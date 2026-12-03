using System.Windows.Media;
using VNLibrary.Core;

namespace VNLibrary.Services;

/// <summary>
/// v1.31 Discover covers through the app's own cache and HTTP client (vndb.org only, at most a few connections per host) instead
/// of WPF's per-image downloads. Cause: 30 results loaded 60 covers through BitmapImage at once, and new connections to
/// t.vndb.org then hung (~20 s) for Details' screenshots. Each image is fetched once, kept on disk (offline later) and decoded
/// off the UI thread.
/// </summary>
public static class RemoteImages
{
    private static readonly Dictionary<(string Url, int Width), Task<ImageSource?>> Loads = new();

    public static Task<ImageSource?> LoadAsync(string url, int decodeWidth)
    {
        lock (Loads)
        {
            if (Loads.TryGetValue((url, decodeWidth), out var t) && !(t.IsCompleted && t.Result is null)) return t;
            return Loads[(url, decodeWidth)] = Fetch(url, decodeWidth);
        }
    }

    private static async Task<ImageSource?> Fetch(string url, int decodeWidth)
    {
        var path = await App.Services.Screenshots.GetAsync(url).ConfigureAwait(false);
        if (path is null) return null;
        try { return await Task.Run(() => Art.Load(path, decodeWidth)).ConfigureAwait(false); }
        catch (Exception ex) { Log.Warn($"Cover not decoded ({url}): {ex.Message}"); return null; }
    }
}
