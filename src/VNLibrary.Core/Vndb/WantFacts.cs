using System.Globalization;

namespace VNLibrary.Core.Vndb;

/// <summary>
/// v1.72 Want to read (TV): the compact labels of the selected-title panel (Length · Released · Languages · Platforms) and the short meta
/// line under each cover ("Steam · ~15 h"). Only real values: a fact VNDB doesn't give is left out (null), never shown as "unknown".
/// </summary>
public static class WantFacts
{
    /// <summary>"~15 h" from VNDB's vote-based length (rounded to whole hours; under an hour "~45 min"), else the length category's name
    /// ("Long"), else null.</summary>
    public static string? Length(int? minutes, int? category)
    {
        if (minutes is int m && m > 0)
            return m < 60 ? $"~{Math.Max(5, (int)Math.Round(m / 5.0) * 5)} min" : $"~{(int)Math.Round(m / 60.0, MidpointRounding.AwayFromZero)} h";
        return category is int c && c is >= 1 and <= 5 ? VndbDiscovery.LengthName(c) : null;
    }

    /// <summary>"EN · RU · JA +9": codes in the display order (English and Russian first), the first <paramref name="max"/> shown.</summary>
    public static string? Languages(IEnumerable<string>? codes, int max = 3)
    {
        var all = LanguageOrder.Order(codes ?? []).Select(c => c.ToUpperInvariant()).Distinct().ToList();
        if (all.Count == 0) return null;
        return string.Join(" · ", all.Take(max)) + (all.Count > max ? $" +{all.Count - max}" : "");
    }

    /// <summary>"Win · Android · iOS" (short names, distinct, the first <paramref name="max"/>), null when none is listed.</summary>
    public static string? Platforms(IEnumerable<string>? platforms, int max = 3)
    {
        var all = (platforms ?? []).Where(p => !string.IsNullOrWhiteSpace(p)).Select(ShortPlatform).Distinct().ToList();
        if (all.Count == 0) return null;
        return string.Join(" · ", all.Take(max)) + (all.Count > max ? $" +{all.Count - max}" : "");
    }

    public static string ShortPlatform(string p) => p.Trim().ToLowerInvariant() switch
    {
        "win" => "Win", "lin" => "Linux", "mac" => "Mac", "and" => "Android", "ios" => "iOS", "swi" => "Switch",
        "ps4" => "PS4", "ps5" => "PS5", "psv" => "Vita", "ps3" => "PS3", "psp" => "PSP", "web" => "Web", "xbo" => "Xbox One", "xxs" => "Xbox Series",
        var o => o.ToUpperInvariant(),
    };

    /// <summary>"28 Jun 2013" (or "Jun 2013" / "2013"); null for TBA or no date.</summary>
    public static string? Released(string? released) => FactChips.ReleaseText(released);

    /// <summary>The line under a cover: "In library", "Steam" and the length, always in that order, joined with " · "; "" when none applies
    /// (the row's height is reserved either way, so every card is the same size). v1.74 the length is resolved exactly as the title panel's
    /// (<see cref="Length"/>: VNDB's vote-based estimate, else its length category), so the card and the panel never disagree; 1.72–1.73
    /// used the minutes only, so a title with just a category showed a length in the panel and none on its card.</summary>
    public static string CardMeta(bool inLibrary, bool onSteam, int? minutes, int? category = null)
    {
        var parts = new List<string>(3);
        if (inLibrary) parts.Add("In library");
        if (onSteam) parts.Add("Steam");
        if (Length(minutes, category) is { } len) parts.Add(len);
        return string.Join(" · ", parts);
    }

    /// <summary>"28 titles" / "1 title"; while a search filters the list: "5 of 28 titles".</summary>
    public static string Count(int shown, int total, bool filtering) =>
        filtering && shown != total ? $"{shown.ToString(CultureInfo.InvariantCulture)} of {total} title{(total == 1 ? "" : "s")}" : $"{total} title{(total == 1 ? "" : "s")}";
}
