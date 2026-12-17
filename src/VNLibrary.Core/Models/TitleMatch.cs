using System.Globalization;
using System.Text;

namespace VNLibrary.Core.Models;

/// <summary>
/// v1.62 typed-query matching for Quick Search and Add from Steam: every word typed must appear in the title, as the start of one of
/// its words or inside one ("ef latter" finds "ef - the latter tale. (All Ages)"); punctuation, accents, width and case are ignored.
/// A number typed alone also matches an exact AppID. Lower rank = better.
/// </summary>
public static class TitleMatch
{
    public static string Normalize(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var d = s.Normalize(NormalizationForm.FormKD);
        var sb = new StringBuilder(d.Length);
        bool space = true;
        foreach (var ch in d)
        {
            var cat = CharUnicodeInfo.GetUnicodeCategory(ch);
            if (cat is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark) continue;
            if (char.IsLetterOrDigit(ch)) { sb.Append(char.ToLowerInvariant(ch)); space = false; }
            else if (!space) { sb.Append(' '); space = true; }
        }
        return sb.ToString().TrimEnd();
    }

    public static string[] Words(string? s) => Normalize(s).Split(' ', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>The rank of <paramref name="title"/> for <paramref name="query"/>: 0 exact (or the AppID), 1 starts with it, 2 every word
    /// starts a word of the title, 3 every word is inside the title; -1 no match. An empty query matches everything at 5.</summary>
    public static int Rank(string title, string query, int? appId = null)
    {
        var q = Normalize(query);
        if (q.Length == 0) return 5;
        if (appId is int a && query.Trim() == a.ToString(CultureInfo.InvariantCulture)) return 0;
        var t = Normalize(title);
        if (t == q) return 0;
        if (t.StartsWith(q, StringComparison.Ordinal)) return 1;
        var qw = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var tw = t.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (qw.All(w => tw.Any(x => x.StartsWith(w, StringComparison.Ordinal)))) return 2;
        if (qw.All(w => t.Contains(w, StringComparison.Ordinal))) return 3;
        return -1;
    }

    /// <summary>An AppID typed, or taken from a Steam store / community link ("…/app/1011220/…").</summary>
    public static int? SteamAppIdOf(string? query)
    {
        var s = (query ?? "").Trim();
        if (s.Length is > 0 and <= 9 && s.All(char.IsAsciiDigit) && int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out int id) && id > 0) return id;
        var m = System.Text.RegularExpressions.Regex.Match(s, @"^(?:https?://)?(?:store\.steampowered\.com|steamcommunity\.com)/app/(\d{1,9})(?:[/?#]|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int l) && l > 0 ? l : null;
    }

    /// <summary>A VNDB id typed ("v1234") or taken from a VNDB link.</summary>
    public static string? VndbIdOf(string? query)
    {
        var s = (query ?? "").Trim();
        var m = System.Text.RegularExpressions.Regex.Match(s, @"^(?:(?:https?://)?vndb\.org/)?(v\d{1,7})/?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value.ToLowerInvariant() : null;
    }
}
