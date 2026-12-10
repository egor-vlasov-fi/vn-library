using VNLibrary.Core.Inbox;

namespace VNLibrary.Core.Models;

/// <summary>v1.43 Settings › TV Mode › Want to read poster action.</summary>
public static class WantPosterAction
{
    /// <summary>A / left click on a poster opens the title's Details page (default).</summary>
    public const string Details = "Details";
    /// <summary>A / left click focuses the actions panel beside the posters (the behaviour before v1.43).</summary>
    public const string Actions = "Actions";

    public static string Normalize(string? saved) =>
        string.Equals(saved?.Trim(), Actions, StringComparison.OrdinalIgnoreCase) ? Actions : Details;

    public static bool OpensDetails(string? saved) => Normalize(saved) == Details;
}

/// <summary>v1.43 the main button of a saved title's Details: Play when an edition can be started, else the shelf's own action.</summary>
public static class WantPlay
{
    /// <summary>
    /// The library edition Play starts, or null (then the saved title's usual action: Open in Library, Import, View on Steam…).
    /// A full edition that can be launched (installed, or a Steam edition whose install state isn't recorded) wins; a demo is only
    /// chosen when the library has no full edition of the work at all ("Play demo"). An owned full game that isn't installed is
    /// left to Open in Library, which says why it can't start, rather than offering its demo.
    /// </summary>
    public static LibraryEntry? Pick(IEnumerable<LibraryEntry> editions, Func<LibraryEntry, InstallState> install)
    {
        var all = editions.ToList();
        static IEnumerable<LibraryEntry> Recent(IEnumerable<LibraryEntry> l) => l.OrderByDescending(e => e.LastPlayedUtc ?? DateTime.MinValue);
        var full = all.Where(e => !e.IsDemo).ToList();
        if (full.Count > 0) return Recent(full).FirstOrDefault(e => InstallCheck.CanLaunch(install(e)));
        return Recent(all.Where(e => e.IsDemo)).FirstOrDefault(e => InstallCheck.CanLaunch(install(e)));
    }
}

/// <summary>v1.43 My Profile's numbers. Counted per work, never per edition; see <see cref="ProfileStats.Explanation"/>.</summary>
public sealed record ProfileStats(int Completed, int Reading, int WantToRead, long PlaySeconds, int Works, int Editions, int DemoOnly)
{
    public const string Explanation =
        "Counted per title: editions linked to the same VNDB work count once. Completed and Currently reading use the status you set " +
        "(Finished, Reading) on a full edition; a demo never counts as the title. Play time adds every edition and demo once " +
        "(Steam's own total for Steam editions).";

    /// <summary>
    /// <paramref name="playSeconds"/> is the play time shown for an edition (Steam's figure for Steam editions). Two editions on the
    /// same Steam AppID share Steam's one total, so it is taken once.
    /// </summary>
    public static ProfileStats Compute(IEnumerable<LibraryEntry> library, IEnumerable<WantToReadItem> want, Func<LibraryEntry, long?> playSeconds)
    {
        var lib = library.ToList();
        var works = lib.GroupBy(WorkKey, StringComparer.OrdinalIgnoreCase).ToList();
        int completed = 0, reading = 0, demoOnly = 0;
        foreach (var w in works)
        {
            var full = w.Where(e => !e.IsDemo).ToList();
            if (full.Count == 0) { demoOnly++; continue; }
            if (full.Any(e => e.ReadingStatus == ReadingStatus.Finished)) completed++;
            else if (full.Any(e => e.ReadingStatus == ReadingStatus.Reading)) reading++;
        }
        long play = 0;
        foreach (var g in lib.GroupBy(e => e.Source == EntrySource.Steam && e.SteamAppId is int app ? $"steam:{app}" : $"entry:{e.Id}"))
            play += g.Max(e => Math.Max(0, playSeconds(e) ?? 0));
        int saved = want.Select(i => Models.WantToRead.NormalizeId(i.VnId)).Where(i => i is not null).Distinct().Count();
        return new ProfileStats(completed, reading, saved, play, works.Count - demoOnly, lib.Count, demoOnly);
    }

    /// <summary>v1.44 one title's play time: its editions added, editions on one Steam AppID counted once (as in <see cref="Compute"/>).</summary>
    public static long WorkPlaySeconds(IEnumerable<LibraryEntry> editions, Func<LibraryEntry, long?> playSeconds) =>
        editions.GroupBy(e => e.Source == EntrySource.Steam && e.SteamAppId is int app ? $"steam:{app}" : $"entry:{e.Id}")
            .Sum(g => g.Max(e => Math.Max(0, playSeconds(e) ?? 0)));

    /// <summary>v1.44 My Profile's Favorite VN (a work key, <see cref="WorkKey"/>): the edition that stands for it (a full edition,
    /// the most recently played first), or null when nothing in the library is that work any more.</summary>
    public static LibraryEntry? FavoriteEdition(IEnumerable<LibraryEntry> library, string? workKey, Func<LibraryEntry, DateTime?> lastPlayed) =>
        string.IsNullOrWhiteSpace(workKey) ? null
            : library.Where(e => string.Equals(WorkKey(e), workKey, StringComparison.OrdinalIgnoreCase))
                .OrderBy(e => e.IsDemo).ThenByDescending(e => lastPlayed(e) ?? DateTime.MinValue).ThenBy(e => e.AddedUtc).FirstOrDefault();

    /// <summary>The work an edition belongs to: its VNDB id, or (not linked) the edition itself.</summary>
    public static string WorkKey(LibraryEntry e) => Models.WantToRead.NormalizeId(e.VndbId) ?? $"entry:{e.Id}";

    /// <summary>The most recently played titles, one row per work (its latest edition), newest first.</summary>
    public static List<(LibraryEntry Entry, DateTime Last)> RecentlyPlayed(IEnumerable<LibraryEntry> library, Func<LibraryEntry, DateTime?> lastPlayed, int count = 6) =>
        library.Select(e => (Entry: e, Last: lastPlayed(e))).Where(x => x.Last is not null)
            .GroupBy(x => WorkKey(x.Entry), StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderByDescending(x => x.Last).First())
            .OrderByDescending(x => x.Last).Take(count).Select(x => (x.Entry, x.Last!.Value)).ToList();
}

/// <summary>
/// v1.43 Recently removed: one history for Want to read removals, made from the phone or on this PC. It is the v1.42 removal list
/// (<see cref="InboxState.Removals"/> in phone-inbox.json): each removal keeps the entry as it was (cover, artwork, notes, links)
/// for <see cref="InboxState.StashKeep"/>, and Restore on either side puts back that same entry.
/// </summary>
public static class RecentlyRemoved
{
    public const string FromPc = "pc";

    /// <summary>Entries that can be restored now, newest first: kept, not expired, and not saved again meanwhile.</summary>
    public static List<InboxRemoval> List(InboxState state, Func<string, bool> isSaved, DateTime nowUtc) =>
        state.Removals.Where(r => r.Stash is not null && nowUtc - r.UpdatedUtc <= InboxState.StashKeep && !isSaved(r.VnId))
            .GroupBy(r => r.VnId, StringComparer.OrdinalIgnoreCase).Select(g => g.OrderByDescending(r => r.UpdatedUtc).First())
            .OrderByDescending(r => r.UpdatedUtc).ToList();

    /// <summary>A removal made on this PC: recorded in the same list as the phone's (its own negative id, never sent to the service).</summary>
    public static InboxRemoval Local(InboxState state, WantToReadItem item, DateTime nowUtc)
    {
        long id = Math.Min(-1, state.Removals.Where(r => r.Id < 0).Select(r => r.Id).DefaultIfEmpty(0).Min() - 1);
        var r = new InboxRemoval { Id = id, VnId = WantToRead.NormalizeId(item.VnId) ?? item.VnId, Title = item.Title, Result = "applied", Origin = FromPc, Stash = item, UpdatedUtc = nowUtc };
        state.PutRemoval(r);
        return r;
    }

    public static bool IsFromPc(InboxRemoval r) => r.Origin == FromPc;

    /// <summary>Days left before a kept entry is dropped ("30 days left" … "less than a day left").</summary>
    public static string TimeLeft(InboxRemoval r, DateTime nowUtc)
    {
        var left = InboxState.StashKeep - (nowUtc - r.UpdatedUtc);
        if (left.TotalHours < 24) return "less than a day left";
        int days = (int)Math.Ceiling(left.TotalDays - 1e-9);
        return days == 1 ? "1 day left" : $"{days} days left";
    }
}
