using System.Text.Json;
using System.Text.Json.Nodes;
using VNLibrary.Core.Models;
using VNLibrary.Core.Storage;

namespace VNLibrary.Core.Games;

/// <summary>v1.45 everything Game Shelf saves, in its own file (games.json) so VN Library's files and older launchers never see a game.</summary>
public sealed class GameShelfDocument
{
    public int Version { get; set; } = 1;
    public List<LibraryEntry> Entries { get; set; } = new();
    public List<GameEntryMeta> Meta { get; set; } = new();
    public List<GameWantItem> Want { get; set; } = new();
    public List<PlayNextItem> PlayNext { get; set; } = new();
    public List<LibraryCollection> Collections { get; set; } = new();
    public Guid? ActiveCollection { get; set; }
    public List<Guid> PinnedCollections { get; set; } = new();
    /// <summary>Recent catalog searches (Discover), newest first.</summary>
    public List<string> RecentSearches { get; set; } = new();
}

/// <summary>
/// v1.45 Game Shelf storage: <c>games.json</c> in the profile folder, catalog metadata and pictures under <c>cache\games\&lt;id&gt;</c>,
/// art copied for library games under <c>art\</c> like VN Library's. Saves are atomic with a backup (<see cref="JsonFile"/>).
/// </summary>
public sealed class GameShelfStore
{
    public const string FileName = "games.json";
    private readonly object _lock = new();
    public AppPaths Paths { get; }
    public string FilePath => Path.Combine(Paths.Root, FileName);
    public string CacheRoot => Path.Combine(Paths.Root, "cache", "games");

    public GameShelfStore(AppPaths paths) { Paths = paths; }

    public GameShelfDocument Load()
    {
        lock (_lock)
        {
            GameShelfDocument? doc = null;
            try { doc = JsonFile.Read<GameShelfDocument>(FilePath); }
            catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException) { Log.Error("Could not read games.json", ex); }
            doc ??= new GameShelfDocument();
            doc.Entries = doc.Entries.Where(e => e is not null).GroupBy(e => e.Id).Select(g => g.First()).ToList();
            foreach (var e in doc.Entries) if (e.ImportedTitle is null && !string.IsNullOrWhiteSpace(e.Title)) e.ImportedTitle = e.Title;
            doc.Want = doc.Want.Where(w => GameIds.IsValid(w.Id)).GroupBy(w => GameIds.Normalize(w.Id)).Select(g => { var w = g.First(); w.Id = g.Key!; return w; }).ToList();
            doc.Meta = doc.Meta.GroupBy(m => m.EntryId).Select(g => g.Last()).ToList();
            return doc;
        }
    }

    public void Save(GameShelfDocument doc)
    {
        lock (_lock)
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(doc, JsonFile.Options);
            JsonFile.WriteBytes(FilePath, bytes);
        }
    }

    // ---------- catalog cache ----------

    public string CacheDir(string id) => Path.Combine(CacheRoot, GameIds.Folder(id));

    public GameInfo? ReadInfo(string id)
    {
        var f = Path.Combine(CacheDir(id), "info.json");
        if (!File.Exists(f)) return null;
        try { return JsonFile.Read<GameInfo>(f); }
        catch (Exception ex) when (ex is JsonException or IOException) { Log.Warn($"Game cache: {f} unreadable ({ex.Message})"); return null; }
    }

    /// <summary>v1.49 the cached series of a game (cache\games\&lt;id&gt;\series.json), or null.</summary>
    public GameSeries? ReadSeries(string id) => GameSeriesRules.Read(Path.Combine(CacheDir(id), "series.json"));

    public void WriteSeries(GameSeries s)
    {
        var dir = CacheDir(s.Id);
        Directory.CreateDirectory(dir);
        JsonFile.Write(Path.Combine(dir, "series.json"), s);
    }

    public void WriteInfo(GameInfo info)
    {
        var dir = CacheDir(info.Id);
        Directory.CreateDirectory(dir);
        JsonFile.Write(Path.Combine(dir, "info.json"), info);
    }

    /// <summary>A manual game's own record (no catalog): kept in the same place so Details read one way.</summary>
    public GameInfo ManualInfo(string id, string title, int? year, string? description) =>
        new() { Id = id, Title = title, Year = year, Description = description, Kind = "Added by you", OnPc = true };
}

/// <summary>v1.45 pure Game Shelf rules (tested): linking, duplicates, statistics.</summary>
public static class GameShelfRules
{
    /// <summary>The library entry a Want item already is: its link, else an entry matched to the same catalog id (v1.47: or one of
    /// the entry's other ids, or the same title and year).</summary>
    public static Guid? EntryFor(GameWantItem w, IEnumerable<LibraryEntry> entries, IEnumerable<GameEntryMeta> meta)
    {
        var ids = entries.Select(e => e.Id).ToHashSet();
        if (w.EntryId is Guid g && ids.Contains(g)) return g;
        return LibraryGameFor(w.Id, [], w.Title, w.Year, meta.Where(m => ids.Contains(m.EntryId)))?.EntryId;
    }

    /// <summary>
    /// v1.47 one game under two catalog ids: the same title (edition left out) and the same known year. Without both years: never,
    /// so Silent Hill 2 (2001) and Silent Hill 2 (2024), the remake, stay two games.
    /// </summary>
    public static bool SameGame(string? t1, int? y1, string? t2, int? y2) =>
        y1 is int a && y2 is int b && a == b && !string.IsNullOrWhiteSpace(t1) && !string.IsNullOrWhiteSpace(t2)
        && GameTitles.Normalize(GameTitles.SplitEdition(t1).Base) == GameTitles.Normalize(GameTitles.SplitEdition(t2).Base);

    /// <summary>v1.47 the matched library game this catalog game is: by id (its own or any other id either side knows), else by
    /// catalog title and year.</summary>
    public static GameEntryMeta? LibraryGameFor(string? id, IEnumerable<string> also, string? title, int? year, IEnumerable<GameEntryMeta> meta)
    {
        var ids = also.Prepend(id ?? "").Select(GameIds.Normalize).OfType<string>().ToHashSet();
        var list = meta.Where(m => m.CatalogId is not null).ToList();
        return list.FirstOrDefault(m => m.AllIds().Any(ids.Contains))
            ?? list.FirstOrDefault(m => SameGame(title, year, m.CatalogTitle, m.Year));
    }

    /// <summary>v1.47 the Want to play item this catalog game already is (by id, else by title and year).</summary>
    public static GameWantItem? WantFor(string? id, IEnumerable<string> also, string? title, int? year, IEnumerable<GameWantItem> want)
    {
        var ids = also.Prepend(id ?? "").Select(GameIds.Normalize).OfType<string>().ToHashSet();
        var list = want.ToList();
        return list.FirstOrDefault(w => ids.Contains(w.Id)) ?? list.FirstOrDefault(w => SameGame(title, year, w.Title, w.Year));
    }

    /// <summary>Saving a game twice keeps one item (the first save's date); a link set later is kept.</summary>
    public static bool AddWant(List<GameWantItem> list, GameWantItem item)
    {
        var id = GameIds.Normalize(item.Id) ?? throw new ArgumentException("bad game id", nameof(item));
        item.Id = id;
        if (list.Any(w => w.Id == id)) return false;
        list.Insert(0, item);
        return true;
    }

    /// <summary>The same executable is already a library game (one entry per file).</summary>
    public static LibraryEntry? SameExecutable(IEnumerable<LibraryEntry> entries, string? exe) =>
        string.IsNullOrWhiteSpace(exe) ? null
        : entries.FirstOrDefault(e => e.Source == EntrySource.Local && string.Equals(Path.GetFullPath(e.ExePath ?? "."), Path.GetFullPath(exe), StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Applies catalog metadata to a library game. Only title (unless the user renamed it), description (unless typed by the user),
    /// cover (unless chosen by the user) and year change. Executable, arguments, working directory, edition, play time stay.
    /// </summary>
    public static void ApplyMatch(LibraryEntry e, GameEntryMeta m, GameInfo info, string? coverFile, bool keepTitle)
    {
        // v1.47 the earlier match stays known (a phone save under the old id is still this game), with the catalog's store ids
        var id = GameIds.Normalize(info.Id);
        m.AlsoIds = m.AllIds().Concat(info.AlsoIds.Select(GameIds.Normalize).OfType<string>()).Where(x => x != id).Distinct().Take(20).ToList();
        m.CatalogTitle = info.Title;
        m.CatalogId = id;
        m.MatchedUtc = DateTime.UtcNow;
        m.Year = info.Year ?? m.Year;
        if (!keepTitle && !m.TitleManual && !string.IsNullOrWhiteSpace(info.Title)) e.Title = info.Title;
        if (!m.DescriptionManual) e.Description = info.Description ?? "";
        if (!m.CoverManual && coverFile is not null) e.CoverFile = coverFile;
    }

    /// <summary>
    /// v1.47 everything a match, rematch or refresh must leave as it is: launch settings (executable, arguments, working directory,
    /// tracked executable, Steam app), controller settings, play history and the user's own artwork (banner, background, and the cover
    /// when it was chosen by hand). Compared before and after; a difference refuses the match.
    /// </summary>
    public static string Kept(LibraryEntry e, GameEntryMeta m) => string.Join("\u001f",
        e.Source, e.ExePath, e.Arguments, e.WorkingDirectory, e.TrackedExeOverride, e.SteamAppId, e.SteamInstallDir,
        e.SteamControllerMode, e.SteamInputDisabledConfirmed, e.RemapperEnabled, e.CaptureWithVnLibrary,
        e.LastPlayedUtc?.Ticks, e.PlayTimeSeconds, e.LastSessionSeconds, e.AddedUtc.Ticks, e.Favorite, e.Pinned,
        e.BannerFile, e.BackgroundFile, e.BannerOrigin, m.CoverManual ? e.CoverFile : "", m.DescriptionManual ? e.Description : "",
        m.TitleManual ? e.Title : "", e.Edition);

    public sealed record Stats(int Games, int Played, long Seconds, int Favorites, int Want, int Installed);

    public static Stats Compute(IReadOnlyCollection<LibraryEntry> entries, IReadOnlyCollection<GameWantItem> want, Func<LibraryEntry, long?> play) =>
        new(entries.Count, entries.Count(e => e.LastPlayedUtc is not null), entries.Sum(e => play(e) ?? 0), entries.Count(e => e.Favorite),
            want.Count, entries.Count(e => e.Source == EntrySource.Steam || !string.IsNullOrWhiteSpace(e.ExePath)));
}
