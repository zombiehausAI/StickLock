using System.Diagnostics;

namespace StickLock.Services;

public class LinuxClipboardService : IClipboardService {
    public async Task<bool> SetTextAsync(string text) {
        var wayland = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"));
        var candidates = wayland
            ? new[] { ("wl-copy", Array.Empty<string>()), ("xclip", new[] { "-selection", "clipboard" }), ("xsel", new[] { "--clipboard", "--input" }) }
            : new[] { ("xclip", new[] { "-selection", "clipboard" }), ("xsel", new[] { "--clipboard", "--input" }), ("wl-copy", Array.Empty<string>()) };

        foreach (var (tool, args) in candidates) {
            if (!LinuxTools.IsOnPath(tool)) {
                continue;
            }

            try {
                var psi = new ProcessStartInfo(tool) {
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false
                };
                foreach (var a in args) {
                    psi.ArgumentList.Add(a);
                }

                using var proc = Process.Start(psi);
                if (proc == null) {
                    continue;
                }

                await proc.StandardInput.WriteAsync(text);
                proc.StandardInput.Close();

                // xclip/xsel stay alive to serve the selection; do not wait for exit on those.
                if (tool == "wl-copy") {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                    try {
                        await proc.WaitForExitAsync(cts.Token);
                    } catch (OperationCanceledException) {
                    }
                }
                return true;
            } catch {
                // try the next tool
            }
        }

        return false;
    }
}
