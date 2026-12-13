namespace VNLibrary.Core.Models;

/// <summary>
/// v1.44.1 "Search Google Images" for a profile background: the browser opens an image search for a title plus "wallpaper". Only
/// the work's short name is searched ("Subarashiki Hibi ~Furenzoku Sonzai~" → "Subarashiki Hibi wallpaper"): subtitles in ~…~ or
/// -…-, text after a colon and edition words (Demo, Trial…) narrow the results to that one release page.
/// </summary>
public static class ImageSearch
{
    private static readonly string[] EditionWords = ["demo", "trial", "trial edition", "体験版"];

    /// <summary>
    /// v1.53 the background picker's search text: the full title, punctuation kept ("Alien: Isolation" stays "Alien: Isolation";
    /// <see cref="ShortTitle"/> cut it at the colon to "Alien", which found unrelated pictures). Trademark signs and edition words
    /// (Demo, Trial…) go; a visual novel's subtitle in ~…~ or -…- goes too ("Subarashiki Hibi ~Furenzoku Sonzai~" → "Subarashiki Hibi").
    /// A shorter, broader text is offered separately (<see cref="BroaderTitle"/>), never used on its own.
    /// </summary>
    public static string SearchTitle(string? title, bool vn)
    {
        var t = (title ?? "").Replace("™", "").Replace("®", "").Replace("©", "").Trim();
        if (t.Length == 0) return "";
        if (vn)
            foreach (var cut in new[] { " ~", "～", " -", " –", " —" })
            {
                int i = t.IndexOf(cut, StringComparison.Ordinal);
                if (i >= 3) t = t[..i].TrimEnd();
            }
        foreach (var w in EditionWords)
            if (t.EndsWith(" " + w, StringComparison.OrdinalIgnoreCase) && t.Length > w.Length + 3) t = t[..^(w.Length + 1)].TrimEnd();
        return t.Trim(' ', '~', '-', '–');
    }

    /// <summary>v1.53 the explicit broader search: the part before a colon or subtitle ("Alien: Isolation" → "Alien"), or null when it
    /// is the same text.</summary>
    public static string? BroaderTitle(string? title, bool vn)
    {
        var full = SearchTitle(title, vn);
        var s = ShortTitle(full);
        return s.Length >= 2 && !string.Equals(s, full, StringComparison.OrdinalIgnoreCase) ? s : null;
    }

    public static string ShortTitle(string? title)
    {
        var t = (title ?? "").Trim();
        if (t.Length == 0) return "";
        foreach (var cut in new[] { " ~", "～", " -", " –", " —", ":", "：" })
        {
            int i = t.IndexOf(cut, StringComparison.Ordinal);
            if (i >= 3) t = t[..i].TrimEnd();
        }
        foreach (var w in EditionWords)
            if (t.EndsWith(" " + w, StringComparison.OrdinalIgnoreCase) && t.Length > w.Length + 3) t = t[..^(w.Length + 1)].TrimEnd();
        return t.Trim(' ', '~', '-', '–');
    }

    public static string Query(string? title) => ShortTitle(title) is { Length: > 0 } s ? $"{s} wallpaper" : "visual novel wallpaper";

    public static string Url(string? title) => "https://www.google.com/search?tbm=isch&q=" + Uri.EscapeDataString(Query(title));
}
