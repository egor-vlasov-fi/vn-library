namespace VNLibrary.Core.Launch;

/// <summary>How a tracked game session ended, as far as VN Library can tell.</summary>
public enum GameExitKind
{
    /// <summary>The game ran (a window appeared, or it ran for a while) and every tracked process has gone.</summary>
    Confirmed,
    /// <summary>
    /// The launched process tree vanished quickly without ever showing a window: a crash, or a launcher that handed off to a
    /// program VN Library can't follow (set Tracked executable in Edit). VN Library doesn't treat this as the game closing.
    /// </summary>
    Unconfirmed,
    /// <summary>Steam never started the game (nothing appeared before the tracker gave up).</summary>
    NeverStarted,
}

public static class GameExit
{
    /// <summary>A session shorter than this, without a window, is not taken as a real game exit.</summary>
    public static readonly TimeSpan ShortLived = TimeSpan.FromSeconds(10);

    public static GameExitKind Classify(bool neverAppeared, bool everHadWindow, TimeSpan lifetime) =>
        neverAppeared ? GameExitKind.NeverStarted
        : everHadWindow || lifetime >= ShortLived ? GameExitKind.Confirmed
        : GameExitKind.Unconfirmed;
}

/// <summary>Who owns the foreground window while a game session runs.</summary>
public enum ForegroundOwner { None, Launcher, Game, Steam, Shell, Other,
    /// <summary>v1.60.1 VN Library's in-game Friends overlay: part of playing the game (the launcher window is not in front).</summary>
    Overlay }

/// <summary>
/// Decides whether VN Library may come back to the front when a game closes. If the user switched to another app while the
/// game was still running (for at least <see cref="BusyAfter"/>), they are using that app and VN Library stays behind it.
/// A window that only came to the front because the game closed doesn't count. Used from the UI thread.
/// </summary>
public sealed class ReturnWatch
{
    public static readonly TimeSpan BusyAfter = TimeSpan.FromSeconds(2);
    private double _otherSeconds;

    /// <summary>The user is working in another app (sticky until the game or VN Library is in front again).</summary>
    public bool UserBusyElsewhere { get; private set; }
    /// <summary>VN Library was brought to the front by the user while the game was running (a manual return).</summary>
    public bool LauncherUsedDuringGame { get; private set; }

    public void Tick(ForegroundOwner owner, bool gameAlive, double dt)
    {
        switch (owner)
        {
            case ForegroundOwner.Game or ForegroundOwner.Overlay:
                _otherSeconds = 0; UserBusyElsewhere = false;
                break;
            case ForegroundOwner.Launcher:
                _otherSeconds = 0; UserBusyElsewhere = false;
                if (gameAlive) LauncherUsedDuringGame = true;
                break;
            case ForegroundOwner.Other:
                if (!gameAlive) break; // came to the front because the game closed
                _otherSeconds += dt;
                if (_otherSeconds >= BusyAfter.TotalSeconds) UserBusyElsewhere = true;
                break;
            default: // desktop, taskbar, Steam's own windows, nothing: neutral
                _otherSeconds = 0;
                break;
        }
    }
}

public enum ReturnAction { None, Activate, StayBehind }

public static class ReturnPolicy
{
    /// <summary>
    /// What to do with the launcher window when a session ends. <paramref name="inputAfterGameGone"/>: keyboard or mouse input
    /// happened after the game's processes were gone (so it went to whatever is in front now, not to the game). A controller
    /// doesn't count as such input, so quitting with the pad still returns.
    /// </summary>
    public static ReturnAction Decide(bool returnSetting, GameExitKind kind, bool userBusyElsewhere, ForegroundOwner now, bool inputAfterGameGone = false)
    {
        if (kind != GameExitKind.Confirmed || !returnSetting) return ReturnAction.None;
        if (now == ForegroundOwner.Launcher) return ReturnAction.None; // already in front
        if (now == ForegroundOwner.Other && (userBusyElsewhere || inputAfterGameGone)) return ReturnAction.StayBehind;
        return ReturnAction.Activate;
    }

    /// <summary>Whether a 32-bit tick count (GetLastInputInfo) is later than another, across wrap-around.</summary>
    public static bool TickAfter(uint tick, uint reference) => tick != reference && unchecked(tick - reference) < 0x8000_0000u;
}
