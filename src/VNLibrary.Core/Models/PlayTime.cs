namespace VNLibrary.Core.Models;

/// <summary>
/// Times confirmed play sessions per edition. A clock starts only once a session is confirmed (the standalone process
/// started, or Steam reports the AppID running) and is added to <see cref="LibraryEntry.PlayTimeSeconds"/> when it stops.
/// One clock per edition: a second confirmation while one is open (a relaunch, a launcher hand-off) keeps the earlier
/// start, so overlapping sessions are never counted twice. Very short sessions are treated as failed launches.
/// Not thread-safe; used from the UI thread.
/// </summary>
public sealed class PlaySessionClock
{
    /// <summary>Sessions shorter than this are not counted (crashed or failed starts).</summary>
    public static readonly TimeSpan MinSession = TimeSpan.FromSeconds(30);
    /// <summary>One session never adds more than this (guards against a missed exit, e.g. across sleep).</summary>
    public static readonly TimeSpan MaxSession = TimeSpan.FromHours(24);

    private readonly Dictionary<Guid, DateTime> _open = new();

    public bool IsOpen(Guid entryId) => _open.ContainsKey(entryId);
    public IReadOnlyCollection<Guid> OpenEntries => _open.Keys;

    /// <summary>Start timing a confirmed session. Returns false (and keeps the earlier start) if one is already open.</summary>
    public bool Start(Guid entryId, DateTime utc) => _open.TryAdd(entryId, utc);

    /// <summary>
    /// Close the edition's clock. Returns the duration to add, or null when no clock was open or the session was too short
    /// to count. A clock is closed at most once, so a duplicate stop adds nothing.
    /// </summary>
    public TimeSpan? Stop(Guid entryId, DateTime utc)
    {
        if (!_open.Remove(entryId, out var start)) return null;
        var d = utc - start;
        if (d < MinSession) return null;
        return d > MaxSession ? MaxSession : d;
    }

    /// <summary>Forget an open clock without counting it (e.g. the edition was removed).</summary>
    public void Abandon(Guid entryId) => _open.Remove(entryId);

    /// <summary>Add a counted duration to the edition (unknown play time becomes known).</summary>
    public static void Record(LibraryEntry entry, TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero) return;
        entry.PlayTimeSeconds = (entry.PlayTimeSeconds ?? 0) + (long)Math.Round(duration.TotalSeconds);
    }
}

/// <summary>Plain-text play time and last-played wording for the library.</summary>
public static class PlayTimeText
{
    /// <summary>"2 h 15 min", "45 min", "3 h", "less than a minute".</summary>
    public static string Duration(TimeSpan t)
    {
        if (t < TimeSpan.FromMinutes(1)) return "less than a minute";
        long minutes = (long)t.TotalMinutes;
        long h = minutes / 60, m = minutes % 60;
        if (h == 0) return $"{m} min";
        return m == 0 ? $"{h} h" : $"{h} h {m} min";
    }

    /// <summary>
    /// The line under Play: "2 h 15 min played · Last played 4 hours ago". Unknown parts are left out; null when both are
    /// unknown (the line is hidden).
    /// </summary>
    public static string? Line(long? playSeconds, DateTime? lastPlayedUtc, DateTime nowUtc)
    {
        var parts = new List<string>(2);
        if (playSeconds is long s && s > 0) parts.Add($"{Duration(TimeSpan.FromSeconds(s))} played");
        if (lastPlayedUtc is DateTime lp) parts.Add($"Last played {RelativeTime.FormatLong(lp, nowUtc)}");
        return parts.Count == 0 ? null : string.Join(" · ", parts);
    }

    /// <summary>
    /// v1.10.1 Continue Playing line: "12 h 40 min · Yesterday", "45 min · Today", "3 days ago". Unknown parts are left out;
    /// null when both are unknown.
    /// </summary>
    public static string? Compact(long? playSeconds, DateTime? lastPlayedUtc, DateTime nowUtc)
    {
        var parts = new List<string>(2);
        if (playSeconds is long s && s > 0) parts.Add(Duration(TimeSpan.FromSeconds(s)));
        if (lastPlayedUtc is DateTime lp) parts.Add(Day(lp, nowUtc));
        return parts.Count == 0 ? null : string.Join("  ·  ", parts);
    }

    /// <summary>
    /// v1.19 play information under a title or in Details: cumulative play time and the last launch, e.g.
    /// "12 h 40 min · Last played yesterday", "45 min · Last played on 3 Mar", "Last played today". Null when both are unknown.
    /// Cumulative time only: the most recent session's length is a different figure (Continue rows show that one).
    /// </summary>
    public static string? Info(long? playSeconds, DateTime? lastPlayedUtc, DateTime nowUtc)
    {
        var parts = new List<string>(2);
        if (playSeconds is long s && s > 0) parts.Add(Duration(TimeSpan.FromSeconds(s)));
        if (lastPlayedUtc is DateTime lp) parts.Add($"Last played {DayPhrase(lp, nowUtc)}");
        return parts.Count == 0 ? null : string.Join(" · ", parts);
    }

    /// <summary>v1.19 line under a cover (narrow): "12 h 40 min · Yesterday", "Today", "45 min". Null when both are unknown.</summary>
    public static string? Short(long? playSeconds, DateTime? lastPlayedUtc, DateTime nowUtc)
    {
        var parts = new List<string>(2);
        if (playSeconds is long s && s > 0) parts.Add(s < 60 ? "< 1 min" : Duration(TimeSpan.FromSeconds(s)));
        if (lastPlayedUtc is DateTime lp) parts.Add(Day(lp, nowUtc));
        return parts.Count == 0 ? null : string.Join(" · ", parts);
    }

    /// <summary>
    /// v1.32 the cumulative total, said as such: "24 h 18 min total", "45 min total", "under a minute total". Null when unknown or
    /// zero. Never the length of the last session (that is a different figure).
    /// </summary>
    public static string? Total(long? playSeconds) => playSeconds is long s && s > 0
        ? (s < 60 ? "under a minute total" : $"{Duration(TimeSpan.FromSeconds(s))} total") : null;

    /// <summary>v1.32 its own line: "Last played today", "Last played yesterday", "Last played 3 days ago", "Last played on 3 Mar". Null when unknown.</summary>
    public static string? LastPlayed(DateTime? lastPlayedUtc, DateTime nowUtc) => lastPlayedUtc is DateTime lp ? $"Last played {DayPhrase(lp, nowUtc)}" : null;

    /// <summary>"today", "yesterday", "3 days ago", "on 3 Mar", "on 3 Mar 2025" (to follow "Last played").</summary>
    public static string DayPhrase(DateTime utc, DateTime nowUtc)
    {
        var d = Day(utc, nowUtc);
        return d switch { "Today" => "today", "Yesterday" => "yesterday", _ when d.EndsWith(" ago") => d, _ => $"on {d}" };
    }

    /// <summary>"Today", "Yesterday", "3 days ago", "3 Mar", "3 Mar 2025" (local calendar days).</summary>
    public static string Day(DateTime utc, DateTime nowUtc)
    {
        var then = utc.ToLocalTime().Date;
        var today = nowUtc.ToLocalTime().Date;
        int days = (today - then).Days;
        if (days <= 0) return "Today";
        if (days == 1) return "Yesterday";
        if (days < 7) return $"{days} days ago";
        return then.Year == today.Year ? then.ToString("d MMM") : then.ToString("d MMM yyyy");
    }

    /// <summary>Exact local date and time, for the Last played tooltip.</summary>
    public static string Exact(DateTime utc) => utc.ToLocalTime().ToString("dddd, d MMMM yyyy, HH:mm", System.Globalization.CultureInfo.CurrentCulture);
}
