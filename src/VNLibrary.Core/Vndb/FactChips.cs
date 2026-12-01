using System.Globalization;
using VNLibrary.Core.Models;

namespace VNLibrary.Core.Vndb;

/// <summary>v1.24 one short, readable fact about a work (shown as a chip with an icon), and its accessible wording.</summary>
public sealed record FactChip(string Kind, string Glyph, string Text, string Name);

/// <summary>
/// v1.24 Discover and Want to read: languages, release date, platforms and the estimated reading time as separate short chips
/// instead of one dense sentence. VNDB's length is always labelled an estimate; the user's own play time (a linked library
/// game) is a separate "Time played" chip and never mixed with it.
/// </summary>
public static class FactChips
{
    public const string LanguageGlyph = "", ReleaseGlyph = "", PlatformGlyph = "", LengthGlyph = "", PlayedGlyph = "";

    public static List<FactChip> For(IEnumerable<string> languages, string? released, IEnumerable<string> platforms, int? lengthMinutes, int? lengthCategory,
        long? playedSeconds = null, int maxLanguages = 3)
    {
        var chips = new List<FactChip>();
        if (lengthMinutes is int m && m > 0)
        {
            string d = PlayTimeText.Duration(TimeSpan.FromMinutes(m));
            chips.Add(new("length", LengthGlyph, $"Estimated length · {d}", $"Estimated length {d} (VNDB votes)"));
        }
        else if (lengthCategory is int c && c is >= 1 and <= 5)
        {
            string n = VndbDiscovery.LengthName(c);
            chips.Add(new("length", LengthGlyph, $"Estimated length · {n}", $"Estimated length {n}"));
        }
        if (playedSeconds is long s && s > 0)
        {
            string d = PlayTimeText.Duration(TimeSpan.FromSeconds(s));
            chips.Add(new("played", PlayedGlyph, $"Time played · {d}", $"Time played {d}"));
        }
        var langs = LanguageOrder.Order(languages).Select(LanguageNames.Display).Distinct().ToList();
        if (langs.Count > 0)
        {
            string shown = string.Join(", ", langs.Take(maxLanguages)) + (langs.Count > maxLanguages ? $" +{langs.Count - maxLanguages}" : "");
            chips.Add(new("languages", LanguageGlyph, shown, $"Languages: {string.Join(", ", langs)}"));
        }
        if (ReleaseText(released) is { } rel) chips.Add(new("released", ReleaseGlyph, rel, $"Released {rel}"));
        var plats = platforms.Select(PlatformName).Distinct().Take(3).ToList();
        if (plats.Count > 0) chips.Add(new("platforms", PlatformGlyph, string.Join(" / ", plats), $"Platforms: {string.Join(", ", plats)}"));
        return chips;
    }

    /// <summary>"26 Mar 2010", "Mar 2010" or "2010" from VNDB's yyyy[-mm[-dd]]; "TBA" and unknown dates give null.</summary>
    public static string? ReleaseText(string? released)
    {
        if (string.IsNullOrWhiteSpace(released) || released.Length < 4 || !int.TryParse(released[..4], out int y)) return null;
        var inv = CultureInfo.InvariantCulture;
        if (released.Length >= 10 && DateTime.TryParseExact(released[..10], "yyyy-MM-dd", inv, DateTimeStyles.None, out var d)) return d.ToString("d MMM yyyy", inv);
        if (released.Length >= 7 && DateTime.TryParseExact(released[..7], "yyyy-MM", inv, DateTimeStyles.None, out var mo)) return mo.ToString("MMM yyyy", inv);
        return y.ToString(inv);
    }

    public static string PlatformName(string p) => p.ToLowerInvariant() switch
    {
        "win" => "Windows", "lin" => "Linux", "mac" => "macOS", "and" => "Android", "ios" => "iOS", "swi" => "Switch",
        "ps4" => "PS4", "ps5" => "PS5", "psv" => "PS Vita", "web" => "Browser", _ => p.ToUpperInvariant(),
    };
}

/// <summary>
/// v1.24 tags to browse in Discover without typing: broad, non-spoiler genre and tone tags. Ids verified against the VNDB API
/// (kana /tag, 2026-12-01): each name matched exactly and is searchable.
/// </summary>
public static class DiscoverTagCatalog
{
    public static readonly IReadOnlyList<DiscoverTag> Suggested =
    [
        new("g19", "Mystery", 0, 0, false, "cont"),
        new("g96", "Romance", 0, 0, false, "cont"),
        new("g104", "Comedy", 0, 0, false, "cont"),
        new("g147", "Drama", 0, 0, false, "cont"),
        new("g7", "Horror", 0, 0, false, "cont"),
        new("g454", "Slice of Life", 0, 0, false, "cont"),
        new("g105", "Science Fiction", 0, 0, false, "cont"),
        new("g2", "Fantasy", 0, 0, false, "cont"),
        new("g47", "School", 0, 0, false, "cont"),
        new("g596", "Nakige", 0, 0, false, "tech"),
        new("g693", "Utsuge", 0, 0, false, "tech"),
    ];

    public const int MaxSelected = 5;
}
