namespace VNLibrary.Core.Steam;

/// <summary>Finds artwork that the Steam client has already cached locally (read-only; nothing is downloaded).</summary>
public static class SteamArtwork
{
    public static (string? Cover, string? Banner) FindCached(string steamRoot, int appId)
    {
        var cache = Path.Combine(steamRoot, "appcache", "librarycache");
        string? cover = null, banner = null;
        try
        {
            // Older clients: flat files named "<appid>_library_600x900.jpg".
            cover = FirstExisting(Path.Combine(cache, $"{appId}_library_600x900_2x.jpg"), Path.Combine(cache, $"{appId}_library_600x900.jpg"));
            banner = FirstExisting(Path.Combine(cache, $"{appId}_library_hero.jpg"), Path.Combine(cache, $"{appId}_header.jpg"));

            // Newer clients: "<appid>\library_600x900.jpg", sometimes one hashed sub-folder deeper.
            var dir = Path.Combine(cache, appId.ToString());
            if (Directory.Exists(dir))
            {
                var files = Directory.EnumerateFiles(dir, "*.*", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 2, IgnoreInaccessible = true })
                    .Where(f => new FileInfo(f).Length > 2048).ToList();
                cover ??= Pick(files, "library_600x900_2x.jpg", "library_600x900.jpg", "library_capsule.jpg");
                banner ??= Pick(files, "library_hero.jpg", "library_header.jpg", "header.jpg");
            }
        }
        catch (Exception ex) { Log.Warn($"Steam art lookup failed for {appId}: {ex.Message}"); }
        return (cover, banner);
    }

    private static string? FirstExisting(params string[] paths) => paths.FirstOrDefault(File.Exists);

    private static string? Pick(List<string> files, params string[] names)
    {
        foreach (var n in names)
        {
            var hit = files.FirstOrDefault(f => string.Equals(Path.GetFileName(f), n, StringComparison.OrdinalIgnoreCase));
            if (hit is not null) return hit;
        }
        return null;
    }
}
