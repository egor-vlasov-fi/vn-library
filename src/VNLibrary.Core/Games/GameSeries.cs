using System.Text.Json;
using System.Text.Json.Nodes;
using VNLibrary.Core.Storage;

namespace VNLibrary.Core.Games;

/// <summary>v1.49 the game a series card's remake / remaster / port / expanded edition is of ("Silent Hill 2", 2001).</summary>
public sealed class GameSeriesParent
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public int? Year { get; set; }
    public string Label => Year is int y ? $"{Title} ({y})" : Title;
}

/// <summary>v1.49 one title of a game's series (IGDB: a member of its collection, or a game it links to explicitly).</summary>
public sealed class GameSeriesMember
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public int? Year { get; set; }
    /// <summary>"Original", "Remake", "Remaster", "Expanded edition", "Port", "Standalone expansion", "Fork"; null = a main game.</summary>
    public string? Label { get; set; }
    public GameSeriesParent? Of { get; set; }
    /// <summary>released, upcoming, early access, delisted, offline… (IGDB's status, lower case).</summary>
    public string Status { get; set; } = "released";
    public string? CoverUrl { get; set; }
    public bool OnPc { get; set; }
    public List<string> Platforms { get; set; } = new();
    public List<string> AlsoIds { get; set; } = new();
    public string? Url { get; set; }
    /// <summary>The game whose series this is.</summary>
    public bool Current { get; set; }
}

/// <summary>
/// v1.49 a Game Shelf game's series, from the phone inbox service's <c>/v1/games/catalog/series</c> (IGDB collections and the explicit
/// remake / remaster / port / expanded-edition links; never guessed from titles). Cached under <c>cache\games\&lt;id&gt;\series.json</c>
/// so the Series page opens offline. <see cref="Games"/> is empty for a standalone game.
/// </summary>
public sealed class GameSeries
{
    public string Id { get; set; } = "";
    public string? Name { get; set; }
    public List<int> Collections { get; set; } = new();
    public List<GameSeriesMember> Games { get; set; } = new();
    public DateTime FetchedUtc { get; set; } = DateTime.UtcNow;

    /// <summary>Other titles to show: a Series action is offered only then.</summary>
    public bool HasOthers => Games.Count(g => !g.Current) >= 1 && Games.Count >= 2;
}

/// <summary>v1.49 pure rules for Series (tested).</summary>
public static class GameSeriesRules
{
    /// <summary>How long a cached series is used without asking the service again (it is still used offline after that).</summary>
    public static readonly TimeSpan FreshFor = TimeSpan.FromDays(7);

    public static bool IsFresh(GameSeries? s, DateTime nowUtc) => s is not null && nowUtc - s.FetchedUtc < FreshFor && s.FetchedUtc <= nowUtc.AddMinutes(5);

    /// <summary>The card's second line: "2024 · Remake", "2001 · Original", "TBA · Remake", "2014 · Delisted".</summary>
    public static string CardLine(GameSeriesMember m)
    {
        var parts = new List<string> { m.Year?.ToString() ?? (m.Status == "upcoming" ? "TBA" : "") };
        if (m.Label is { Length: > 0 } l) parts.Add(l);
        else if (m.Status is "upcoming" && m.Year is not null) parts.Add("Upcoming");
        else if (m.Status is "delisted" or "offline" or "early access") parts.Add(char.ToUpperInvariant(m.Status[0]) + m.Status[1..]);
        return string.Join(" · ", parts.Where(p => p.Length > 0));
    }

    /// <summary>What the card is, in words: "Remake of Silent Hill 2 (2001)", "Original: remade or re-released later", null for a plain entry.</summary>
    public static string? Relation(GameSeriesMember m) => m.Label switch
    {
        null => null,
        "Original" => "The original release",
        "Standalone expansion" when m.Of is { } p => $"Standalone expansion of {p.Label}",
        { } l when m.Of is { } p => $"{l} of {p.Label}",
        { } l => l,
    };

    /// <summary>Pure (tested): the service's answer. Unknown ids and duplicate cards are dropped; exactly one card is the current game.</summary>
    public static GameSeries? Parse(JsonNode? d, string forId)
    {
        if (d is null || GameIds.Normalize(forId) is not { } id) return null;
        var s = new GameSeries { Id = id, Name = d["series"]?["name"]?.ToString() };
        foreach (var c in d["series"]?["collections"]?.AsArray() ?? []) if (c is JsonValue cv && cv.TryGetValue<int>(out var ci)) s.Collections.Add(ci);
        var seen = new HashSet<string>();
        foreach (var x in d["games"]?.AsArray() ?? [])
        {
            if (GameIds.Normalize(x?["id"]?.ToString()) is not { } gid || !seen.Add(gid) || x!["title"]?.ToString() is not { Length: > 0 } title) continue;
            var m = new GameSeriesMember
            {
                Id = gid, Title = title, Year = Int(x["year"]), Label = x["label"]?.ToString() is { Length: > 0 } l ? l : null,
                Status = x["status"]?.ToString() is { Length: > 0 } st ? st.ToLowerInvariant() : "released",
                CoverUrl = GameCatalog.SeriesPicture(x["cover"]?.ToString()), OnPc = x["pc"] is JsonValue pv && pv.TryGetValue<bool>(out var pb) && pb,
                Platforms = (x["platforms"]?.AsArray() ?? []).Select(p => p?.ToString()).OfType<string>().Take(8).ToList(),
                AlsoIds = (x["also"]?.AsArray() ?? []).Select(a => GameIds.Normalize(a?.ToString())).OfType<string>().ToList(),
                Url = x["url"]?.ToString() is { } u && u.StartsWith("https://www.igdb.com/", StringComparison.Ordinal) ? u : null,
                Current = gid == id,
            };
            if (x["of"] is JsonObject of && GameIds.Normalize(of["id"]?.ToString()) is { } pid && of["title"]?.ToString() is { Length: > 0 } pt)
                m.Of = new GameSeriesParent { Id = pid, Title = pt, Year = Int(of["year"]) };
            s.Games.Add(m);
        }
        if (s.Games.Count > 0 && !s.Games.Any(g => g.Current)) s.Games.Clear(); // the answer must be about this game
        if (s.Games.Count < 2) s.Games.Clear();
        return s;

        static int? Int(JsonNode? n) => n is JsonValue v && v.TryGetValue<int>(out var i) ? i : null;
    }

    public static GameSeries? Read(string file)
    {
        if (!File.Exists(file)) return null;
        try { return JsonFile.Read<GameSeries>(file); }
        catch (Exception ex) when (ex is JsonException or IOException or NotSupportedException) { Log.Warn($"Game cache: {file} unreadable ({ex.Message})"); return null; }
    }
}
