using System.Diagnostics;

namespace StickLock.Services;

public class BrowserService : IBrowserService {
    public void OpenUrl(string url) {
        try {
            if (OperatingSystem.IsLinux()) {
                Process.Start(new ProcessStartInfo("xdg-open") { ArgumentList = { url }, UseShellExecute = false });
                return;
            }

            Process.Start(new ProcessStartInfo(url) {
                UseShellExecute = true
            });
        } catch { }
    }

    public void OpenFolder(string folderPath) {
        try {
            if (Directory.Exists(folderPath)) {
                if (OperatingSystem.IsLinux()) {
                    Process.Start(new ProcessStartInfo("xdg-open") { ArgumentList = { folderPath }, UseShellExecute = false });
                    return;
                }

                Process.Start(new ProcessStartInfo {
                    FileName = folderPath,
                    UseShellExecute = true
                });
            }
        } catch { }
    }
}

