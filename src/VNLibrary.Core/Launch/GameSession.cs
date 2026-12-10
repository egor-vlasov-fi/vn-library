using System.Diagnostics;
using VNLibrary.Core.Input;
using VNLibrary.Core.Models;
using VNLibrary.Core.Native;

namespace VNLibrary.Core.Launch;

/// <summary>
/// A running game plus (optionally) its controller remapper. Mapping is applied only while one of the game's
/// processes owns the foreground window; everything held is released on focus loss, disconnect, exit or
/// <see cref="Dispose"/>.
/// <para>
/// Standalone editions start the executable directly and track its process tree. Steam editions in
/// <see cref="SteamControllerMode.VnLibrary"/> mode are started by Steam (by AppID); the session then tracks the
/// title's processes by install folder and launch time, and stays idle until the game window is identified.
/// </para>
/// </summary>
public sealed class GameSession : IDisposable
{
    private readonly GameProcessTracker _tracker;
    private readonly RemapEngine? _engine;
    private readonly IInputSink? _sink;
    private IDisposable? _lease;
    private volatile bool _foreground;
    private volatile bool _connected;
    private int _disposed;
    private volatile bool _stopped;
    private GuidePause _guide;
    private volatile bool _guidePaused;

    public LibraryEntry Entry { get; }
    /// <summary>The directly launched process (standalone editions); 0 for Steam sessions.</summary>
    public int RootPid { get; }
    public bool Elevated { get; }
    public bool IsSteam { get; }
    public bool RemapperEnabled => _engine is not null && !_stopped;
    public bool GameInForeground => _foreground;
    public bool ControllerConnected => _connected;
    public bool MappingActive => _engine?.IsActive ?? false;
    public int LastInjectionError => _sink?.LastError ?? 0;
    public bool HasEnded => _tracker.HasExited;
    public GameProcessTracker Tracker => _tracker;
    /// <summary>Steam sessions: the game window has been identified (mapping can start once it is in front).</summary>
    public bool GameWindowFound => _tracker.HasGameWindow;
    /// <summary>Steam sessions: the Guide (Xbox) button was pressed, so the Steam overlay may be open. Press again to resume.</summary>
    public bool PausedForOverlay => _guidePaused;

    public event Action<GameSession>? Ended;
    /// <summary>The game is evidently running (window seen, or alive for a while); raised once on a pool thread. See <see cref="IsConfirmed"/>.</summary>
    public event Action<GameSession>? Confirmed;
    public bool IsConfirmed => _tracker.IsConfirmed;
    /// <summary>How the session ended (valid after <see cref="Ended"/>).</summary>
    public GameExitKind ExitKind => _tracker.ExitKind;
    /// <summary>The controller's Take screenshot binding was pressed while the game was in front (input thread).</summary>
    public event Action<GameSession>? ScreenshotRequested;

    /// <summary>The game's window to capture: the foreground window when it belongs to the game, else its largest visible window.</summary>
    public nint FindGameWindow()
    {
        var fg = Win32.GetForegroundWindowRaw();
        if (fg != 0)
        {
            Win32.GetWindowThreadProcessId(fg, out var pid);
            if (_tracker.TrackedPids.Contains(pid) && Win32.IsWindowVisible(fg) && !Win32.IsToolWindow(fg)) return fg;
        }
        return Win32.FindVisibleTopLevelWindow(_tracker.TrackedPids);
    }

    private GameSession(LibraryEntry entry, GameProcessTracker tracker, int rootPid, bool elevated, bool steam,
        ControllerProfile? profile, IInputSink? sink, GamepadService? gamepads)
    {
        Entry = entry;
        RootPid = rootPid;
        Elevated = elevated;
        IsSteam = steam;
        _tracker = tracker;
        _tracker.Exited += OnExited;
        _tracker.Confirmed += OnConfirmed;

        if (profile is not null && sink is not null && gamepads is not null)
        {
            _sink = sink;
            _engine = new RemapEngine(sink, profile.Clone().Normalize());
            _engine.ScreenshotRequested += () => ScreenshotRequested?.Invoke(this);
            _lease = gamepads.Acquire(OnTick);
            Log.Info(steam
                ? $"Remapper attached to Steam edition '{entry.Title}' (AppID {entry.SteamAppId}, folder '{entry.SteamInstallDir}', exe override '{entry.TrackedExeOverride}')"
                : $"Remapper attached to '{entry.Title}' (pid {RootPid}, override '{entry.TrackedExeOverride}')");
        }
    }

    /// <summary>Launch a local entry. Pass <paramref name="profile"/> = null to run without the remapper.</summary>
    public static GameSession Start(LibraryEntry entry, ControllerProfile? profile, IInputSink? sink = null, GamepadService? gamepads = null)
    {
        if (entry.Source != EntrySource.Local) throw new InvalidOperationException("Use AttachSteam for Steam editions; they are started by Steam.");
        var p = LocalLauncher.Launch(entry, out bool elevated);
        return Attach(entry, p, elevated, profile, sink, gamepads);
    }

    /// <summary>Attach to an already-started process (used by tests and diagnostics).</summary>
    public static GameSession Attach(LibraryEntry entry, Process process, bool elevated, ControllerProfile? profile, IInputSink? sink = null, GamepadService? gamepads = null)
    {
        if (profile is not null) { sink ??= new SendInputSink(); gamepads ??= GamepadService.Shared; }
        var tracker = new GameProcessTracker(process.Id, entry.TrackedExeOverride);
        int pid = process.Id;
        process.Dispose();
        return new GameSession(entry, tracker, pid, elevated, steam: false, profile, sink, gamepads);
    }

    /// <summary>
    /// Start the remapper for a Steam edition that has just been handed to Steam. The game is found by its install
    /// folder (or <see cref="LibraryEntry.TrackedExeOverride"/> as an exact path) among processes created after
    /// <paramref name="launchedUtc"/>. <paramref name="steamSaysRunning"/> (Steam's RunningAppID check) keeps the
    /// session alive across a launcher hand-off.
    /// </summary>
    /// <param name="profile">Null = track the game only (Steam Input keeps the controller), e.g. for VN Library screenshots.</param>
    public static GameSession AttachSteam(LibraryEntry entry, ControllerProfile? profile, DateTime launchedUtc,
        Func<bool>? steamSaysRunning, IInputSink? sink = null, GamepadService? gamepads = null, TimeSpan? giveUpAfter = null)
    {
        if (entry.Source != EntrySource.Steam) throw new InvalidOperationException("AttachSteam is only for Steam editions.");
        if (string.IsNullOrWhiteSpace(entry.SteamInstallDir) && string.IsNullOrWhiteSpace(entry.TrackedExeOverride))
            throw new LaunchException("This Steam edition has no install folder recorded, so its game window can't be identified. Re-import it from Steam or set the game executable in Edit.");
        if (profile is not null) { sink ??= new SendInputSink(); gamepads ??= GamepadService.Shared; }
        var dir = !string.IsNullOrWhiteSpace(entry.SteamInstallDir) ? entry.SteamInstallDir! : Path.GetDirectoryName(entry.TrackedExeOverride!)!;
        var tracker = GameProcessTracker.ForInstallFolder(dir, entry.TrackedExeOverride, launchedUtc, steamSaysRunning, giveUpAfter: giveUpAfter);
        return new GameSession(entry, tracker, 0, elevated: false, steam: true, profile, sink, gamepads);
    }

    private ulong _diagPrev;
    private static readonly PadButton[] DiagButtons = [PadButton.Back, PadButton.Start, PadButton.Misc1, PadButton.Guide];

    /// <summary>
    /// v1.7 diagnostics: presses of the centre buttons (View, Menu, Share, Xbox) are logged with the binding the running
    /// profile has and whether the game was in front, so "nothing happened" can be traced to the binding or the foreground check.
    /// </summary>
    private void LogCenterPresses(in GamepadSnapshot snap, bool fg)
    {
        ulong mask = snap.Connected ? snap.Buttons : 0;
        ulong down = mask & ~_diagPrev;
        _diagPrev = mask;
        if (down == 0 || _engine is null) return;
        foreach (var b in DiagButtons)
        {
            if ((down & GamepadSnapshot.Bit(b)) == 0) continue;
            var bind = _engine.BindingFor(b);
            string what = bind is null ? "not bound in this profile" : bind.Action is BindingAction.KeyTap or BindingAction.KeyHold ? $"{bind.Action} 0x{bind.VirtualKey:X2}" : bind.Action.ToString();
            Log.Info($"Pad: {PadNames.Label(b, GamepadService.Shared.Status.Layout)} pressed (SDL {b}) -> {what}; game in front: {(fg ? "yes" : "no")}{(_guidePaused ? " (paused: Xbox button)" : "")}");
        }
    }

    /// <summary>v1.37 tests only: stands in for the real foreground check (so a session can be driven without taking the
    /// user's foreground). Null in the app.</summary>
    internal Func<bool>? ForegroundProbe { get; set; }

    private void OnTick(in GamepadSnapshot snap, double dt)
    {
        bool fg = ForegroundProbe?.Invoke() ?? _tracker.IsForeground();
        _foreground = fg;
        _connected = snap.Connected;
        LogCenterPresses(snap, fg);
        if (!IsSteam)
        {
            _engine!.Update(snap, fg, dt);
            return;
        }

        // Steam sessions: Guide opens the Steam overlay, which draws inside the game window, so the
        // foreground check alone can't tell. Guide toggles a pause and is never mapped; leaving the game resets it.
        _guidePaused = _guide.Update(snap.Connected && snap.IsDown(PadButton.Guide), fg);
        var masked = snap with { Buttons = snap.Buttons & ~GamepadSnapshot.Bit(PadButton.Guide) };
        _engine!.Update(masked, fg && !_guidePaused, dt);
    }

    public void UpdateProfile(ControllerProfile profile) => _engine?.SetProfile(profile);

    private void OnConfirmed() => Confirmed?.Invoke(this);

    private void OnExited()
    {
        StopRemapper();
        Ended?.Invoke(this);
    }

    /// <summary>Detach the remapper (releasing anything held) without touching the game.</summary>
    public void StopRemapper()
    {
        _stopped = true;
        _engine?.Shutdown();
        Interlocked.Exchange(ref _lease, null)?.Dispose();
        _engine?.Shutdown(); // again, in case a tick raced the lease release
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        StopRemapper();
        _tracker.Exited -= OnExited;
        _tracker.Confirmed -= OnConfirmed;
        _tracker.Dispose();
    }
}

/// <summary>Guide toggles a pause (the Steam overlay may be open); losing the foreground clears it.</summary>
internal struct GuidePause
{
    private bool _prev;
    public bool Paused { get; private set; }

    public bool Update(bool guideDown, bool foreground)
    {
        if (guideDown && !_prev) Paused = !Paused;
        _prev = guideDown;
        if (!foreground) Paused = false;
        return Paused;
    }
}
