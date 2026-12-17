using System.Diagnostics;

namespace StickLock.Services;

/// <summary>Desktop notifications through notify-send (libnotify) or kdialog's passive popup.</summary>
public class DesktopNotifier {
    private readonly string _iconPath;

    public DesktopNotifier(string iconPath) {
        _iconPath = iconPath;
    }

    public void Notify(string title, string message, bool warning = false) {
        try {
            if (LinuxTools.IsOnPath("notify-send")) {
                Start("notify-send", "-a", "StickLock", "-i", File.Exists(_iconPath) ? _iconPath : (warning ? "dialog-warning" : "dialog-information"),
                    "-u", warning ? "critical" : "normal", title, message);
            } else if (LinuxTools.IsOnPath("kdialog")) {
                Start("kdialog", "--title", title, "--passivepopup", message, "6");
            }
        } catch {
            // Notifications are best effort
        }
    }

    private static void Start(string tool, params string[] args) {
        var psi = new ProcessStartInfo(tool) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) {
            psi.ArgumentList.Add(a);
        }
        Process.Start(psi)?.Dispose();
    }
}
