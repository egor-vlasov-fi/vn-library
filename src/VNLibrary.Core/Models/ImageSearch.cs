namespace VNLibrary.Core.Models;

/// <summary>
/// v1.44.1 "Search Google Images" for a profile background: the browser opens an image search for a title plus "wallpaper". Only
/// the work's short name is searched ("Subarashiki Hibi ~Furenzoku Sonzai~" → "Subarashiki Hibi wallpaper"): subtitles in ~…~ or
/// -…-, text after a colon and edition words (Demo, Trial…) narrow the results to that one release page.
/// </summary>
public static class ImageSearch
{
    private static readonly string[] EditionWords = ["demo", "trial", "trial edition", "体験版"];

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
