using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Input;
using VNLibrary.Core.Launch;
using VNLibrary.Core.Native;
using VNLibrary.Core.Steam;
using VNLibrary.Services;

namespace VNLibrary;

/// <summary>
/// v1.38 focus, stacking and input routing while a launched game is around (see <see cref="FocusArbiter"/> for the rules and
/// what was found in real sessions). This file samples the real state (who is in front, the game's window, the Z order),
/// carries out the arbiter's decision and writes one "Focus:" log line whenever the picture changes, so a session that goes
/// wrong can be read back: the foreground window, what is stacked over the launcher, whether the game responds, and where
/// each controller command went.
/// </summary>
public partial class MainWindow
{
    private FocusArbiter? _arbiter;
    private LauncherInput _hold = LauncherInput.Accept;
    private string _holdWhy = "", _focusState = "";
    private double _holdSampledAt = -1;
    private uint _displayChangeTick;
    private bool _displayChangedInSession;
    private int _heldCommands;
    private DispatcherTimer? _refitTimer;

    /// <summary>Verification hooks (debug-window launches): WM_APP+0x5D stands in a foreground window (wParam 0 = real, 1 = VN
    /// Library, 2 = the game's window, 3 = the window in lParam); WM_APP+0x5E sends a controller command through the same
    /// foreground and hold checks as a real controller (wParam = NavCommand).</summary>
    private const int WM_APP_DEBUG_FOREGROUND = 0x8000 + 0x5D, WM_APP_DEBUG_PADSIM = 0x8000 + 0x5E;

    private static double NowSeconds => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
    private nint MainHandle => new WindowInteropHelper(this).Handle;

    private void InitFocus()
    {
        Deactivated += (_, _) => { if (_launcherRaised) Dispatcher.BeginInvoke(() => LowerLauncher("VN Library lost the foreground"), DispatcherPriority.Background); };
        Closing += (_, _) => _launcherRaised = false;
        if (!DebugHooks) return;
        SourceInitialized += (_, _) => (PresentationSource.FromVisual(this) as HwndSource)?.AddHook((nint hwnd, int msg, nint w, nint l, ref bool handled) =>
        {
            if (msg == WM_APP_DEBUG_FOREGROUND)
            {
                handled = true;
                int mode = (int)w;
                ForegroundDebug.Override = mode switch
                {
                    1 => () => hwnd,
                    2 => () => AwaitedSession(_awaiting)?.Tracker.CurrentWindow(out _) ?? 0,
                    3 => () => l,
                    _ => null,
                };
                Log.Info($"Debug: foreground stand-in {mode switch { 1 => "VN Library", 2 => "the game's window", 3 => $"window 0x{l:X}", _ => "off (real foreground)" }}");
            }
            else if (msg == WM_APP_DEBUG_PADSIM)
            {
                handled = true;
                var cmd = (NavCommand)(int)w;
                Dispatcher.BeginInvoke(() => _pad.Handle(cmd, "padsim"), DispatcherPriority.Input);
            }
            return 0;
        });
    }

    private GameSession? AwaitedSession(ReturnContext? ctx) =>
        ctx is null ? null
        : S.ActiveSession is { } s && s.Entry.Id == ctx.EntryId ? s
        : _trackOnly is { } t && t.Entry.Id == ctx.EntryId ? t : null;

    /// <summary>A launch was handed off: start judging focus for it.</summary>
    private void BeginFocusWatch()
    {
        _arbiter = new FocusArbiter(NowSeconds);
        _hold = LauncherInput.Accept;
        _holdSampledAt = -1;
        _focusState = "";
        _heldCommands = 0;
        _displayChangedInSession = false;
    }

    private void EndFocusWatch(string why)
    {
        if (_arbiter is null) return;
        _arbiter = null;
        LowerLauncher("the game ended");
        if (_heldCommands > 0) Log.Info($"Focus: {_heldCommands} controller/key press(es) were held back from the launcher during this game ({why})");
        _hold = LauncherInput.Accept;
        _heldCommands = 0;
    }

    /// <summary>
    /// Why the launcher isn't taking controller or key presses right now, or null when it is. Asked for every command (and by
    /// the stick loop), so a press can never slip in between two timer ticks; the sample is reused for 100 ms.
    /// </summary>
    public string? PadHeld()
    {
        if (IdleSwallowsPad()) return "it woke the idle screen"; // v1.38: the first press only wakes the screen
        if (_arbiter is null) return null;
        if (NowSeconds - _holdSampledAt > 0.1) SampleFocus("input");
        return _hold == LauncherInput.Accept ? null : _holdWhy;
    }

    /// <summary>A press was dropped because of <see cref="PadHeld"/> (logged for the first few, then counted).</summary>
    public void NotePadHeld(string what, string why)
    {
        if (++_heldCommands <= 6) Log.Info($"Focus: {what} not passed to the launcher ({why})");
    }

    /// <summary>Sample who is in front and the game's window, decide, act, and log when the picture changed.</summary>
    private FocusDecision? SampleFocus(string from)
    {
        if (_awaiting is not { } ctx || _arbiter is not { } arb) return null;
        var session = AwaitedSession(ctx);
        bool alive = session is not null ? !session.HasEnded && session.Tracker.TrackedPids.Count > 0
            : ctx.SteamAppId is int app && SteamLauncher.GetRunningAppId() == app;
        bool minimized = false;
        nint game = session is not null && !session.HasEnded ? session.Tracker.CurrentWindow(out minimized) : 0;
        nint me = MainHandle;
        var owner = WindowActivation.Classify(session?.Tracker.TrackedPids);
        bool shown = game != 0 && !minimized;
        double overlap = shown && me != 0 && !Win32.IsIconic(me) ? Win32.Overlap(game, me) : 0;
        bool above = overlap > 0 && Win32.IsAbove(game, me);
        bool covers = above && overlap >= 0.15;
        bool topmost = shown && Win32.IsTopmost(game);
        bool hung = game != 0 && Win32.IsHungAppWindow(game);
        bool inputSince = _displayChangedInSession && ReturnPolicy.TickAfter(WindowActivation.LastInputTick(), unchecked(_displayChangeTick + 250));
        double now = NowSeconds;
        var d = arb.Decide(new FocusSample(now, owner, alive, shown, minimized, covers, topmost, hung, inputSince));
        _hold = d.Input;
        _holdWhy = d.Why;
        _holdSampledAt = now;

        string state = $"front {owner}; game {(game == 0 ? (alive ? "alive, no window" : "gone") : minimized ? "minimized" : $"window 0x{game:X}{(topmost ? " always-on-top" : "")}{(hung ? " NOT RESPONDING" : "")}{(above ? $" above the launcher (covers {overlap:P0})" : "")}")}; launcher input {d.Input}";
        if (state != _focusState)
        {
            _focusState = state;
            Log.Info($"Focus: {state} ({d.Why}); foreground window {WindowActivation.Describe(Win32.GetForegroundWindow())}{(game != 0 ? $"; game window {WindowActivation.DescribeWindow(game)}" : "")}");
        }
        if (_launcherRaised && owner != ForegroundOwner.Launcher) LowerLauncher($"front {owner}");
        if (d.Action != FocusAction.None) Act(d, game, me, session);
        return d;
    }

    private void Act(FocusDecision d, nint game, nint me, GameSession? session)
    {
        const uint flags = Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE | Win32.SWP_NOOWNERZORDER | Win32.SWP_ASYNCWINDOWPOS;
        string title = session?.Entry.Title ?? "the game";
        switch (d.Action)
        {
            case FocusAction.HandForegroundToGame:
                bool given = WindowActivation.BringForward(game);
                Log.Info($"Focus: foreground handed back to \"{title}\" ({d.Why}): {(given ? "accepted" : "refused by Windows")}");
                _focusState = "";
                break;
            case FocusAction.PutGameBehindLauncher:
                if (!S.Settings.KeepGameWindowsInOrder) { LogOnce("Focus: the game's window is over the launcher; not moved (Keep game windows in order is off)"); break; }
                bool behind = Win32.SetWindowPos(game, me, 0, 0, 0, 0, flags);
                Log.Info($"Focus: \"{title}\" window placed behind VN Library ({d.Why}): {(behind ? "requested" : $"failed, error {Marshal.GetLastWin32Error()}")}");
                _vm.SetStatus(d.Why.Contains("responding")
                    ? $"\"{title}\" isn't responding. Its window was moved behind VN Library."
                    : $"\"{title}\" is still running behind VN Library.");
                _focusState = "";
                break;
            case FocusAction.RaiseLauncherAboveGame:
                if (!S.Settings.KeepGameWindowsInOrder) { LogOnce("Focus: the game's window stays over the launcher; the launcher is not lifted (Keep game windows in order is off)"); break; }
                _launcherRaised = Win32.SetWindowPos(me, -1 /* HWND_TOPMOST */, 0, 0, 0, 0, Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE | Win32.SWP_NOOWNERZORDER);
                Log.Info($"Focus: VN Library kept above \"{title}\" while it is the active window ({d.Why}): {(_launcherRaised ? "done" : $"failed, error {Marshal.GetLastWin32Error()}")}");
                _vm.SetStatus($"\"{title}\" is still running, but its window couldn't be moved. VN Library stays above it while you use VN Library.");
                _focusState = "";
                break;
            case FocusAction.ResumeLauncher:
                ResumeAfterGame(d.Why);
                break;
            case FocusAction.PutGameBehindForeground:
                if (!S.Settings.KeepGameWindowsInOrder) { LogOnce("Focus: the game's window is always-on-top over another app; not moved (Keep game windows in order is off)"); break; }
                nint fg = Win32.GetForegroundWindow();
                nint root = fg == 0 ? 0 : WindowActivation.RootOf(fg);
                if (root == 0 || root == game) break;
                bool ok = Win32.SetWindowPos(game, root, 0, 0, 0, 0, flags);
                Log.Info($"Focus: \"{title}\" window placed behind {WindowActivation.Describe(root)} ({d.Why}): {(ok ? "requested" : $"failed, error {Marshal.GetLastWin32Error()}")}");
                _focusState = "";
                break;
        }
    }

    private bool _launcherRaised;

    /// <summary>
    /// v1.60.1: the game's window and processes are gone and VN Library is in front, but the session hasn't formally ended yet
    /// (Steam clears RunningAppID seconds later). Restore the page and focus now, close the in-game overlay, and let the controller
    /// navigate at once; the formal end later doesn't restore again. Never takes the foreground (only runs with the launcher in front).
    /// </summary>
    private void ResumeAfterGame(string why)
    {
        if (_awaiting is not { Resumed: false } ctx) return;
        ctx.Resumed = true;
        CloseOverlayForExit("the game closed");
        LowerLauncher("the game closed");
        bool userMoved = _vm.Page != ctx.Page || _vm.Selected?.Id != ctx.SelectedId;
        if (ctx.Watch.LauncherUsedDuringGame && userMoved) Log.Info("Return: VN Library was used while the game ran; keeping the current view");
        else RestoreContext(ctx);
        _pad.Disarm(); // a button still held from the game must be released first; the next press navigates
        Log.Info($"Focus: '{ctx.Title}' has closed and VN Library is in front: controller navigation resumed ({why}); waiting for the session's end only for play time and history");
    }

    /// <summary>End the temporary always-on-top state: directly behind whatever is in front now (never over it).</summary>
    private void LowerLauncher(string why)
    {
        if (!_launcherRaised) return;
        _launcherRaised = false;
        const uint flags = Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE | Win32.SWP_NOOWNERZORDER;
        nint me = MainHandle, fg = Win32.GetForegroundWindow();
        nint root = fg == 0 ? 0 : WindowActivation.RootOf(fg);
        Win32.GetWindowThreadProcessId(root, out var pid);
        bool other = root != 0 && pid != (uint)Environment.ProcessId && !Win32.IsTopmost(root);
        Win32.SetWindowPos(me, other ? root : -2 /* HWND_NOTOPMOST */, 0, 0, 0, 0, flags);
        Log.Info($"Focus: VN Library is no longer kept above the game ({why})");
    }

    private string? _loggedOnce;
    private void LogOnce(string line) { if (_loggedOnce != line) { _loggedOnce = line; Log.Info(line); } }

    /// <summary>WM_DISPLAYCHANGE: a monitor was added, removed or changed mode. Logged with the whole picture; a running
    /// game's arbiter is told, and TV Mode re-fits (again once Windows has finished moving windows).</summary>
    private void OnDisplayChanged()
    {
        _displayChangeTick = (uint)Environment.TickCount;
        string monitors = string.Join(", ", DisplayList());
        Log.Info($"Display changed: {monitors}; foreground {WindowActivation.Describe(Win32.GetForegroundWindow())}; VN Library {(WindowState == WindowState.Minimized ? "minimized" : _tv ? "TV Mode" : "Desktop Mode")}{(_arbiter is null ? "" : "; a game is running")}");
        if (_arbiter is { } arb)
        {
            _displayChangedInSession = true;
            arb.DisplayChanged(NowSeconds);
            _focusState = "";
            _holdSampledAt = -1;
        }
        if (!_tv) return;
        Dispatcher.BeginInvoke(() => FitTvToMonitor("display changed", fromWindow: true), DispatcherPriority.Background);
        // Windows moves windows in steps after a monitor goes away; fit once more when it has settled.
        _refitTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(1200), DispatcherPriority.Background, (_, _) =>
        {
            _refitTimer!.Stop();
            FitTvToMonitor("display change settled", fromWindow: true);
        }, Dispatcher);
        _refitTimer.Stop();
        _refitTimer.Start();
    }

    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(nint hdc, nint clip, MonitorEnumProc cb, nint data);
    private delegate bool MonitorEnumProc(nint monitor, nint hdc, nint rect, nint data);

    private static List<string> DisplayList()
    {
        var list = new List<string>();
        EnumDisplayMonitors(0, 0, (m, _, _, _) =>
        {
            var info = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
            if (GetMonitorInfo(m, ref info))
                list.Add($"{info.szDevice.Replace(@"\\.\", "")} {info.rcMonitor.Right - info.rcMonitor.Left}x{info.rcMonitor.Bottom - info.rcMonitor.Top} at {info.rcMonitor.Left},{info.rcMonitor.Top}{((info.dwFlags & 1) != 0 ? " primary" : "")}");
            return true;
        }, 0);
        return list;
    }
}
