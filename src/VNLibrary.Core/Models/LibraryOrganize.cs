using System.Globalization;
using System.Text;
using VNLibrary.Core.Steam;

namespace VNLibrary.Core.Models;

/// <summary>Library search (v1.5): every term must appear in one of the edition's names.</summary>
public static class LibrarySearch
{
    /// <summary>
    /// Names searched: display title, the title it was imported with, the user's aliases, cached VNDB titles (work,
    /// original script, release), plus edition, source and AppID / VNDB id.
    /// </summary>
    public static IEnumerable<string> Names(LibraryEntry e)
    {
        yield return e.Title;
        if (!string.IsNullOrWhiteSpace(e.ImportedTitle)) yield return e.ImportedTitle!;
        if (e.Aliases is { } a) foreach (var x in a) if (!string.IsNullOrWhiteSpace(x)) yield return x;
        if (e.Vndb is { } d)
        {
            yield return d.Title;
            if (d.OriginalTitle is { } o) yield return o;
            if (d.ReleaseTitle is { } r) yield return r;
        }
    }

    public static bool Matches(LibraryEntry e, string? query)
    {
        if (string.IsNullOrWhiteSpace(query)) return true;
        var names = Names(e).Where(n => !string.IsNullOrWhiteSpace(n)).ToList();
        var extra = $"{e.Edition} {(e.Source == EntrySource.Steam ? "Steam" : "Local")} {e.SteamAppId} {e.VndbId}";
        var hay = string.Join(" \u0001 ", names.Append(extra));
        var compact = string.Join("\u0001", names.Select(Compact));
        var terms = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        // Each term matches as typed, or ignoring spaces, punctuation and accents ("subahibi" finds "Suba Hibi").
        return terms.All(t => hay.Contains(t, StringComparison.CurrentCultureIgnoreCase)
                              || (Compact(t) is { Length: > 0 } ct && compact.Contains(ct, StringComparison.Ordinal)));
    }

    /// <summary>Lower-case letters and digits only, accents removed.</summary>
    public static string Compact(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch));
        }
        return sb.ToString();
    }

    /// <summary>"Also known as" text box ↔ list: one alias per line or comma-separated; blanks and duplicates dropped.</summary>
    public static List<string>? ParseAliases(string? text)
    {
        var list = (text ?? "").Split(['\n', '\r', ',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(x => x.Length > 0).Distinct(StringComparer.CurrentCultureIgnoreCase).ToList();
        return list.Count == 0 ? null : list;
    }
}

/// <summary>Shelf filters (v1.5): favorites and reading status. Combined with AND; statuses with OR.</summary>
public sealed record LibraryFilter(bool FavoritesOnly = false, IReadOnlySet<ReadingStatus?>? Statuses = null)
{
    public static readonly LibraryFilter None = new();
    public bool IsActive => FavoritesOnly || Statuses is { Count: > 0 };

    public bool Matches(LibraryEntry e) =>
        (!FavoritesOnly || e.Favorite) && (Statuses is not { Count: > 0 } s || s.Contains(e.ReadingStatus));

    /// <summary>
    /// v1.17 status picker (beside search): one choice — All, one status, or No status. Keeps the favorites part, so the picker
    /// and the full filter menu work together. Filtering never changes an edition's status.
    /// </summary>
    public LibraryFilter WithStatus(StatusChoice choice) => this with
    {
        Statuses = choice.IsAll ? null : new HashSet<ReadingStatus?> { choice.Status },
    };

    /// <summary>The status part as one picker choice; null when several statuses are ticked in the full filter menu.</summary>
    public StatusChoice? StatusPick => Statuses switch
    {
        null or { Count: 0 } => StatusChoice.All,
        { Count: 1 } s => StatusChoice.Of(s.First()),
        _ => null,
    };

    public bool HasStatusFilter => Statuses is { Count: > 0 };

    /// <summary>"Reading", "No status", "Reading, On hold" or "All statuses".</summary>
    public string StatusLabel => Statuses is { Count: > 0 } s
        ? string.Join(", ", s.OrderBy(ReadingStatusText.Order).Select(ReadingStatusText.Name))
        : "All statuses";

    /// <summary>Short label for the filter button: "Favorites · Reading, On hold".</summary>
    public string Describe()
    {
        var parts = new List<string>();
        if (FavoritesOnly) parts.Add("Favorites");
        if (Statuses is { Count: > 0 } s)
            parts.Add(string.Join(", ", s.OrderBy(ReadingStatusText.Order).Select(ReadingStatusText.Name)));
        return parts.Count == 0 ? "All" : string.Join(" · ", parts);
    }
}

/// <summary>v1.17 one entry of the status picker: All, a status, or No status.</summary>
public readonly record struct StatusChoice(bool IsAll, ReadingStatus? Status)
{
    public static readonly StatusChoice All = new(true, null);
    public static readonly StatusChoice NoStatus = new(false, null);
    public static StatusChoice Of(ReadingStatus? s) => new(false, s);
    /// <summary>All, Reading, On hold, Finished, Plan to read, No status.</summary>
    public static IReadOnlyList<StatusChoice> Picker { get; } =
        [All, .. ReadingStatusText.All.Select(s => Of(s)), NoStatus];
    public string Label => IsAll ? "All statuses" : ReadingStatusText.Name(Status);
}

public static class ReadingStatusText
{
    /// <summary>v1.15 menu and filter order: Reading, On hold, Finished, Plan to read.</summary>
    public static readonly IReadOnlyList<ReadingStatus> All = [ReadingStatus.Reading, ReadingStatus.OnHold, ReadingStatus.Finished, ReadingStatus.PlanToRead];

    public static string Name(ReadingStatus? s) => s switch
    {
        ReadingStatus.Reading => "Reading",
        ReadingStatus.OnHold => "On hold",
        ReadingStatus.Finished => "Finished",
        ReadingStatus.PlanToRead => "Plan to read",
        _ => "No status",
    };

    /// <summary>Position in <see cref="All"/>; "no status" last.</summary>
    public static int Order(ReadingStatus? s) => s is { } v ? ((IList<ReadingStatus>)All).IndexOf(v) : 99;
}

/// <summary>
/// One action per physical press: key auto-repeat or a held button produces repeated "down" events, and only the first
/// counts until an "up" is seen. Thread-safe.
/// </summary>
public sealed class PressEdge
{
    private int _down;
    /// <summary>True for the first down of a press.</summary>
    public bool Down() => Interlocked.Exchange(ref _down, 1) == 0;
    public void Up() => Interlocked.Exchange(ref _down, 0);
    public bool IsDown => Volatile.Read(ref _down) == 1;
}

/// <summary>A screenshot in "My screenshots": a VN Library capture or one of Steam's own (read-only).</summary>
public sealed record PersonalShot(string Path, DateTime TakenUtc, bool FromSteam)
{
    public string SourceLabel => FromSteam ? "Steam" : "VN Library";
}

public static class PersonalScreenshots
{
    /// <summary>File name for a new capture: local time, sortable, unique to the millisecond (a counter is added if needed).</summary>
    public static string NewCapturePath(string dir, DateTime localNow)
    {
        var name = $"{localNow:yyyy-MM-dd_HH-mm-ss-fff}";
        var path = Path.Combine(dir, name + ".png");
        for (int i = 2; File.Exists(path); i++) path = Path.Combine(dir, $"{name}_{i}.png");
        return path;
    }

    /// <summary>VN Library captures (PNG) and, when given, Steam's screenshots for the edition; newest first.</summary>
    public static List<PersonalShot> List(string captureDir, string? steamDir)
    {
        var list = new List<PersonalShot>();
        void Add(string? dir, string pattern, bool steam)
        {
            if (dir is null || !Directory.Exists(dir)) return;
            try
            {
                foreach (var f in Directory.EnumerateFiles(dir, pattern, SearchOption.TopDirectoryOnly))
                    list.Add(new PersonalShot(f, File.GetLastWriteTimeUtc(f), steam));
            }
            catch (Exception ex) { Log.Warn($"Couldn't list screenshots in {dir}: {ex.Message}"); }
        }
        Add(captureDir, "*.png", false);
        Add(steamDir, "*.jpg", true);
        Add(steamDir, "*.png", true);
        return list.OrderByDescending(s => s.TakenUtc).ToList();
    }
}

/// <summary>
/// Finds Steam's own screenshots for an AppID (read-only): <c>userdata\&lt;account&gt;\760\remote\&lt;appid&gt;\screenshots</c>.
/// The account is the most recent Steam login (loginusers.vdf); when that can't be read, a folder is used only if exactly
/// one account has screenshots for the game, so another user's pictures are never shown by guesswork.
/// </summary>
public static class SteamScreenshots
{
    private const ulong SteamId64Base = 76561197960265728UL;

    public static string? FindFolder(string? steamRoot, int appId)
    {
        if (string.IsNullOrWhiteSpace(steamRoot) || appId <= 0) return null;
        var userdata = Path.Combine(steamRoot, "userdata");
        if (!Directory.Exists(userdata)) return null;
        string Folder(string account) => Path.Combine(userdata, account, "760", "remote", appId.ToString(CultureInfo.InvariantCulture), "screenshots");
        try
        {
            if (MostRecentAccount(steamRoot) is { } acct)
                return Directory.Exists(Folder(acct)) ? Folder(acct) : null;
            var hits = Directory.EnumerateDirectories(userdata).Select(Path.GetFileName).Where(a => a is not null && a.All(char.IsDigit))
                .Select(a => Folder(a!)).Where(Directory.Exists).ToList();
            return hits.Count == 1 ? hits[0] : null;
        }
        catch (Exception ex) { Log.Warn($"Steam screenshots lookup failed for {appId}: {ex.Message}"); return null; }
    }

    /// <summary>Account id (userdata folder name) of the most recent login, or null.</summary>
    public static string? MostRecentAccount(string steamRoot)
    {
        var file = Path.Combine(steamRoot, "config", "loginusers.vdf");
        if (!File.Exists(file)) return null;
        try
        {
            var users = VdfParser.ParseFile(file);
            var node = users.IsObject && string.Equals(users.Key, "users", StringComparison.OrdinalIgnoreCase) ? users : users["users"] ?? users;
            var recent = node.Children.FirstOrDefault(u => u.GetString("MostRecent") == "1") ?? (node.Children.Count == 1 ? node.Children[0] : null);
            if (recent is null || !ulong.TryParse(recent.Key, out var id64) || id64 <= SteamId64Base) return null;
            return (id64 - SteamId64Base).ToString(CultureInfo.InvariantCulture);
        }
        catch (Exception ex) { Log.Warn($"Couldn't read loginusers.vdf: {ex.Message}"); return null; }
    }
}
