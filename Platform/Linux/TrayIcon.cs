using StickLock.Platform.Linux;

namespace StickLock.Services;

/// <summary>
/// System-tray icon via the StatusNotifier/AppIndicator protocol (KDE Plasma, GNOME with the AppIndicator extension,
/// XFCE, Cinnamon, ...). Runs a private GTK main loop on its own thread. <see cref="TryStart"/> returns false when
/// GTK or an AppIndicator library is missing, so the app can fall back to window-only operation.
/// </summary>
public sealed class TrayIcon {
    public record MenuEntry(string Label, Action OnActivate, bool IsCheck = false, Func<bool>? InitialChecked = null, Action<bool>? OnToggled = null);

    private readonly List<GtkNative.SignalHandler> _keepAlive = new();
    private readonly ManualResetEventSlim _ready = new();
    private bool _started;
    private Exception? _error;

    public Exception? Error => _error;

    public bool TryStart(string iconDirectory, string iconName, string title, IReadOnlyList<MenuEntry?> entries) {
        var thread = new Thread(() => RunLoop(iconDirectory, iconName, title, entries)) {
            IsBackground = true,
            Name = "StickLock-Tray"
        };
        thread.Start();
        _ready.Wait(TimeSpan.FromSeconds(5));
        return _started;
    }

    private void RunLoop(string iconDirectory, string iconName, string title, IReadOnlyList<MenuEntry?> entries) {
        try {
            var argc = 0;
            var argv = IntPtr.Zero;
            if (!GtkNative.gtk_init_check(ref argc, ref argv)) {
                throw new InvalidOperationException("GTK could not initialise (no display?).");
            }

            var indicator = GtkNative.app_indicator_new_with_path("sticklock", iconName, 0, iconDirectory);
            if (indicator == IntPtr.Zero) {
                throw new InvalidOperationException("AppIndicator could not be created.");
            }

            var menu = GtkNative.gtk_menu_new();
            IntPtr first = IntPtr.Zero;
            foreach (var entry in entries) {
                IntPtr item;
                if (entry == null) {
                    item = GtkNative.gtk_separator_menu_item_new();
                } else if (entry.IsCheck) {
                    item = GtkNative.gtk_check_menu_item_new_with_label(entry.Label);
                    GtkNative.gtk_check_menu_item_set_active(item, entry.InitialChecked?.Invoke() ?? false);
                    var captured = item;
                    Connect(item, () => {
                        var active = GtkNative.gtk_check_menu_item_get_active(captured);
                        var toggled = entry.OnToggled;
                        if (toggled != null) {
                            Task.Run(() => toggled(active));
                        }
                    });
                } else {
                    item = GtkNative.gtk_menu_item_new_with_label(entry.Label);
                    Connect(item, () => Task.Run(entry.OnActivate));
                    if (first == IntPtr.Zero) {
                        first = item;
                    }
                }
                GtkNative.gtk_menu_shell_append(menu, item);
            }

            GtkNative.gtk_widget_show_all(menu);
            GtkNative.app_indicator_set_title(indicator, title);
            GtkNative.app_indicator_set_menu(indicator, menu);
            if (first != IntPtr.Zero) {
                GtkNative.app_indicator_set_secondary_activate_target(indicator, first); // middle-click opens the window
            }
            GtkNative.app_indicator_set_status(indicator, 1); // APP_INDICATOR_STATUS_ACTIVE

            _started = true;
            _ready.Set();
            GtkNative.gtk_main();
        } catch (Exception ex) {
            _error = ex;
            _ready.Set();
        }
    }

    private void Connect(IntPtr item, Action action) {
        GtkNative.SignalHandler handler = (_, _) => action();
        _keepAlive.Add(handler);
        GtkNative.g_signal_connect_data(item, "activate", handler, IntPtr.Zero, IntPtr.Zero, 0);
    }
}
