using Microsoft.AspNetCore.Components.Server.Circuits;

namespace StickLock.Services;

/// <summary>Counts live UI connections so the host can exit when there is no tray to quit from.</summary>
public class CircuitTracker : CircuitHandler {
    private int _open;

    public int OpenCircuits => Volatile.Read(ref _open);
    public bool EverConnected { get; private set; }
    public event Action? AllClosed;

    public override Task OnCircuitOpenedAsync(Circuit circuit, CancellationToken cancellationToken) {
        EverConnected = true;
        Interlocked.Increment(ref _open);
        return Task.CompletedTask;
    }

    public override Task OnCircuitClosedAsync(Circuit circuit, CancellationToken cancellationToken) {
        if (Interlocked.Decrement(ref _open) <= 0) {
            AllClosed?.Invoke();
        }
        return Task.CompletedTask;
    }
}
