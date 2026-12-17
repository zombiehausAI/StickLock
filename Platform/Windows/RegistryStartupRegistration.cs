using Microsoft.Win32;

namespace StickLock.Services;

public class RegistryStartupRegistration : IStartupRegistration {
    private const string StartupRegistryKeyName = "StickLock";
    private const string RunRegistrySubKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public void Apply(bool enable) {
        try {
            using var key = Registry.CurrentUser.OpenSubKey(RunRegistrySubKey, true);
            if (key == null) {
                return;
            }

            if (enable) {
                var exePath = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(exePath)) {
                    key.SetValue(StartupRegistryKeyName, $"\"{exePath}\" --minimized");
                }
            } else {
                key.DeleteValue(StartupRegistryKeyName, false);
            }
        } catch {
            // Registry access error handled gracefully
        }
    }
}
