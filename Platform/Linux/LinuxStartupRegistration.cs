using System.Reflection;

namespace StickLock.Services;

/// <summary>XDG autostart: ~/.config/autostart/sticklock.desktop</summary>
public class LinuxStartupRegistration : IStartupRegistration {
    private static string DesktopFilePath {
        get {
            var configHome = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
            if (string.IsNullOrWhiteSpace(configHome)) {
                configHome = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
            }
            return Path.Combine(configHome, "autostart", "sticklock.desktop");
        }
    }

    public void Apply(bool enable) {
        try {
            var file = DesktopFilePath;
            if (!enable) {
                if (File.Exists(file)) {
                    File.Delete(file);
                }
                return;
            }

            var exec = BuildExecLine();
            if (exec == null) {
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, string.Join('\n',
                "[Desktop Entry]",
                "Type=Application",
                "Name=StickLock",
                "Comment=Flight controller slot synchronizer",
                $"Exec={exec} --minimized",
                "Terminal=false",
                "X-GNOME-Autostart-enabled=true",
                string.Empty));
        } catch {
            // Autostart is best effort
        }
    }

    private static string? BuildExecLine() {
        var proc = Environment.ProcessPath;
        if (string.IsNullOrEmpty(proc)) {
            return null;
        }

        if (Path.GetFileNameWithoutExtension(proc).Equals("dotnet", StringComparison.Ordinal)) {
            var dll = Assembly.GetEntryAssembly()?.Location;
            return string.IsNullOrEmpty(dll) ? null : $"{Quote(proc)} {Quote(dll)}";
        }

        return Quote(proc);
    }

    // Desktop Entry quoting: wrap in double quotes, escape " ` $ \
    private static string Quote(string s) {
        var escaped = s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("`", "\\`").Replace("$", "\\$");
        return $"\"{escaped}\"";
    }
}
