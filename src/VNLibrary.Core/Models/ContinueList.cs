namespace VNLibrary.Core.Models;

/// <summary>
/// v1.15 Continue tab: the most recently played library entries, newest first, one row per entry. Built from
/// <see cref="LibraryEntry.LastPlayedUtc"/>, which is written only once a launch is confirmed (a failed launch never appears),
/// so a library from an older version has a useful list at once.
/// </summary>
public static class RecentPlays
{
    public const int MaxRows = 5;

    public static List<LibraryEntry> Pick(IEnumerable<LibraryEntry> entries, int max = MaxRows) =>
        entries.Where(e => e.LastPlayedUtc is not null)
            .GroupBy(e => e.Id).Select(g => g.First()) // one row per entry, even if a list were to hold an entry twice
            .OrderByDescending(e => e.LastPlayedUtc)
            .ThenBy(e => e.Title, StringComparer.CurrentCultureIgnoreCase)
            .Take(Math.Max(0, max))
            .ToList();

    /// <summary>
    /// "Yesterday · 1 h 20 min session" when the latest session's length was recorded, else just when it was played
    /// ("Played 3 days ago"). Never shows a duration that wasn't measured.
    /// </summary>
    public static string? Meta(LibraryEntry e, DateTime nowUtc)
    {
        if (e.LastPlayedUtc is not DateTime lp) return null;
        if (e.LastSessionSeconds is long s && s > 0)
            return $"{PlayTimeText.Day(lp, nowUtc)} · {PlayTimeText.Duration(TimeSpan.FromSeconds(s))} session";
        return $"Played {RelativeTime.FormatLong(lp, nowUtc)}";
    }
}

/// <summary>v1.15 "Where I left off" notes: short, multiline, local.</summary>
public static class ReadingNotes
{
    public const int MaxLength = 600;

    /// <summary>Line endings unified, trailing spaces trimmed, capped at <see cref="MaxLength"/>; blank = no note (null).</summary>
    public static string? Normalize(string? text)
    {
        if (text is null) return null;
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').Select(l => l.TrimEnd());
        var s = string.Join("\n", lines).Trim('\n', ' ', '\t');
        if (s.Length == 0) return null;
        return s.Length > MaxLength ? s[..MaxLength].TrimEnd() : s;
    }

    public static bool Has(LibraryEntry e) => !string.IsNullOrWhiteSpace(e.ReadingNote);
}

/// <summary>
/// v1.15 smooth page scrolling: each frame moves the offset a fixed share of the way to the target (exponential ease-out), so
/// a new wheel tick changes the target at once, reversing is immediate, and nothing overshoots.
/// </summary>
public static class SmoothScrollMath
{
    /// <summary>Time constant: about 95 % of the distance is covered in 3τ ≈ 150 ms.</summary>
    public const double TimeConstantMs = 50;
    /// <summary>Closer than this (pixels), the offset snaps to the target and the motion ends.</summary>
    public const double SettleDistance = 0.5;

    /// <summary>The next offset after <paramref name="dtMs"/> milliseconds. Never passes the target.</summary>
    public static double Step(double current, double target, double dtMs, double tauMs = TimeConstantMs)
    {
        if (!double.IsFinite(current) || !double.IsFinite(target)) return target;
        double diff = target - current;
        if (Math.Abs(diff) <= SettleDistance || !(tauMs > 0)) return target;
        double dt = Math.Clamp(dtMs, 0, 100); // a stalled frame doesn't jump
        double next = current + diff * (1 - Math.Exp(-dt / tauMs));
        return Math.Abs(target - next) <= SettleDistance ? target : next;
    }

    /// <summary>New target for a wheel tick: from the current target (ticks add up), clamped to the page.</summary>
    public static double WheelTarget(double currentTarget, double offset, int delta, double pixelsPerNotch, double scrollable)
    {
        double from = double.IsFinite(currentTarget) ? currentTarget : offset;
        // Reversing direction starts from where the page is now, not from a target still far ahead.
        if (Math.Sign(delta) != 0 && Math.Sign(from - offset) == Math.Sign(delta)) from = offset;
        return Math.Clamp(from - delta / 120.0 * pixelsPerNotch, 0, Math.Max(0, scrollable));
    }
}
