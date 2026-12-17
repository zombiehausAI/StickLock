namespace StickLock.Services;

public static class PlatformInfo {
    public static bool IsLinux => OperatingSystem.IsLinux();
    public static bool IsWindows => OperatingSystem.IsWindows();

    /// <summary>Short OS name for UI copy.</summary>
    public static string OsName => IsLinux ? "Linux" : "Windows";

    /// <summary>What the "tray" is called on this OS.</summary>
    public static string TrayName => IsLinux ? "System Tray" : "Windows System Tray";

    /// <summary>The place a user enables "launch at login".</summary>
    public static string StartupName => IsLinux ? "Login" : "Windows Startup";
}
