using System.Globalization;

namespace VNLibrary.Core.Vndb;

/// <summary>
/// Chooses screenshots to show. VNDB rates each screenshot for sexual content and violence (0 safe … 2 explicit/brutal,
/// averaged from votes); the API has no spoiler rating for screenshots, so the safest images come first, in VNDB's order
/// (which follows the release and usually the story), and anything flagged is left out.
/// </summary>
public static class ScreenshotPicker
{
    /// <summary>Screenshots fit for the library: not flagged suggestive/explicit or brutal, landscape, with real dimensions.</summary>
    /// <remarks>v1.39 flagged screenshots are left out only with Hide NSFW artwork on (<see cref="ArtFilter"/>).</remarks>
    public static bool IsSuitable(VndbImage s) =>
        !s.IsHidden && s.Width > 0 && s.Height > 0 && s.Width >= s.Height && !string.IsNullOrWhiteSpace(s.Url);

    /// <summary>
    /// Suitable screenshots, safest first (stable, so VNDB's order breaks ties), without duplicates. v1.35: at the same safety,
    /// clearly low-resolution ones (narrower than <see cref="LowResShare"/> of the work's widest) follow the full-size ones, so a
    /// work with both opens on a sharp picture (Virtue's Last Reward lists its 400×240 3DS screenshots before its 960×544 PC ones).
    /// </summary>
    public static List<VndbImage> Gallery(IEnumerable<VndbImage>? shots)
    {
        var ok = (shots ?? []).Where(IsSuitable).DistinctBy(s => s.Url).ToList();
        int widest = ok.Count == 0 ? 0 : ok.Max(s => s.Width);
        return ok
            .Select((s, i) => (s, i))
            .OrderBy(t => Math.Round(t.s.Sexual + t.s.Violence, 1))
            .ThenBy(t => t.s.Width < widest * LowResShare ? 1 : 0)
            .ThenBy(t => t.i)
            .Select(t => t.s)
            .ToList();
    }

    /// <summary>v1.35 a screenshot narrower than this share of the work's widest one counts as low resolution (a handheld port).</summary>
    public const double LowResShare = 0.6;

    /// <summary>A screenshot wide and large enough to feature behind the title, or null. Only near-safe images qualify.</summary>
    public static VndbImage? HeroCandidate(IEnumerable<VndbImage> shots) => HeroCandidates(shots).FirstOrDefault();

    /// <summary>v1.21: every screenshot that may be an automatic backdrop, best first (the app then prefers one without game UI).</summary>
    /// <remarks>v1.39 with Hide NSFW artwork on, only near-safe pictures; off, any wide one (the safest still come first).</remarks>
    public static IEnumerable<VndbImage> HeroCandidates(IEnumerable<VndbImage> shots) =>
        Gallery(shots).Where(s => (!ArtFilter.HideNsfw || (s.Sexual < 0.5 && s.Violence < 0.5)) && Models.HeroArt.IsWide(new Models.ImageSize(s.Width, s.Height)));

    /// <summary>v1.58 the smallest landscape screenshot that may stand in for a missing wallpaper (TV backdrop only).</summary>
    public const int FallbackMinWidth = 640;
    public const double FallbackMinAspect = 1.3;

    /// <summary>
    /// v1.58 TV backdrop fallback when a title has no wallpaper and no screenshot passes <see cref="HeroCandidates"/> (Soukou Akki
    /// Muramasa's are all 1024×576, under the 1200 px minimum, so its scene fell back to the plain theme): landscape screenshots of
    /// the same title at least 640 px wide, same content filter, safest and largest first. Portrait or square images never qualify.
    /// </summary>
    public static IEnumerable<VndbImage> FallbackCandidates(IEnumerable<VndbImage>? shots)
    {
        var hero = HeroCandidates(shots ?? []).Select(s => s.Url).ToHashSet(StringComparer.Ordinal);
        return Gallery(shots).Where(s => !hero.Contains(s.Url) && (!ArtFilter.HideNsfw || (s.Sexual < 0.5 && s.Violence < 0.5))
            && s.Width >= FallbackMinWidth && (double)s.Width / s.Height >= FallbackMinAspect)
            .OrderBy(s => Math.Round(s.Sexual + s.Violence, 1)).ThenByDescending(s => s.Width);
    }
}

/// <summary>Language lists for display.</summary>
public static class LanguageOrder
{
    private static readonly string[] Preferred = ["en", "ru"];

    /// <summary>Deduplicated codes with English and Russian first (when present), then the rest in their given order.</summary>
    public static List<string> Order(IEnumerable<string> codes)
    {
        var distinct = codes.Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c.Trim())
            .DistinctBy(c => c, StringComparer.OrdinalIgnoreCase).ToList();
        return distinct.OrderBy(c => Array.FindIndex(Preferred, p => p.Equals(c, StringComparison.OrdinalIgnoreCase)) is int i and >= 0 ? i : Preferred.Length)
            .ToList(); // OrderBy is stable
    }

    /// <summary>Display names in that order, e.g. "English · Russian · Japanese".</summary>
    public static List<string> DisplayNames(IEnumerable<string> codes) =>
        Order(codes).Select(LanguageNames.Display).Distinct().ToList();
}

/// <summary>
/// The compact language row (v1.6): English and Russian first when available, otherwise the first available languages,
/// and the remainder behind a "+N" disclosure.
/// </summary>
public static class LanguageRow
{
    /// <summary>How many languages lead the row when neither English nor Russian is available.</summary>
    public const int FallbackLead = 2;

    public static (List<string> Lead, List<string> Others) Split(IEnumerable<string> codes)
    {
        var ordered = LanguageOrder.Order(codes);
        int preferred = ordered.TakeWhile(c => c.Equals("en", StringComparison.OrdinalIgnoreCase) || c.Equals("ru", StringComparison.OrdinalIgnoreCase)).Count();
        int lead = preferred > 0 ? preferred : Math.Min(FallbackLead, ordered.Count);
        return (ordered.Take(lead).ToList(), ordered.Skip(lead).ToList());
    }
}

/// <summary>Readable release facts and the order releases are offered in.</summary>
public static class ReleaseInfo
{
    private static readonly Dictionary<string, string> PlatformNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["win"] = "Windows", ["lin"] = "Linux", ["mac"] = "macOS", ["web"] = "Web", ["ios"] = "iOS", ["and"] = "Android", ["mob"] = "Mobile",
        ["psv"] = "PS Vita", ["psp"] = "PSP", ["ps1"] = "PlayStation", ["ps2"] = "PS2", ["ps3"] = "PS3", ["ps4"] = "PS4", ["ps5"] = "PS5",
        ["swi"] = "Switch", ["nds"] = "Nintendo DS", ["n3d"] = "3DS", ["wii"] = "Wii", ["wiu"] = "Wii U", ["gba"] = "Game Boy Advance", ["gbc"] = "Game Boy Color",
        ["xb1"] = "Xbox One", ["xbo"] = "Xbox", ["x36"] = "Xbox 360", ["xxs"] = "Xbox Series", ["drc"] = "Dreamcast", ["sat"] = "Saturn",
        ["dvd"] = "DVD player", ["bdp"] = "Blu-ray player", ["p98"] = "PC-98", ["x68"] = "X68000", ["fmt"] = "FM Towns", ["msx"] = "MSX",
        ["pce"] = "PC Engine", ["pcf"] = "PC-FX", ["sfc"] = "Super Famicom", ["smd"] = "Mega Drive", ["tdo"] = "3DO", ["vnd"] = "VNDS", ["oth"] = "Other",
    };

    public static string Platform(string code) => PlatformNames.TryGetValue(code, out var n) ? n : code;

    public static bool IsWindows(VndbRelease r) => r.Platforms.Any(p => p.Equals("win", StringComparison.OrdinalIgnoreCase));
    public static bool HasLanguage(VndbRelease r, string code) => r.Languages.Any(l => !l.Mtl && l.Code.Equals(code, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Offer order for the advanced release picker: the Steam AppID match, then Windows releases in English or Russian,
    /// other Windows releases, then everything else; official releases before patches; newest first within a group.
    /// </summary>
    public static List<VndbRelease> Rank(IEnumerable<VndbRelease> releases, int? steamAppId = null) =>
        releases
            .OrderByDescending(r => steamAppId is int a && r.SteamAppIds.Contains(a))
            .ThenBy(r => IsWindows(r) ? (HasLanguage(r, "en") || HasLanguage(r, "ru") ? 0 : 1) : (HasLanguage(r, "en") || HasLanguage(r, "ru") ? 2 : 3))
            .ThenBy(r => r.Patch ? 1 : 0)
            .ThenByDescending(r => SortableDate(r.Released))
            .ToList();

    private static string SortableDate(string? d) => string.IsNullOrWhiteSpace(d) || d == "tba" ? "0000" : d;

    /// <summary>"Windows · English, Russian · 2017-08-04 · Fan patch" — enough to tell similar entries apart.</summary>
    public static string Describe(VndbRelease r)
    {
        var parts = new List<string>();
        parts.Add(r.Platforms.Count == 0 ? "Platform unknown" : string.Join(", ", r.Platforms.Select(Platform)));
        var langs = LanguageOrder.Order(r.Languages.Select(l => l.Code))
            .Select(c => LanguageNames.Display(c) + (r.Languages.Any(l => l.Code.Equals(c, StringComparison.OrdinalIgnoreCase) && l.Mtl) ? " (machine translation)" : ""))
            .ToList();
        parts.Add(langs.Count == 0 ? "Languages unknown" : string.Join(", ", langs));
        parts.Add(FormatDate(r.Released));
        var flags = new List<string>();
        if (r.Patch) flags.Add("Patch");
        if (!r.Official) flags.Add("Unofficial");
        if (r.Freeware) flags.Add("Freeware");
        if (r.MinAge is int age && age >= 18) flags.Add("18+");
        if (flags.Count > 0) parts.Add(string.Join(", ", flags));
        return string.Join(" · ", parts);
    }

    /// <summary>"2017-08-04" → "4 Aug 2017"; partial dates stay partial; "tba"/missing → "Date unknown".</summary>
    public static string FormatDate(string? d)
    {
        if (string.IsNullOrWhiteSpace(d) || d == "tba") return "Date unknown";
        if (DateTime.TryParseExact(d, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var full)) return full.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
        if (DateTime.TryParseExact(d, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var month)) return month.ToString("MMM yyyy", CultureInfo.InvariantCulture);
        return d;
    }
}
