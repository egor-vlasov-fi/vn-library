using System.Text.RegularExpressions;

namespace VNLibrary.Core.Games;

/// <summary>v1.45 the two shelves of the launcher: visual novels (VN Library) and games (Game Shelf).</summary>
public enum Shelf { Vn = 0, Games = 1 }

public static class ShelfNames
{
    public const string VnSetting = "vn", GamesSetting = "games";
    public static Shelf Parse(string? s) => string.Equals(s, GamesSetting, StringComparison.OrdinalIgnoreCase) ? Shelf.Games : Shelf.Vn;
    public static string ToSetting(Shelf s) => s == Shelf.Games ? GamesSetting : VnSetting;
    public static string Name(Shelf s) => s == Shelf.Games ? "Game Shelf" : "VN Library";
}

/// <summary>
/// v1.45 a catalog identity. One string so it can key files, lists and the phone protocol:
/// <c>steam:2124490</c>, <c>gog:1141086411</c>, <c>wd:Q752835</c> (Wikidata work, described from Wikipedia), <c>manual:&lt;guid&gt;</c>,
/// v1.47 <c>igdb:481</c> (IGDB, through the phone inbox service: the primary catalog).
/// </summary>
public static class GameIds
{
    public const string Steam = "steam", Gog = "gog", Wikidata = "wd", Manual = "manual", Igdb = "igdb";

    public static string Of(string kind, string value) => $"{kind}:{value}";
    public static string NewManual() => Of(Manual, Guid.NewGuid().ToString("N"));

    public static (string Kind, string Value)? Split(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        int c = id.IndexOf(':');
        if (c <= 0 || c == id.Length - 1) return null;
        var kind = id[..c].ToLowerInvariant();
        var value = id[(c + 1)..];
        return kind switch
        {
            Igdb when int.TryParse(value, out var ig) && ig > 0 => (kind, ig.ToString()),
            Steam when int.TryParse(value, out var n) && n > 0 => (kind, n.ToString()),
            Gog when long.TryParse(value, out var g) && g > 0 => (kind, g.ToString()),
            Wikidata when Regex.IsMatch(value, "^[Qq][0-9]+$") => (kind, value.ToUpperInvariant()),
            Manual when Regex.IsMatch(value, "^[0-9a-fA-F-]{8,40}$") => (kind, value.ToLowerInvariant()),
            _ => null,
        };
    }

    public static bool IsValid(string? id) => Split(id) is not null;
    public static string? Normalize(string? id) => Split(id) is { } p ? Of(p.Kind, p.Value) : null;
    public static bool IsManual(string? id) => Split(id)?.Kind == Manual;

    /// <summary>A file-system safe folder name for the id (cache\games\steam_2124490).</summary>
    public static string Folder(string id) => Regex.Replace(Normalize(id) ?? id, "[^A-Za-z0-9]+", "_");

    /// <summary>Where the metadata says it comes from, for the Details footer.</summary>
    public static string SourceName(string? id) => Split(id)?.Kind switch
    {
        Igdb => "IGDB", Steam => "Steam", Gog => "GOG", Wikidata => "Wikipedia / Wikidata", Manual => "Entered by you", _ => "Unknown",
    };
}

/// <summary>One search result from the game catalog.</summary>
public sealed record GameHit(string Id, string Title, int? Year, string? Note, string? CoverUrl, bool OnPc)
{
    /// <summary>Other ids the same game has (a Wikidata work's Steam app), so a merged hit is still found by them.</summary>
    public IReadOnlyList<string> AlsoIds { get; init; } = [];
    /// <summary>"Silent Hill 2 (2001)": results that share a title stay distinct.</summary>
    public string Label => Year is int y ? $"{Title} ({y})" : Title;
}

/// <summary>A screenshot: where it came from, and the cached copy (data-relative) once downloaded.</summary>
public sealed class GameShot
{
    public string Url { get; set; } = "";
    public string? File { get; set; }
}

/// <summary>
/// v1.45 metadata of one catalog game, cached under cache\games\&lt;id&gt;\info.json with its pictures, so Details work offline.
/// Never holds launch settings: those belong to the library entry.
/// </summary>
public sealed class GameInfo
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public int? Year { get; set; }
    public string? Description { get; set; }
    /// <summary>A one-line description of what it is ("2001 survival horror video game developed by Konami").</summary>
    public string? Kind { get; set; }
    public string? Developer { get; set; }
    public string? CoverUrl { get; set; }
    /// <summary>The cached cover, relative to the data folder.</summary>
    public string? CoverFile { get; set; }
    public List<GameShot> Shots { get; set; } = new();
    public int? SteamAppId { get; set; }
    public string? GogId { get; set; }
    public string? WikidataId { get; set; }
    public string? WikipediaTitle { get; set; }
    /// <summary>v1.47 the platforms the catalog lists ("PS2", "PC", "Series X|S").</summary>
    public List<string> Platforms { get; set; } = new();
    /// <summary>v1.47 the game's page at its source (https://www.igdb.com/games/…), shown as a link in Details.</summary>
    public string? SourceUrl { get; set; }
    /// <summary>v1.47 other ids of the same game (its Steam / GOG apps from IGDB), so an older match or a phone save is recognised.</summary>
    public List<string> AlsoIds { get; set; } = new();
    public bool OnPc { get; set; } = true;
    public DateTime FetchedUtc { get; set; } = DateTime.UtcNow;

    public string Label => Year is int y ? $"{Title} ({y})" : Title;
}

/// <summary>v1.45 a game on Want to play. It needs no installation; linking it to a library entry never copies it.</summary>
public sealed class GameWantItem
{
    /// <summary>The catalog id (or manual:…): one item per game.</summary>
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public int? Year { get; set; }
    public string? Note { get; set; }
    public string? CoverUrl { get; set; }
    /// <summary>Cached cover (data-relative).</summary>
    public string? CoverFile { get; set; }
    public DateTime SavedUtc { get; set; } = DateTime.UtcNow;
    /// <summary>"pc" or "phone".</summary>
    public string Origin { get; set; } = "pc";
    /// <summary>The library entry it was linked to (an executable chosen, or an existing entry picked). Null = not installed.</summary>
    public Guid? EntryId { get; set; }
}

/// <summary>
/// v1.45 the catalog side of one library game. Launch settings (executable, arguments, working directory) stay on the entry and are
/// never touched by a match. <see cref="CoverManual"/> / <see cref="DescriptionManual"/> keep the user's choices over the catalog's.
/// </summary>
public sealed class GameEntryMeta
{
    public Guid EntryId { get; set; }
    public string? CatalogId { get; set; }
    public int? Year { get; set; }
    public bool CoverManual { get; set; }
    public bool DescriptionManual { get; set; }
    public bool TitleManual { get; set; }
    public DateTime? MatchedUtc { get; set; }
    /// <summary>v1.47 the game's other ids: earlier matches (a Wikidata or Steam id before IGDB) and the catalog's store ids.</summary>
    public List<string> AlsoIds { get; set; } = new();
    /// <summary>v1.47 the matched catalog title (before an edition label), for recognising the same game under another id.</summary>
    public string? CatalogTitle { get; set; }

    /// <summary>
    /// v1.50 the verified IGDB game of a card whose catalog id is a store id (a Steam import: steam:524220 → igdb:11208), from IGDB's
    /// external-game mapping. Kept apart from <see cref="CatalogId"/> so the card's Steam launch, artwork and metadata stay as they are;
    /// used for Series. <see cref="IgdbState"/> "none" / "ambiguous" is remembered too (asked again after 7 days).
    /// </summary>
    public string? IgdbId { get; set; }
    public string? IgdbState { get; set; }
    public DateTime? IgdbCheckedUtc { get; set; }

    /// <summary>Every id this library game is known by.</summary>
    public IEnumerable<string> AllIds() => (CatalogId is null ? AlsoIds : AlsoIds.Prepend(CatalogId)).Select(GameIds.Normalize).OfType<string>().Distinct();
}

/// <summary>v1.45 title rules for matching local games to the catalog.</summary>
public static partial class GameTitles
{
    // Edition words: a different release of the same game, so the work's metadata applies. "Remake" is deliberately NOT here: a remake
    // is another game (Silent Hill 2 (2024) is not Silent Hill 2 (2001)).
    private static readonly string[] EditionWords =
    [
        "Enhanced Edition", "Definitive Edition", "Director's Cut", "Directors Cut", "Complete Edition", "Special Edition",
        "Game of the Year Edition", "GOTY Edition", "GOTY", "Gold Edition", "Ultimate Edition", "Deluxe Edition", "Collector's Edition",
        "Anniversary Edition", "Remastered", "HD Remaster", "Restless Dreams", "Classic", "Edition",
    ];

    /// <summary>"Silent Hill 2: Enhanced Edition" → ("Silent Hill 2", "Enhanced Edition"); a plain title → (title, null).</summary>
    public static (string Base, string? Edition) SplitEdition(string? title)
    {
        var t = (title ?? "").Trim();
        if (t.Length == 0) return ("", null);
        foreach (var w in EditionWords.OrderByDescending(x => x.Length))
        {
            var m = Regex.Match(t, @"^(?<base>.+?)\s*(?:[:\-–—(\[]\s*)?(?<ed>(?:the\s+)?" + Regex.Escape(w).Replace("'", "['’]?") + @")\s*[)\]]?$", RegexOptions.IgnoreCase);
            if (m.Success && m.Groups["base"].Value.Trim().Length > 0)
            {
                var b = m.Groups["base"].Value.Trim().TrimEnd(':', '-', '–', '—').Trim();
                if (b.Length > 0 && !string.Equals(w, "Edition", StringComparison.OrdinalIgnoreCase)) return (b, m.Groups["ed"].Value.Trim());
            }
        }
        return (t, null);
    }

    /// <summary>Lower-case letters and digits only, Roman numerals II–V as digits, "&amp;" as "and".</summary>
    public static string Normalize(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        var t = s.ToLowerInvariant().Replace("&", " and ").Replace("’", "'");
        t = Regex.Replace(t, @"[™®©]", "");
        t = Regex.Replace(t, @"[^\p{L}\p{N}]+", " ").Trim();
        var words = t.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => w switch { "ii" => "2", "iii" => "3", "iv" => "4", "v" => "5", "the" => "", _ => w });
        return string.Join(" ", words.Where(w => w.Length > 0));
    }

    /// <summary>0–100: how well a catalog title fits the query (exact = 100).</summary>
    public static int Score(string query, string title)
    {
        var q = Normalize(SplitEdition(query).Base);
        var t = Normalize(title);
        if (q.Length == 0 || t.Length == 0) return 0;
        if (q == t) return 100;
        if (t.StartsWith(q + " ", StringComparison.Ordinal)) return 70;
        if (q.StartsWith(t + " ", StringComparison.Ordinal)) return 60;
        var qs = q.Split(' ').ToHashSet();
        var ts = t.Split(' ').ToHashSet();
        int common = qs.Intersect(ts).Count();
        return (int)Math.Round(50.0 * common / Math.Max(qs.Count, ts.Count));
    }

    /// <summary>A title for a newly chosen executable: its product name, else its folder, else the file name.</summary>
    public static string FromExecutable(string exePath, string? productName)
    {
        static bool Useful(string? s) => !string.IsNullOrWhiteSpace(s) && s.Trim().Length > 2 && !Regex.IsMatch(s, @"^(game|launcher|setup|start|play|main|app)$", RegexOptions.IgnoreCase);
        if (Useful(productName)) return productName!.Trim();
        var dir = Path.GetFileName(Path.GetDirectoryName(exePath) ?? "");
        if (Useful(dir)) return Regex.Replace(dir, @"[_]+", " ").Trim();
        return Path.GetFileNameWithoutExtension(exePath);
    }

    /// <summary>Plain text from store HTML (paragraphs and line breaks kept, tags and entities removed).</summary>
    public static string PlainText(string? html, int max = 2400)
    {
        if (string.IsNullOrWhiteSpace(html)) return "";
        var t = Regex.Replace(html, @"<\s*(br|/p|/li|/h\d)\s*/?\s*>", "\n", RegexOptions.IgnoreCase);
        t = Regex.Replace(t, "<[^>]+>", "");
        t = System.Net.WebUtility.HtmlDecode(t);
        t = Regex.Replace(t, @"[ \t\r\f\v]+", " ");
        t = Regex.Replace(t, @" *\n *", "\n");
        t = Regex.Replace(t, @"\n{3,}", "\n\n").Trim();
        if (t.Length > max) { int cut = t.LastIndexOf(' ', max); t = t[..(cut > max / 2 ? cut : max)].TrimEnd() + "…"; }
        return t;
    }
}
