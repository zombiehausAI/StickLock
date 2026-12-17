namespace StickLock.Services;

/// <summary>Raises <see cref="Changed"/> whenever input hardware is added or removed (WMI on Windows, /dev/input on Linux).</summary>
public interface IHardwareChangeMonitor : IDisposable {
    event Action? Changed;
    void Start();
    void Stop();
}
