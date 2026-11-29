using VNLibrary.Core.Models;

namespace VNLibrary.Core.Storage;

public enum ArtKind { Cover, Banner, VndbCover, Background }

public sealed class LibraryDocument
{
    public int Version { get; set; } = 1;
    public List<LibraryEntry> Entries { get; set; } = new();
}

/// <summary>Persists library entries, imported artwork, controller profiles and settings under <see cref="AppPaths.Root"/>.</summary>
public sealed class LibraryStore
{
    public AppPaths Paths { get; }
    public LibraryStore(AppPaths paths) => Paths = paths;

    public static readonly string[] ImageExtensions = [".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp", ".tif", ".tiff"];

    public List<LibraryEntry> Load()
    {
        var doc = JsonFile.Read<LibraryDocument>(Paths.LibraryFile);
        var list = doc?.Entries ?? new List<LibraryEntry>();
        // Defensive: drop accidental duplicate ids from hand edits.
        var entries = list.Where(e => e is not null).GroupBy(e => e.Id).Select(g => g.First()).ToList();
        // v1.5: remember the title each edition had when this version first saw it, so search finds it after a rename.
        foreach (var e in entries)
            if (e.ImportedTitle is null && !string.IsNullOrWhiteSpace(e.Title)) e.ImportedTitle = e.Title;
        return entries;
    }

    public void Save(IEnumerable<LibraryEntry> entries) =>
        JsonFile.Write(Paths.LibraryFile, new LibraryDocument { Entries = entries.ToList() });

    /// <summary>Copy an image into the entry's art folder and return the data-relative path.</summary>
    public string ImportArt(Guid entryId, string sourceFile, ArtKind kind)
    {
        var ext = Path.GetExtension(sourceFile).ToLowerInvariant();
        if (!ImageExtensions.Contains(ext)) throw new InvalidOperationException($"Unsupported image type '{ext}'.");
        var dir = Path.Combine(Paths.ArtDir, entryId.ToString("N"));
        Directory.CreateDirectory(dir);
        var prefix = Prefix(kind);
        // Unique name per import so image caches never show a stale picture.
        var dest = Path.Combine(dir, $"{prefix}-{DateTime.UtcNow:yyyyMMddHHmmssfff}{ext}");
        File.Copy(sourceFile, dest, overwrite: false);
        foreach (var old in Directory.EnumerateFiles(dir, prefix + "-*"))
            if (!string.Equals(old, dest, StringComparison.OrdinalIgnoreCase))
                TryDelete(old);
        return Path.GetRelativePath(Paths.Root, dest);
    }

    public void RemoveArt(Guid entryId, ArtKind kind)
    {
        var dir = Path.Combine(Paths.ArtDir, entryId.ToString("N"));
        if (!Directory.Exists(dir)) return;
        foreach (var f in Directory.EnumerateFiles(dir, Prefix(kind) + "-*"))
            TryDelete(f);
    }

    private static string Prefix(ArtKind kind) => kind switch
    {
        ArtKind.Cover => "cover", ArtKind.Banner => "banner", ArtKind.VndbCover => "vndbcover", _ => "background",
    };

    /// <summary>Folder for temporary downloads (VNDB images before Save). Cleared at startup.</summary>
    public string DownloadsDir => Path.Combine(Paths.Root, "cache", "downloads");

    public void ClearDownloads()
    {
        try { if (Directory.Exists(DownloadsDir)) Directory.Delete(DownloadsDir, true); }
        catch (Exception ex) { Log.Warn($"Could not clear downloads: {ex.Message}"); }
    }

    public void DeleteEntryData(Guid entryId)
    {
        var dir = Path.Combine(Paths.ArtDir, entryId.ToString("N"));
        try { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        catch (Exception ex) { Log.Warn($"Could not delete art for {entryId}: {ex.Message}"); }
        TryDelete(ProfilePath(entryId));
        TryDelete(ProfilePath(entryId) + ".bak");
    }

    // ---- Controller profiles (one file per entry) ----
    public string ProfilePath(Guid entryId) => Path.Combine(Paths.ProfilesDir, entryId.ToString("N") + ".json");

    public ControllerProfile LoadProfile(Guid entryId) =>
        (JsonFile.Read<ControllerProfile>(ProfilePath(entryId)) ?? ControllerProfile.CreateStarter()).Normalize();

    public bool HasProfile(Guid entryId) => File.Exists(ProfilePath(entryId));

    public void SaveProfile(Guid entryId, ControllerProfile profile) =>
        JsonFile.Write(ProfilePath(entryId), profile);

    // ---- Settings ----
    public AppSettings LoadSettings() => JsonFile.Read<AppSettings>(Paths.SettingsFile) ?? new AppSettings();
    public void SaveSettings(AppSettings settings) => JsonFile.Write(Paths.SettingsFile, settings);

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) { Log.Warn($"Could not delete {path}: {ex.Message}"); }
    }
}
