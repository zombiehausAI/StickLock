using System.Diagnostics;

namespace StickLock.Services;

/// <summary>
/// Opens the UI in a chromeless "app mode" window using any installed Chromium-based browser, with its own private
/// profile so it never touches the user's normal browsing session. Falls back to the default browser.
/// </summary>
public class AppWindow {
    private static readonly string[] ChromiumFamily = {
        "chromium", "chromium-browser", "google-chrome-stable", "google-chrome", "brave-browser", "brave",
        "microsoft-edge-stable", "microsoft-edge", "vivaldi", "vivaldi-stable", "opera"
    };

    private readonly string _profileDir;
    private readonly IBrowserService _browser;
    private Process? _window;

    public AppWindow(string profileDir, IBrowserService browser) {
        _profileDir = profileDir;
        _browser = browser;
    }

    public void Open(string url, int width = 1100, int height = 780) {
        try {
            if (_window is { HasExited: false }) {
                return; // already open; Wayland does not let us raise it, and a second window would just be clutter
            }
        } catch {
            // fall through and open a new one
        }

        var exe = ChromiumFamily.Select(LinuxTools.FindOnPath).FirstOrDefault(p => p != null);
        if (exe == null) {
            _browser.OpenUrl(url);
            return;
        }

        try {
            Directory.CreateDirectory(_profileDir);
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            psi.ArgumentList.Add($"--app={url}");
            psi.ArgumentList.Add($"--user-data-dir={_profileDir}");
            psi.ArgumentList.Add($"--window-size={width},{height}");
            psi.ArgumentList.Add("--class=StickLock");
            psi.ArgumentList.Add("--no-first-run");
            psi.ArgumentList.Add("--no-default-browser-check");
            psi.ArgumentList.Add("--disable-features=Translate");
            _window = Process.Start(psi);
        } catch {
            _browser.OpenUrl(url);
        }
    }
}
