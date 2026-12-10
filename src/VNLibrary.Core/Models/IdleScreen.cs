namespace VNLibrary.Core.Models;

/// <summary>What the launcher is doing, as far as the idle screen cares.</summary>
/// <param name="Enabled">The idle screen is switched on.</param>
/// <param name="Fullscreen">TV Mode (the fullscreen launcher) is showing.</param>
/// <param name="Foreground">A VN Library window is the foreground window.</param>
/// <param name="GameRunning">A game started from here is running (or starting / closing).</param>
public readonly record struct IdleContext(bool Enabled, bool Fullscreen, bool Foreground, bool GameRunning)
{
    /// <summary>The only situation the idle screen exists in: the fullscreen launcher in front, in use, no game.</summary>
    public bool Eligible => Enabled && Fullscreen && Foreground && !GameRunning;
}

/// <summary>
/// v1.38 TV Mode idle screen (optional): after a while without any mouse, keyboard or controller input, the fullscreen
/// launcher fades to true black with a small clock that moves to another place every <see cref="MoveEvery"/>. The first
/// input wakes it and is swallowed, so waking the screen never starts a game or presses anything.
/// <para>
/// While the launcher is <see cref="IdleContext.Eligible"/> it asks Windows to keep the display awake (also while the idle
/// screen is shown, which is what protects the panel instead of a blank signal). The request is dropped the moment the
/// launcher loses the foreground, starts a game, leaves TV Mode or closes: during a game Windows' own display timeout and
/// sleep apply untouched.
/// </para>
/// Pure logic: the caller feeds time, context and input, and draws.
/// </summary>
public sealed class IdleScreen
{
    public static readonly TimeSpan MoveEvery = TimeSpan.FromSeconds(15);
    public const double MinMinutes = 0.1, MaxMinutes = 120, DefaultMinutes = 1;
    /// <summary>The delays offered: 1 and 2 minutes, then Custom (any value in <see cref="CustomChoices"/> or typed into the settings file).</summary>
    public static readonly double[] Presets = [1, 2];
    public static readonly double[] CustomChoices = [3, 5, 10, 15, 20, 30, 45, 60];

    public static double ClampMinutes(double minutes) => double.IsFinite(minutes) ? Math.Clamp(minutes, MinMinutes, MaxMinutes) : DefaultMinutes;
    public static bool IsPreset(double minutes) => Presets.Any(p => Math.Abs(p - minutes) < 0.001);
    public static string Label(double minutes) => minutes < 1 ? $"{minutes * 60:0} seconds" : Math.Abs(minutes - 1) < 0.001 ? "1 minute" : $"{minutes:0.##} minutes";

    private double _lastInput;
    private double _shownAt, _movedAt;
    private bool _wasEligible;

    public bool Showing { get; private set; }
    /// <summary>How many times the clock has been placed since the screen came up (0 = its first place).</summary>
    public int Moves { get; private set; }
    /// <summary>The display should be kept awake right now.</summary>
    public bool KeepDisplayAwake { get; private set; }

    public IdleScreen(double now) => _lastInput = now;

    /// <summary>
    /// Mouse, keyboard or controller input. Returns true when it only woke the idle screen and must go no further.
    /// </summary>
    public bool Input(double now)
    {
        _lastInput = now;
        if (!Showing) return false;
        Showing = false;
        return true;
    }

    /// <summary>Call about once a second. Returns what changed: the screen came up, the clock should move, or the screen must go.</summary>
    public IdleChange Tick(double now, IdleContext ctx, double delayMinutes)
    {
        bool eligible = ctx.Eligible;
        KeepDisplayAwake = eligible;
        if (!eligible)
        {
            _wasEligible = false;
            if (!Showing) return IdleChange.None;
            Showing = false; // a game started, another app came forward, TV Mode ended: gone at once, nothing swallowed
            return IdleChange.Hide;
        }
        if (!_wasEligible) { _wasEligible = true; _lastInput = now; } // coming back to the launcher starts the count afresh
        if (!Showing)
        {
            if (now - _lastInput < ClampMinutes(delayMinutes) * 60) return IdleChange.None;
            Showing = true; Moves = 0; _shownAt = _movedAt = now;
            return IdleChange.Show;
        }
        if (now - _movedAt >= MoveEvery.TotalSeconds) { _movedAt = now; Moves++; return IdleChange.Move; }
        return IdleChange.None;
    }

    /// <summary>
    /// Where the clock block goes for a given move: one of a 3×3 grid of places inside the safe area, jittered so it doesn't
    /// rest on the same pixels, and never the cell it was just in. Returns the block's top-left corner.
    /// </summary>
    public static (double X, double Y) Place(int move, int seed, double areaW, double areaH, double blockW, double blockH, double margin)
    {
        double roomX = Math.Max(0, areaW - blockW - 2 * margin), roomY = Math.Max(0, areaH - blockH - 2 * margin);
        int cell = Cell(move, seed);
        var rnd = new Random(unchecked(seed * 31 + move * 7919));
        double fx = (cell % 3 + 0.15 + rnd.NextDouble() * 0.7) / 3, fy = (cell / 3 + 0.15 + rnd.NextDouble() * 0.7) / 3;
        return (margin + roomX * fx, margin + roomY * fy);
    }

    /// <summary>The grid cell (0–8) for a move: a seeded walk in which consecutive moves always differ.</summary>
    public static int Cell(int move, int seed)
    {
        int cell = Math.Abs(seed) % 9;
        for (int i = 1; i <= move; i++)
        {
            var rnd = new Random(unchecked(seed + i * 104729));
            cell = (cell + 1 + rnd.Next(8)) % 9; // 1..8 steps on: any cell but the current one
        }
        return cell;
    }
}

public enum IdleChange { None, Show, Move, Hide }
