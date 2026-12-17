using System.Diagnostics;

namespace StickLock.Services;

internal static class LinuxTools {
    public static bool IsOnPath(string tool) => FindOnPath(tool) != null;

    public static string? FindOnPath(string tool) {
        var path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var dir in path.Split(':', StringSplitOptions.RemoveEmptyEntries)) {
            var candidate = Path.Combine(dir, tool);
            if (File.Exists(candidate)) {
                return candidate;
            }
        }
        return null;
    }

    /// <summary>Runs a tool without a shell and returns (exit code, trimmed stdout).</summary>
    public static async Task<(int ExitCode, string Output)> RunAsync(string tool, IEnumerable<string> args) {
        var psi = new ProcessStartInfo(tool) {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        foreach (var a in args) {
            psi.ArgumentList.Add(a);
        }

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException($"Could not start {tool}.");
        var stdout = await proc.StandardOutput.ReadToEndAsync();
        await proc.WaitForExitAsync();
        return (proc.ExitCode, stdout.Trim());
    }
}
