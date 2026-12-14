namespace VNLibrary.Core.Launch;

/// <summary>v1.38 verification launches only: a stand-in for the foreground window (a test desktop never has a real one).
/// Null in normal runs. Never used for controller input injection.</summary>
public static class ForegroundDebug
{
    public static Func<nint>? Override { get; set; }
}

/// <summary>What the launcher does with controller and key presses while a game it started is around.</summary>
public enum LauncherInput
{
    /// <summary>The launcher is in front and visible: navigate as usual.</summary>
    Accept,
    /// <summary>Play was pressed and the game's window hasn't appeared yet: extra presses must not start it twice or wander off.</summary>
    HoldStarting,
    /// <summary>The game's window has closed but its processes are still exiting: presses meant for the game are dropped.</summary>
    HoldClosing,
    /// <summary>The launcher is in front, but the game's window is drawn over it: nothing is operated blind.</summary>
    HoldCovered,
    /// <summary>A display change handed the launcher the foreground while the game was being played: it is being given back.</summary>
    HoldHandBack,
}

public enum FocusAction
{
    None,
    /// <summary>Make the game the foreground window again (the launcher is in front, so Windows allows it).</summary>
    HandForegroundToGame,
    /// <summary>Place the game's window directly behind the launcher (this also ends an always-on-top state).</summary>
    PutGameBehindLauncher,
    /// <summary>Place the game's always-on-top window directly behind the app the user switched to.</summary>
    PutGameBehindForeground,
    /// <summary>The game's window couldn't be moved (not responding, or run as administrator): keep the launcher above it
    /// for as long as the launcher is the foreground window.</summary>
    RaiseLauncherAboveGame,
    /// <summary>v1.60.1 the game's window and processes are gone and the launcher is in front: restore the page and focus now and
    /// take input (the session's formal end, e.g. Steam's RunningAppID clearing, can follow seconds later).</summary>
    ResumeLauncher,
}

/// <summary>One observation of who is in front and what the game's window is doing.</summary>
/// <param name="Now">Monotonic seconds.</param>
/// <param name="GameAlive">Tracked processes exist (or Steam still reports the title running).</param>
/// <param name="WindowShown">The game has a visible window that isn't minimized.</param>
/// <param name="WindowMinimized">The game's only window is minimized.</param>
/// <param name="CoversLauncher">The game's window is above the launcher in the Z order and overlaps a real part of it.</param>
/// <param name="Topmost">The game's window is always-on-top.</param>
/// <param name="Hung">Windows reports the game's window as not responding.</param>
/// <param name="UserInputSinceDisplayChange">Keyboard or mouse input happened after the last display change.</param>
public readonly record struct FocusSample(double Now, ForegroundOwner Owner, bool GameAlive, bool WindowShown, bool WindowMinimized,
    bool CoversLauncher, bool Topmost, bool Hung, bool UserInputSinceDisplayChange);

public readonly record struct FocusDecision(LauncherInput Input, FocusAction Action, string Why);

/// <summary>
/// v1.38: decides, for one launched game, whether the launcher may take input and whether a window needs putting right.
/// <list type="bullet">
/// <item>Found in real sessions (v1.37 log): the launcher became the foreground window 1–5 s before a game's processes were
/// gone, and the presses still meant for the game moved its focus and opened its menus. Those are held now.</item>
/// <item>A display change (a monitor unplugged) handed the launcher the foreground while the game was being played; the game's
/// last frame stayed above it and the controller operated the launcher underneath. Now the foreground is handed back to a
/// responsive game, and a window that stays drawn over the launcher is put behind it; until then nothing is operated blind.</item>
/// <item>A game window that stays always-on-top after the user switches to another app is put behind that app.</item>
/// </list>
/// Pure logic (no Win32): the caller samples and carries out <see cref="FocusDecision.Action"/>. UI thread only.
/// </summary>
public sealed class FocusArbiter
{
    /// <summary>Longest wait for a game's first window before the launcher takes input again (a slow start, a Steam update).</summary>
    public static readonly TimeSpan StartHold = TimeSpan.FromSeconds(12);
    /// <summary>Longest wait for a closing game's processes before the launcher takes input again (a helper that lingers).</summary>
    public static readonly TimeSpan CloseHold = TimeSpan.FromSeconds(8);
    /// <summary>How long after a display change a foreground switch to the launcher is taken as Windows' doing.</summary>
    public static readonly TimeSpan DisplaySettle = TimeSpan.FromSeconds(6);
    /// <summary>The game counts as "being played" at a display change if it was in front this recently before it.</summary>
    public static readonly TimeSpan PlayedWithin = TimeSpan.FromSeconds(1.5);
    /// <summary>Another app must be in front this long before the game's always-on-top window is moved behind it.</summary>
    public static readonly TimeSpan SwitchedAwayFor = TimeSpan.FromSeconds(0.4);
    /// <summary>How long a freshly opened game window is given to come to the front before the usual rules apply.</summary>
    public static readonly TimeSpan StartSettle = TimeSpan.FromSeconds(3);
    public const int MaxHandBacks = 2, MaxReorders = 2;

    private readonly double _startedAt;
    private bool _everWindow;
    private double? _windowGoneAt, _lastGameFrontAt, _displayChangedAt, _otherSince, _coveredSince;
    private bool _playedAtDisplayChange;
    private int _handBacks, _reorders, _otherReorders;
    private bool _raised, _startHandOff, _resumed;
    private double? _firstWindowAt;

    public FocusArbiter(double now) => _startedAt = now;

    /// <summary>A window of the game has been seen at some point.</summary>
    public bool EverHadWindow => _everWindow;
    /// <summary>When the game's window was last seen to have gone while its processes lived on (null while it shows).</summary>
    public double? WindowGoneAt => _windowGoneAt;
    public int HandBacks => _handBacks;

    /// <summary>The display layout changed (WM_DISPLAYCHANGE). Several arrive for one change; each restarts the settle time.</summary>
    public void DisplayChanged(double now)
    {
        bool fresh = _displayChangedAt is not { } t || now - t > DisplaySettle.TotalSeconds;
        if (fresh)
        {
            _playedAtDisplayChange = _lastGameFrontAt is { } g && now - g <= PlayedWithin.TotalSeconds;
            _handBacks = 0;
        }
        _displayChangedAt = now;
    }

    public FocusDecision Decide(in FocusSample s)
    {
        bool window = s.WindowShown || s.WindowMinimized;
        if (window) { _everWindow = true; _windowGoneAt = null; }
        if (s.WindowShown) _firstWindowAt ??= s.Now;
        else if (_everWindow) _windowGoneAt ??= s.Now;
        if (s.Owner == ForegroundOwner.Game) { _lastGameFrontAt = s.Now; _reorders = 0; _otherReorders = 0; _raised = false; }
        if (s.Owner is ForegroundOwner.Other or ForegroundOwner.Steam) _otherSince ??= s.Now; else _otherSince = null;
        if (!(s.Owner == ForegroundOwner.Launcher && s.CoversLauncher)) _coveredSince = null;

        if (s.Owner != ForegroundOwner.Launcher)
        {
            // Not ours to take input. One thing to put right: an always-on-top game window left over the app the user chose.
            if (_otherSince is { } since && s.Now - since >= SwitchedAwayFor.TotalSeconds && s.GameAlive && s.WindowShown && s.Topmost
                && _otherReorders < MaxReorders)
            {
                _otherReorders++;
                return new(LauncherInput.Accept, FocusAction.PutGameBehindForeground, "the game's window stayed always-on-top after switching to another app");
            }
            return new(LauncherInput.Accept, FocusAction.None, "launcher not in front");
        }

        if (!_everWindow)
        {
            // Nothing shown yet. Steam may not even have started a process: the launch itself is the evidence.
            return s.Now - _startedAt < StartHold.TotalSeconds
                ? new(LauncherInput.HoldStarting, FocusAction.None, "the game is starting")
                : new(LauncherInput.Accept, FocusAction.None, "no game window after the start wait");
        }
        if (!window)
        {
            // v1.60.1: once the processes are gone too, the game is over. The launcher restores its page and focus at once and takes
            // input (found in real sessions: Steam reported the AppID running for 3-6 s more, and every press in between was dropped
            // while the launcher already said "Game closed"). Only a game that is genuinely still exiting holds presses.
            if (!s.GameAlive)
            {
                if (_resumed) return new(LauncherInput.Accept, FocusAction.None, "the game has closed");
                _resumed = true;
                return new(LauncherInput.Accept, FocusAction.ResumeLauncher, "the game has closed; the launcher takes input again");
            }
            return s.Now - (_windowGoneAt ?? s.Now) < CloseHold.TotalSeconds
                ? new(LauncherInput.HoldClosing, FocusAction.None, s.GameAlive ? "the game's window closed; its processes are still exiting" : "the game has closed; returning to the launcher")
                : new(LauncherInput.Accept, FocusAction.None, "no game window for a while");
        }
        if (s.WindowMinimized) return new(LauncherInput.Accept, FocusAction.None, "game minimized");

        // The game shows a window and the launcher is the foreground window.
        if (_lastGameFrontAt is null && _firstWindowAt is { } first && s.Now - first < StartSettle.TotalSeconds)
        {
            // Its first window has just opened and it hasn't been in front yet: the launch isn't over. Hand over at once
            // (a game that opened behind the launcher), and never rearrange a window that is only just arriving.
            if (!s.Hung && !_startHandOff)
            {
                _startHandOff = true;
                return new(LauncherInput.HoldStarting, FocusAction.HandForegroundToGame, "the game's window is ready");
            }
            return new(LauncherInput.HoldStarting, FocusAction.None, "the game's window is coming to the front");
        }
        bool settling = _displayChangedAt is { } dc && s.Now - dc < DisplaySettle.TotalSeconds;
        if (settling && _playedAtDisplayChange && !s.UserInputSinceDisplayChange)
        {
            if (!s.Hung && _handBacks < MaxHandBacks)
            {
                _handBacks++;
                return new(LauncherInput.HoldHandBack, FocusAction.HandForegroundToGame, "a display change moved the foreground from the game to the launcher");
            }
            // Not responding, or it gave the foreground up again: the launcher stays in front and must at least be visible.
        }
        if (s.CoversLauncher)
        {
            _coveredSince ??= s.Now;
            if (_reorders < MaxReorders)
            {
                _reorders++;
                return new(LauncherInput.HoldCovered, FocusAction.PutGameBehindLauncher,
                    s.Hung ? "the game's window isn't responding and is drawn over the launcher" : "the game's window is drawn over the launcher");
            }
            // It can't be moved (not responding, or an elevated game) or keeps coming back: lift the launcher instead, once.
            if (!_raised)
            {
                _raised = true;
                return new(LauncherInput.HoldCovered, FocusAction.RaiseLauncherAboveGame, "the game's window couldn't be moved from over the launcher");
            }
            // Never navigate underneath it.
            return new(LauncherInput.HoldCovered, FocusAction.None, "the game's window stays over the launcher");
        }
        return new(LauncherInput.Accept, FocusAction.None, "launcher in front and visible");
    }
}
