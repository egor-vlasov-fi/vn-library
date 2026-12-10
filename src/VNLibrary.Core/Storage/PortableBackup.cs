using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using VNLibrary.Core.Models;

namespace VNLibrary.Core.Storage;

/// <summary>How an import treats an edition (or a named item) that both this PC and the backup have.</summary>
public enum ImportConflict
{
    /// <summary>This PC's data wins; the backup only fills what is missing here (notes, status, tags, art…).</summary>
    KeepThisPc = 0,
    /// <summary>The backup's launcher data wins (this PC's install folders are always kept).</summary>
    PreferBackup = 1,
}

public sealed record ImportOptions
{
    public ImportConflict Conflict { get; init; } = ImportConflict.KeepThisPc;
    /// <summary>Also take the backup's settings (theme, text size, TV options…). Window size and Steam folder never travel.</summary>
    public bool IncludeSettings { get; init; }
    public bool IncludeArtwork { get; init; } = true;
    /// <summary>Backup edition id → executable on this PC, for local editions whose path differs here.</summary>
    public IReadOnlyDictionary<Guid, string> Relink { get; init; } = new Dictionary<Guid, string>();
}

public enum ImportAction { Add, Update, Merge }

/// <summary>One edition of the backup and what importing it does.</summary>
public sealed record ImportItem(Guid BackupId, Guid TargetId, string Title, string Edition, EntrySource Source, ImportAction Action, string Reason, string? MissingExe, string? ExeName);

public sealed class ImportPreview
{
    public string File { get; init; } = "";
    public DateTime CreatedUtc { get; init; }
    public string AppVersion { get; init; } = "";
    public int ArtFiles { get; init; }
    public List<ImportItem> Items { get; init; } = new();
    public int Collections, SmartCollections, Tags, SavedFilters, WantToRead, Bookmarks, Profiles, PlayNext;
    public bool HasSettings { get; init; }
    public IEnumerable<ImportItem> NeedsRelink => Items.Where(i => i.MissingExe is not null);
    public int Added => Items.Count(i => i.Action == ImportAction.Add);
    public int Matched => Items.Count(i => i.Action != ImportAction.Add);

    /// <summary>Plain sentences for the preview: what will be added and how duplicates and conflicts are handled.</summary>
    public List<string> Explain(ImportOptions o)
    {
        var lines = new List<string>
        {
            $"{Items.Count} edition{S(Items.Count)} in the backup: {Added} new, {Matched} already here.",
            o.Conflict == ImportConflict.KeepThisPc
                ? "Games already here keep this PC's data; the backup only fills in what's missing (notes, status, favorites, tags, art)."
                : "Games already here take the backup's launcher data (notes, status, art, controller settings); this PC's install folders stay.",
            "Collections and tags with the same name are combined; nothing here is deleted.",
        };
        if (WantToRead + Bookmarks + SmartCollections + SavedFilters > 0)
            lines.Add($"Also: {Collections} collection{S(Collections)}, {SmartCollections} smart collection{S(SmartCollections)}, {Tags} tag{S(Tags)}, {SavedFilters} saved filter{S(SavedFilters)}, {WantToRead} Want to read, {Bookmarks} bookmark{S(Bookmarks)}, {Profiles} controller profile{S(Profiles)}.");
        int missing = NeedsRelink.Count();
        if (missing > 0) lines.Add($"{missing} local game{S(missing)} point{(missing == 1 ? "s" : "")} to a program this PC doesn't have. Relink {(missing == 1 ? "it" : "them")} now or later (Game settings).");
        lines.Add(o.IncludeSettings ? "Settings: the backup's settings replace this PC's (window size and Steam folder stay)." : "Settings: this PC's settings stay.");
        lines.Add("Game installations and save files are not part of a backup.");
        return lines;
    }

    private static string S(int n) => n == 1 ? "" : "s";
}

public sealed record ImportResult(int Added, int Updated, int Merged, int Relinked, int ArtFiles, string SnapshotFolder);

/// <summary>The backup file is unreadable, from another app or newer than this build. The message says so in plain words.</summary>
public sealed class BackupException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// v1.26 portable library backup (.vnlbackup, a zip): editions, notes, favorites, pins, tags, saved filters, collections and
/// smart rules, Want to read, Play Next, bookmarks, settings, controller profiles, and (optionally) artwork. Game installs and
/// saves are never included.
/// Import is two steps: <see cref="Inspect"/> validates the whole file and explains what would change without writing
/// anything; <see cref="Apply"/> snapshots the destination's files, merges, and restores the snapshot if anything fails.
/// </summary>
public static class PortableBackup
{
    public const string Format = "vnlibrary-backup", Extension = ".vnlbackup";
    public const int Version = 1;
    /// <summary>Zip-bomb guard: more than this, uncompressed, is refused.</summary>
    public const long MaxUncompressed = 4L * 1024 * 1024 * 1024;
    private const int MaxZipEntries = 100_000;

    /// <summary>Settings that describe this PC rather than the user's choices; they never travel.</summary>
    public static readonly string[] MachineSettings = ["windowWidth", "windowHeight", "windowMaximized", "steamPathOverride", "tvUiScale"];

    public sealed record ExportSummary(int Entries, int Profiles, int ArtFiles, long Bytes);

    // ---------------- Export ----------------

    public static ExportSummary Export(LibraryStore store, string destFile, bool includeArtwork, string appVersion)
    {
        PreviewSidecar.FlushAll(); // v1.44 a write-behind save finishes before the data folder is read or replaced
        var paths = store.Paths;
        var entries = store.Load();
        var tmp = destFile + ".tmp";
        int profiles = 0, art = 0;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destFile))!);
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            var lib = JsonSerializer.SerializeToNode(new LibraryDocument { Entries = entries }, JsonFile.Options)!;
            WriteJson(zip, "library.json", lib);
            var settings = JsonFile.ReadNode(paths.SettingsFile) as JsonObject;
            if (settings is not null)
            {
                var merged = (JsonObject)JsonSerializer.SerializeToNode(store.LoadSettings(), JsonFile.Options)!;
                foreach (var k in MachineSettings) merged.Remove(k);
                WriteJson(zip, "settings.json", merged);
            }
            var personal = new JsonObject();
            foreach (var section in PreviewSidecar.PersonalSections) personal[section] = store.RawSection(section);
            WriteJson(zip, "personal.json", personal);
            foreach (var e in entries)
                if (store.HasProfile(e.Id) && JsonFile.ReadNode(store.ProfilePath(e.Id)) is { } prof)
                { WriteJson(zip, $"profiles/{e.Id:N}.json", prof); profiles++; }
            if (includeArtwork && Directory.Exists(paths.ArtDir))
            {
                var keep = entries.Select(e => e.Id.ToString("N")).ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (var f in Directory.EnumerateFiles(paths.ArtDir, "*", SearchOption.AllDirectories))
                {
                    var rel = Path.GetRelativePath(paths.Root, f).Replace('\\', '/');
                    var folder = rel.Split('/').ElementAtOrDefault(1) ?? "";
                    if (!(keep.Contains(folder) || folder.Equals("wishlist", StringComparison.OrdinalIgnoreCase))) continue; // only art of editions in the library, and Want to read covers
                    zip.CreateEntryFromFile(f, rel, CompressionLevel.Fastest);
                    art++;
                }
            }
            var manifest = new JsonObject
            {
                ["format"] = Format, ["version"] = Version, ["app"] = "VN Library", ["appVersion"] = appVersion, ["createdUtc"] = DateTime.UtcNow,
                ["entries"] = entries.Count, ["profiles"] = profiles, ["artFiles"] = art, ["includesArtwork"] = includeArtwork,
            };
            WriteJson(zip, "manifest.json", manifest);
        }
        File.Move(tmp, destFile, overwrite: true);
        long bytes = new FileInfo(destFile).Length;
        Log.Info($"Backup exported: {entries.Count} editions, {profiles} controller profiles, {art} art files, {bytes / 1024} KB → {destFile}");
        return new ExportSummary(entries.Count, profiles, art, bytes);
    }

    private static void WriteJson(ZipArchive zip, string name, JsonNode node)
    {
        var e = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var s = e.Open();
        using var w = new Utf8JsonWriter(s, new JsonWriterOptions { Indented = true });
        node.WriteTo(w);
    }

    // ---------------- Reading and validating ----------------

    private sealed class Backup
    {
        public JsonObject Manifest = new();
        public List<LibraryEntry> Entries = new();
        public JsonObject? Settings;
        public JsonObject Personal = new();
        public Dictionary<Guid, JsonNode> Profiles = new();
        public List<string> Art = new();
    }

    private static Backup Read(string file)
    {
        if (!File.Exists(file)) throw new BackupException("The backup file isn't there anymore.");
        ZipArchive zip;
        try { zip = ZipFile.OpenRead(file); }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        { throw new BackupException("This file isn't a VN Library backup (it can't be opened as one).", ex); }
        using (zip)
        {
            if (zip.Entries.Count > MaxZipEntries || zip.Entries.Sum(z => z.Length) > MaxUncompressed)
                throw new BackupException("This backup is far larger than a VN Library backup can be, so it was not opened.");
            var b = new Backup();
            JsonNode Node(string name, bool required)
            {
                var z = zip.GetEntry(name);
                if (z is null) return required ? throw new BackupException($"The backup is incomplete ({name} is missing).") : null!;
                try { using var s = z.Open(); return JsonNode.Parse(s) ?? throw new JsonException("empty"); }
                catch (Exception ex) when (ex is JsonException or InvalidDataException or IOException)
                { throw new BackupException($"The backup is damaged ({name} can't be read).", ex); }
            }
            b.Manifest = Node("manifest.json", true) as JsonObject ?? throw new BackupException("The backup is damaged (manifest).");
            if ((string?)b.Manifest["format"] != Format) throw new BackupException("This file isn't a VN Library backup.");
            int v = b.Manifest["version"] is JsonValue vv && vv.TryGetValue(out int vi) ? vi : 0;
            if (v < 1) throw new BackupException("The backup is damaged (unknown version).");
            if (v > Version) throw new BackupException("This backup was made by a newer VN Library. Update VN Library on this PC, then import it.");
            var lib = Node("library.json", true);
            try { b.Entries = lib.Deserialize<LibraryDocument>(JsonFile.Options)?.Entries.Where(e => e is not null).ToList() ?? new(); }
            catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException)
            { throw new BackupException("The backup is damaged (its game list can't be read).", ex); }
            if (b.Entries.Any(e => e.Id == Guid.Empty)) throw new BackupException("The backup is damaged (a game has no id).");
            if (b.Entries.GroupBy(e => e.Id).Any(g => g.Count() > 1)) throw new BackupException("The backup is damaged (two games share an id).");
            b.Settings = zip.GetEntry("settings.json") is null ? null : Node("settings.json", false) as JsonObject;
            b.Personal = zip.GetEntry("personal.json") is null ? new JsonObject() : Node("personal.json", false) as JsonObject ?? new JsonObject();
            foreach (var z in zip.Entries)
            {
                var name = z.FullName.Replace('\\', '/');
                if (name.EndsWith('/')) continue;
                if (name.Contains("..") || Path.IsPathRooted(name)) throw new BackupException("The backup contains an unsafe file path, so it was not opened.");
                if (name.StartsWith("profiles/", StringComparison.Ordinal) && Guid.TryParseExact(Path.GetFileNameWithoutExtension(name), "N", out var pid))
                    b.Profiles[pid] = Node(name, false);
                else if (name.StartsWith("art/", StringComparison.Ordinal)) b.Art.Add(name);
            }
            return b;
        }
    }

    /// <summary>Validates the backup and explains what importing it would do. Never writes anything.</summary>
    public static ImportPreview Inspect(string file, AppPaths dest, ImportOptions? options = null) => Inspect(file, new LibraryStore(dest).Load(), options);

    /// <param name="here">The destination's editions (the running app passes its own, so no second store reads its folder).</param>
    public static ImportPreview Inspect(string file, IReadOnlyList<LibraryEntry> here, ImportOptions? options = null)
    {
        options ??= new ImportOptions();
        var b = Read(file);
        var items = Plan(b.Entries, here.ToList(), options);
        int Count(string section) => (b.Personal[section]?["items"] as JsonArray)?.Count ?? 0;
        return new ImportPreview
        {
            File = file,
            CreatedUtc = b.Manifest["createdUtc"] is JsonValue c && c.TryGetValue(out DateTime cd) ? cd : default,
            AppVersion = (string?)b.Manifest["appVersion"] ?? "",
            ArtFiles = b.Art.Count, Items = items, HasSettings = b.Settings is not null, Profiles = b.Profiles.Count,
            Collections = Count(PreviewSidecar.CollectionsSection), SmartCollections = Count(PreviewSidecar.SmartCollectionsSection), Tags = Count(PreviewSidecar.TagsSection),
            SavedFilters = Count(PreviewSidecar.SavedFiltersSection), WantToRead = Count(PreviewSidecar.WantToReadSection), Bookmarks = Count(PreviewSidecar.BookmarksSection),
            PlayNext = Count(PreviewSidecar.PlayNextSection),
        };
    }

    private static string NormPath(string? p)
    {
        if (string.IsNullOrWhiteSpace(p)) return "";
        try { return Path.GetFullPath(p.Trim()).TrimEnd('\\', '/').ToLowerInvariant(); } catch { return p.Trim().ToLowerInvariant(); }
    }

    /// <summary>Which edition here each backup edition becomes (same id, else same Steam game, same program, or same VNDB edition).</summary>
    private static List<ImportItem> Plan(List<LibraryEntry> backup, List<LibraryEntry> here, ImportOptions o)
    {
        var taken = new HashSet<Guid>();
        var list = new List<ImportItem>();
        foreach (var e in backup)
        {
            LibraryEntry? d = here.FirstOrDefault(x => x.Id == e.Id);
            var action = ImportAction.Update;
            string reason = "same edition";
            if (d is null || taken.Contains(d.Id))
            {
                action = ImportAction.Merge;
                d = e.Source == EntrySource.Steam && e.SteamAppId is int app
                    ? here.FirstOrDefault(x => x.Source == EntrySource.Steam && x.SteamAppId == app && !taken.Contains(x.Id)) : null;
                if (d is not null) reason = $"same Steam game ({e.SteamAppId})";
                if (d is null && e.Source == EntrySource.Local && NormPath(e.ExePath) is { Length: > 0 } exe)
                { d = here.FirstOrDefault(x => x.Source == EntrySource.Local && NormPath(x.ExePath) == exe && !taken.Contains(x.Id)); if (d is not null) reason = "same program"; }
                if (d is null && !string.IsNullOrWhiteSpace(e.VndbId))
                {
                    d = here.FirstOrDefault(x => x.Source == e.Source && string.Equals(x.VndbId, e.VndbId, StringComparison.OrdinalIgnoreCase)
                        && string.Equals((x.Edition ?? "").Trim(), (e.Edition ?? "").Trim(), StringComparison.OrdinalIgnoreCase) && !taken.Contains(x.Id));
                    if (d is not null) reason = $"same VNDB edition ({e.VndbId})";
                }
                if (d is null) { action = ImportAction.Add; reason = "new"; }
            }
            var target = d?.Id ?? (here.Any(x => x.Id == e.Id) ? Guid.NewGuid() : e.Id);
            taken.Add(target);
            string? missing = null, exeName = null;
            if (e.Source == EntrySource.Local)
            {
                string? exe = o.Relink.TryGetValue(e.Id, out var r) ? r
                    : d is not null && (o.Conflict == ImportConflict.KeepThisPc || File.Exists(d.ExePath ?? "")) ? d.ExePath : e.ExePath;
                exeName = Path.GetFileName(e.ExePath ?? exe ?? "");
                if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe)) missing = exe ?? "";
            }
            list.Add(new ImportItem(e.Id, target, e.Title, e.Edition, e.Source, action, reason, missing, exeName));
        }
        return list;
    }

    // ---------------- Apply ----------------

    /// <summary>
    /// Imports into <paramref name="dest"/> (VN Library must not be using that folder, or must reload afterwards). The current
    /// files are copied to backups\pre-import-… first; if anything fails they're put back, so the destination is never half done.
    /// </summary>
    public static ImportResult Apply(string file, AppPaths dest, ImportOptions options, CancellationToken cancel = default)
    {
        PreviewSidecar.FlushAll(); // v1.44 a write-behind save finishes before the data folder is read or replaced
        var b = Read(file); // validates again: the file may have changed since the preview
        cancel.ThrowIfCancellationRequested();
        var snapshot = Path.Combine(dest.Root, "backups", $"pre-import-{DateTime.Now:yyyyMMdd-HHmmss}");
        var written = new List<string>(); // files that didn't exist before (removed again on failure)
        Snapshot(dest, snapshot);
        try
        {
            var result = ApplyCore(b, file, dest, options, written, cancel);
            Log.Info($"Backup imported from {file}: {result.Added} added, {result.Updated} updated, {result.Merged} merged, {result.Relinked} relinked, {result.ArtFiles} art files; snapshot {snapshot}");
            return result with { SnapshotFolder = snapshot };
        }
        catch (Exception ex)
        {
            Log.Error("Import failed; restoring the snapshot", ex);
            Restore(dest, snapshot, written);
            if (ex is OperationCanceledException) throw;
            throw ex as BackupException ?? new BackupException("The import couldn't be completed, so nothing was changed. Details are in the log.", ex);
        }
    }

    private static readonly string[] SnapshotFiles = ["library.json", "settings.json", PreviewSidecar.FileName];

    private static void Snapshot(AppPaths dest, string folder)
    {
        Directory.CreateDirectory(folder);
        foreach (var f in SnapshotFiles)
        {
            var src = Path.Combine(dest.Root, f);
            if (File.Exists(src)) File.Copy(src, Path.Combine(folder, f), true);
        }
        var prof = Path.Combine(folder, "profiles");
        Directory.CreateDirectory(prof);
        if (Directory.Exists(dest.ProfilesDir))
            foreach (var f in Directory.EnumerateFiles(dest.ProfilesDir, "*.json")) File.Copy(f, Path.Combine(prof, Path.GetFileName(f)), true);
        File.WriteAllText(Path.Combine(folder, "README.txt"), "VN Library made this copy of its data just before an import. To undo the import by hand, close VN Library and copy these files back.\n");
    }

    private static void Restore(AppPaths dest, string folder, List<string> written)
    {
        foreach (var w in written) { try { if (File.Exists(w)) File.Delete(w); } catch { } }
        foreach (var f in SnapshotFiles)
        {
            var src = Path.Combine(folder, f); var to = Path.Combine(dest.Root, f);
            try { if (File.Exists(src)) File.Copy(src, to, true); else if (File.Exists(to)) File.Delete(to); } catch (Exception ex) { Log.Error($"Restore of {f} failed", ex); }
        }
        var prof = Path.Combine(folder, "profiles");
        if (Directory.Exists(prof))
            foreach (var f in Directory.EnumerateFiles(prof, "*.json"))
                try { File.Copy(f, Path.Combine(dest.ProfilesDir, Path.GetFileName(f)), true); } catch (Exception ex) { Log.Error("Restore of a profile failed", ex); }
    }

    private static ImportResult ApplyCore(Backup b, string file, AppPaths dest, ImportOptions o, List<string> written, CancellationToken cancel)
    {
        var store = new LibraryStore(dest);
        var here = store.Load();
        var plan = Plan(b.Entries, here, o);
        var map = plan.ToDictionary(i => i.BackupId, i => i.TargetId);
        bool prefer = o.Conflict == ImportConflict.PreferBackup;
        int added = 0, updated = 0, merged = 0, relinked = 0;
        var result = here.ToDictionary(e => e.Id);
        var order = here.Select(e => e.Id).ToList();

        foreach (var item in plan)
        {
            cancel.ThrowIfCancellationRequested();
            var src = b.Entries.First(e => e.Id == item.BackupId).Clone();
            src.Id = item.TargetId;
            RetargetArt(src, item.BackupId, item.TargetId);
            LibraryEntry e;
            if (item.Action == ImportAction.Add)
            {
                e = src; added++; order.Add(e.Id);
            }
            else
            {
                var d = result[item.TargetId];
                e = prefer ? TakeBackup(d, src) : FillMissing(d, src);
                if (item.Action == ImportAction.Update) updated++; else merged++;
            }
            if (o.Relink.TryGetValue(item.BackupId, out var exe) && File.Exists(exe))
            {
                var oldDir = Path.GetDirectoryName(e.ExePath ?? "");
                e.ExePath = exe;
                if (string.IsNullOrWhiteSpace(e.WorkingDirectory) || NormPath(e.WorkingDirectory) == NormPath(oldDir) || !Directory.Exists(e.WorkingDirectory)) e.WorkingDirectory = null;
                relinked++;
            }
            result[e.Id] = e;
        }

        // Artwork: copy what the backup has (never overwriting a file here), then drop art paths that point nowhere.
        int artFiles = 0;
        if (o.IncludeArtwork && b.Art.Count > 0)
        {
            using var zip = ZipFile.OpenRead(file);
            foreach (var name in b.Art)
            {
                cancel.ThrowIfCancellationRequested();
                var parts = name.Split('/');
                if (parts.Length >= 3 && Guid.TryParseExact(parts[1], "N", out var owner) && map.TryGetValue(owner, out var target)) parts[1] = target.ToString("N");
                var to = Path.Combine(dest.Root, Path.Combine(parts));
                if (!Path.GetFullPath(to).StartsWith(Path.GetFullPath(dest.ArtDir), StringComparison.OrdinalIgnoreCase)) continue;
                if (File.Exists(to)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                zip.GetEntry(name)!.ExtractToFile(to);
                written.Add(to);
                artFiles++;
            }
        }
        foreach (var e in result.Values)
        {
            if (e.CoverFile is { } c && !File.Exists(dest.ResolveArt(c)!)) e.CoverFile = null;
            if (e.BannerFile is { } bn && !File.Exists(dest.ResolveArt(bn)!)) { e.BannerFile = null; e.BannerOrigin = null; e.BannerFraming = null; }
            if (e.BackgroundFile is { } bg && !File.Exists(dest.ResolveArt(bg)!)) { e.BackgroundFile = null; e.BackgroundFraming = null; }
        }

        // Controller profiles of imported editions.
        foreach (var item in plan)
        {
            if (!b.Profiles.TryGetValue(item.BackupId, out var prof)) continue;
            var path = store.ProfilePath(item.TargetId);
            bool exists = File.Exists(path);
            if (exists && !prefer) continue;
            if (!exists) written.Add(path);
            JsonFile.WriteNode(path, prof.DeepClone());
        }

        cancel.ThrowIfCancellationRequested();
        store.Save(order.Select(id => result[id]));
        MergeSections(store, b.Personal, map, prefer);
        if (o.IncludeSettings && b.Settings is not null)
        {
            var mine = (JsonObject)JsonSerializer.SerializeToNode(store.LoadSettings(), JsonFile.Options)!;
            foreach (var (k, v) in b.Settings) if (!MachineSettings.Contains(k)) mine[k] = v?.DeepClone();
            var s = mine.Deserialize<AppSettings>(JsonFile.Options) ?? new AppSettings();
            store.SaveSettings(s);
        }
        return new ImportResult(added, updated, merged, relinked, artFiles, "");
    }

    /// <summary>Art paths are stored as art\&lt;edition id&gt;\…; an edition that gets this PC's id points at that folder.</summary>
    private static void RetargetArt(LibraryEntry e, Guid from, Guid to)
    {
        if (from == to) return;
        string f = from.ToString("N"), t = to.ToString("N");
        string? R(string? p) => p is null ? null : p.Replace(f, t, StringComparison.OrdinalIgnoreCase);
        e.CoverFile = R(e.CoverFile); e.BannerFile = R(e.BannerFile); e.BackgroundFile = R(e.BackgroundFile);
    }

    /// <summary>This PC wins; the backup fills what's missing.</summary>
    private static LibraryEntry FillMissing(LibraryEntry here, LibraryEntry backup)
    {
        var e = here.Clone();
        e.Favorite |= backup.Favorite;
        e.Pinned |= backup.Pinned;
        e.ReadingStatus ??= backup.ReadingStatus;
        if (string.IsNullOrWhiteSpace(e.ReadingNote)) e.ReadingNote = backup.ReadingNote;
        if (string.IsNullOrWhiteSpace(e.Description)) e.Description = backup.Description;
        if (backup.Aliases is { Count: > 0 } a) e.Aliases = (e.Aliases ?? new()).Concat(a).Distinct(StringComparer.CurrentCultureIgnoreCase).ToList();
        if (string.IsNullOrWhiteSpace(e.VndbId) && !string.IsNullOrWhiteSpace(backup.VndbId)) { e.VndbId = backup.VndbId; e.VndbReleaseId = backup.VndbReleaseId; e.Vndb = backup.Vndb; e.VndbExtra = backup.VndbExtra; }
        e.LanguageOverride ??= backup.LanguageOverride?.ToList();
        e.LanguageNote ??= backup.LanguageNote;
        e.CoverFile ??= backup.CoverFile;
        if (e.BannerFile is null && backup.BannerFile is not null) { e.BannerFile = backup.BannerFile; e.BannerOrigin = backup.BannerOrigin; e.BannerFraming = backup.BannerFraming; }
        if (e.BackgroundFile is null && backup.BackgroundFile is not null) { e.BackgroundFile = backup.BackgroundFile; e.BackgroundFraming = backup.BackgroundFraming; }
        Times(e, here, backup);
        return e;
    }

    /// <summary>The backup wins, but this PC's install folders (and a program that exists here) are kept.</summary>
    private static LibraryEntry TakeBackup(LibraryEntry here, LibraryEntry backup)
    {
        var e = backup.Clone();
        e.Id = here.Id;
        e.SteamInstallDir = here.SteamInstallDir ?? backup.SteamInstallDir;
        e.SteamLibraryPath = here.SteamLibraryPath ?? backup.SteamLibraryPath;
        if (here.Source == EntrySource.Local && File.Exists(here.ExePath ?? "") && !File.Exists(backup.ExePath ?? ""))
        { e.ExePath = here.ExePath; e.WorkingDirectory = here.WorkingDirectory; e.Arguments ??= here.Arguments; }
        Times(e, here, backup);
        return e;
    }

    /// <summary>Play time and history never go backwards: the larger total, the later last launch, the earlier date added.</summary>
    private static void Times(LibraryEntry e, LibraryEntry a, LibraryEntry b)
    {
        e.PlayTimeSeconds = a.PlayTimeSeconds is null && b.PlayTimeSeconds is null ? null : Math.Max(a.PlayTimeSeconds ?? 0, b.PlayTimeSeconds ?? 0);
        var last = a.LastPlayedUtc > b.LastPlayedUtc || b.LastPlayedUtc is null ? a : b;
        e.LastPlayedUtc = last.LastPlayedUtc; e.LastSessionSeconds = last.LastSessionSeconds;
        e.AddedUtc = a.AddedUtc < b.AddedUtc ? a.AddedUtc : b.AddedUtc;
    }

    private static Guid Map(IReadOnlyDictionary<Guid, Guid> map, Guid id) => map.TryGetValue(id, out var t) ? t : id;

    /// <summary>Collections, tags, rules, Want to read, Play Next and bookmarks: combined, never deleted; ids follow the edition map.</summary>
    private static void MergeSections(LibraryStore store, JsonObject personal, IReadOnlyDictionary<Guid, Guid> map, bool prefer)
    {
        var live = store.Load().Select(e => e.Id).ToHashSet();

        // Collections: by id, else by name.
        var (cols, active) = store.LoadCollections();
        var fake = new PreviewSidecar(Path.Combine(Path.GetTempPath(), "vnl-import-" + Guid.NewGuid().ToString("N")));
        fake.SetRaw(PreviewSidecar.CollectionsSection, personal[PreviewSidecar.CollectionsSection]);
        foreach (var c in fake.ReadCollections().Items)
        {
            var entries = c.Entries.Select(id => Map(map, id)).Where(live.Contains).ToList();
            var existing = cols.FirstOrDefault(x => x.Id == c.Id) ?? cols.FirstOrDefault(x => string.Equals(x.Name, c.Name, StringComparison.CurrentCultureIgnoreCase));
            if (existing is null) cols.Add(new LibraryCollection { Id = cols.Any(x => x.Id == c.Id) ? Guid.NewGuid() : c.Id, Name = c.Name, Entries = entries, CreatedUtc = c.CreatedUtc });
            else foreach (var id in entries) if (!existing.Entries.Contains(id)) existing.Entries.Add(id);
        }
        store.SaveCollections(cols, active);

        // Tags: by name; the backup's tag ids are mapped to this PC's.
        var tags = store.LoadTags();
        var tagMap = new Dictionary<Guid, Guid>();
        foreach (var t in PersonalJson.Tags(personal[PreviewSidecar.TagsSection]?["items"]))
        {
            var name = TagSet.CleanName(t.Name);
            if (name.Length == 0) continue;
            var entries = t.Entries.Select(id => Map(map, id)).Where(live.Contains).ToList();
            var existing = tags.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.CurrentCultureIgnoreCase));
            if (existing is null)
            {
                var id = tags.Any(x => x.Id == t.Id) ? Guid.NewGuid() : t.Id;
                tags.Add(new PersonalTag { Id = id, Name = name, Entries = entries, CreatedUtc = t.CreatedUtc });
                tagMap[t.Id] = id;
            }
            else
            {
                foreach (var id in entries) if (!existing.Entries.Contains(id)) existing.Entries.Add(id);
                tagMap[t.Id] = existing.Id;
            }
        }
        store.SaveTags(tags);

        LibraryFilter Remap(LibraryFilter f) => f.Tags is { Count: > 0 } ts ? f with { Tags = ts.Select(id => tagMap.TryGetValue(id, out var m) ? m : id).ToHashSet() } : f;
        foreach (var section in new[] { PreviewSidecar.SavedFiltersSection, PreviewSidecar.SmartCollectionsSection })
        {
            var mine = store.LoadNamed(section);
            foreach (var f in PersonalJson.Named(personal[section]?["items"]))
            {
                var rule = Remap(f.Filter);
                var existing = mine.FirstOrDefault(x => x.Id == f.Id);
                if (existing is not null) { if (prefer) { existing.Filter = rule; existing.Name = f.Name; } continue; }
                var set = new NamedFilterSet("x", mine);
                mine.Add(new NamedFilter { Id = f.Id, Name = set.UniqueName(f.Name), Filter = rule, CreatedUtc = f.CreatedUtc });
            }
            store.SaveNamed(section, mine);
        }

        // Want to read: by VNDB work id.
        fake.SetRaw(PreviewSidecar.WantToReadSection, personal[PreviewSidecar.WantToReadSection]);
        var want = store.LoadWantToRead();
        foreach (var w in fake.ReadWantToRead())
        {
            var linked = w.LinkedEntries.Select(id => Map(map, id)).Where(live.Contains).ToList();
            var unlinked = w.UnlinkedEntries.Select(id => Map(map, id)).Where(live.Contains).ToList(); // v1.39
            int at = want.FindIndex(x => string.Equals(x.VnId, w.VnId, StringComparison.OrdinalIgnoreCase));
            if (at < 0) want.Add(w with { LinkedEntries = linked, UnlinkedEntries = unlinked });
            else if (prefer) want[at] = w with { LinkedEntries = linked.Union(want[at].LinkedEntries).ToList(), UnlinkedEntries = unlinked.Union(want[at].UnlinkedEntries).Except(linked).ToList() };
        }
        store.SaveWantToRead(want);

        // Play Next: the backup's queue items that aren't queued here, after this PC's.
        fake.SetRaw(PreviewSidecar.PlayNextSection, personal[PreviewSidecar.PlayNextSection]);
        var queue = store.LoadPlayNext();
        foreach (var q in fake.ReadPlayNext())
        {
            var id = Map(map, q.Id);
            if (live.Contains(id) && !queue.Any(x => x.Id == id)) queue.Add(q with { Id = id });
        }
        store.SavePlayNext(queue);

        // Bookmarks: by id.
        var marks = store.LoadBookmarks();
        foreach (var bm in BookmarkSet.FromJson(personal[PreviewSidecar.BookmarksSection]?["items"]))
        {
            var entry = Map(map, bm.EntryId);
            if (!live.Contains(entry)) continue;
            int at = marks.FindIndex(x => x.Id == bm.Id);
            if (at < 0) marks.Add(bm with { EntryId = entry });
            else if (prefer) marks[at] = bm with { EntryId = entry };
        }
        store.SaveBookmarks(marks);
    }

    // ---------------- Pending import (applied at the next start, before anything is loaded) ----------------

    public static string PendingFolder(AppPaths p) => Path.Combine(p.Root, "import-pending");

    /// <summary>Copies the backup and the chosen options next to the data, to be applied by <see cref="ApplyPending"/> on restart.</summary>
    public static void Stage(string file, AppPaths dest, ImportOptions o)
    {
        PreviewSidecar.FlushAll(); // v1.44 a write-behind save finishes before the data folder is read or replaced
        var dir = PendingFolder(dest);
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        Directory.CreateDirectory(dir);
        File.Copy(file, Path.Combine(dir, "backup" + Extension));
        var opt = new JsonObject
        {
            ["conflict"] = o.Conflict.ToString(), ["includeSettings"] = o.IncludeSettings, ["includeArtwork"] = o.IncludeArtwork,
            ["relink"] = new JsonObject(o.Relink.Select(kv => KeyValuePair.Create(kv.Key.ToString(), (JsonNode?)JsonValue.Create(kv.Value)))),
            ["source"] = file,
        };
        File.WriteAllText(Path.Combine(dir, "options.json"), opt.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    /// <summary>Applies a staged import, if any. Returns null when nothing was pending; the outcome otherwise (also on failure).</summary>
    public static (ImportResult? Result, string? Error, string Source)? ApplyPending(AppPaths dest)
    {
        var dir = PendingFolder(dest);
        var file = Path.Combine(dir, "backup" + Extension);
        if (!File.Exists(file)) return null;
        string source = file;
        try
        {
            var opt = JsonNode.Parse(File.ReadAllText(Path.Combine(dir, "options.json"))) as JsonObject ?? new JsonObject();
            source = (string?)opt["source"] ?? file;
            var relink = new Dictionary<Guid, string>();
            if (opt["relink"] is JsonObject r)
                foreach (var (k, v) in r) if (Guid.TryParse(k, out var g) && v is JsonValue jv && jv.TryGetValue(out string? path) && path is not null) relink[g] = path;
            var o = new ImportOptions
            {
                Conflict = Enum.TryParse<ImportConflict>((string?)opt["conflict"], out var c) ? c : ImportConflict.KeepThisPc,
                IncludeSettings = opt["includeSettings"] is JsonValue s && s.TryGetValue(out bool sb) && sb,
                IncludeArtwork = opt["includeArtwork"] is not JsonValue a || !a.TryGetValue(out bool ab) || ab,
                Relink = relink,
            };
            var res = Apply(file, dest, o);
            return (res, null, source);
        }
        catch (Exception ex)
        {
            Log.Error("Pending import failed", ex);
            return (null, ex.Message, source);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (Exception ex) { Log.Warn($"Couldn't remove {dir}: {ex.Message}"); }
        }
    }
}

/// <summary>v1.26 relinking local editions whose program lives elsewhere on this PC.</summary>
public static class Relink
{
    /// <summary>
    /// Looks under <paramref name="folder"/> (a few levels deep) for each missing program by file name; when several match, the one
    /// whose parent folders look most like the old path wins. Returns backup edition id → program found.
    /// </summary>
    public static Dictionary<Guid, string> FindInFolder(string folder, IEnumerable<ImportItem> missing, int maxDepth = 4)
    {
        var want = missing.Where(m => !string.IsNullOrWhiteSpace(m.ExeName)).ToList();
        var found = new Dictionary<Guid, string>();
        if (want.Count == 0 || !Directory.Exists(folder)) return found;
        var names = want.Select(w => w.ExeName!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var hits = new List<string>();
        void Walk(string dir, int depth)
        {
            try
            {
                foreach (var f in Directory.EnumerateFiles(dir, "*.exe")) if (names.Contains(Path.GetFileName(f))) hits.Add(f);
                if (depth >= maxDepth) return;
                foreach (var d in Directory.EnumerateDirectories(dir)) Walk(d, depth + 1);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { }
        }
        Walk(folder, 0);
        foreach (var w in want)
        {
            var candidates = hits.Where(h => string.Equals(Path.GetFileName(h), w.ExeName, StringComparison.OrdinalIgnoreCase)).ToList();
            if (candidates.Count == 0) continue;
            var oldParts = (w.MissingExe ?? "").Split('\\', '/').Reverse().Skip(1).ToList();
            found[w.BackupId] = candidates.OrderByDescending(c => c.Split('\\', '/').Reverse().Skip(1).Zip(oldParts).TakeWhile(p => string.Equals(p.First, p.Second, StringComparison.OrdinalIgnoreCase)).Count()).First();
        }
        return found;
    }
}
