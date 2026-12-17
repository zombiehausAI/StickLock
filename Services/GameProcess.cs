using System.Diagnostics;

namespace StickLock.Services;

/// <summary>
/// Cross-platform "is this game running?" probe. On Windows it uses the process table; on Linux it scans /proc,
/// because a Wine/Proton game appears as a process whose argv[0] is a Windows path such as
/// <c>C:\Program Files\Roberts Space Industries\StarCitizen\LIVE\Bin64\StarCitizen.exe</c>.
/// </summary>
public static class GameProcess {
    public static bool IsRunning(string? processName) {
        if (string.IsNullOrWhiteSpace(processName)) {
            return false;
        }

        var name = processName.Trim();
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) {
            name = name[..^4];
        }

        if (OperatingSystem.IsLinux()) {
            return IsRunningLinux(name);
        }

        try {
            var processes = Process.GetProcessesByName(name);
            var running = processes.Length > 0;
            foreach (var p in processes) {
                p.Dispose();
            }
            return running;
        } catch {
            return false;
        }
    }

    private static bool IsRunningLinux(string name) {
        var self = Environment.ProcessId.ToString();
        try {
            foreach (var dir in Directory.EnumerateDirectories("/proc")) {
                var pid = Path.GetFileName(dir);
                if (pid.Length == 0 || !char.IsAsciiDigit(pid[0]) || pid == self) {
                    continue;
                }

                try {
                    // /proc/<pid>/comm is the executable name truncated to 15 characters ("StarCitizen.exe" under Wine).
                    var comm = File.ReadAllText(Path.Combine(dir, "comm")).Trim();
                    var full = name + ".exe";
                    var commKey = full.Length > 15 ? full[..15] : full;
                    if (comm.Equals(commKey, StringComparison.OrdinalIgnoreCase)) {
                        return true;
                    }

                    // Wine rewrites argv[0] to the Windows path, and "wine game.exe" launches carry it in argv[1].
                    var args = File.ReadAllText(Path.Combine(dir, "cmdline")).Split('\0', StringSplitOptions.RemoveEmptyEntries);
                    for (var i = 0; i < Math.Min(args.Length, 2); i++) {
                        if (BaseName(args[i]).Equals(name, StringComparison.OrdinalIgnoreCase)) {
                            return true;
                        }
                    }
                } catch {
                    // Process exited or is not readable; ignore.
                }
            }
        } catch {
            return false;
        }

        return false;
    }

    private static string BaseName(string arg) {
        var idx = arg.LastIndexOfAny(new[] { '\\', '/' });
        var file = idx >= 0 ? arg[(idx + 1)..] : arg;
        return file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? file[..^4] : file;
    }
}
