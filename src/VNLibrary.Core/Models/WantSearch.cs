using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using VNLibrary.Core.Vndb;

namespace VNLibrary.Core.Models;

/// <summary>
/// v1.40 Want to read → Search saved: an offline filter over the saved titles. A saved title matches when every word of the
/// query appears in one of its known names: the title, the original (alternative) title, VNDB release titles saved with it
/// (often the English or other official names), and the titles and aliases of library editions linked to it. Case, accents,
/// width (full-width Latin) and punctuation are ignored, so "fata morgana" finds "Fata Morgana no Yakata" and "steins gate"
/// finds "STEINS;GATE". The chosen sort order is kept (this only removes titles).
/// </summary>
public static class WantSearch
{
    /// <summary>Lower case, accents and width folded, punctuation as spaces, single spaces.</summary>
    public static string Normalize(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        var folded = s.Normalize(NormalizationForm.FormKD);
        var sb = new StringBuilder(folded.Length);
        bool space = true;
        foreach (var ch in folded)
        {
            var cat = CharUnicodeInfo.GetUnicodeCategory(ch);
            if (cat is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark) continue;
            if (char.IsLetterOrDigit(ch)) { sb.Append(char.ToLowerInvariant(ch)); space = false; }
            else if (!space) { sb.Append(' '); space = true; }
        }
        return sb.ToString().Trim();
    }

    /// <summary>The query's words (normalised); empty when there is nothing to search for.</summary>
    public static string[] Words(string? query) => Normalize(query).Split(' ', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Every name a saved title is known by (title, original title, release titles, linked editions' names).</summary>
    public static IEnumerable<string> Names(WantToReadItem item, IEnumerable<string>? linkedNames = null)
    {
        yield return item.Title;
        if (item.AltTitle is { Length: > 0 } a) yield return a;
        foreach (var r in item.Releases) if (r.Title is { Length: > 0 } t) yield return t;
        if (linkedNames is not null) foreach (var n in linkedNames) if (!string.IsNullOrWhiteSpace(n)) yield return n;
    }

    /// <summary>True when every query word is in one of the names (or the query is empty).</summary>
    public static bool Matches(WantToReadItem item, string? query, IEnumerable<string>? linkedNames = null)
    {
        var words = Words(query);
        if (words.Length == 0) return true;
        // "v12402" (a VNDB id) finds that saved title too
        if (words.Length == 1 && WantToRead.NormalizeId(words[0]) is { } id && WantToRead.NormalizeId(item.VnId) == id) return true;
        foreach (var name in Names(item, linkedNames))
        {
            var n = Normalize(name);
            if (n.Length == 0) continue;
            // compare with spaces removed as well, so "steinsgate" and "steins gate" both find STEINS;GATE
            var squeezed = n.Replace(" ", "");
            if (words.All(w => n.Contains(w, StringComparison.Ordinal) || squeezed.Contains(w, StringComparison.Ordinal))) return true;
        }
        return false;
    }

    /// <summary>The saved titles (in the given order) that match.</summary>
    public static List<WantToReadItem> Filter(IEnumerable<WantToReadItem> sorted, string? query, Func<WantToReadItem, IEnumerable<string>>? linkedNames = null) =>
        Words(query).Length == 0 ? sorted.ToList() : sorted.Where(i => Matches(i, query, linkedNames?.Invoke(i))).ToList();
}

/// <summary>
/// v1.40 Want to read → Search VNDB: the request for a typed title (or a pasted VNDB id / link), and a one-line description of
/// a result that tells similar titles apart (year, developer, languages, length, rating).
/// </summary>
public static class VndbTitleSearch
{
    /// <summary>Results per search (VNDB's search rank order).</summary>
    public const int PageSize = 30;

    private static readonly Regex VnLink = new(@"(?:^|vndb\.org/)(v\d+)(?:\b|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>A VNDB work id in the query ("v12402", "https://vndb.org/v12402/…"), else null.</summary>
    public static string? IdIn(string? query)
    {
        var q = query?.Trim() ?? "";
        if (q.Length == 0) return null;
        var m = VnLink.Match(q);
        if (!m.Success) return null;
        // a bare id must be the whole query ("v2" alone, not "v2 something")
        if (!q.Contains("vndb.org", StringComparison.OrdinalIgnoreCase) && !string.Equals(q, m.Groups[1].Value, StringComparison.OrdinalIgnoreCase)) return null;
        return WantToRead.NormalizeId(m.Groups[1].Value);
    }

    /// <summary>The VNDB filter for a query, and the sort to use: an id lookup, or VNDB's own title search ranked by relevance.</summary>
    public static (JsonNode Filter, string? Sort) Request(string query)
    {
        if (IdIn(query) is { } id) return (new JsonArray("id", "=", id), null);
        return (new JsonArray("search", "=", query.Trim()), "searchrank");
    }

    /// <summary>True when a query is worth sending (at least two letters or digits, or an id).</summary>
    public static bool Searchable(string? query) => IdIn(query) is not null || WantSearch.Normalize(query).Replace(" ", "").Length >= 2;

    /// <summary>"2012 · Novectacle · English, Japanese +2 · about 30 h · ★ 8.9 (1,234)".</summary>
    public static string Describe(DiscoverVn v)
    {
        var parts = new List<string>();
        if (v.Released is { Length: >= 4 } r && char.IsDigit(r[0])) parts.Add(r[..4]);
        else if (v.Released == "TBA" || v.Released is null) parts.Add("unreleased");
        if (v.Developers.Count > 0) parts.Add(string.Join(", ", v.Developers.Take(2).Select(d => d.Name)) + (v.Developers.Count > 2 ? " +" + (v.Developers.Count - 2) : ""));
        var langs = LanguageOrder.Order(v.Languages).Select(LanguageNames.Display).Distinct().ToList();
        if (langs.Count > 0) parts.Add(string.Join(", ", langs.Take(3)) + (langs.Count > 3 ? $" +{langs.Count - 3}" : ""));
        if (v.LengthMinutes is int m && m > 0 && v.LengthVotes > 0) parts.Add("about " + PlayTimeText.Duration(TimeSpan.FromMinutes(m)));
        else if (v.LengthCategory is int c) parts.Add(VndbDiscovery.LengthName(c));
        if (v.Rating is double rt && rt > 0) parts.Add($"★ {rt / 10:0.0}" + (v.VoteCount > 0 ? $" ({v.VoteCount:N0})" : ""));
        return string.Join("  ·  ", parts);
    }
}

/// <summary>
/// v1.40 "latest wins" for searches typed one key at a time: each request takes a ticket; only the newest ticket's results are
/// shown, so a slow answer to an older query never replaces the current results.
/// </summary>
public sealed class LatestOnly
{
    private int _ticket;
    public int Next() => Interlocked.Increment(ref _ticket);
    public bool IsCurrent(int ticket) => Volatile.Read(ref _ticket) == ticket;
    /// <summary>Invalidates every outstanding ticket (the search closed).</summary>
    public void Cancel() => Interlocked.Increment(ref _ticket);
}
