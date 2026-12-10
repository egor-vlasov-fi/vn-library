namespace VNLibrary.Core.Inbox;

/// <summary>
/// v1.46 how soon the running launcher asks the phone inbox again (one small /v1/health request). Before, a fixed 45 s timer
/// meant a game saved on the phone showed up 0–45 s later (≈23 s on average). Now: every 5 s while someone is at the PC with
/// the launcher open, 30 s behind another app, slower while a game runs, the window is minimized or nobody has touched the PC for a while, and backing
/// off after failures (offline) or when the service says "too many requests" (honouring Retry-After).
/// </summary>
public static class PhonePollPolicy
{
    public static readonly TimeSpan Active = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan Background = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan Idle = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan Away = TimeSpan.FromSeconds(180);
    public static readonly TimeSpan MaxBackoff = TimeSpan.FromMinutes(5);
    /// <summary>No input on the PC for this long counts as idle; four times as long as away.</summary>
    public static readonly TimeSpan IdleAfter = TimeSpan.FromMinutes(10);

    /// <param name="failures">Checks in a row that failed (0 after a success).</param>
    /// <param name="retryAfter">The service's Retry-After on a 429 (or a default minute when it gave none).</param>
    public static TimeSpan Next(bool minimized, bool gameRunning, bool windowActive, TimeSpan sinceInput, int failures, TimeSpan? retryAfter)
    {
        TimeSpan normal = sinceInput >= IdleAfter * 4 ? Away
            : minimized || sinceInput >= IdleAfter ? Idle
            : gameRunning ? Idle
            : windowActive ? Active        // the launcher in front (TV Mode on the couch, phone in hand)
            : Background;                  // behind another app: activating the launcher checks at once
        if (retryAfter is { } ra) return Max(Clamp(ra), normal);
        if (failures <= 0) return normal;
        var backoff = TimeSpan.FromSeconds(10 * Math.Pow(2, Math.Min(failures - 1, 8)));
        return Max(Clamp(backoff), normal);
    }

    private static TimeSpan Clamp(TimeSpan t) => t < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : t > MaxBackoff ? MaxBackoff : t;
    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;
}

/// <summary>v1.46 one /v1/health answer: VN adds and removals waiting, and Game Shelf operations (null: the service predates them).</summary>
public sealed record InboxHealth(int Open, int Changes, int? GameOps);

/// <summary>v1.46 the service asked to slow down (HTTP 429).</summary>
public sealed class InboxRateLimitedException(TimeSpan? retryAfter)
    : System.Net.Http.HttpRequestException("the inbox asked to slow down (429)", null, System.Net.HttpStatusCode.TooManyRequests)
{
    public TimeSpan? RetryAfter { get; } = retryAfter;
}
