using System.Text.RegularExpressions;
using System.Xml.Linq;
using StickLock.Models;

namespace StickLock.Services;

public class ActionMapsXmlService : IActionMapsXmlService {
    private readonly IAppConfigService _configService;
    private readonly IDirectInputService _directInputService;
    private readonly IStarCitizenDetector _starCitizenDetector;
    private readonly IActivityLogService _logService;
    private readonly SemaphoreSlim _syncLock = new(1, 1);

    private static readonly Regex GuidRegex = new(
        @"\{([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})\}",
        RegexOptions.Compiled);

    public ActionMapsXmlService(
        IAppConfigService configService,
        IDirectInputService directInputService,
        IStarCitizenDetector starCitizenDetector,
        IActivityLogService logService) {
        _configService = configService;
        _directInputService = directInputService;
        _starCitizenDetector = starCitizenDetector;
        _logService = logService;
    }

    public async Task<SyncStatus> CheckSyncStatusAsync() {
        if (_starCitizenDetector.IsGameRunning()) {
            return SyncStatus.StarCitizenActive;
        }

        var xmlPath = _configService.Config.StarCitizenPath;
        if (string.IsNullOrWhiteSpace(xmlPath) || !File.Exists(xmlPath)) {
            return SyncStatus.FileNotFound;
        }

        var canonical = _configService.Config.CanonicalSticks;
        var liveDevices = _directInputService.CurrentDevices;
        if (canonical.Count == 0) {
            var xml = await GetXmlMappingsAsync();
            if (xml.Count >= 2 && liveDevices.Count >= 2) {
                var alignment = await CheckAlignmentAsync();
                return alignment.IsMisaligned ? SyncStatus.NeedsSync : SyncStatus.Aligned;
            }
            return SyncStatus.Unknown;
        }

        foreach (var stick in canonical) {
            var found = liveDevices.Any(d => IsStickMatch(stick, d));
            if (!found) {
                return SyncStatus.SticksDisconnected;
            }
        }

        var xmlMappings = await GetXmlMappingsAsync();
        if (xmlMappings.Count == 0) {
            return SyncStatus.Unknown;
        }

        var needsSync = CheckIfNeedsSync(canonical, liveDevices, xmlMappings);
        return needsSync ? SyncStatus.NeedsSync : SyncStatus.Aligned;
    }

    public async Task<MappingAlignmentCheck> CheckAlignmentAsync() {
        var check = new MappingAlignmentCheck();
        check.IsGameRunning = _starCitizenDetector.IsGameRunning();

        var xmlPath = _configService.Config.StarCitizenPath;
        if (string.IsNullOrWhiteSpace(xmlPath) || !File.Exists(xmlPath)) {
            check.Status = SyncStatus.FileNotFound;
            check.StatusMessage = "actionmaps.xml not found. Please verify Star Citizen path.";
            return check;
        }

        var xmlMappings = await GetXmlMappingsAsync();
        check.ExistingXmlDevices = xmlMappings.ToList();

        var canonical = _configService.Config.CanonicalSticks;
        check.HasCanonicalConfigured = canonical.Count >= 2;

        var liveDevices = _directInputService.CurrentDevices;

        if (canonical.Count >= 2) {
            var missing = canonical.Where(c => !liveDevices.Any(d => IsStickMatch(c, d))).ToList();
            if (missing.Count > 0) {
                check.Status = SyncStatus.SticksDisconnected;
                check.StatusMessage = $"Disconnected flight stick(s): {string.Join(", ", missing.Select(m => m.FriendlyRoleName))}";
                return check;
            }

            foreach (var stick in canonical) {
                var live = liveDevices.FirstOrDefault(d => IsStickMatch(stick, d));
                var xmlEntry = xmlMappings.FirstOrDefault(x =>
                    (stick.InstanceGuid != Guid.Empty && x.ExtractedGuid == stick.InstanceGuid) ||
                    (stick.ProductGuid != Guid.Empty && x.ExtractedGuid == stick.ProductGuid) ||
                    (!string.IsNullOrWhiteSpace(stick.ProductName) && string.Equals(x.ProductName, stick.ProductName, StringComparison.OrdinalIgnoreCase)))
                    ?? xmlMappings.FirstOrDefault(x => x.Instance == stick.RoleSlot);

                var liveSlot = live?.SlotIndex ?? 0;
                var xmlInst = xmlEntry?.Instance ?? stick.RoleSlot;

                check.Mismatches.Add(new StickMismatchDetail {
                    DeviceName = stick.FriendlyRoleName,
                    XmlInstance = xmlInst,
                    LiveWindowsSlot = liveSlot
                });

                if (xmlInst != liveSlot) {
                    check.IsMisaligned = true;
                }
            }
        } else if (xmlMappings.Count >= 2) {
            foreach (var xmlEntry in xmlMappings) {
                var live = liveDevices.FirstOrDefault(d =>
                    (xmlEntry.ExtractedGuid != Guid.Empty && d.InstanceGuid == xmlEntry.ExtractedGuid) ||
                    (xmlEntry.ExtractedGuid != Guid.Empty && d.ProductGuid == xmlEntry.ExtractedGuid) ||
                    string.Equals(d.ProductName, xmlEntry.ProductName, StringComparison.OrdinalIgnoreCase));

                if (live != null) {
                    var isFlipped = xmlEntry.Instance != live.SlotIndex;
                    check.Mismatches.Add(new StickMismatchDetail {
                        DeviceName = live.ProductName,
                        XmlInstance = xmlEntry.Instance,
                        LiveWindowsSlot = live.SlotIndex
                    });

                    if (isFlipped) {
                        check.IsMisaligned = true;
                    }
                }
            }
        }

        if (!check.IsMisaligned && liveDevices.Count > 0) {
            try {
                await using var stream = File.OpenRead(xmlPath);
                var doc = await XDocument.LoadAsync(stream, LoadOptions.None, CancellationToken.None);
                var optionsSwapMap = ComputeSlotSwapMap(canonical, liveDevices, xmlMappings);
                var rebindSwapMap = ComputeRebindSwapMap(doc, canonical, liveDevices, optionsSwapMap);
                if (rebindSwapMap.Count > 0) {
                    check.IsMisaligned = true;
                    foreach (var kv in rebindSwapMap) {
                        var liveMatch = liveDevices.FirstOrDefault(d => d.SlotIndex == kv.Value);
                        check.Mismatches.Add(new StickMismatchDetail {
                            DeviceName = $"{liveMatch?.ProductName ?? $"Stick {kv.Value}"} (Rebinds)",
                            XmlInstance = kv.Key,
                            LiveWindowsSlot = kv.Value
                        });
                    }
                }
            } catch {
                // Ignore transient XML read failures during status polling
            }
        }

        check.InGameResortCommand = await GetConsoleResortCommandAsync();

        if (check.IsMisaligned) {
            check.Status = SyncStatus.NeedsSync;
            check.CanAutoFix = !check.IsGameRunning || _configService.Config.AllowSyncWhileGameRunning;
            check.StatusMessage = check.IsGameRunning
                ? "Star Citizen is running and joystick slot order is inverted! Use in-game console command or Force Sync."
                : "Star Citizen joystick slot assignments do not match current Windows DirectInput enumeration order!";
        } else if (canonical.Count >= 2 || (xmlMappings.Count >= 2 && check.Mismatches.Count >= 2)) {
            check.Status = check.IsGameRunning ? SyncStatus.StarCitizenActive : SyncStatus.Aligned;
            check.StatusMessage = check.IsGameRunning
                ? "Star Citizen is running. Sticks are currently aligned."
                : "All flight sticks are correctly aligned with Star Citizen mappings.";
        } else {
            check.Status = SyncStatus.Unknown;
            check.StatusMessage = "Awaiting flight stick configuration or device connection.";
        }

        var backups = GetAvailableBackups();
        if (backups.Count > 0) {
            check.LatestBackupPath = backups[0];
        }

        return check;
    }

    public async Task<SyncResult> FixAndSyncAsync(bool force = false) {
        var canonical = _configService.Config.CanonicalSticks;
        if (canonical.Count < 2) {
            return await AutoLockAndAlignFromXmlAsync(force);
        }

        return await SyncAsync(force);
    }

    public async Task<SyncResult> AutoLockAndAlignFromXmlAsync(bool force = false) {
        var xmlPath = _configService.Config.StarCitizenPath;
        var xmlMappings = await GetXmlMappingsAsync();
        if (xmlMappings.Count == 0) {
            return SyncResult.Fail("No joystick mappings found in Star Citizen actionmaps.xml.");
        }

        var boundInstances = await GetBoundJoystickInstancesAsync(xmlPath);
        var candidates = xmlMappings
            .Where(x => !string.IsNullOrWhiteSpace(x.ProductName))
            .ToList();

        // Filter out keyboards, keypads, and mice presenting as DirectInput devices if real flight controllers are detected
        var nonKeyboard = candidates.Where(c =>
            !c.ProductName.Contains("Keychron", StringComparison.OrdinalIgnoreCase) &&
            !c.ProductName.Contains("Keyboard", StringComparison.OrdinalIgnoreCase) &&
            !c.ProductName.Contains("Mouse", StringComparison.OrdinalIgnoreCase)).ToList();
        if (nonKeyboard.Count >= 2) {
            candidates = nonKeyboard;
        }

        var withRebinds = candidates.Where(x => boundInstances.Contains(x.Instance)).ToList();
        if (withRebinds.Count >= 2) {
            candidates = withRebinds;
        }

        var detectedFlightSlot = await DetectFlightStickSlotFromXmlAsync(xmlPath);
        var detectedStrafeSlots = await DetectStrafeStickSlotsFromXmlAsync(xmlPath);

        while (_configService.Config.CanonicalSticks.Count > 0) {
            await _configService.RemoveCanonicalStickAsync(_configService.Config.CanonicalSticks[0].RoleSlot);
        }

        var liveDevices = await _directInputService.RefreshDevicesAsync();
        var added = 0;

        foreach (var xml in candidates) {
            var live = liveDevices.FirstOrDefault(d =>
                (xml.ExtractedGuid != Guid.Empty && d.InstanceGuid == xml.ExtractedGuid) ||
                (xml.ExtractedGuid != Guid.Empty && d.ProductGuid == xml.ExtractedGuid) ||
                string.Equals(d.ProductName, xml.ProductName, StringComparison.OrdinalIgnoreCase));

            var stickName = live != null ? live.ProductName : xml.ProductName;
            string friendlyRole;
            if (xml.Instance == detectedFlightSlot || IsRightStickName(stickName)) {
                friendlyRole = $"Right Stick (Pitch / Yaw / Roll)";
            } else if (detectedStrafeSlots.Contains(xml.Instance) || IsLeftStickName(stickName)) {
                friendlyRole = $"Left Stick (Strafe / Throttle)";
            } else {
                friendlyRole = $"Stick {xml.Instance} ({stickName})";
            }

            var deviceToAssign = live ?? new DirectInputDevice {
                SlotIndex = xml.Instance,
                ProductName = stickName,
                InstanceGuid = xml.ExtractedGuid,
                ProductGuid = xml.ExtractedGuid
            };

            await _configService.SetCanonicalStickAsync(xml.Instance, deviceToAssign, friendlyRole);
            added++;
        }

        _logService.LogSuccess($"Auto-locked {added} canonical joystick assignment(s) from Star Citizen XML.");

        var status = await CheckSyncStatusAsync();
        if (status == SyncStatus.NeedsSync) {
            return await SyncAsync(force);
        }

        return SyncResult.Ok($"Locked {added} joystick(s) from Star Citizen. Devices are aligned with current Windows order.", changesMade: false, status: SyncStatus.Aligned);
    }

    private static async Task<HashSet<int>> GetBoundJoystickInstancesAsync(string? xmlPath) {
        var result = new HashSet<int>();
        if (string.IsNullOrWhiteSpace(xmlPath) || !File.Exists(xmlPath)) {
            return result;
        }

        try {
            await using var stream = File.OpenRead(xmlPath);
            var doc = await XDocument.LoadAsync(stream, LoadOptions.None, CancellationToken.None);
            var jsRegex = new Regex(@"\bjs(\d+)_", RegexOptions.Compiled);
            foreach (var rebind in doc.Descendants("rebind")) {
                var input = (string?)rebind.Attribute("input");
                if (string.IsNullOrWhiteSpace(input)) {
                    continue;
                }
                foreach (Match m in jsRegex.Matches(input)) {
                    if (int.TryParse(m.Groups[1].Value, out var inst)) {
                        result.Add(inst);
                    }
                }
            }
        } catch { }

        return result;
    }

    public async Task<SyncResult> SyncAsync(bool force = false) {
        var isGameRunning = _starCitizenDetector.IsGameRunning();
        if (isGameRunning && !force && !_configService.Config.AllowSyncWhileGameRunning) {
            var resortCmd = await GetConsoleResortCommandAsync();
            _logService.LogWarning(
                "Star Citizen is running. Auto-sync skipped to avoid file lock conflict.",
                $"Use game console (~) command: {resortCmd}");
            return SyncResult.Fail("Star Citizen is currently running. Use in-game console resort command or enable Force Sync.", SyncStatus.StarCitizenActive);
        }

        var xmlPath = _configService.Config.StarCitizenPath;
        if (string.IsNullOrWhiteSpace(xmlPath) || !File.Exists(xmlPath)) {
            _logService.LogError("actionmaps.xml not found at specified path.", xmlPath ?? "Empty path");
            return SyncResult.Fail($"File not found: {xmlPath}", SyncStatus.FileNotFound);
        }

        if (_configService.Config.CanonicalSticks.Count < 2) {
            var xmlMappings = await GetXmlMappingsAsync();
            if (xmlMappings.Count >= 2) {
                _logService.LogInfo("Fewer than 2 canonical sticks configured; auto-locking sticks from detected game configuration...");
                return await AutoLockAndAlignFromXmlAsync(force);
            }

            _logService.LogInfo("Need at least 2 canonical sticks configured to evaluate sync.", $"Configured: {_configService.Config.CanonicalSticks.Count}");
            return SyncResult.Ok("Less than 2 flight sticks detected. Please connect your sticks or lock slots in Controllers & Slots.", changesMade: false, status: SyncStatus.Aligned);
        }

        await _syncLock.WaitAsync();
        try {
            var canonical = _configService.Config.CanonicalSticks;
            if (canonical.Count < 2) {
                return SyncResult.Ok("Less than 2 flight sticks configured. Nothing to sync.", changesMade: false, status: SyncStatus.Aligned);
            }

            var liveDevices = await _directInputService.RefreshDevicesAsync();
            var missingSticks = canonical.Where(c => !liveDevices.Any(d => IsStickMatch(c, d))).ToList();
            if (missingSticks.Count > 0) {
                var missingNames = string.Join(", ", missingSticks.Select(m => m.FriendlyRoleName));
                _logService.LogWarning($"Cannot sync: Sticks disconnected ({missingNames})");
                return SyncResult.Fail($"Disconnected sticks: {missingNames}", SyncStatus.SticksDisconnected);
            }

            // Collect all target XML paths to sync (primary + any other detected SC installs if SyncAllDetectedInstalls is enabled)
            var targetPaths = new List<string> { xmlPath };
            if (_configService.Config.SyncAllDetectedInstalls) {
                foreach (var install in _configService.GetDetectedInstalls()) {
                    if (install.HasActionMapsXml &&
                        !string.IsNullOrWhiteSpace(install.ActionMapsPath) &&
                        !targetPaths.Contains(install.ActionMapsPath, StringComparer.OrdinalIgnoreCase)) {
                        targetPaths.Add(install.ActionMapsPath);
                    }
                }
            }

            var syncedChannels = new List<string>();
            string? primaryBackupPath = null;
            Dictionary<int, int>? primarySwapMap = null;

            foreach (var targetXml in targetPaths) {
                var targetMappings = await ParseXmlMappingsFromFileAsync(targetXml);
                var optionsSwapMap = ComputeSlotSwapMap(canonical, liveDevices, targetMappings);
                var doc = await Task.Run(() => XDocument.Load(targetXml));
                var rebindSwapMap = ComputeRebindSwapMap(doc, canonical, liveDevices, optionsSwapMap);
                if (optionsSwapMap.Count == 0 && rebindSwapMap.Count == 0) {
                    continue;
                }

                if (string.Equals(targetXml, xmlPath, StringComparison.OrdinalIgnoreCase)) {
                    primarySwapMap = rebindSwapMap.Count > 0 ? rebindSwapMap : optionsSwapMap;
                }

                var bPath = await Task.Run(() => {
                    var backup = CreateBackup(targetXml);
                    ApplyTransform(doc, optionsSwapMap, rebindSwapMap);
                    doc.Save(targetXml);

                    if (string.Equals(targetXml, xmlPath, StringComparison.OrdinalIgnoreCase)) {
                        try {
                            Directory.CreateDirectory(_configService.MappingsDirectory);
                            var persistentActivePath = Path.Combine(_configService.MappingsDirectory, "active_actionmaps.xml");
                            doc.Save(persistentActivePath);
                        } catch { }
                    }

                    if (_configService.Config.AutoDeployToMappingsFolder) {
                        try {
                            var scMappingsDir = ResolveMappingsDirectoryForXml(targetXml);
                            if (!string.IsNullOrWhiteSpace(scMappingsDir)) {
                                Directory.CreateDirectory(scMappingsDir);
                                var activeDeployPath = Path.Combine(scMappingsDir, "layout_StickLock_Active.xml");
                                doc.Save(activeDeployPath);
                            }
                        } catch { }
                    }

                    return backup;
                });

                if (primaryBackupPath == null || string.Equals(targetXml, xmlPath, StringComparison.OrdinalIgnoreCase)) {
                    primaryBackupPath = bPath;
                }

                syncedChannels.Add(ResolveChannelLabel(targetXml));
            }

            if (syncedChannels.Count == 0) {
                _logService.LogSuccess("Sticks are already aligned with actionmaps.xml.");
                return SyncResult.Ok("Sticks are already aligned with actionmaps.xml.", changesMade: false, status: SyncStatus.Aligned);
            }

            var activeSwap = primarySwapMap ?? new Dictionary<int, int>();
            var swapDescriptions = activeSwap.Count > 0
                ? string.Join(", ", activeSwap.Select(kv => $"js{kv.Key} -> js{kv.Value}"))
                : "aligned slots";
            var channelLabel = string.Join(", ", syncedChannels.Distinct(StringComparer.OrdinalIgnoreCase));
            var deployNote = _configService.Config.AutoDeployToMappingsFolder
                ? " (Deployed layout_StickLock_Active.xml)"
                : "";
            var summary = $"Synced [{channelLabel}] actionmaps.xml: {swapDescriptions}{deployNote}";
            _logService.LogSuccess(summary, primaryBackupPath != null ? $"Backup created: {Path.GetFileName(primaryBackupPath)}" : "");

            return SyncResult.Ok(summary, changesMade: true, backupPath: primaryBackupPath, status: SyncStatus.Aligned);
        } catch (Exception ex) {
            _logService.LogError($"Sync error: {ex.Message}", ex.ToString());
            return SyncResult.Fail($"Error during sync: {ex.Message}");
        } finally {
            _syncLock.Release();
        }
    }

    public async Task<SyncResult> PropagateActiveToDetectedInstallsAsync(bool force = false) {
        var isGameRunning = _starCitizenDetector.IsGameRunning();
        if (isGameRunning && !force && !_configService.Config.AllowSyncWhileGameRunning) {
            return SyncResult.Fail("Star Citizen is currently running. Close the game or enable Force Sync before propagating across installs.", SyncStatus.StarCitizenActive);
        }

        var sourceXml = _configService.Config.StarCitizenPath;
        if (string.IsNullOrWhiteSpace(sourceXml) || !File.Exists(sourceXml)) {
            return SyncResult.Fail("Active actionmaps.xml not found to propagate.", SyncStatus.FileNotFound);
        }

        // First ensure the active XML itself is aligned with live DirectInput order
        if (_configService.Config.CanonicalSticks.Count >= 2) {
            await SyncAsync(force);
        }

        var installs = _configService.GetDetectedInstalls()
            .Where(i => i.IsDirectoryPresent && !string.IsNullOrWhiteSpace(i.ActionMapsPath))
            .ToList();

        if (installs.Count == 0) {
            return SyncResult.Fail("No Star Citizen environment folders (LIVE, PTU, EPTU, TECH-PREVIEW) detected.");
        }

        var updatedChannels = new List<string>();
        try {
            await Task.Run(() => {
                foreach (var install in installs) {
                    if (!string.Equals(install.ActionMapsPath, sourceXml, StringComparison.OrdinalIgnoreCase)) {
                        var targetDir = Path.GetDirectoryName(install.ActionMapsPath);
                        if (!string.IsNullOrWhiteSpace(targetDir)) {
                            Directory.CreateDirectory(targetDir);
                            if (File.Exists(install.ActionMapsPath)) {
                                CreateBackup(install.ActionMapsPath);
                            }
                            File.Copy(sourceXml, install.ActionMapsPath, overwrite: true);
                        }
                    }

                    if (_configService.Config.AutoDeployToMappingsFolder && !string.IsNullOrWhiteSpace(install.MappingsDirectory)) {
                        Directory.CreateDirectory(install.MappingsDirectory);
                        File.Copy(sourceXml, Path.Combine(install.MappingsDirectory, "layout_StickLock_Active.xml"), overwrite: true);
                    }

                    updatedChannels.Add(install.ChannelName);
                }
            });

            var msg = $"Synchronized active mappings across {updatedChannels.Count} install(s): {string.Join(", ", updatedChannels)}";
            _logService.LogSuccess(msg);
            return SyncResult.Ok(msg, changesMade: true, status: SyncStatus.Aligned);
        } catch (Exception ex) {
            _logService.LogError($"Failed to propagate across installs: {ex.Message}");
            return SyncResult.Fail($"Failed to propagate across installs: {ex.Message}");
        }
    }

    public async Task<IReadOnlyList<XmlStickMapping>> GetXmlMappingsAsync() {
        return await ParseXmlMappingsFromFileAsync(_configService.Config.StarCitizenPath);
    }

    private async Task<IReadOnlyList<XmlStickMapping>> ParseXmlMappingsFromFileAsync(string? xmlPath) {
        if (string.IsNullOrWhiteSpace(xmlPath) || !File.Exists(xmlPath)) {
            return Array.Empty<XmlStickMapping>();
        }

        try {
            await using var stream = File.OpenRead(xmlPath);
            var doc = await XDocument.LoadAsync(stream, LoadOptions.None, CancellationToken.None);
            var results = new List<XmlStickMapping>();
            var seenInstances = new HashSet<int>();

            var optionNodes = doc.Descendants("options")
                .Where(e => string.Equals((string?)e.Attribute("type"), "joystick", StringComparison.OrdinalIgnoreCase));

            foreach (var opt in optionNodes) {
                var instanceAttr = (string?)opt.Attribute("instance");
                if (!int.TryParse(instanceAttr, out var instance)) {
                    continue;
                }

                var productAttr = (string?)opt.Attribute("Product") ?? string.Empty;
                if (string.IsNullOrWhiteSpace(productAttr)) {
                    continue;
                }

                if (!seenInstances.Add(instance)) {
                    continue;
                }

                var guid = Guid.Empty;
                var guidMatch = GuidRegex.Match(productAttr);
                if (guidMatch.Success) {
                    _ = Guid.TryParse(guidMatch.Groups[1].Value, out guid);
                }

                var productName = productAttr;
                if (guidMatch.Success) {
                    productName = productAttr.Replace(guidMatch.Value, "").Trim();
                }

                results.Add(new XmlStickMapping {
                    Instance = instance,
                    ProductAttribute = productAttr,
                    ProductName = productName,
                    ExtractedGuid = guid
                });
            }

            return results.OrderBy(r => r.Instance).ToList();
        } catch {
            return Array.Empty<XmlStickMapping>();
        }
    }

    private string? ResolveMappingsDirectoryForXml(string xmlPath) {
        try {
            var profilesDefaultDir = Path.GetDirectoryName(xmlPath);
            var profilesDir = Path.GetDirectoryName(profilesDefaultDir);
            var clientZeroDir = Path.GetDirectoryName(profilesDir);
            if (!string.IsNullOrWhiteSpace(clientZeroDir)) {
                return Path.Combine(clientZeroDir, "Controls", "Mappings");
            }
        } catch { }
        return GetStarCitizenMappingsDirectory();
    }

    private static string ResolveChannelLabel(string xmlPath) {
        var known = new[] { "LIVE", "PTU", "EPTU", "TECH-PREVIEW", "TECHPREVIEW", "HOTFIX" };
        foreach (var ch in known) {
            if (xmlPath.Contains(Path.DirectorySeparatorChar + ch + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                xmlPath.Contains("/" + ch + "/", StringComparison.OrdinalIgnoreCase)) {
                return string.Equals(ch, "TECHPREVIEW", StringComparison.OrdinalIgnoreCase) ? "TECH-PREVIEW" : ch.ToUpperInvariant();
            }
        }
        return "ACTIVE";
    }

    public async Task<IReadOnlyList<string>> GetConsoleResortCommandsAsync() {
        var canonical = _configService.Config.CanonicalSticks;
        var liveDevices = _directInputService.CurrentDevices;

        var xmlMappings = await GetXmlMappingsAsync();
        var swapMap = ComputeSlotSwapMap(canonical, liveDevices, xmlMappings);

        var commands = new List<string>();
        var handledPairs = new HashSet<string>();

        foreach (var (fromInst, toInst) in swapMap) {
            if (fromInst == toInst) {
                continue;
            }

            var min = Math.Min(fromInst, toInst);
            var max = Math.Max(fromInst, toInst);
            if (min == max) {
                continue;
            }

            var key = $"{min}_{max}";
            if (handledPairs.Add(key)) {
                commands.Add($"pp_resortdevices joystick {min} {max}");
            }
        }

        return commands;
    }

    public async Task<string> GetConsoleResortCommandAsync() {
        var commands = await GetConsoleResortCommandsAsync();
        return string.Join(" ; ", commands);
    }

    public async Task<SyncResult> RestoreLatestBackupAsync() {
        await _syncLock.WaitAsync();
        try {
            var xmlPath = _configService.Config.StarCitizenPath;
            if (string.IsNullOrWhiteSpace(xmlPath)) {
                return SyncResult.Fail("Star Citizen path is not configured.");
            }

            var backups = GetAvailableBackups();
            if (backups.Count == 0) {
                return SyncResult.Fail("No backups found to restore.");
            }

            var latest = backups[0];
            await Task.Run(() => File.Copy(latest, xmlPath, overwrite: true));
            var fileName = Path.GetFileName(latest);
            _logService.LogSuccess($"Restored backup: {fileName}");
            return SyncResult.Ok($"Successfully restored {fileName}", changesMade: true, backupPath: latest);
        } catch (Exception ex) {
            _logService.LogError($"Failed to restore backup: {ex.Message}", ex.ToString());
            return SyncResult.Fail($"Failed to restore backup: {ex.Message}");
        } finally {
            _syncLock.Release();
        }
    }

    public IReadOnlyList<string> GetAvailableBackups() {
        var backupDir = Path.Combine(_configService.BaseDirectory, "backups");
        var results = new List<FileInfo>();

        if (Directory.Exists(backupDir)) {
            results.AddRange(Directory.GetFiles(backupDir, "actionmaps_backup_*.xml").Select(f => new FileInfo(f)));
        }

        var xmlPath = _configService.Config.StarCitizenPath;
        if (!string.IsNullOrWhiteSpace(xmlPath)) {
            var dir = Path.GetDirectoryName(xmlPath);
            if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir)) {
                var legacyDir = Path.Combine(dir, "StickLock_Backups");
                if (Directory.Exists(legacyDir)) {
                    results.AddRange(Directory.GetFiles(legacyDir, "actionmaps_backup_*.xml").Select(f => new FileInfo(f)));
                }
            }
        }

        return results.OrderByDescending(f => f.CreationTime)
            .Select(f => f.FullName)
            .Distinct()
            .ToList();
    }

    public async Task<SyncResult> ExportActiveXmlAsync(string destinationPath) {
        var xmlPath = _configService.Config.StarCitizenPath;
        if (string.IsNullOrWhiteSpace(xmlPath) || !File.Exists(xmlPath)) {
            _logService.LogError("Export failed: Active actionmaps.xml file does not exist.");
            return SyncResult.Fail("Active actionmaps.xml not found. Nothing to export.", SyncStatus.FileNotFound);
        }

        try {
            await Task.Run(() => {
                var destDir = Path.GetDirectoryName(destinationPath);
                if (!string.IsNullOrWhiteSpace(destDir)) {
                    Directory.CreateDirectory(destDir);
                }
                File.Copy(xmlPath, destinationPath, overwrite: true);
            });

            var fileName = Path.GetFileName(destinationPath);
            _logService.LogSuccess($"Exported profile XML to {fileName}", destinationPath);
            return SyncResult.Ok($"Successfully exported profile to {fileName}", changesMade: false);
        } catch (Exception ex) {
            _logService.LogError($"Export failed: {ex.Message}", ex.ToString());
            return SyncResult.Fail($"Failed to export XML: {ex.Message}");
        }
    }

    public async Task<SyncResult> ImportAndApplyXmlAsync(string sourcePath) {
        if (!File.Exists(sourcePath)) {
            return SyncResult.Fail($"Import file not found: {sourcePath}");
        }

        var xmlPath = _configService.Config.StarCitizenPath;
        if (string.IsNullOrWhiteSpace(xmlPath)) {
            return SyncResult.Fail("Active actionmaps.xml path is not configured.");
        }

        if (_starCitizenDetector.IsGameRunning()) {
            return SyncResult.Fail("Star Citizen is currently running. Please close the game before applying a new profile XML.", SyncStatus.StarCitizenActive);
        }

        await _syncLock.WaitAsync();
        string? backupPath = null;
        try {
            await Task.Run(() => {
                var doc = XDocument.Load(sourcePath);
                if (doc.Root == null) {
                    throw new InvalidOperationException("Imported XML file is empty or missing root element.");
                }

                var targetDir = Path.GetDirectoryName(xmlPath);
                if (!string.IsNullOrWhiteSpace(targetDir)) {
                    Directory.CreateDirectory(targetDir);
                }

                if (File.Exists(xmlPath)) {
                    backupPath = CreateBackup(xmlPath);
                }

                File.Copy(sourcePath, xmlPath, overwrite: true);
            });

            var importName = Path.GetFileName(sourcePath);
            _logService.LogSuccess($"Imported and applied '{importName}' to active game XML.", backupPath != null ? $"Backup saved: {Path.GetFileName(backupPath)}" : "");
        } catch (Exception ex) {
            _logService.LogError($"Import error: {ex.Message}", ex.ToString());
            return SyncResult.Fail($"Import error: {ex.Message}");
        } finally {
            _syncLock.Release();
        }

        // Run sync to immediately align the newly imported profile with physical sticks
        var syncResult = await SyncAsync();
        if (syncResult.ChangesMade) {
            _logService.LogSuccess("Imported profile automatically aligned with current physical joysticks.");
            return SyncResult.Ok($"Applied '{Path.GetFileName(sourcePath)}' and aligned joystick slots to Windows order.", changesMade: true, status: SyncStatus.Aligned);
        }

        return SyncResult.Ok($"Applied '{Path.GetFileName(sourcePath)}' to active game XML.", changesMade: true, status: SyncStatus.Aligned);
    }

    public async Task<XmlProfileSummary> InspectXmlProfileAsync(string filePath) {
        var summary = new XmlProfileSummary {
            FilePath = filePath,
            FileName = Path.GetFileName(filePath)
        };

        if (!File.Exists(filePath)) {
            summary.IsValid = false;
            summary.ErrorMessage = "File does not exist.";
            return summary;
        }

        try {
            return await Task.Run(async () => {
                await using var stream = File.OpenRead(filePath);
                var doc = await XDocument.LoadAsync(stream, LoadOptions.None, CancellationToken.None);
                var options = doc.Descendants("options")
                    .Where(e => string.Equals((string?)e.Attribute("type"), "joystick", StringComparison.OrdinalIgnoreCase) &&
                                !string.IsNullOrWhiteSpace((string?)e.Attribute("Product")))
                    .ToList();

                var seenInstances = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var opt in options) {
                    var inst = (string?)opt.Attribute("instance") ?? string.Empty;
                    if (!seenInstances.Add(inst)) {
                        continue;
                    }
                    var product = (string?)opt.Attribute("Product") ?? $"Joystick {inst}";
                    var guidMatch = GuidRegex.Match(product);
                    if (guidMatch.Success) {
                        product = product.Replace(guidMatch.Value, "").Trim();
                    }
                    summary.DeviceNames.Add(product.Trim());
                }
                summary.JoystickOptionsCount = summary.DeviceNames.Count;

                summary.RebindCount = doc.Descendants("rebind").Count();
                summary.IsValid = true;
                return summary;
            });
        } catch (Exception ex) {
            summary.IsValid = false;
            summary.ErrorMessage = ex.Message;
            return summary;
        }
    }

    public async Task<IReadOnlyList<ControllerMappingItem>> GetDetailedMappingsAsync(string? filePath = null) {
        filePath ??= _configService.Config.StarCitizenPath;
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) {
            return Array.Empty<ControllerMappingItem>();
        }

        try {
            return await Task.Run(async () => {
                await using var stream = File.OpenRead(filePath);
                var doc = await XDocument.LoadAsync(stream, LoadOptions.None, CancellationToken.None);

                var deviceLookup = new Dictionary<int, (string Name, string Guid)>();
                foreach (var opt in doc.Descendants("options").Where(o => (string?)o.Attribute("type") == "joystick")) {
                    var instStr = (string?)opt.Attribute("instance") ?? "";
                    if (int.TryParse(instStr, out var inst)) {
                        var prod = (string?)opt.Attribute("Product") ?? $"Joystick {inst}";
                        var guid = string.Empty;
                        var guidMatch = GuidRegex.Match(prod);
                        if (guidMatch.Success) {
                            guid = guidMatch.Value.Trim('{', '}');
                            prod = prod.Replace(guidMatch.Value, "").Trim();
                        }
                        deviceLookup[inst] = (prod.Trim(), guid);
                    }
                }

                var items = new List<ControllerMappingItem>();
                var jsInputRegex = new Regex(@"^js(\d+)_(.+)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
                var kbInputRegex = new Regex(@"^kb\d*_(.+)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
                var mouseInputRegex = new Regex(@"^(?:mo\d*_|mouse_)(.+)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
                var gpInputRegex = new Regex(@"^gp\d*_(.+)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

                foreach (var map in doc.Descendants("actionmap")) {
                    var mapName = (string?)map.Attribute("name") ?? "general";
                    var displayCategory = FormatActionMapCategory(mapName);

                    foreach (var action in map.Elements("action")) {
                        var actionName = (string?)action.Attribute("name") ?? "";
                        var displayAction = FormatActionName(actionName);

                        foreach (var rebind in action.Elements("rebind")) {
                            var input = (string?)rebind.Attribute("input") ?? "";
                            if (string.IsNullOrWhiteSpace(input)) {
                                continue;
                            }

                            var jsMatch = jsInputRegex.Match(input);
                            if (jsMatch.Success && int.TryParse(jsMatch.Groups[1].Value, out var stickInst)) {
                                var rawInput = jsMatch.Groups[2].Value;
                                var (inputType, displayInput) = FormatInputTypeAndDisplay(rawInput);

                                var devName = deviceLookup.TryGetValue(stickInst, out var devInfo)
                                    ? devInfo.Name
                                    : $"Joystick #{stickInst}";
                                var devGuid = devInfo.Guid ?? string.Empty;

                                items.Add(new ControllerMappingItem {
                                    StickInstance = stickInst,
                                    DeviceName = devName,
                                    DeviceGuid = devGuid,
                                    DeviceCategory = "Joystick",
                                    InputCode = input,
                                    InputType = inputType,
                                    DisplayInput = displayInput,
                                    ActionMap = mapName,
                                    ActionName = actionName,
                                    DisplayCategory = displayCategory,
                                    DisplayAction = displayAction,
                                    IsInverted = (string?)rebind.Attribute("invert") == "1",
                                    MultiTap = (string?)rebind.Attribute("multiTap") == "2" ? "Double Tap" : ""
                                });
                                continue;
                            }

                            var kbMatch = kbInputRegex.Match(input);
                            if (kbMatch.Success) {
                                var rawKey = kbMatch.Groups[1].Value;
                                items.Add(new ControllerMappingItem {
                                    StickInstance = ControllerMappingItem.KeyboardMouseSlot,
                                    DeviceName = "Keyboard & Mouse",
                                    DeviceCategory = "KeyboardMouse",
                                    InputCode = input,
                                    InputType = "Key",
                                    DisplayInput = FormatKeyDisplay(rawKey),
                                    ActionMap = mapName,
                                    ActionName = actionName,
                                    DisplayCategory = displayCategory,
                                    DisplayAction = displayAction,
                                    IsInverted = (string?)rebind.Attribute("invert") == "1",
                                    MultiTap = (string?)rebind.Attribute("multiTap") == "2" ? "Double Tap" : ""
                                });
                                continue;
                            }

                            var moMatch = mouseInputRegex.Match(input);
                            if (moMatch.Success) {
                                var rawMouse = moMatch.Groups[1].Value;
                                items.Add(new ControllerMappingItem {
                                    StickInstance = ControllerMappingItem.KeyboardMouseSlot,
                                    DeviceName = "Keyboard & Mouse",
                                    DeviceCategory = "KeyboardMouse",
                                    InputCode = input,
                                    InputType = "Mouse",
                                    DisplayInput = FormatMouseDisplay(rawMouse),
                                    ActionMap = mapName,
                                    ActionName = actionName,
                                    DisplayCategory = displayCategory,
                                    DisplayAction = displayAction,
                                    IsInverted = (string?)rebind.Attribute("invert") == "1",
                                    MultiTap = (string?)rebind.Attribute("multiTap") == "2" ? "Double Tap" : ""
                                });
                                continue;
                            }

                            var gpMatch = gpInputRegex.Match(input);
                            if (gpMatch.Success) {
                                var rawGp = gpMatch.Groups[1].Value;
                                items.Add(new ControllerMappingItem {
                                    StickInstance = ControllerMappingItem.GamepadSlot,
                                    DeviceName = "Xbox Controller (Gamepad)",
                                    DeviceCategory = "Gamepad",
                                    InputCode = input,
                                    InputType = "Gamepad",
                                    DisplayInput = FormatGamepadDisplay(rawGp),
                                    ActionMap = mapName,
                                    ActionName = actionName,
                                    DisplayCategory = displayCategory,
                                    DisplayAction = displayAction,
                                    IsInverted = (string?)rebind.Attribute("invert") == "1",
                                    MultiTap = (string?)rebind.Attribute("multiTap") == "2" ? "Double Tap" : ""
                                });
                            }
                        }
                    }
                }

                return (IReadOnlyList<ControllerMappingItem>)items
                    .OrderBy(i => i.StickInstance)
                    .ThenBy(i => i.DisplayCategory)
                    .ThenBy(i => i.DisplayAction)
                    .ToList();
            });
        } catch (Exception ex) {
            _logService.LogError($"Failed to parse detailed mappings from {filePath}: {ex.Message}");
            return Array.Empty<ControllerMappingItem>();
        }
    }

    public async Task<SyncResult> RebindActionAsync(string actionMapName, string actionName, int stickSlot, string inputCode) {
        if (string.IsNullOrWhiteSpace(actionMapName) || string.IsNullOrWhiteSpace(actionName)) {
            return SyncResult.Fail("Action map and action name are required.");
        }

        var xmlPath = _configService.Config.StarCitizenPath;
        if (string.IsNullOrWhiteSpace(xmlPath) || !File.Exists(xmlPath)) {
            return SyncResult.Fail("Star Citizen actionmaps.xml not found.");
        }

        await _syncLock.WaitAsync();
        try {
            CreateBackup(xmlPath);

            var doc = await Task.Run(() => XDocument.Load(xmlPath));
            var root = doc.Element("ActionMaps");
            if (root == null) {
                return SyncResult.Fail("Invalid actionmaps.xml: Missing root <ActionMaps> element.");
            }

            var map = root.Elements("actionmap")
                .FirstOrDefault(m => string.Equals((string?)m.Attribute("name"), actionMapName, StringComparison.OrdinalIgnoreCase));

            if (map == null) {
                map = new XElement("actionmap", new XAttribute("name", actionMapName));
                root.Add(map);
            }

            var action = map.Elements("action")
                .FirstOrDefault(a => string.Equals((string?)a.Attribute("name"), actionName, StringComparison.OrdinalIgnoreCase));

            if (action == null) {
                action = new XElement("action", new XAttribute("name", actionName));
                map.Add(action);
            }

            // Normalize input string based on target device
            var cleanInput = inputCode.Trim();
            string fullInputStr;
            string targetDeviceLabel;
            XElement? existingRebind;

            if (stickSlot == ControllerMappingItem.KeyboardMouseSlot) {
                var clean = cleanInput;
                if (clean.StartsWith("kb1_", StringComparison.OrdinalIgnoreCase)) {
                    clean = clean[4..];
                } else if (clean.StartsWith("mo1_", StringComparison.OrdinalIgnoreCase)) {
                    clean = clean[4..];
                }

                if (clean.StartsWith("mouse", StringComparison.OrdinalIgnoreCase) || clean.StartsWith("wheel", StringComparison.OrdinalIgnoreCase) || clean.StartsWith("maxis", StringComparison.OrdinalIgnoreCase)) {
                    fullInputStr = clean.StartsWith("mo1_", StringComparison.OrdinalIgnoreCase) ? clean : $"mo1_{clean}";
                    targetDeviceLabel = "Mouse";
                } else {
                    fullInputStr = $"kb1_{clean}";
                    targetDeviceLabel = "Keyboard";
                }

                existingRebind = action.Elements("rebind")
                    .FirstOrDefault(r => {
                        var inp = (string?)r.Attribute("input") ?? "";
                        return inp.StartsWith("kb", StringComparison.OrdinalIgnoreCase) || inp.StartsWith("mo", StringComparison.OrdinalIgnoreCase) || inp.StartsWith("mouse", StringComparison.OrdinalIgnoreCase);
                    });
            } else if (stickSlot == ControllerMappingItem.GamepadSlot) {
                var clean = cleanInput;
                if (clean.StartsWith("gp1_", StringComparison.OrdinalIgnoreCase) || clean.StartsWith("gp_", StringComparison.OrdinalIgnoreCase)) {
                    var uIdx = clean.IndexOf('_');
                    clean = clean[(uIdx + 1)..];
                }
                fullInputStr = $"gp1_{clean}";
                targetDeviceLabel = "Xbox Controller";

                existingRebind = action.Elements("rebind")
                    .FirstOrDefault(r => ((string?)r.Attribute("input") ?? "").StartsWith("gp", StringComparison.OrdinalIgnoreCase));
            } else {
                var clean = cleanInput;
                if (clean.StartsWith("js", StringComparison.OrdinalIgnoreCase) && clean.Contains('_')) {
                    var underscoreIdx = clean.IndexOf('_');
                    clean = clean[(underscoreIdx + 1)..];
                }
                fullInputStr = $"js{stickSlot}_{clean}";
                targetDeviceLabel = $"Stick {stickSlot}";

                existingRebind = action.Elements("rebind")
                    .FirstOrDefault(r => ((string?)r.Attribute("input") ?? "").StartsWith("js", StringComparison.OrdinalIgnoreCase));
            }

            if (existingRebind != null) {
                existingRebind.SetAttributeValue("input", fullInputStr);
            } else {
                action.Add(new XElement("rebind", new XAttribute("input", fullInputStr)));
            }

            await Task.Run(() => doc.Save(xmlPath));

            // Also mirror to active layout if auto deploy enabled
            if (_configService.Config.AutoDeployToMappingsFolder) {
                var mappingsDir = GetStarCitizenMappingsDirectory();
                if (!string.IsNullOrWhiteSpace(mappingsDir)) {
                    Directory.CreateDirectory(mappingsDir);
                    File.Copy(xmlPath, Path.Combine(mappingsDir, "layout_StickLock_Active.xml"), overwrite: true);
                }
            }

            _logService.LogSuccess($"Rebound [{actionName}] -> {fullInputStr}");
            return SyncResult.Ok($"Rebound {actionName} to {targetDeviceLabel} ({cleanInput})", changesMade: true, status: SyncStatus.Aligned);
        } catch (Exception ex) {
            _logService.LogError($"Failed to rebind action {actionName}: {ex.Message}");
            return SyncResult.Fail($"Failed to rebind action: {ex.Message}");
        } finally {
            _syncLock.Release();
        }
    }

    public async Task<SyncResult> ClearRebindActionAsync(string actionMapName, string actionName) {
        if (string.IsNullOrWhiteSpace(actionMapName) || string.IsNullOrWhiteSpace(actionName)) {
            return SyncResult.Fail("Action map and action name are required.");
        }

        var xmlPath = _configService.Config.StarCitizenPath;
        if (string.IsNullOrWhiteSpace(xmlPath) || !File.Exists(xmlPath)) {
            return SyncResult.Fail("Star Citizen actionmaps.xml not found.");
        }

        await _syncLock.WaitAsync();
        try {
            CreateBackup(xmlPath);

            var doc = await Task.Run(() => XDocument.Load(xmlPath));
            var root = doc.Element("ActionMaps");
            if (root == null) {
                return SyncResult.Fail("Invalid actionmaps.xml: Missing root <ActionMaps> element.");
            }

            var map = root.Elements("actionmap")
                .FirstOrDefault(m => string.Equals((string?)m.Attribute("name"), actionMapName, StringComparison.OrdinalIgnoreCase));

            if (map != null) {
                var action = map.Elements("action")
                    .FirstOrDefault(a => string.Equals((string?)a.Attribute("name"), actionName, StringComparison.OrdinalIgnoreCase));

                if (action != null) {
                    var jsRebinds = action.Elements("rebind")
                        .Where(r => ((string?)r.Attribute("input") ?? "").StartsWith("js", StringComparison.OrdinalIgnoreCase))
                        .ToList();

                    foreach (var r in jsRebinds) {
                        r.Remove();
                    }

                    if (!action.HasElements && !action.HasAttributes) {
                        action.Remove();
                    }
                }
            }

            await Task.Run(() => doc.Save(xmlPath));

            if (_configService.Config.AutoDeployToMappingsFolder) {
                var mappingsDir = GetStarCitizenMappingsDirectory();
                if (!string.IsNullOrWhiteSpace(mappingsDir)) {
                    Directory.CreateDirectory(mappingsDir);
                    File.Copy(xmlPath, Path.Combine(mappingsDir, "layout_StickLock_Active.xml"), overwrite: true);
                }
            }

            _logService.LogSuccess($"Cleared binding for [{actionName}]");
            return SyncResult.Ok($"Cleared binding for {actionName}", changesMade: true, status: SyncStatus.Aligned);
        } catch (Exception ex) {
            _logService.LogError($"Failed to clear binding for {actionName}: {ex.Message}");
            return SyncResult.Fail($"Failed to clear binding: {ex.Message}");
        } finally {
            _syncLock.Release();
        }
    }

    private static (string Type, string Display) FormatInputTypeAndDisplay(string rawInput) {
        var lower = rawInput.ToLowerInvariant();
        if (lower.StartsWith("button")) {
            var num = lower.Replace("button", "").Trim();
            return ("Button", $"Button {num}");
        }
        if (lower.StartsWith("hat")) {
            var parts = lower.Split('_');
            var hatNum = parts[0].Replace("hat", "");
            var dir = parts.Length > 1 ? char.ToUpper(parts[1][0]) + parts[1][1..] : "Press";
            return ("Hat", $"Hat {hatNum} {dir}");
        }
        if (lower == "x") return ("Axis", "X Axis");
        if (lower == "y") return ("Axis", "Y Axis");
        if (lower == "z") return ("Axis", "Z Axis");
        if (lower == "rotx") return ("Axis", "RotX Axis");
        if (lower == "roty") return ("Axis", "RotY Axis");
        if (lower == "rotz") return ("Axis", "Twist (RotZ)");
        if (lower == "throttle") return ("Axis", "Throttle Axis");
        if (lower.StartsWith("slider")) return ("Axis", $"Slider {lower.Replace("slider", "")}");

        return ("Input", rawInput);
    }

    private static string FormatKeyDisplay(string rawKey) {
        var lower = rawKey.ToLowerInvariant();
        return lower switch {
            "space" => "Spacebar",
            "lctrl" => "Left Ctrl",
            "rctrl" => "Right Ctrl",
            "lshift" => "Left Shift",
            "rshift" => "Right Shift",
            "lalt" => "Left Alt",
            "ralt" => "Right Alt",
            "capslock" => "Caps Lock",
            "tab" => "Tab",
            "enter" => "Enter",
            "backspace" => "Backspace",
            "escape" => "Esc",
            "pageup" => "Page Up",
            "pagedown" => "Page Down",
            _ => rawKey.Length == 1 ? rawKey.ToUpperInvariant() : char.ToUpper(rawKey[0]) + rawKey[1..]
        };
    }

    private static string FormatMouseDisplay(string rawMouse) {
        var lower = rawMouse.ToLowerInvariant();
        return lower switch {
            "mouse1" or "button1" => "Left Click (Mouse 1)",
            "mouse2" or "button2" => "Right Click (Mouse 2)",
            "mouse3" or "button3" => "Middle Click (Mouse 3)",
            "mouse4" or "button4" => "Thumb 1 (Mouse 4)",
            "mouse5" or "button5" => "Thumb 2 (Mouse 5)",
            "wheel_up" or "mwheelup" => "Wheel Scroll UP",
            "wheel_down" or "mwheeldown" => "Wheel Scroll DOWN",
            "maxis_x" or "x" => "Mouse X (Yaw)",
            "maxis_y" or "y" => "Mouse Y (Pitch)",
            _ => rawMouse
        };
    }

    private static string FormatGamepadDisplay(string rawGp) {
        var lower = rawGp.ToLowerInvariant();
        return lower switch {
            "button_a" or "a" => "A Button",
            "button_b" or "b" => "B Button",
            "button_x" or "x" => "X Button",
            "button_y" or "y" => "Y Button",
            "shoulderl" or "lb" => "Left Bumper (LB)",
            "shoulderr" or "rb" => "Right Bumper (RB)",
            "triggerl" or "lt" or "triggerl_val" => "Left Trigger (LT)",
            "triggerr" or "rt" or "triggerr_val" => "Right Trigger (RT)",
            "dpad_up" => "D-Pad UP",
            "dpad_down" => "D-Pad DOWN",
            "dpad_left" => "D-Pad LEFT",
            "dpad_right" => "D-Pad RIGHT",
            "thumble" or "ls" => "Left Stick Click (LS)",
            "thumbr" or "rs" => "Right Stick Click (RS)",
            "thumblx" => "Left Stick X",
            "thumbly" => "Left Stick Y",
            "thumbrx" => "Right Stick X",
            "thumbry" => "Right Stick Y",
            "back" or "view" => "View / Back Button",
            "start" or "menu" => "Menu / Start Button",
            _ => rawGp
        };
    }

    private static string FormatActionMapCategory(string rawMap) {
        return rawMap.ToLowerInvariant() switch {
            "spaceship_movement" => "Flight Movement",
            "spaceship_weapons" => "Flight Weapons",
            "spaceship_missiles" => "Flight Missiles",
            "spaceship_targeting" => "Flight Targeting",
            "spaceship_general" => "Flight General",
            "spaceship_view" => "Flight View & Camera",
            "spaceship_power" => "Power & Shields",
            "spaceship_quantum" => "Quantum Travel",
            "spaceship_radar" => "Radar & Ping",
            "spaceship_mining" => "Mining & Salvage",
            "vehicle_driver" => "Ground Vehicles: Driving",
            "vehicle_general" => "Ground Vehicles: General",
            "seat_general" => "Cockpit & Seat",
            "lights_power" => "Systems & Lights",
            _ => CapitalizeWords(rawMap.Replace("_", " "))
        };
    }

    private static string FormatActionName(string rawAction) {
        if (rawAction.StartsWith("v_")) {
            rawAction = rawAction[2..];
        }
        return CapitalizeWords(rawAction.Replace("_", " "));
    }

    private static string CapitalizeWords(string text) {
        if (string.IsNullOrWhiteSpace(text)) return text;
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return string.Join(" ", words.Select(w => char.ToUpper(w[0]) + (w.Length > 1 ? w[1..] : "")));
    }

    public string? GetStarCitizenMappingsDirectory() {
        var xmlPath = _configService.Config.StarCitizenPath;
        if (string.IsNullOrWhiteSpace(xmlPath)) {
            return null;
        }

        try {
            var defaultDir = Path.GetDirectoryName(xmlPath);
            if (string.IsNullOrWhiteSpace(defaultDir)) {
                return null;
            }

            var profilesDir = Path.GetDirectoryName(defaultDir);
            if (string.IsNullOrWhiteSpace(profilesDir)) {
                return null;
            }

            var clientZeroDir = Path.GetDirectoryName(profilesDir);
            if (string.IsNullOrWhiteSpace(clientZeroDir)) {
                return null;
            }

            return Path.Combine(clientZeroDir, "Controls", "Mappings");
        } catch {
            return null;
        }
    }

    public IReadOnlyList<string> GetStarCitizenCustomMappings() {
        var scMappingsDir = GetStarCitizenMappingsDirectory();
        if (string.IsNullOrWhiteSpace(scMappingsDir) || !Directory.Exists(scMappingsDir)) {
            return Array.Empty<string>();
        }

        try {
            return Directory.GetFiles(scMappingsDir, "*.xml");
        } catch {
            return Array.Empty<string>();
        }
    }

    public async Task<IReadOnlyList<SavedMappingProfile>> GetSavedMappingsAsync() {
        var mappingsDir = _configService.MappingsDirectory;
        if (!Directory.Exists(mappingsDir)) {
            return Array.Empty<SavedMappingProfile>();
        }

        return await Task.Run(async () => {
            var files = Directory.GetFiles(mappingsDir, "*.xml")
                .Select(f => new FileInfo(f))
                .OrderByDescending(f => f.LastWriteTime)
                .ToList();

            var scMappingsDir = GetStarCitizenMappingsDirectory();
            var scFiles = (!string.IsNullOrWhiteSpace(scMappingsDir) && Directory.Exists(scMappingsDir))
                ? Directory.GetFiles(scMappingsDir, "*.xml").Select(Path.GetFileName).ToHashSet(StringComparer.OrdinalIgnoreCase)
                : new HashSet<string?>();

            var results = new List<SavedMappingProfile>();
            foreach (var fi in files) {
                var profile = new SavedMappingProfile {
                    FileName = fi.Name,
                    FilePath = fi.FullName,
                    LastModified = fi.LastWriteTime,
                    FileSizeBytes = fi.Length,
                    ExistsInStarCitizen = scFiles.Contains(fi.Name)
                };

                try {
                    var summary = await InspectXmlProfileAsync(fi.FullName);
                    if (summary.IsValid) {
                        profile.JoystickOptionsCount = summary.JoystickOptionsCount;
                        profile.RebindCount = summary.RebindCount;
                        profile.DeviceNames = summary.DeviceNames;
                    }
                } catch { }

                results.Add(profile);
            }

            return (IReadOnlyList<SavedMappingProfile>)results;
        });
    }

    public async Task<SyncResult> SaveActiveAsProfileAsync(string profileName) {
        if (string.IsNullOrWhiteSpace(profileName)) {
            return SyncResult.Fail("Profile name cannot be empty.");
        }

        var xmlPath = _configService.Config.StarCitizenPath;
        if (string.IsNullOrWhiteSpace(xmlPath) || !File.Exists(xmlPath)) {
            return SyncResult.Fail("Active actionmaps.xml not found. Nothing to save.", SyncStatus.FileNotFound);
        }

        var invalidChars = Path.GetInvalidFileNameChars();
        var cleanName = new string(profileName.Where(c => !invalidChars.Contains(c)).ToArray()).Trim();
        if (string.IsNullOrWhiteSpace(cleanName)) {
            return SyncResult.Fail("Profile name contains invalid characters.");
        }

        if (!cleanName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) {
            cleanName += ".xml";
        }

        var destinationPath = Path.Combine(_configService.MappingsDirectory, cleanName);

        try {
            await Task.Run(() => {
                Directory.CreateDirectory(_configService.MappingsDirectory);
                File.Copy(xmlPath, destinationPath, overwrite: true);
            });

            _logService.LogSuccess($"Saved active profile as '{cleanName}' in .sticklock library.", destinationPath);
            return SyncResult.Ok($"Successfully saved '{cleanName}' to your .sticklock mappings library!");
        } catch (Exception ex) {
            _logService.LogError($"Failed to save profile: {ex.Message}", ex.ToString());
            return SyncResult.Fail($"Failed to save profile: {ex.Message}");
        }
    }

    public async Task<SyncResult> CopyProfileToStarCitizenAsync(string profileFileName) {
        var sourcePath = Path.Combine(_configService.MappingsDirectory, profileFileName);
        if (!File.Exists(sourcePath)) {
            return SyncResult.Fail($"Profile not found in .sticklock library: {profileFileName}");
        }

        var targetDirs = GetTargetMappingsDirectories();
        if (targetDirs.Count == 0) {
            return SyncResult.Fail("Star Citizen directory could not be resolved. Please verify your game path.");
        }

        try {
            var liveDevices = await _directInputService.RefreshDevicesAsync();
            var canonical = _configService.Config.CanonicalSticks;
            var sourceMappings = await ParseXmlMappingsFromFileAsync(sourcePath);

            await Task.Run(() => {
                var doc = XDocument.Load(sourcePath);
                var optionsSwapMap = ComputeSlotSwapMap(canonical, liveDevices, sourceMappings);
                var rebindSwapMap = ComputeRebindSwapMap(doc, canonical, liveDevices, optionsSwapMap);
                if (optionsSwapMap.Count > 0 || rebindSwapMap.Count > 0) {
                    ApplyTransform(doc, optionsSwapMap, rebindSwapMap);
                }

                foreach (var dir in targetDirs) {
                    Directory.CreateDirectory(dir);
                    var destPath = Path.Combine(dir, profileFileName);
                    doc.Save(destPath);
                }
            });

            _logService.LogSuccess($"Copied '{profileFileName}' to {targetDirs.Count} Star Citizen Controls\\Mappings folder(s).", string.Join("; ", targetDirs));
            return SyncResult.Ok($"Copied '{profileFileName}' to {targetDirs.Count} Star Citizen Controls\\Mappings folder(s). You can now load it in-game!");
        } catch (Exception ex) {
            _logService.LogError($"Failed to copy profile to Star Citizen: {ex.Message}", ex.ToString());
            return SyncResult.Fail($"Failed to copy profile to Star Citizen: {ex.Message}");
        }
    }

    public async Task<SyncResult> CopyAllProfilesToStarCitizenAsync() {
        var targetDirs = GetTargetMappingsDirectories();
        if (targetDirs.Count == 0) {
            return SyncResult.Fail("Star Citizen directory could not be resolved. Please verify your game path.");
        }

        try {
            var files = Directory.GetFiles(_configService.MappingsDirectory, "*.xml");
            if (files.Length == 0) {
                return SyncResult.Fail("No saved profiles found in .sticklock library to copy.");
            }

            await Task.Run(() => {
                foreach (var dir in targetDirs) {
                    Directory.CreateDirectory(dir);
                    foreach (var file in files) {
                        var fileName = Path.GetFileName(file);
                        File.Copy(file, Path.Combine(dir, fileName), overwrite: true);
                    }
                }
            });

            _logService.LogSuccess($"Copied {files.Length} profile(s) to {targetDirs.Count} Star Citizen Controls\\Mappings folder(s).", string.Join("; ", targetDirs));
            return SyncResult.Ok($"Successfully copied {files.Length} profile(s) across {targetDirs.Count} Star Citizen USER folder(s)!");
        } catch (Exception ex) {
            _logService.LogError($"Failed to copy profiles to Star Citizen: {ex.Message}", ex.ToString());
            return SyncResult.Fail($"Failed to copy profiles: {ex.Message}");
        }
    }

    private List<string> GetTargetMappingsDirectories() {
        var dirs = new List<string>();
        var primary = GetStarCitizenMappingsDirectory();
        if (!string.IsNullOrWhiteSpace(primary)) {
            dirs.Add(primary);
        }

        if (_configService.Config.SyncAllDetectedInstalls) {
            foreach (var install in _configService.GetDetectedInstalls()) {
                if (install.IsDirectoryPresent &&
                    !string.IsNullOrWhiteSpace(install.MappingsDirectory) &&
                    !dirs.Contains(install.MappingsDirectory, StringComparer.OrdinalIgnoreCase)) {
                    dirs.Add(install.MappingsDirectory);
                }
            }
        }

        return dirs;
    }

    public async Task<SyncResult> PullProfilesFromStarCitizenAsync() {
        var scMappingsDir = GetStarCitizenMappingsDirectory();
        if (string.IsNullOrWhiteSpace(scMappingsDir) || !Directory.Exists(scMappingsDir)) {
            return SyncResult.Fail("Star Citizen Controls\\Mappings directory not found or empty.");
        }

        try {
            var files = Directory.GetFiles(scMappingsDir, "*.xml");
            if (files.Length == 0) {
                return SyncResult.Fail("No XML profiles found in Star Citizen Controls\\Mappings folder.");
            }

            var copied = 0;
            await Task.Run(() => {
                Directory.CreateDirectory(_configService.MappingsDirectory);
                foreach (var file in files) {
                    var fileName = Path.GetFileName(file);
                    var destPath = Path.Combine(_configService.MappingsDirectory, fileName);
                    File.Copy(file, destPath, overwrite: true);
                    copied++;
                }
            });

            _logService.LogSuccess($"Imported {copied} profile(s) from Star Citizen to .sticklock library.", _configService.MappingsDirectory);
            return SyncResult.Ok($"Successfully backed up {copied} profile(s) from Star Citizen into your .sticklock library!");
        } catch (Exception ex) {
            _logService.LogError($"Failed to pull profiles from Star Citizen: {ex.Message}", ex.ToString());
            return SyncResult.Fail($"Failed to pull profiles: {ex.Message}");
        }
    }

    public async Task<SyncResult> ApplySavedProfileToActiveAsync(string profileFileName) {
        var sourcePath = Path.Combine(_configService.MappingsDirectory, profileFileName);
        if (!File.Exists(sourcePath)) {
            return SyncResult.Fail($"Profile '{profileFileName}' not found in .sticklock library.");
        }

        return await ImportAndApplyXmlAsync(sourcePath);
    }

    public async Task<bool> DeleteSavedProfileAsync(string profileFileName) {
        var path = Path.Combine(_configService.MappingsDirectory, profileFileName);
        if (!File.Exists(path)) {
            return false;
        }

        try {
            await Task.Run(() => File.Delete(path));
            _logService.LogInfo($"Deleted profile '{profileFileName}' from .sticklock library.");
            return true;
        } catch (Exception ex) {
            _logService.LogError($"Failed to delete profile '{profileFileName}': {ex.Message}");
            return false;
        }
    }

    private string CreateBackup(string xmlPath) {
        var backupDir = Path.Combine(_configService.BaseDirectory, "backups");
        Directory.CreateDirectory(backupDir);

        var timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        var backupFile = Path.Combine(backupDir, $"actionmaps_backup_{timestamp}.xml");
        File.Copy(xmlPath, backupFile, overwrite: true);

        // Prune old backups
        var maxBackups = Math.Max(1, _configService.Config.MaxBackupsToKeep);
        var existing = Directory.GetFiles(backupDir, "actionmaps_backup_*.xml")
            .Select(f => new FileInfo(f))
            .OrderByDescending(f => f.CreationTime)
            .ToList();

        if (existing.Count > maxBackups) {
            foreach (var oldFile in existing.Skip(maxBackups)) {
                try {
                    oldFile.Delete();
                } catch { }
            }
        }

        return backupFile;
    }

    private bool CheckIfNeedsSync(
        List<CanonicalStick> canonical,
        IReadOnlyList<DirectInputDevice> liveDevices,
        IReadOnlyList<XmlStickMapping> xmlMappings) {
        var swapMap = ComputeSlotSwapMap(canonical, liveDevices, xmlMappings);
        return swapMap.Count > 0;
    }

    private Dictionary<int, int> ComputeSlotSwapMap(
        List<CanonicalStick> canonical,
        IReadOnlyList<DirectInputDevice> liveDevices,
        IReadOnlyList<XmlStickMapping> xmlMappings) {
        var swapMap = new Dictionary<int, int>();

        if (canonical.Count >= 1) {
            // Determine which live slot each canonical stick currently occupies in Windows
            var stickLiveSlots = new Dictionary<CanonicalStick, int>();
            foreach (var stick in canonical) {
                var live = liveDevices.FirstOrDefault(d => IsStickMatch(stick, d));
                if (live == null) {
                    return swapMap; // Stick missing, cannot reliably compute swap
                }
                stickLiveSlots[stick] = live.SlotIndex;
            }

            // Determine which XML instance currently belongs to each canonical stick
            var stickXmlInstances = new Dictionary<CanonicalStick, int>();
            foreach (var stick in canonical) {
                var xmlEntry = xmlMappings.FirstOrDefault(x =>
                    (stick.InstanceGuid != Guid.Empty && x.ExtractedGuid == stick.InstanceGuid) ||
                    (stick.ProductGuid != Guid.Empty && x.ExtractedGuid == stick.ProductGuid) ||
                    (!string.IsNullOrWhiteSpace(stick.ProductName) && string.Equals(x.ProductName, stick.ProductName, StringComparison.OrdinalIgnoreCase)));

                if (xmlEntry != null) {
                    stickXmlInstances[stick] = xmlEntry.Instance;
                } else {
                    // Fallback: match by RoleSlot if instance exists
                    var fallbackEntry = xmlMappings.FirstOrDefault(x => x.Instance == stick.RoleSlot);
                    if (fallbackEntry != null) {
                        stickXmlInstances[stick] = fallbackEntry.Instance;
                    }
                }
            }

            // Compare: for each canonical stick, does its XML instance match its current live Windows slot?
            foreach (var stick in canonical) {
                if (!stickLiveSlots.TryGetValue(stick, out var liveSlot)) {
                    continue;
                }
                if (!stickXmlInstances.TryGetValue(stick, out var xmlInstance)) {
                    continue;
                }

                if (xmlInstance != liveSlot) {
                    swapMap[xmlInstance] = liveSlot;
                }
            }

            // If at least one locked stick moved slots, also align any remaining XML devices that were displaced
            if (swapMap.Count > 0) {
                foreach (var xmlEntry in xmlMappings) {
                    if (swapMap.ContainsKey(xmlEntry.Instance)) {
                        continue;
                    }
                    var live = liveDevices.FirstOrDefault(d =>
                        (xmlEntry.ExtractedGuid != Guid.Empty && d.InstanceGuid == xmlEntry.ExtractedGuid) ||
                        (xmlEntry.ExtractedGuid != Guid.Empty && d.ProductGuid == xmlEntry.ExtractedGuid) ||
                        string.Equals(d.ProductName, xmlEntry.ProductName, StringComparison.OrdinalIgnoreCase));

                    if (live != null && xmlEntry.Instance != live.SlotIndex && !swapMap.ContainsValue(live.SlotIndex)) {
                        swapMap[xmlEntry.Instance] = live.SlotIndex;
                    }
                }

                // Ensure any target slot that exists in xmlMappings but isn't yet a key in swapMap swaps into a vacated source slot
                var vacatedSlots = swapMap.Keys.Except(swapMap.Values).ToList();
                var displacedTargets = swapMap.Values
                    .Where(target => !swapMap.ContainsKey(target) && xmlMappings.Any(x => x.Instance == target))
                    .Distinct()
                    .ToList();

                for (var i = 0; i < Math.Min(displacedTargets.Count, vacatedSlots.Count); i++) {
                    swapMap[displacedTargets[i]] = vacatedSlots[i];
                }
            }
        } else if (xmlMappings.Count >= 2) {
            // Match XML mappings directly against live devices
            foreach (var xmlEntry in xmlMappings) {
                var live = liveDevices.FirstOrDefault(d =>
                    (xmlEntry.ExtractedGuid != Guid.Empty && d.InstanceGuid == xmlEntry.ExtractedGuid) ||
                    (xmlEntry.ExtractedGuid != Guid.Empty && d.ProductGuid == xmlEntry.ExtractedGuid) ||
                    string.Equals(d.ProductName, xmlEntry.ProductName, StringComparison.OrdinalIgnoreCase));

                if (live != null && xmlEntry.Instance != live.SlotIndex) {
                    swapMap[xmlEntry.Instance] = live.SlotIndex;
                }
            }
        }

        return swapMap;
    }

    private Dictionary<int, int> ComputeRebindSwapMap(
        XDocument doc,
        List<CanonicalStick> canonical,
        IReadOnlyList<DirectInputDevice> liveDevices,
        Dictionary<int, int> optionsSwapMap) {
        if (optionsSwapMap.Count > 0) {
            return new Dictionary<int, int>(optionsSwapMap);
        }

        var rebindSwapMap = new Dictionary<int, int>();
        if (liveDevices.Count == 0) {
            return rebindSwapMap;
        }

        var movementMap = doc.Descendants("actionmap")
            .FirstOrDefault(e => string.Equals((string?)e.Attribute("name"), "spaceship_movement", StringComparison.OrdinalIgnoreCase));

        var flightRebindSlot = ExtractSlotFromMovementAction(movementMap, "v_pitch", "v_yaw", "v_roll");
        var strafeRebindSlot = ExtractSlotFromMovementAction(movementMap, "v_strafe_lateral", "v_strafe_longitudinal", "v_strafe_vertical");

        var liveRightSlot = ResolveLiveRoleSlot(canonical, liveDevices, isRight: true);
        var liveLeftSlot = ResolveLiveRoleSlot(canonical, liveDevices, isRight: false);

        if (flightRebindSlot > 0 && liveRightSlot > 0 && flightRebindSlot != liveRightSlot) {
            rebindSwapMap[flightRebindSlot] = liveRightSlot;
        }

        if (strafeRebindSlot > 0 && liveLeftSlot > 0 && strafeRebindSlot != liveLeftSlot) {
            rebindSwapMap[strafeRebindSlot] = liveLeftSlot;
        }

        // Complete any remaining orphaned rebind slots (e.g. active jsX_ bindings where <options instance="X"> has no Product)
        if (rebindSwapMap.Count > 0) {
            var populatedOptionsSlots = doc.Descendants("options")
                .Where(o => string.Equals((string?)o.Attribute("type"), "joystick", StringComparison.OrdinalIgnoreCase) &&
                            !string.IsNullOrWhiteSpace((string?)o.Attribute("Product")) &&
                            int.TryParse((string?)o.Attribute("instance"), out _))
                .Select(o => int.Parse((string)o.Attribute("instance")!))
                .ToHashSet();

            var vacatedSlots = rebindSwapMap.Keys.Except(rebindSwapMap.Values).ToList();
            var displacedTargets = rebindSwapMap.Values
                .Where(target => !rebindSwapMap.ContainsKey(target) && populatedOptionsSlots.Contains(target))
                .Distinct()
                .ToList();

            for (var i = 0; i < Math.Min(displacedTargets.Count, vacatedSlots.Count); i++) {
                if (displacedTargets[i] != vacatedSlots[i]) {
                    rebindSwapMap[displacedTargets[i]] = vacatedSlots[i];
                }
            }
        }

        return rebindSwapMap;
    }

    private int ResolveLiveRoleSlot(List<CanonicalStick> canonical, IReadOnlyList<DirectInputDevice> liveDevices, bool isRight) {
        var designatedGuid = isRight
            ? _configService.Config.DesignatedRightStickGuid
            : _configService.Config.DesignatedLeftStickGuid;

        if (!string.IsNullOrWhiteSpace(designatedGuid) && !designatedGuid.Equals("auto", StringComparison.OrdinalIgnoreCase)) {
            if (Guid.TryParse(designatedGuid, out var parsedGuid)) {
                var liveByDesignated = liveDevices.FirstOrDefault(d => d.InstanceGuid == parsedGuid || d.ProductGuid == parsedGuid);
                if (liveByDesignated != null) {
                    return liveByDesignated.SlotIndex;
                }
            }
        }

        foreach (var stick in canonical) {
            var matchesRole = isRight
                ? (stick.FriendlyRoleName.Contains("Right", StringComparison.OrdinalIgnoreCase) ||
                   stick.FriendlyRoleName.Contains("Flight", StringComparison.OrdinalIgnoreCase) ||
                   IsRightStickName(stick.ProductName))
                : (stick.FriendlyRoleName.Contains("Left", StringComparison.OrdinalIgnoreCase) ||
                   stick.FriendlyRoleName.Contains("Strafe", StringComparison.OrdinalIgnoreCase) ||
                   stick.FriendlyRoleName.Contains("Throttle", StringComparison.OrdinalIgnoreCase) ||
                   IsLeftStickName(stick.ProductName));

            if (matchesRole) {
                var live = liveDevices.FirstOrDefault(d => IsStickMatch(stick, d));
                if (live != null) {
                    return live.SlotIndex;
                }
            }
        }

        var fallbackLive = liveDevices.FirstOrDefault(d =>
            !IsNonFlightDevice(d.ProductName) &&
            (isRight ? IsRightStickName(d.ProductName) : IsLeftStickName(d.ProductName)));

        return fallbackLive?.SlotIndex ?? 0;
    }

    private static int ExtractSlotFromMovementAction(XElement? movementMap, params string[] actionNames) {
        if (movementMap == null) {
            return 0;
        }

        var jsActiveRegex = new Regex(@"\bjs(\d+)_(\S+)", RegexOptions.Compiled);
        foreach (var actionName in actionNames) {
            var action = movementMap.Elements("action")
                .FirstOrDefault(a => string.Equals((string?)a.Attribute("name"), actionName, StringComparison.OrdinalIgnoreCase));
            var input = (string?)action?.Element("rebind")?.Attribute("input");
            if (string.IsNullOrWhiteSpace(input)) {
                continue;
            }

            var match = jsActiveRegex.Match(input);
            if (match.Success && int.TryParse(match.Groups[1].Value, out var slot) && slot > 0) {
                return slot;
            }
        }

        return 0;
    }

    private void ApplyTransform(XDocument doc, Dictionary<int, int> optionsSwapMap, Dictionary<int, int>? rebindSwapMap = null) {
        var effectiveRebindMap = rebindSwapMap ?? optionsSwapMap;
        if (optionsSwapMap.Count == 0 && effectiveRebindMap.Count == 0) {
            return;
        }

        // Pass 1: Replace targets with unique placeholders
        var optionsNodes = doc.Descendants("options")
            .Where(e => string.Equals((string?)e.Attribute("type"), "joystick", StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (optionsSwapMap.Count > 0) {
            foreach (var opt in optionsNodes) {
                var instAttr = opt.Attribute("instance");
                if (instAttr != null && int.TryParse(instAttr.Value, out var inst) && optionsSwapMap.ContainsKey(inst)) {
                    instAttr.Value = $"__TEMP_JS_INSTANCE_{inst}__";
                }
            }
        }

        var rebindNodes = doc.Descendants("rebind").ToList();
        if (effectiveRebindMap.Count > 0) {
            foreach (var rebind in rebindNodes) {
                TransformRebindAttributes(rebind, (val) => {
                    foreach (var kv in effectiveRebindMap) {
                        val = Regex.Replace(val, $@"\bjs{kv.Key}_", $"__TEMP_JS_{kv.Key}__");
                    }
                    return val;
                });
            }
        }

        // Pass 2: Replace placeholders with final swapped slots
        if (optionsSwapMap.Count > 0) {
            foreach (var opt in optionsNodes) {
                var instAttr = opt.Attribute("instance");
                if (instAttr == null) {
                    continue;
                }

                foreach (var kv in optionsSwapMap) {
                    var placeholder = $"__TEMP_JS_INSTANCE_{kv.Key}__";
                    if (instAttr.Value == placeholder) {
                        instAttr.Value = kv.Value.ToString();
                        break;
                    }
                }
            }
        }

        if (effectiveRebindMap.Count > 0) {
            foreach (var rebind in rebindNodes) {
                TransformRebindAttributes(rebind, (val) => {
                    foreach (var kv in effectiveRebindMap) {
                        val = val.Replace($"__TEMP_JS_{kv.Key}__", $"js{kv.Value}_");
                    }
                    return val;
                });
            }
        }

        if (_configService.Config.AutoEnsureFlightAxes && _configService.Config.FlightAxisMode != FlightAxisMode.PreserveOnly) {
            EnsureFlightAxes(doc);
        }
    }

    public async Task<int> DetectFlightStickSlotFromXmlAsync(string? xmlPath = null) {
        xmlPath ??= _configService.Config.StarCitizenPath;
        if (string.IsNullOrWhiteSpace(xmlPath) || !File.Exists(xmlPath)) {
            return 1;
        }

        try {
            await using var stream = File.OpenRead(xmlPath);
            var doc = await XDocument.LoadAsync(stream, LoadOptions.None, CancellationToken.None);
            return DetectFlightStickSlotFromDoc(doc);
        } catch {
            return 1;
        }
    }

    private static async Task<HashSet<int>> DetectStrafeStickSlotsFromXmlAsync(string? xmlPath) {
        var slots = new HashSet<int>();
        if (string.IsNullOrWhiteSpace(xmlPath) || !File.Exists(xmlPath)) {
            return slots;
        }

        try {
            await using var stream = File.OpenRead(xmlPath);
            var doc = await XDocument.LoadAsync(stream, LoadOptions.None, CancellationToken.None);
            var movementMap = doc.Descendants("actionmap")
                .FirstOrDefault(e => string.Equals((string?)e.Attribute("name"), "spaceship_movement", StringComparison.OrdinalIgnoreCase));
            var jsRegex = new Regex(@"\bjs(\d+)_", RegexOptions.Compiled);

            if (movementMap != null) {
                foreach (var action in movementMap.Elements("action")) {
                    var actionName = (string?)action.Attribute("name") ?? "";
                    if (actionName.Contains("strafe", StringComparison.OrdinalIgnoreCase) ||
                        actionName.Contains("throttle", StringComparison.OrdinalIgnoreCase)) {
                        var input = (string?)action.Element("rebind")?.Attribute("input");
                        if (!string.IsNullOrWhiteSpace(input)) {
                            var m = jsRegex.Match(input);
                            if (m.Success && int.TryParse(m.Groups[1].Value, out var s) && s > 0) {
                                slots.Add(s);
                            }
                        }
                    }
                }
            }
        } catch { }

        return slots;
    }

    private int DetectFlightStickSlotFromDoc(XDocument doc) {
        // 0. Explicit user designation from settings dropdown
        var designatedGuid = _configService.Config.DesignatedRightStickGuid;
        if (!string.IsNullOrWhiteSpace(designatedGuid) && !designatedGuid.Equals("auto", StringComparison.OrdinalIgnoreCase)) {
            var slot = FindInstanceByGuid(doc, designatedGuid);
            if (slot > 0) {
                return slot;
            }
        }

        // 1. Check options for products matching Right / R in name, excluding non-flight hardware (keyboards, mice, vJoy)
        foreach (var opt in doc.Descendants("options").Where(o => (string?)o.Attribute("type") == "joystick")) {
            var prod = (string?)opt.Attribute("Product") ?? "";
            var instStr = (string?)opt.Attribute("instance") ?? "";
            if (int.TryParse(instStr, out var inst)) {
                if (IsRightStickName(prod) && !IsNonFlightDevice(prod)) {
                    return inst;
                }
            }
        }

        // 2. Check canonical sticks for right/flight designation
        var rightCanonical = _configService.Config.CanonicalSticks
            .FirstOrDefault(s => s.FriendlyRoleName.Contains("Right", StringComparison.OrdinalIgnoreCase) ||
                                 s.FriendlyRoleName.Contains("Flight", StringComparison.OrdinalIgnoreCase));
        if (rightCanonical != null) {
            var slot = FindInstanceByGuid(doc, rightCanonical.InstanceGuid.ToString());
            if (slot > 0) {
                return slot;
            }
            return rightCanonical.RoleSlot;
        }

        // 3. Check spaceship_movement for existing v_pitch, v_yaw, or v_roll on a GENUINE flight stick (not a keyboard!)
        var movementMap = doc.Descendants("actionmap")
            .FirstOrDefault(e => string.Equals((string?)e.Attribute("name"), "spaceship_movement", StringComparison.OrdinalIgnoreCase));
        var jsRegex = new Regex(@"\bjs(\d+)_", RegexOptions.Compiled);

        if (movementMap != null) {
            foreach (var actionName in new[] { "v_pitch", "v_yaw", "v_roll" }) {
                var rebind = movementMap.Elements("action")
                    .FirstOrDefault(a => string.Equals((string?)a.Attribute("name"), actionName, StringComparison.OrdinalIgnoreCase))
                    ?.Element("rebind");
                var input = (string?)rebind?.Attribute("input");
                if (!string.IsNullOrWhiteSpace(input)) {
                    var match = jsRegex.Match(input);
                    if (match.Success && int.TryParse(match.Groups[1].Value, out var slot) && slot > 0) {
                        var opt = doc.Descendants("options").FirstOrDefault(o => (string?)o.Attribute("instance") == slot.ToString());
                        var prod = (string?)opt?.Attribute("Product") ?? "";
                        if (!IsNonFlightDevice(prod)) {
                            return slot;
                        }
                    }
                }
            }
        }

        // 4. Fallback: Find the first genuine flight stick in options
        foreach (var opt in doc.Descendants("options").Where(o => (string?)o.Attribute("type") == "joystick")) {
            var prod = (string?)opt.Attribute("Product") ?? "";
            var instStr = (string?)opt.Attribute("instance") ?? "";
            if (int.TryParse(instStr, out var inst)) {
                if (!IsNonFlightDevice(prod)) {
                    return inst;
                }
            }
        }

        return 1;
    }

    private static int FindInstanceByGuid(XDocument doc, string guid) {
        if (string.IsNullOrWhiteSpace(guid)) {
            return 0;
        }
        var cleanGuid = guid.Replace("{", "").Replace("}", "").Trim();
        foreach (var opt in doc.Descendants("options").Where(o => (string?)o.Attribute("type") == "joystick")) {
            var prod = (string?)opt.Attribute("Product") ?? "";
            var instStr = (string?)opt.Attribute("instance") ?? "";
            if (prod.Contains(cleanGuid, StringComparison.OrdinalIgnoreCase) && int.TryParse(instStr, out var inst)) {
                return inst;
            }
        }
        return 0;
    }

    private static bool IsNonFlightDevice(string productName) {
        if (string.IsNullOrWhiteSpace(productName)) {
            return false;
        }
        var p = productName.ToLowerInvariant();
        return p.Contains("keychron") ||
               p.Contains("keyboard") ||
               p.Contains("tartarus") ||
               p.Contains("wooting") ||
               p.Contains("azeron") ||
               p.Contains("mouse") ||
               p.Contains("vjoy") ||
               p.Contains("headtracker") ||
               p.Contains("tobii") ||
               p.Contains("trackir") ||
               p.Contains("link");
    }

    private static bool IsRightStickName(string productName) {
        if (string.IsNullOrWhiteSpace(productName) || IsNonFlightDevice(productName)) {
            return false;
        }
        if (productName.Contains("Throttle", StringComparison.OrdinalIgnoreCase) ||
            productName.Contains("TWCS", StringComparison.OrdinalIgnoreCase)) {
            return false;
        }
        var tokens = productName.Split(new[] { ' ', '_', '-', '[', ']', '(', ')', '.' }, StringSplitOptions.RemoveEmptyEntries);
        return tokens.Any(t => string.Equals(t, "R", StringComparison.OrdinalIgnoreCase) ||
                               string.Equals(t, "Right", StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsLeftStickName(string productName) {
        if (string.IsNullOrWhiteSpace(productName) || IsNonFlightDevice(productName)) {
            return false;
        }
        if (productName.Contains("Throttle", StringComparison.OrdinalIgnoreCase) ||
            productName.Contains("TWCS", StringComparison.OrdinalIgnoreCase) ||
            productName.Contains("Quadrant", StringComparison.OrdinalIgnoreCase) ||
            productName.Contains("TCS", StringComparison.OrdinalIgnoreCase)) {
            return true;
        }
        var tokens = productName.Split(new[] { ' ', '_', '-', '[', ']', '(', ')', '.' }, StringSplitOptions.RemoveEmptyEntries);
        return tokens.Any(t => string.Equals(t, "L", StringComparison.OrdinalIgnoreCase) ||
                               string.Equals(t, "Left", StringComparison.OrdinalIgnoreCase) ||
                               string.Equals(t, "Omni", StringComparison.OrdinalIgnoreCase));
    }

    public async Task<SyncResult> ApplyFlightAxisModeAsync(FlightAxisMode mode, bool force = false) {
        await _configService.SetFlightAxisModeAsync(mode);
        if (mode == FlightAxisMode.PreserveOnly) {
            return SyncResult.Ok("Flight Axis Mode set to Preserve XML Only.", changesMade: false);
        }

        var isGameRunning = _starCitizenDetector.IsGameRunning();
        if (isGameRunning && !force && !_configService.Config.AllowSyncWhileGameRunning) {
            return SyncResult.Fail("Star Citizen is currently running. Close the game or enable Force Sync to apply flight axes.", SyncStatus.StarCitizenActive);
        }

        var xmlPath = _configService.Config.StarCitizenPath;
        if (string.IsNullOrWhiteSpace(xmlPath) || !File.Exists(xmlPath)) {
            return SyncResult.Fail($"File not found: {xmlPath}", SyncStatus.FileNotFound);
        }

        await _syncLock.WaitAsync();
        try {
            string? backupPath = null;
            await Task.Run(() => {
                backupPath = CreateBackup(xmlPath);
                var doc = XDocument.Load(xmlPath);
                EnsureFlightAxes(doc);
                doc.Save(xmlPath);

                try {
                    Directory.CreateDirectory(_configService.MappingsDirectory);
                    var persistentActivePath = Path.Combine(_configService.MappingsDirectory, "active_actionmaps.xml");
                    doc.Save(persistentActivePath);
                } catch { }

                if (_configService.Config.AutoDeployToMappingsFolder) {
                    try {
                        var scMappingsDir = ResolveMappingsDirectoryForXml(xmlPath);
                        if (!string.IsNullOrWhiteSpace(scMappingsDir)) {
                            Directory.CreateDirectory(scMappingsDir);
                            var activeDeployPath = Path.Combine(scMappingsDir, "layout_StickLock_Active.xml");
                            doc.Save(activeDeployPath);
                        }
                    } catch { }
                }
            });

            var label = mode switch {
                FlightAxisMode.SpaceSim => "Space Sim (Pitch=Y, Yaw=X, Roll=Twist)",
                FlightAxisMode.Atmospheric => "Atmospheric (Pitch=Y, Roll=X, Yaw=Twist)",
                _ => "Preserve XML Only"
            };

            _logService.LogSuccess($"Applied flight axes: {label}", $"Updated: {Path.GetFileName(xmlPath)}");
            return SyncResult.Ok($"Applied {label} to Star Citizen actionmaps.", changesMade: true, backupPath: backupPath, status: SyncStatus.Aligned);
        } catch (Exception ex) {
            _logService.LogError($"Failed to apply flight axes: {ex.Message}", ex.ToString());
            return SyncResult.Fail($"Error: {ex.Message}");
        } finally {
            _syncLock.Release();
        }
    }

    private void EnsureFlightAxes(XDocument doc) {
        var movementMap = doc.Descendants("actionmap")
            .FirstOrDefault(e => string.Equals((string?)e.Attribute("name"), "spaceship_movement", StringComparison.OrdinalIgnoreCase));
        if (movementMap == null) {
            return;
        }

        var rightSlot = DetectFlightStickSlotFromDoc(doc);
        if (rightSlot <= 0) {
            var rightStick = _configService.Config.CanonicalSticks
                .FirstOrDefault(s => s.FriendlyRoleName.Contains("Right", StringComparison.OrdinalIgnoreCase));
            if (rightStick != null) {
                var live = _directInputService.CurrentDevices.FirstOrDefault(d => IsStickMatch(rightStick, d));
                rightSlot = live?.SlotIndex ?? rightStick.RoleSlot;
            } else {
                rightSlot = 1;
            }
        }

        var isSpaceSim = _configService.Config.FlightAxisMode == FlightAxisMode.SpaceSim;

        EnsureActionRebind(movementMap, "v_pitch", $"js{rightSlot}_y", forceOverwrite: true);
        EnsureActionRebind(movementMap, isSpaceSim ? "v_yaw" : "v_roll", $"js{rightSlot}_x", forceOverwrite: true);
        EnsureActionRebind(movementMap, isSpaceSim ? "v_roll" : "v_yaw", $"js{rightSlot}_rotz", forceOverwrite: true);
    }

    private static void EnsureActionRebind(XElement actionMap, string actionName, string defaultInput, bool forceOverwrite = false) {
        var action = actionMap.Elements("action")
            .FirstOrDefault(a => string.Equals((string?)a.Attribute("name"), actionName, StringComparison.OrdinalIgnoreCase));
        if (action == null) {
            action = new XElement("action", new XAttribute("name", actionName));
            actionMap.Add(action);
        }

        var rebind = action.Element("rebind");
        if (rebind == null) {
            rebind = new XElement("rebind", new XAttribute("input", defaultInput));
            action.Add(rebind);
        } else {
            var currentInput = (string?)rebind.Attribute("input") ?? "";
            if (forceOverwrite || string.IsNullOrWhiteSpace(currentInput) || currentInput.EndsWith("_ ") || currentInput.StartsWith("js1_")) {
                rebind.SetAttributeValue("input", defaultInput);
            }
        }
    }

    private void TransformRebindAttributes(XElement element, Func<string, string> transformer) {
        var inputAttr = element.Attribute("input");
        if (inputAttr != null && !string.IsNullOrEmpty(inputAttr.Value)) {
            inputAttr.Value = transformer(inputAttr.Value);
        }

        var defaultInputAttr = element.Attribute("defaultInput");
        if (defaultInputAttr != null && !string.IsNullOrEmpty(defaultInputAttr.Value)) {
            defaultInputAttr.Value = transformer(defaultInputAttr.Value);
        }
    }

    private bool IsStickMatch(CanonicalStick stick, DirectInputDevice device) {
        if (stick.InstanceGuid != Guid.Empty && device.InstanceGuid != Guid.Empty) {
            if (stick.InstanceGuid == device.InstanceGuid) {
                return true;
            }
        }

        if (stick.ProductGuid != Guid.Empty && device.ProductGuid != Guid.Empty) {
            if (stick.ProductGuid == device.ProductGuid) {
                return true;
            }
        }

        if (!string.IsNullOrWhiteSpace(stick.ProductName) && !string.IsNullOrWhiteSpace(device.ProductName)) {
            if (string.Equals(stick.ProductName, device.ProductName, StringComparison.OrdinalIgnoreCase)) {
                return true;
            }
        }

        return false;
    }
}

