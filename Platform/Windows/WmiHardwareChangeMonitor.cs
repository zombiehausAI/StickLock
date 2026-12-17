using System.Management;

namespace StickLock.Services;

public class WmiHardwareChangeMonitor : IHardwareChangeMonitor {
    private ManagementEventWatcher? _watcher;

    public event Action? Changed;

    public void Start() {
        if (_watcher != null) {
            return;
        }

        var query = new WqlEventQuery("SELECT * FROM Win32_DeviceChangeEvent");
        _watcher = new ManagementEventWatcher(query);
        _watcher.EventArrived += OnEventArrived;
        _watcher.Start();
    }

    public void Stop() {
        if (_watcher == null) {
            return;
        }

        try {
            _watcher.Stop();
            _watcher.EventArrived -= OnEventArrived;
            _watcher.Dispose();
        } catch {
            // Ignore teardown errors
        }
        _watcher = null;
    }

    private void OnEventArrived(object sender, EventArrivedEventArgs e) => Changed?.Invoke();

    public void Dispose() => Stop();
}
