namespace StickLock.Services;

public class WinFormsClipboardService : IClipboardService {
    public Task<bool> SetTextAsync(string text) {
        var tcs = new TaskCompletionSource<bool>();
        var thread = new Thread(() => {
            try {
                Clipboard.SetText(text);
                tcs.TrySetResult(true);
            } catch {
                tcs.TrySetResult(false);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return tcs.Task;
    }
}
