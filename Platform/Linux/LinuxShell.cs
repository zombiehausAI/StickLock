using Microsoft.Extensions.Hosting;
using StickLock.Models;

namespace StickLock.Services;

/// <summary>
/// The Linux counterpart of the WinForms MainForm: owns the tray icon, desktop notifications, USB monitoring and
/// the app window, while the Blazor UI itself is served by Kestrel.
/// </summary>
public sealed class LinuxShell : IHostedService {
    private readonly IAppConfigService _config;
    private readonly IActionMapsXmlService _xmlService;
    private readonly IUsbWatcherService _usbWatcher;
    private readonly IBrowserService _browser;
    private readonly IActivityLogService _log;
    private readonly CircuitTracker _circuits;
    private readonly IHostApplicationLifetime _lifetime;
    private readonly LinuxLaunchOptions _options;
    private readonly AppWindow _window;
    private readonly DesktopNotifier _notifier;
    private readonly TrayIcon _tray = new();
    private bool _trayActive;
    private CancellationTokenSource? _idleExit;

    public LinuxShell(
        IAppConfigService config,
        IActionMapsXmlService xmlService,
        IUsbWatcherService usbWatcher,
        IBrowserService browser,
        IActivityLogService log,
        CircuitTracker circuits,
        IHostApplicationLifetime lifetime,
        LinuxLaunchOptions options) {
        _config = config;
        _xmlService = xmlService;
        _usbWatcher = usbWatcher;
        _browser = browser;
        _log = log;
        _circuits = circuits;
        _lifetime = lifetime;
        _options = options;
        _window = new AppWindow(Path.Combine(config.BaseDirectory, "browser-profile"), browser);
        _notifier = new DesktopNotifier(IconPath);
    }

    private static string IconDirectory => Path.Combine(AppContext.BaseDirectory, "wwwroot");
    private static string IconPath => Path.Combine(IconDirectory, "icon.png");

    public Task StartAsync(CancellationToken cancellationToken) {
        // Notify when the order changes and auto-sync is off (mirrors the Windows balloon tip).
        _usbWatcher.UsbDevicesChanged += async _ => {
            try {
                var alignment = await _xmlService.CheckAlignmentAsync();
                if (alignment.IsMisaligned && !_config.Config.AutoSyncOnUsbChange) {
                    _notifier.Notify(
                        "StickLock: Joystick Order Mismatch!",
                        "The system joystick order does not match the game's mappings. Open StickLock to fix and back up.",
                        warning: true);
                }
            } catch { }
        };

        _usbWatcher.Start();
        if (_config.Config.AutoSyncOnUsbChange) {
            _ = Task.Run(() => _usbWatcher.TriggerManualScanAsync());
        }

        if (!_options.NoTray) {
            _trayActive = StartTray();
        }

        // Without a tray there would be no way to reach or quit a hidden app, so always show the window then.
        var startHidden = (_options.Minimized || _config.Config.StartMinimizedToTray) && _trayActive;
        _lifetime.ApplicationStarted.Register(() => {
            if (!startHidden && !_options.NoWindow) {
                OpenWindow();
            }
        });

        if (!_trayActive) {
            _log.LogInfo("No system tray available; StickLock will exit when its window is closed.");
            _circuits.AllClosed += OnAllCircuitsClosed;
        }

        return Task.CompletedTask;
    }

    private bool StartTray() {
        try {
            var entries = new List<TrayIcon.MenuEntry?> {
                new("Open StickLock", OpenWindow),
                null,
                new("Sync Sticks Now", () => _ = SyncFromTrayAsync()),
                new("Auto-Sync Enabled", () => { }, IsCheck: true,
                    InitialChecked: () => _config.Config.AutoSyncOnUsbChange,
                    OnToggled: on => _ = _config.SetAutoSyncAsync(on)),
                null,
                new("Support on Ko-fi", () => _browser.OpenUrl("https://ko-fi.com/zombiehaus")),
                null,
                new("Exit", () => _lifetime.StopApplication())
            };

            if (_tray.TryStart(IconDirectory, "icon", "StickLock", entries)) {
                return true;
            }

            _log.LogWarning("System tray unavailable.", _tray.Error?.Message ?? "unknown error");
        } catch (Exception ex) {
            _log.LogWarning("System tray unavailable.", ex.Message);
        }

        return false;
    }

    private void OpenWindow() {
        _window.Open(_options.Url, _config.Config.WindowWidth ?? 1100, _config.Config.WindowHeight ?? 780);
    }

    private async Task SyncFromTrayAsync() {
        try {
            var result = await _xmlService.SyncAsync();
            _notifier.Notify("StickLock Sync", result.Message, warning: !result.Success);
        } catch (Exception ex) {
            _notifier.Notify("StickLock Sync Error", ex.Message, warning: true);
        }
    }

    private void OnAllCircuitsClosed() {
        // Give a page reload / reconnect a moment before concluding that the window is gone.
        _idleExit?.Cancel();
        var cts = _idleExit = new CancellationTokenSource();
        _ = Task.Delay(TimeSpan.FromSeconds(10), cts.Token).ContinueWith(t => {
            if (!t.IsCanceled && _circuits.OpenCircuits == 0) {
                _lifetime.StopApplication();
            }
        }, TaskScheduler.Default);
    }

    public Task StopAsync(CancellationToken cancellationToken) {
        _usbWatcher.Stop();
        return Task.CompletedTask;
    }
}

public sealed record LinuxLaunchOptions(string Url, bool Minimized, bool NoTray, bool NoWindow);
