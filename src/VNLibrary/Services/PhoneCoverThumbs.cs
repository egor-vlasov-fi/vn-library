using System.IO;
using System.Security.Cryptography;
using System.Windows.Media.Imaging;
using VNLibrary.Core;

namespace VNLibrary.Services;

/// <summary>
/// v1.58 the Mini App's library covers: a 300 px wide JPEG of the cover each title shows on this PC (its own, a custom one, a
/// cached store or IGDB cover), named by the first 32 hex digits of its SHA-256. Made off the UI thread and kept per file (size and
/// time), so a sync only encodes covers that changed. Only the image bytes are ever sent: never a path.
/// </summary>
public static class PhoneCoverThumbs
{
    public const int Width = 300;
    private static readonly Dictionary<string, (long Len, DateTime Time, string Hash, byte[] Data)> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>id → (hash, bytes) for each id whose file could be read and encoded (the rest keep their public address, if any).</summary>
    public static Dictionary<string, (string Hash, byte[] Data)> For(IReadOnlyDictionary<string, string> files)
    {
        var result = new Dictionary<string, (string, byte[])>(StringComparer.Ordinal);
        foreach (var (id, path) in files)
            if (Thumb(path) is { } t) result[id] = t;
        return result;
    }

    public static (string Hash, byte[] Data)? Thumb(string path)
    {
        try
        {
            var fi = new FileInfo(path);
            if (!fi.Exists || fi.Length == 0) return null;
            lock (Cache)
                if (Cache.TryGetValue(path, out var c) && c.Len == fi.Length && c.Time == fi.LastWriteTimeUtc) return (c.Hash, c.Data);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bmp.UriSource = new Uri(path);
            bmp.DecodePixelWidth = Width;
            bmp.EndInit();
            bmp.Freeze();
            var enc = new JpegBitmapEncoder { QualityLevel = 82 };
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using var ms = new MemoryStream();
            enc.Save(ms);
            var data = ms.ToArray();
            string hash = Convert.ToHexString(SHA256.HashData(data))[..32].ToLowerInvariant();
            lock (Cache) Cache[path] = (fi.Length, fi.LastWriteTimeUtc, hash, data);
            return (hash, data);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or InvalidOperationException or System.Runtime.InteropServices.COMException or FileFormatException)
        {
            Log.Warn($"Add from phone: cover thumbnail not made for {Path.GetFileName(path)} ({ex.GetType().Name})");
            return null;
        }
    }
}
