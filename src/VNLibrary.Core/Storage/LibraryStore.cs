using System.Text.Json;
using System.Text.Json.Nodes;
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
    public LibraryStore(AppPaths paths)
    {
        Paths = paths;
        Sidecar = new PreviewSidecar(paths.Root);
    }

    /// <summary>v1.16: this build's copy of the fields the stable build would drop on save. See <see cref="PreviewSidecar"/>.</summary>
    public PreviewSidecar Sidecar { get; }
    private readonly object _sidecarLock = new();

    public static readonly string[] ImageExtensions = [".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp", ".tif", ".tiff"];

    public List<LibraryEntry> Load()
    {
        var node = JsonFile.ReadNode(Paths.LibraryFile);
        LibraryDocument? doc = null;
        if (node is not null)
        {
            bool adopted;
            lock (_sidecarLock) adopted = Sidecar.MergeLibrary(node);
            try { doc = node.Deserialize<LibraryDocument>(JsonFile.Options); }
            catch (Exception ex) when (ex is System.Text.Json.JsonException or NotSupportedException or InvalidOperationException)
            {
                Log.Error("Could not read library.json after merging preview data", ex);
                doc = JsonFile.Read<LibraryDocument>(Paths.LibraryFile);
                adopted = false;
            }
            if (adopted)
            {
                // Record the migrated values right away (library.json is left as it is), so a retry or the next start agrees.
                lock (_sidecarLock) TrySaveSidecar();
                Log.Info("Preview data: adopted values from library.json written by another build");
            }
        }
        var list = doc?.Entries ?? new List<LibraryEntry>();
        // Defensive: drop accidental duplicate ids from hand edits.
        var entries = list.Where(e => e is not null).GroupBy(e => e.Id).Select(g => g.First()).ToList();
        // v1.5: remember the title each edition had when this version first saw it, so search finds it after a rename.
        foreach (var e in entries)
            if (e.ImportedTitle is null && !string.IsNullOrWhiteSpace(e.Title)) e.ImportedTitle = e.Title;
        return entries;
    }

    public void Save(IEnumerable<LibraryEntry> entries)
    {
        var node = JsonSerializer.SerializeToNode(new LibraryDocument { Entries = entries.ToList() }, JsonFile.Options)!;
        // Sidecar first: if library.json is then not written, its stale values are already marked as seen and stay ignored.
        lock (_sidecarLock) { Sidecar.CaptureLibrary(node); Sidecar.Save(); }
        JsonFile.WriteNode(Paths.LibraryFile, node);
    }

    // ---- v1.18 Play Next (preview-data.json only) ----

    public List<PlayNextItem> LoadPlayNext()
    {
        lock (_sidecarLock) return Sidecar.ReadPlayNext();
    }

    public void SavePlayNext(IEnumerable<PlayNextItem> items)
    {
        lock (_sidecarLock) { Sidecar.WritePlayNext(items); Sidecar.Save(); }
    }

    // ---- v1.19 collections (preview-data.json only) ----

    public (List<LibraryCollection> Items, Guid? Active) LoadCollections()
    {
        lock (_sidecarLock) return Sidecar.ReadCollections();
    }

    public void SaveCollections(IEnumerable<LibraryCollection> items, Guid? active)
    {
        lock (_sidecarLock) { Sidecar.WriteCollections(items, active); Sidecar.Save(); }
    }

    /// <summary>v1.21 Want to read (sidecar only; library.json never has it, so no build's save can drop it).</summary>
    /// <summary>v1.44 the saved works as last read or written. Reading them meant deserializing every item (synopses, releases,
    /// screenshots: ~500 KB) on each call, and the UI asks many times per page (6 times per Details open). Items are immutable
    /// records (their lists are never changed in place), so callers share them; each gets its own list.</summary>
    private List<WantToReadItem>? _want;

    public List<WantToReadItem> LoadWantToRead()
    {
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        try { lock (_sidecarLock) return [.. (_want ??= Sidecar.ReadWantToRead())]; }
        finally { PerfCounters.Add(ref PerfCounters.WantReads, ref PerfCounters.WantReadTicks, t0); }
    }

    public void SaveWantToRead(IEnumerable<WantToReadItem> items)
    {
        lock (_sidecarLock) { var list = items.ToList(); Sidecar.WriteWantToRead(list); _want = AsRead(list); Sidecar.Save(); }
    }

    /// <summary>v1.44 what reading the list back would give (the same records: ids normalized, the first of each work kept), so a
    /// save doesn't cost a full read afterwards and unchanged items keep their written form.</summary>
    private static List<WantToReadItem> AsRead(IEnumerable<WantToReadItem> items)
    {
        var list = new List<WantToReadItem>();
        var seen = new HashSet<string>();
        foreach (var i in items)
            if (WantToRead.NormalizeId(i.VnId) is { } id && seen.Add(id)) list.Add(i.VnId == id ? i : i with { VnId = id });
        return list;
    }

    /// <summary>v1.44 read, change and save the saved works in one step under the store's lock (safe from a background thread: no
    /// other change can land between the read and the write). Returns the list as saved.</summary>
    public List<WantToReadItem> UpdateWantToRead(Func<List<WantToReadItem>, List<WantToReadItem>> change)
    {
        lock (_sidecarLock)
        {
            var list = change([.. (_want ??= Sidecar.ReadWantToRead())]);
            Sidecar.WriteWantToRead(list);
            _want = AsRead(list);
            Sidecar.Save();
            return list;
        }
    }

    // ---- v1.26 personal tags, saved filters, user smart collections (preview-data.json only) ----

    public List<PersonalTag> LoadTags() { lock (_sidecarLock) return Sidecar.ReadTags(); }
    public void SaveTags(IEnumerable<PersonalTag> tags) { lock (_sidecarLock) { Sidecar.WriteTags(tags); Sidecar.Save(); } }
    public List<NamedFilter> LoadNamed(string section) { lock (_sidecarLock) return Sidecar.ReadNamed(section); }
    public List<Bookmark> LoadBookmarks() { lock (_sidecarLock) return Sidecar.ReadBookmarks(); }
    public void SaveBookmarks(IEnumerable<Bookmark> items) { lock (_sidecarLock) { Sidecar.WriteBookmarks(items); Sidecar.Save(); } }
    /// <summary>v1.26 portable backup: a copy of a whole preview-data.json section.</summary>
    public System.Text.Json.Nodes.JsonNode? RawSection(string section) { lock (_sidecarLock) return Sidecar.Raw(section); }
    public void SetRawSections(IReadOnlyDictionary<string, System.Text.Json.Nodes.JsonNode?> sections)
    {
        lock (_sidecarLock) { foreach (var (k, v) in sections) Sidecar.SetRaw(k, v); _want = null; Sidecar.Save(); }
    }
    public void SaveNamed(string section, IEnumerable<NamedFilter> items) { lock (_sidecarLock) { Sidecar.WriteNamed(section, items); Sidecar.Save(); } }

    /// <summary>v1.21: where a saved work's cover is cached (relative path under the data folder, and the full path).</summary>
    public (string Relative, string Full) WantCoverPath(string vnId)
    {
        var rel = Path.Combine("art", "wishlist", $"{vnId}.jpg");
        return (rel, Path.Combine(Paths.Root, rel));
    }

    private void TrySaveSidecar()
    {
        try { Sidecar.Save(); }
        catch (Exception ex) { Log.Error("Could not save preview-data.json", ex); }
    }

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
        lock (_sidecarLock) { Sidecar.Forget(entryId); TrySaveSidecar(); }
    }

    // ---- Controller profiles (one file per entry) ----
    public string ProfilePath(Guid entryId) => Path.Combine(Paths.ProfilesDir, entryId.ToString("N") + ".json");

    public ControllerProfile LoadProfile(Guid entryId) =>
        (JsonFile.Read<ControllerProfile>(ProfilePath(entryId)) ?? ControllerProfile.CreateStarter()).Normalize();

    public bool HasProfile(Guid entryId) => File.Exists(ProfilePath(entryId));

    public void SaveProfile(Guid entryId, ControllerProfile profile) =>
        JsonFile.Write(ProfilePath(entryId), profile);

    // ---- Settings ----
    public AppSettings LoadSettings()
    {
        if (JsonFile.ReadNode(Paths.SettingsFile) is not JsonObject node) return new AppSettings();
        bool adopted;
        lock (_sidecarLock) adopted = Sidecar.MergeSettings(node);
        AppSettings? s = null;
        try { s = node.Deserialize<AppSettings>(JsonFile.Options); }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException)
        {
            Log.Error("Could not read settings.json after merging preview data", ex);
            return JsonFile.Read<AppSettings>(Paths.SettingsFile) ?? new AppSettings();
        }
        if (adopted) lock (_sidecarLock) TrySaveSidecar();
        return s ?? new AppSettings();
    }

    public void SaveSettings(AppSettings settings)
    {
        var node = (JsonObject)JsonSerializer.SerializeToNode(settings, JsonFile.Options)!;
        lock (_sidecarLock) { Sidecar.CaptureSettings(node); Sidecar.Save(); }
        JsonFile.WriteNode(Paths.SettingsFile, node);
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) { Log.Warn($"Could not delete {path}: {ex.Message}"); }
    }
}

/// <summary>v1.44 perf diagnostics: how often (and how long) the hot paths read Want to read and save preview-data.json. Read by the
/// app's open timings (difference before / after); no behaviour depends on them.</summary>
public static class PerfCounters
{
    public static long WantReads, WantReadTicks, SidecarSaves, SidecarSaveTicks;
    public static void Add(ref long count, ref long ticks, long startTimestamp)
    {
        Interlocked.Increment(ref count);
        Interlocked.Add(ref ticks, System.Diagnostics.Stopwatch.GetTimestamp() - startTimestamp);
    }
    public static double Ms(long ticks) => ticks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
    public static (long WantReads, long WantTicks, long Saves, long SaveTicks) Snapshot() =>
        (Interlocked.Read(ref WantReads), Interlocked.Read(ref WantReadTicks), Interlocked.Read(ref SidecarSaves), Interlocked.Read(ref SidecarSaveTicks));
}
