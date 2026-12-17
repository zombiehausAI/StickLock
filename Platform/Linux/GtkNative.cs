using System.Runtime.InteropServices;

namespace StickLock.Platform.Linux;

/// <summary>Minimal GTK3 / AppIndicator P/Invoke surface used for the system-tray icon.</summary>
internal static class GtkNative {
    public const string Gtk = "libgtk-3.so.0";
    public const string GObject = "libgobject-2.0.so.0";
    public const string Indicator = "appindicator";

    public delegate void SignalHandler(IntPtr widget, IntPtr userData);

    static GtkNative() {
        NativeLibrary.SetDllImportResolver(typeof(GtkNative).Assembly, (name, assembly, path) => {
            if (name != Indicator) {
                return IntPtr.Zero;
            }

            foreach (var candidate in new[] { "libayatana-appindicator3.so.1", "libappindicator3.so.1" }) {
                if (NativeLibrary.TryLoad(candidate, out var handle)) {
                    return handle;
                }
            }
            return IntPtr.Zero;
        });
    }

    [DllImport(Gtk)] public static extern bool gtk_init_check(ref int argc, ref IntPtr argv);
    [DllImport(Gtk)] public static extern void gtk_main();
    [DllImport(Gtk)] public static extern void gtk_main_quit();
    [DllImport(Gtk)] public static extern IntPtr gtk_menu_new();
    [DllImport(Gtk)] public static extern IntPtr gtk_menu_item_new_with_label([MarshalAs(UnmanagedType.LPUTF8Str)] string label);
    [DllImport(Gtk)] public static extern IntPtr gtk_check_menu_item_new_with_label([MarshalAs(UnmanagedType.LPUTF8Str)] string label);
    [DllImport(Gtk)] public static extern void gtk_check_menu_item_set_active(IntPtr item, bool active);
    [DllImport(Gtk)] public static extern bool gtk_check_menu_item_get_active(IntPtr item);
    [DllImport(Gtk)] public static extern IntPtr gtk_separator_menu_item_new();
    [DllImport(Gtk)] public static extern void gtk_menu_shell_append(IntPtr menuShell, IntPtr child);
    [DllImport(Gtk)] public static extern void gtk_widget_show_all(IntPtr widget);

    [DllImport(GObject)]
    public static extern ulong g_signal_connect_data(
        IntPtr instance,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string detailedSignal,
        SignalHandler handler,
        IntPtr data,
        IntPtr destroyData,
        int connectFlags);

    [DllImport(Indicator)]
    public static extern IntPtr app_indicator_new_with_path(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string id,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string iconName,
        int category,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string iconThemePath);

    [DllImport(Indicator)] public static extern void app_indicator_set_status(IntPtr indicator, int status);
    [DllImport(Indicator)] public static extern void app_indicator_set_menu(IntPtr indicator, IntPtr menu);
    [DllImport(Indicator)] public static extern void app_indicator_set_title(IntPtr indicator, [MarshalAs(UnmanagedType.LPUTF8Str)] string title);
    [DllImport(Indicator)] public static extern void app_indicator_set_secondary_activate_target(IntPtr indicator, IntPtr menuItem);
}
