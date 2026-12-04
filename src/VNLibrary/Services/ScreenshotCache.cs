using System.IO;
using System.Security.Cryptography;
using System.Text;
using VNLibrary.Core;

namespace VNLibrary.Services;

/// <summary>
/// Disk cache for VNDB screenshots and their thumbnails (<c>cache\screenshots</c>), downloaded through the shared
/// <see cref="Core.Vndb.VndbClient"/> (vndb.org only, size-capped). Each URL is fetched once: concurrent requests share
/// one download, and cached files are reused across sessions. Never blocks the UI thread.
/// </summary>
public sealed class ScreenshotCache
{
    private readonly string _dir;
    private readonly Dictionary<string, Task<string?>> _inflight = new();
    public const int MaxFiles = 400;

    public ScreenshotCache(string root)
    {
        _dir = Path.Combine(root, "cache", "screenshots");
        Task.Run(Trim);
    }

    private string PathFor(string url)
    {
        var hash = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(url)))[..20].ToLowerInvariant();
        var ext = Path.GetExtension(new Uri(url).AbsolutePath);
        if (ext.Length is < 2 or > 5) ext = ".jpg";
        return Path.Combine(_dir, hash + ext);
    }

    /// <summary>The cached file for this URL, or null when it hasn't been downloaded yet.</summary>
    public string? TryGet(string url)
    {
        try { var p = PathFor(url); return File.Exists(p) ? p : null; }
        catch (UriFormatException) { return null; }
    }

    /// <summary>Local path of the image, downloading it first if needed. Null when offline or the download failed.</summary>
    public Task<string?> GetAsync(string url)
    {
        if (TryGet(url) is { } hit) return Task.FromResult<string?>(hit);
        lock (_inflight)
        {
            if (_inflight.TryGetValue(url, out var running)) return running;
            var t = DownloadAsync(url);
            _inflight[url] = t;
            return t;
        }
    }

    private async Task<string?> DownloadAsync(string url)
    {
        try
        {
            var path = PathFor(url);
            Directory.CreateDirectory(_dir);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            await App.Services.Vndb.DownloadAsync(url, path).ConfigureAwait(false);
            Log.Info($"Image downloaded ({url}) in {sw.ElapsedMilliseconds} ms");
            return path;
        }
        catch (Exception ex)
        {
            Log.Warn($"Image download failed ({url}): {ex.Message}{(ex.InnerException is { } ie ? $" ({ie.GetType().Name}: {ie.Message})" : "")}");
            return null;
        }
        finally { lock (_inflight) _inflight.Remove(url); }
    }

    /// <summary>Keep the cache bounded: drop the least recently written files beyond <see cref="MaxFiles"/>.</summary>
    private void Trim()
    {
        try
        {
            if (!Directory.Exists(_dir)) return;
            // v1.37: one file that is busy (being read at startup, or held by a scanner) is skipped; before, the first failure
            // stopped the whole cleanup and the cache grew past its bound (seen in a real profile: 413 files, 4 failures).
            int skipped = 0; string? first = null;
            void Del(FileInfo f)
            {
                try { f.Delete(); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { skipped++; first ??= ex.Message; }
            }
            foreach (var f in new DirectoryInfo(_dir).GetFiles("*.part")) Del(f);
            var files = new DirectoryInfo(_dir).GetFiles().Where(f => f.Extension != ".part").OrderByDescending(f => f.LastWriteTimeUtc).ToList();
            foreach (var f in files.Skip(MaxFiles)) Del(f);
            if (skipped > 0) Log.Warn($"Screenshot cache cleanup: {skipped} busy file(s) skipped (next start retries): {first}");
        }
        catch (Exception ex) { Log.Warn($"Screenshot cache cleanup failed: {ex.Message}"); }
    }
}
