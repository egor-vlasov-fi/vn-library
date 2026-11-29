using System.Globalization;
using System.Text.RegularExpressions;

namespace VNLibrary.Core.Vndb;

public sealed record VndbLanguage(string Code, bool Mtl = false);

public sealed record VndbImage(string Url, int Width, int Height, double Sexual, double Violence, string? Thumbnail = null, string? ReleaseId = null)
{
    /// <summary>VNDB flags average ≥ 1 sexual (suggestive or explicit) or ≥ 1.5 violence (brutal).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsSensitive => Sexual >= 1 || Violence >= 1.5;
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsFullWindowSize => Width >= 1280 && Height >= 720;
}

/// <summary>A VN (work) as returned by search or lookup.</summary>
public sealed record VndbVn(
    string Id, string Title, string? AltTitle, string? Released, string? Description,
    IReadOnlyList<string> Languages, VndbImage? Image, IReadOnlyList<VndbImage> Screenshots);

/// <summary>A release (one edition of one or more works).</summary>
public sealed record VndbRelease(
    string Id, string Title, string? AltTitle, string? Released,
    IReadOnlyList<VndbLanguage> Languages, IReadOnlyList<string> Platforms,
    IReadOnlyList<int> SteamAppIds, IReadOnlyList<(string Id, string Title)> Vns,
    bool Patch = false, bool Official = true, bool Freeware = false, int? MinAge = null);

/// <summary>
/// Metadata cached locally per edition, so details show offline. Never overwrites the user's own
/// title, description, cover or banner: those stay in <see cref="Models.LibraryEntry"/> and win when set.
/// </summary>
public sealed record VndbDetails
{
    public string Title { get; init; } = "";
    public string? OriginalTitle { get; init; }
    public string? Description { get; init; }
    public string? Released { get; init; }
    public string? ReleaseTitle { get; init; }
    /// <summary>Text languages: from the linked release, or the work's known languages when no release is linked.</summary>
    public List<VndbLanguage> Languages { get; init; } = new();
    public bool LanguagesFromRelease { get; init; }
    public string? CoverFile { get; init; }
    public string? CoverUrl { get; init; }
    public bool CoverSensitive { get; init; }
    public List<VndbImage> Screenshots { get; init; } = new();
    public DateTime FetchedUtc { get; init; }
}

public static class VndbUrls
{
    public static string Page(string id) => $"https://vndb.org/{id}";
}

public static class VndbText
{
    private static readonly Regex Spoiler = new(@"\[spoiler\].*?\[/spoiler\]", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex Url = new(@"\[url=[^\]]*\](.*?)\[/url\]", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex Tag = new(@"\[/?(b|i|u|s|quote|raw|code|url)(=[^\]]*)?\]", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Blank = new(@"\n{3,}", RegexOptions.Compiled);

    /// <summary>Plain text from VNDB markup. Spoiler blocks are removed entirely.</summary>
    public static string Clean(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var s = text.Replace("\r\n", "\n");
        s = Spoiler.Replace(s, "");
        s = Url.Replace(s, "$1");
        s = Tag.Replace(s, "");
        s = Blank.Replace(s, "\n\n");
        return s.Trim();
    }
}

public static class LanguageNames
{
    private static readonly Dictionary<string, string> Special = new(StringComparer.OrdinalIgnoreCase)
    {
        ["zh-Hans"] = "Chinese (Simplified)", ["zh-Hant"] = "Chinese (Traditional)", ["zh"] = "Chinese",
        ["pt-br"] = "Portuguese (Brazil)", ["pt-pt"] = "Portuguese (Portugal)", ["es-la"] = "Spanish (Latin America)",
    };

    public static string Display(string code)
    {
        if (Special.TryGetValue(code, out var n)) return n;
        try { var c = CultureInfo.GetCultureInfo(code); if (!c.EnglishName.StartsWith("Unknown")) return c.EnglishName; } catch (CultureNotFoundException) { }
        return code;
    }

    /// <summary>Parse a user-typed list ("en, ru" or "English, Russian") into VNDB codes.</summary>
    public static List<string> ParseList(string text)
    {
        var result = new List<string>();
        foreach (var raw in text.Split([',', ';', '/'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var code = Special.FirstOrDefault(kv => kv.Value.Equals(raw, StringComparison.OrdinalIgnoreCase)).Key
                ?? CultureInfo.GetCultures(CultureTypes.NeutralCultures).FirstOrDefault(c => c.EnglishName.Equals(raw, StringComparison.OrdinalIgnoreCase))?.Name
                ?? raw.ToLowerInvariant();
            if (!result.Contains(code, StringComparer.OrdinalIgnoreCase)) result.Add(code);
        }
        return result;
    }
}
