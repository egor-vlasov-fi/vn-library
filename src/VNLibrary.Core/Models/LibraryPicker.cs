using VNLibrary.Core.Vndb;

namespace VNLibrary.Core.Models;

/// <summary>v1.18 picker: install availability.</summary>
public enum PickInstall { Any, Installed, NotInstalled }

/// <summary>v1.18 picker: where a language must be available.</summary>
public enum PickLanguageScope
{
    /// <summary>The installed edition has it (edition override, or the linked VNDB release).</summary>
    ThisEdition,
    /// <summary>This edition or any other release of the work.</summary>
    AnyRelease,
}

/// <summary>v1.18 picker: estimated length bands (VNDB's own categories).</summary>
public enum PickLength { Any, UnderTen, TenToThirty, ThirtyToFifty, OverFifty }

/// <summary>Which picker filter (for explanations and "remove this filter" suggestions).</summary>
public enum PickFilterKind { Status, NeverPlayed, Install, Language, Length, Tag }

/// <summary>
/// v1.18 "Pick from my library" filters. Independent of the Library search and shelf filter (opening the picker never changes
/// what the Library shows). All active filters must match (AND). Not saved.
/// </summary>
public sealed record PickerFilter
{
    public StatusChoice Status { get; init; } = StatusChoice.All;
    /// <summary>Only editions never launched (no launch history, no measured play time). Independent of the Plan to read status.</summary>
    public bool NeverPlayed { get; init; }
    public PickInstall Install { get; init; } = PickInstall.Any;
    /// <summary>VNDB language code, or null for any language.</summary>
    public string? Language { get; init; }
    public PickLanguageScope LanguageScope { get; init; } = PickLanguageScope.ThisEdition;
    public PickLength Length { get; init; } = PickLength.Any;
    /// <summary>A cached VNDB tag name, or null for any.</summary>
    public string? Tag { get; init; }

    public static readonly PickerFilter None = new();

    public bool IsActive(PickFilterKind k) => k switch
    {
        PickFilterKind.Status => !Status.IsAll,
        PickFilterKind.NeverPlayed => NeverPlayed,
        PickFilterKind.Install => Install != PickInstall.Any,
        PickFilterKind.Language => Language is not null,
        PickFilterKind.Length => Length != PickLength.Any,
        PickFilterKind.Tag => Tag is not null,
        _ => false,
    };

    public IEnumerable<PickFilterKind> Active => Enum.GetValues<PickFilterKind>().Where(IsActive);
    public bool AnyActive => Active.Any();

    /// <summary>This filter with one part reset to "any".</summary>
    public PickerFilter Without(PickFilterKind k) => k switch
    {
        PickFilterKind.Status => this with { Status = StatusChoice.All },
        PickFilterKind.NeverPlayed => this with { NeverPlayed = false },
        PickFilterKind.Install => this with { Install = PickInstall.Any },
        PickFilterKind.Language => this with { Language = null },
        PickFilterKind.Length => this with { Length = PickLength.Any },
        PickFilterKind.Tag => this with { Tag = null },
        _ => this,
    };

    // ---- Labels (filter buttons and explanations) ----

    public string StatusLabel => Status.Label;
    public string PlayedLabel => NeverPlayed ? "Never played" : "Played or not";
    public string InstallLabel => Install switch { PickInstall.Installed => "Installed", PickInstall.NotInstalled => "Not installed", _ => "Installed or not" };
    public string LanguageLabel => Language is null ? "Any language"
        : $"{LanguageNames.Display(Language)}{(LanguageScope == PickLanguageScope.ThisEdition ? " · this edition" : " · any release")}";
    public string LengthLabel => PickerText.Length(Length);
    public string TagLabel => Tag ?? "Any tag";

    public string Label(PickFilterKind k) => k switch
    {
        PickFilterKind.Status => StatusLabel,
        PickFilterKind.NeverPlayed => PlayedLabel,
        PickFilterKind.Install => InstallLabel,
        PickFilterKind.Language => LanguageLabel,
        PickFilterKind.Length => LengthLabel,
        _ => TagLabel,
    };
}

public static class PickerText
{
    public static string Length(PickLength l) => l switch
    {
        PickLength.UnderTen => "Under 10 h",
        PickLength.TenToThirty => "10–30 h",
        PickLength.ThirtyToFifty => "30–50 h",
        PickLength.OverFifty => "Over 50 h",
        _ => "Any length",
    };

    public static string Kind(PickFilterKind k) => k switch
    {
        PickFilterKind.Status => "status",
        PickFilterKind.NeverPlayed => "Never played",
        PickFilterKind.Install => "install",
        PickFilterKind.Language => "language",
        PickFilterKind.Length => "length",
        _ => "tag",
    };
}

/// <summary>One match with the short reasons it was picked (one per active filter, or a summary when no filter is set).</summary>
public sealed record PickMatch(LibraryEntry Entry, IReadOnlyList<string> Reasons)
{
    public string Reason => string.Join(" · ", Reasons);
}

/// <summary>Editions left out only because they lack the data a filter needs, with how to include them.</summary>
public sealed record PickMissing(PickFilterKind Kind, int Count, string Hint);

/// <summary>A way out of zero results: drop one filter and see this many matches.</summary>
public sealed record PickRelax(PickFilterKind Kind, string Label, int Matches)
{
    public string MatchesText => Matches == 1 ? "1 match" : $"{Matches} matches";
}

public sealed record PickResult(IReadOnlyList<PickMatch> Matches, IReadOnlyList<PickMissing> Missing, IReadOnlyList<PickRelax> Relax, int LibraryCount);

/// <summary>
/// v1.18 "Pick from my library": filters the local library with cached data only (works offline). Order is predictable:
/// title, then edition, then id. Entries lacking the data a filter needs are excluded and counted, with a hint.
/// </summary>
public static class LibraryPicker
{
    private enum Verdict { Match, Fail, NoData }

    public static PickResult Run(IReadOnlyCollection<LibraryEntry> library, PickerFilter f, Func<LibraryEntry, InstallState>? install = null)
    {
        install ??= InstallCheck.Of;
        var cache = new Dictionary<Guid, InstallState>();
        InstallState Inst(LibraryEntry e) => cache.TryGetValue(e.Id, out var s) ? s : cache[e.Id] = install(e);

        var matches = new List<PickMatch>();
        var missing = new Dictionary<PickFilterKind, int>();
        foreach (var e in Ordered(library))
        {
            var reasons = new List<string>();
            bool ok = true;
            PickFilterKind? lacking = null;
            foreach (var k in f.Active)
            {
                var (v, why) = Check(e, f, k, Inst);
                if (v == Verdict.Match) { reasons.Add(why!); continue; }
                ok = false;
                if (v == Verdict.NoData) lacking ??= k;
                else { lacking = null; break; } // a real mismatch: not "missing data"
            }
            if (ok)
            {
                if (reasons.Count == 0) reasons.AddRange(Summary(e, Inst(e)));
                matches.Add(new PickMatch(e, reasons));
            }
            else if (lacking is { } lk) missing[lk] = missing.GetValueOrDefault(lk) + 1;
        }

        var miss = missing.OrderBy(m => m.Key).Select(m => new PickMissing(m.Key, m.Value, Hint(m.Key, f, m.Value))).ToList();
        var relax = new List<PickRelax>();
        if (matches.Count == 0)
            foreach (var k in f.Active)
            {
                var loose = f.Without(k);
                int n = Ordered(library).Count(e => loose.Active.All(x => Check(e, loose, x, Inst).Item1 == Verdict.Match));
                relax.Add(new PickRelax(k, $"Remove “{f.Label(k)}”", n));
            }
        return new PickResult(matches, miss, relax.OrderByDescending(r => r.Matches).ToList(), library.Count);
    }

    /// <summary>One eligible match at random; avoids repeating <paramref name="previous"/> when there is another choice.</summary>
    public static PickMatch? Surprise(IReadOnlyList<PickMatch> matches, Random rng, Guid? previous = null)
    {
        if (matches.Count == 0) return null;
        var pool = matches.Count > 1 && previous is Guid p ? matches.Where(m => m.Entry.Id != p).ToList() : matches.ToList();
        return pool[rng.Next(pool.Count)];
    }

    public static IEnumerable<LibraryEntry> Ordered(IEnumerable<LibraryEntry> library) =>
        library.OrderBy(e => e.Title, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(e => e.Edition, StringComparer.CurrentCultureIgnoreCase).ThenBy(e => e.Id);

    // ---- Data helpers (shared with the filter menus) ----

    public static bool NeverPlayed(LibraryEntry e) => e.LastPlayedUtc is null && e.PlayTimeSeconds is not > 0;

    /// <summary>Languages of the installed edition: the user's override, or the linked VNDB release's; null when not recorded.</summary>
    public static IReadOnlyList<string>? EditionLanguages(LibraryEntry e)
    {
        if (e.LanguageOverride is { Count: > 0 } o) return o;
        if (e.Vndb is { LanguagesFromRelease: true, Languages.Count: > 0 } d) return d.Languages.Select(l => l.Code).ToList();
        return null;
    }

    /// <summary>Languages of the work across all releases (cached VNDB data); null when unknown.</summary>
    public static IReadOnlyList<string>? WorkLanguages(LibraryEntry e)
    {
        var x = Extras(e);
        if (x is { WorkLanguages.Count: > 0 }) return x.WorkLanguages;
        if (e.Vndb is { LanguagesFromRelease: false, Languages.Count: > 0 } d) return d.Languages.Select(l => l.Code).ToList();
        return null;
    }

    /// <summary>The cached picker data, only when it belongs to the currently linked work.</summary>
    public static VndbExtras? Extras(LibraryEntry e) => e.VndbExtra is { } x && x.VnId == e.VndbId ? x : null;

    /// <summary>Estimated length in minutes: VNDB's vote average, else the middle of its category; null when unknown.</summary>
    public static (int Minutes, bool FromVotes)? LengthOf(LibraryEntry e)
    {
        if (Extras(e) is not { } x) return null;
        if (x.LengthMinutes is int m and > 0) return (m, true);
        return x.LengthCategory switch
        {
            1 => (60, false), 2 => (6 * 60, false), 3 => (20 * 60, false), 4 => (40 * 60, false), 5 => (60 * 60, false),
            _ => null,
        };
    }

    public static PickLength Band(int minutes) => minutes switch
    {
        < 10 * 60 => PickLength.UnderTen,
        < 30 * 60 => PickLength.TenToThirty,
        <= 50 * 60 => PickLength.ThirtyToFifty,
        _ => PickLength.OverFifty,
    };

    public static string LengthText(LibraryEntry e) => LengthOf(e) is { } l
        ? l.FromVotes ? $"≈ {Math.Max(1, (int)Math.Round(l.Minutes / 60.0))} h" : CategoryText(Extras(e)!.LengthCategory)
        : "length unknown";

    private static string CategoryText(int? c) => c switch
    {
        1 => "Very short (under 2 h)", 2 => "Short (2–10 h)", 3 => "Medium (10–30 h)", 4 => "Long (30–50 h)", 5 => "Very long (over 50 h)", _ => "length unknown",
    };

    public static IReadOnlyList<string>? Tags(LibraryEntry e) => Extras(e) is { Tags.Count: > 0 } x ? x.Tags : null;

    /// <summary>Tags offered in the filter: every cached tag, most common first.</summary>
    public static List<(string Tag, int Count)> TagChoices(IEnumerable<LibraryEntry> library) =>
        library.SelectMany(e => Tags(e) ?? []).GroupBy(t => t, StringComparer.OrdinalIgnoreCase)
            .Select(g => (g.First(), g.Count())).OrderByDescending(x => x.Item2).ThenBy(x => x.Item1, StringComparer.CurrentCultureIgnoreCase).ToList();

    /// <summary>Languages offered in the filter: every language known for the library, editions' own first in each count.</summary>
    public static List<(string Code, int Edition, int Other)> LanguageChoices(IEnumerable<LibraryEntry> library)
    {
        var counts = new Dictionary<string, (int Ed, int Other)>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in library)
        {
            var ed = EditionLanguages(e)?.ToHashSet(StringComparer.OrdinalIgnoreCase) ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in ed) { var v = counts.GetValueOrDefault(c); counts[c] = (v.Ed + 1, v.Other); }
            foreach (var c in (WorkLanguages(e) ?? []).Where(c => !ed.Contains(c)).Distinct(StringComparer.OrdinalIgnoreCase))
            { var v = counts.GetValueOrDefault(c); counts[c] = (v.Ed, v.Other + 1); }
        }
        return LanguageOrder.Order(counts.Keys).Select(c => (c, counts[c].Ed, counts[c].Other))
            .OrderByDescending(x => x.Item2 + x.Item3 > 0 && (x.c.Equals("en", StringComparison.OrdinalIgnoreCase) || x.c.Equals("ru", StringComparison.OrdinalIgnoreCase)))
            .ThenByDescending(x => x.Item2).ThenByDescending(x => x.Item3).ToList();
    }

    // ---- Matching ----

    private static (Verdict, string?) Check(LibraryEntry e, PickerFilter f, PickFilterKind k, Func<LibraryEntry, InstallState> inst)
    {
        switch (k)
        {
            case PickFilterKind.Status:
                return e.ReadingStatus == f.Status.Status ? (Verdict.Match, ReadingStatusText.Name(e.ReadingStatus)) : (Verdict.Fail, null);
            case PickFilterKind.NeverPlayed:
                return NeverPlayed(e) ? (Verdict.Match, "Never played") : (Verdict.Fail, null);
            case PickFilterKind.Install:
            {
                var s = inst(e);
                if (s == InstallState.Unknown) return (Verdict.NoData, null);
                bool want = f.Install == PickInstall.Installed;
                return (s == InstallState.Installed) == want ? (Verdict.Match, want ? "Installed" : InstallCheck.Label(e, s)) : (Verdict.Fail, null);
            }
            case PickFilterKind.Language:
            {
                var code = f.Language!;
                var name = LanguageNames.Display(code);
                var ed = EditionLanguages(e);
                bool inEdition = ed?.Contains(code, StringComparer.OrdinalIgnoreCase) == true;
                if (inEdition) return (Verdict.Match, $"{name} in this edition");
                if (f.LanguageScope == PickLanguageScope.ThisEdition) return ed is null ? (Verdict.NoData, null) : (Verdict.Fail, null);
                var work = WorkLanguages(e);
                if (work?.Contains(code, StringComparer.OrdinalIgnoreCase) == true)
                    return (Verdict.Match, ed is null ? $"{name} in a release of this work (edition not recorded)" : $"{name} in another release, not this edition");
                return ed is null && work is null ? (Verdict.NoData, null) : (Verdict.Fail, null);
            }
            case PickFilterKind.Length:
            {
                if (LengthOf(e) is not { } l) return (Verdict.NoData, null);
                return Band(l.Minutes) == f.Length ? (Verdict.Match, LengthText(e)) : (Verdict.Fail, null);
            }
            default:
            {
                var tags = Tags(e);
                if (tags is null) return (Verdict.NoData, null);
                return tags.Contains(f.Tag!, StringComparer.OrdinalIgnoreCase) ? (Verdict.Match, $"Tagged {f.Tag}") : (Verdict.Fail, null);
            }
        }
    }

    /// <summary>No filter set: what is useful to know when choosing (status, played, availability, length when cached).</summary>
    private static IEnumerable<string> Summary(LibraryEntry e, InstallState s)
    {
        yield return ReadingStatusText.Name(e.ReadingStatus);
        if (NeverPlayed(e)) yield return "Never played";
        yield return InstallCheck.Label(e, s);
        if (LengthOf(e) is not null) yield return LengthText(e);
    }

    private static string Hint(PickFilterKind k, PickerFilter f, int n)
    {
        string games = n == 1 ? "1 game" : $"{n} games";
        string verb = n == 1 ? "has" : "have";
        return k switch
        {
            PickFilterKind.Install => $"{games} left out: Steam hasn't recorded where {(n == 1 ? "it is" : "they are")} installed. Choose “Installed or not” to include {(n == 1 ? "it" : "them")}.",
            PickFilterKind.Language when f.LanguageScope == PickLanguageScope.ThisEdition =>
                $"{games} left out: the installed edition's languages aren't recorded. Choose “any release”, or set the edition's languages in Edit details.",
            PickFilterKind.Language => $"{games} left out: no language data cached. Link {(n == 1 ? "it" : "them")} to VNDB, or choose “Any language”.",
            PickFilterKind.Length => $"{games} {verb} no cached length. Choose “Any length”, or update details from VNDB while online.",
            PickFilterKind.Tag => $"{games} {verb} no cached tags. Choose “Any tag”, or update details from VNDB while online.",
            _ => $"{games} left out for missing data.",
        };
    }
}
