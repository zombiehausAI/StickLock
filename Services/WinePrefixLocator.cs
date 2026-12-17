namespace StickLock.Services;

/// <summary>
/// Finds Wine/Proton prefixes on Linux (Lutris, Heroic, Bottles, Steam compatdata, the LUG helper, ~/.wine, ...)
/// and translates Windows-style paths ("%LOCALAPPDATA%\Foo", "C:\Games") into host paths inside them.
/// </summary>
public static class WinePrefixLocator {
    private static readonly string[] StarCitizenRelativeRoots = {
        "Program Files/Roberts Space Industries/StarCitizen",
        "Program Files (x86)/Roberts Space Industries/StarCitizen",
        "Roberts Space Industries/StarCitizen",
        "Games/Roberts Space Industries/StarCitizen",
        "Games/StarCitizen",
        "StarCitizen"
    };

    /// <summary>Optional explicit prefix configured by the user; searched first.</summary>
    public static string? PreferredPrefix {
        get => _preferredPrefix;
        set {
            if (_preferredPrefix != value) {
                _preferredPrefix = value;
                _cache = null;
            }
        }
    }

    private static string? _preferredPrefix;
    private static (DateTime At, IReadOnlyList<string> Prefixes)? _cache;
    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(20);

    public static bool IsPrefix(string dir) {
        try {
            return Directory.Exists(Path.Combine(dir, "drive_c"))
                   && (File.Exists(Path.Combine(dir, "system.reg")) || Directory.Exists(Path.Combine(dir, "drive_c", "windows")));
        } catch {
            return false;
        }
    }

    public static IReadOnlyList<string> FindPrefixes(string? userHome = null) {
        if (userHome == null && _cache is { } c && DateTime.UtcNow - c.At < CacheTtl) {
            return c.Prefixes;
        }

        var result = ScanPrefixes(userHome);
        if (userHome == null) {
            _cache = (DateTime.UtcNow, result);
        }
        return result;
    }

    private static List<string> ScanPrefixes(string? userHome) {
        var home = userHome ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var found = new List<string>();

        void Add(string? dir) {
            if (string.IsNullOrWhiteSpace(dir)) {
                return;
            }
            var full = Path.GetFullPath(dir);
            if (!found.Contains(full) && IsPrefix(full)) {
                found.Add(full);
            }
        }

        Add(PreferredPrefix);
        Add(Environment.GetEnvironmentVariable("WINEPREFIX"));

        // Anything under ~/Games (Lutris, LUG helper, Heroic, ...): descend until a prefix is found.
        ScanForPrefixes(Path.Combine(home, "Games"), 4, Add);

        Add(Path.Combine(home, ".wine"));

        var dataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        if (string.IsNullOrWhiteSpace(dataHome)) {
            dataHome = Path.Combine(home, ".local", "share");
        }

        var steamRoots = new[] {
            Path.Combine(dataHome, "Steam"),
            Path.Combine(home, ".steam", "steam"),
            Path.Combine(home, ".var", "app", "com.valvesoftware.Steam", ".local", "share", "Steam")
        };
        foreach (var steam in steamRoots) {
            var compat = Path.Combine(steam, "steamapps", "compatdata");
            if (Directory.Exists(compat)) {
                foreach (var d in SafeDirs(compat)) {
                    Add(Path.Combine(d, "pfx"));
                }
            }
        }

        var bottleRoots = new[] {
            Path.Combine(home, ".var", "app", "com.usebottles.bottles", "data", "bottles", "bottles"),
            Path.Combine(dataHome, "bottles", "bottles")
        };
        foreach (var root in bottleRoots) {
            foreach (var d in SafeDirs(root)) {
                Add(d);
            }
        }

        ScanForPrefixes(Path.Combine(dataHome, "lutris"), 3, Add);
        return found;
    }

    private static void ScanForPrefixes(string root, int depth, Action<string> add) {
        if (depth < 0 || !Directory.Exists(root)) {
            return;
        }

        foreach (var d in SafeDirs(root)) {
            if (Path.GetFileName(d).StartsWith('.')) {
                continue;
            }
            if (IsPrefix(d)) {
                add(d);
            } else {
                ScanForPrefixes(d, depth - 1, add);
            }
        }
    }

    private static IEnumerable<string> SafeDirs(string dir) {
        try {
            return Directory.Exists(dir) ? Directory.GetDirectories(dir) : Array.Empty<string>();
        } catch {
            return Array.Empty<string>();
        }
    }

    /// <summary>User profile folders inside a prefix, the current Linux user first, "Public" excluded.</summary>
    public static IReadOnlyList<string> GetPrefixUserDirs(string prefix) {
        var users = Path.Combine(prefix, "drive_c", "users");
        return SafeDirs(users)
            .Where(d => !Path.GetFileName(d).Equals("Public", StringComparison.OrdinalIgnoreCase))
            .OrderBy(d => Path.GetFileName(d).Equals(Environment.UserName, StringComparison.Ordinal) ? 0
                        : Path.GetFileName(d).Equals("steamuser", StringComparison.Ordinal) ? 1 : 2)
            .ToList();
    }

    /// <summary>Extra drive roots from the prefix's dosdevices (d:, e:, ... symlinks), skipping c: and z:.</summary>
    public static IReadOnlyList<string> GetExtraDriveRoots(string prefix) {
        var result = new List<string>();
        var dos = Path.Combine(prefix, "dosdevices");
        foreach (var d in SafeDirs(dos)) {
            var name = Path.GetFileName(d);
            if (name.Length == 2 && name[1] == ':' && char.IsLetter(name[0]) && !"cz".Contains(char.ToLowerInvariant(name[0]))) {
                result.Add(d);
            }
        }
        return result;
    }

    public static IEnumerable<string> GetStarCitizenRootCandidates() {
        foreach (var prefix in FindPrefixes()) {
            var driveC = Path.Combine(prefix, "drive_c");
            foreach (var rel in StarCitizenRelativeRoots) {
                yield return Path.Combine(driveC, rel);
            }
            foreach (var drive in GetExtraDriveRoots(prefix)) {
                foreach (var rel in StarCitizenRelativeRoots.Skip(2)) {
                    yield return Path.Combine(drive, rel);
                }
            }
        }
    }

    public static string DefaultEliteBindingsFolder() {
        const string rel = "Frontier Developments/Elite Dangerous/Options/Bindings";
        if (!OperatingSystem.IsLinux()) {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Frontier Developments", "Elite Dangerous", "Options", "Bindings");
        }

        // Elite's Steam app id is 359320; when no bindings exist yet, prefer its prefix over an unrelated one.
        var ordered = FindPrefixes()
            .OrderBy(p => p.Contains("/359320/", StringComparison.Ordinal) || p.Contains("elite", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ToList();

        string? first = null;
        foreach (var prefix in ordered) {
            foreach (var user in GetPrefixUserDirs(prefix)) {
                var candidate = Path.Combine(user, "AppData", "Local", rel);
                first ??= candidate;
                if (Directory.Exists(candidate)) {
                    return candidate;
                }
            }
        }

        return first ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".wine",
            "drive_c", "users", Environment.UserName, "AppData", "Local", rel);
    }

    /// <summary>
    /// Expands a path from a plugin manifest or script. On Windows this is plain environment-variable expansion.
    /// On Linux, Windows variables (%LOCALAPPDATA%, %APPDATA%, %USERPROFILE%, %PROGRAMFILES%, ...) and drive paths
    /// (C:\...) resolve inside the detected Wine prefixes, returning the first candidate that exists.
    /// </summary>
    public static string ExpandPath(string? path) {
        if (string.IsNullOrWhiteSpace(path)) {
            return string.Empty;
        }

        if (!OperatingSystem.IsLinux()) {
            return Environment.ExpandEnvironmentVariables(path);
        }

        var candidates = ExpandCandidates(path).ToList();
        return candidates.FirstOrDefault(c => Directory.Exists(c) || File.Exists(c))
               ?? candidates.FirstOrDefault()
               ?? path;
    }

    public static IEnumerable<string> ExpandCandidates(string path) {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var p = path.Trim();

        if (p == "~" || p.StartsWith("~/")) {
            yield return Path.Combine(home, p.Length > 2 ? p[2..] : string.Empty);
            yield break;
        }

        var usesWindowsStyle = p.Contains('%') || (p.Length >= 2 && p[1] == ':' && char.IsLetter(p[0])) || p.Contains('\\');
        if (!usesWindowsStyle) {
            yield return Environment.ExpandEnvironmentVariables(p);
            yield break;
        }

        foreach (var prefix in FindPrefixes()) {
            var driveC = Path.Combine(prefix, "drive_c");
            var users = GetPrefixUserDirs(prefix);
            if (users.Count == 0) {
                users = new[] { Path.Combine(driveC, "users", Environment.UserName) };
            }

            foreach (var user in users) {
                var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
                    ["LOCALAPPDATA"] = Path.Combine(user, "AppData", "Local"),
                    ["APPDATA"] = Path.Combine(user, "AppData", "Roaming"),
                    ["USERPROFILE"] = user,
                    ["HOME"] = user,
                    ["DOCUMENTS"] = Path.Combine(user, "Documents"),
                    ["PROGRAMFILES"] = Path.Combine(driveC, "Program Files"),
                    ["PROGRAMFILES(X86)"] = Path.Combine(driveC, "Program Files (x86)"),
                    ["PROGRAMDATA"] = Path.Combine(driveC, "ProgramData"),
                    ["SYSTEMDRIVE"] = driveC,
                    ["TEMP"] = Path.Combine(driveC, "users", Path.GetFileName(user), "Temp"),
                    ["USERNAME"] = Path.GetFileName(user)
                };

                var expanded = System.Text.RegularExpressions.Regex.Replace(p, "%([^%]+)%", m =>
                    map.TryGetValue(m.Groups[1].Value, out var v) ? v : Environment.GetEnvironmentVariable(m.Groups[1].Value) ?? m.Value);

                // Drive-letter paths: C:\Foo\Bar -> <prefix>/drive_c/Foo/Bar, other letters via dosdevices.
                if (expanded.Length >= 2 && expanded[1] == ':' && char.IsLetter(expanded[0])) {
                    var rest = expanded[2..].TrimStart('\\', '/');
                    var letter = char.ToLowerInvariant(expanded[0]);
                    var root = letter == 'c' ? driveC : Path.Combine(prefix, "dosdevices", $"{letter}:");
                    expanded = Path.Combine(root, rest);
                }

                yield return expanded.Replace('\\', '/');
            }
        }

        // No prefix found: fall back to a best-effort literal translation so callers get a stable string.
        yield return Environment.ExpandEnvironmentVariables(p).Replace('\\', '/');
    }
}
