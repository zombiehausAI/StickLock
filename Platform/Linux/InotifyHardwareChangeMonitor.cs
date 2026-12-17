namespace StickLock.Services;

/// <summary>Watches /dev/input for event/js nodes appearing or disappearing (inotify via FileSystemWatcher).</summary>
public class InotifyHardwareChangeMonitor : IHardwareChangeMonitor {
    private readonly string _path;
    private FileSystemWatcher? _watcher;

    public event Action? Changed;

    public InotifyHardwareChangeMonitor(string path = "/dev/input") {
        _path = path;
    }

    public void Start() {
        if (_watcher != null) {
            return;
        }

        if (!Directory.Exists(_path)) {
            throw new DirectoryNotFoundException($"{_path} does not exist.");
        }

        _watcher = new FileSystemWatcher(_path) {
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName,
            IncludeSubdirectories = false,
            EnableRaisingEvents = false
        };
        _watcher.Created += OnNode;
        _watcher.Deleted += OnNode;
        _watcher.Renamed += (_, _) => Changed?.Invoke();
        _watcher.EnableRaisingEvents = true;
    }

    private void OnNode(object sender, FileSystemEventArgs e) {
        if (e.Name != null && (e.Name.StartsWith("event", StringComparison.Ordinal) || e.Name.StartsWith("js", StringComparison.Ordinal))) {
            Changed?.Invoke();
        }
    }

    public void Stop() {
        if (_watcher == null) {
            return;
        }

        try {
            _watcher.EnableRaisingEvents = false;
            _watcher.Dispose();
        } catch {
            // ignore teardown errors
        }
        _watcher = null;
    }

    public void Dispose() => Stop();
}
