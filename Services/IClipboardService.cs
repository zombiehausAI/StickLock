namespace StickLock.Services;

public interface IClipboardService {
    /// <summary>Returns false when no native clipboard route is available; the UI then falls back to the browser clipboard.</summary>
    Task<bool> SetTextAsync(string text);
}
