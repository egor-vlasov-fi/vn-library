using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Models;

namespace VNLibrary;

/// <summary>
/// v1.66 the pointer stays hidden through trailer playback with the controller (report on 1.65: the cursor occasionally showed while a
/// trailer was already playing, trigger unknown). The launcher's hidden flag alone doesn't say what the screen shows: the player is a
/// WebView2 window in another process, with its own host windows, and any window that gets a WM_SETCURSOR under the parked pointer (a
/// window appearing, resizing or going) can put its own arrow up without the launcher hearing of it.
/// <list type="bullet">
/// <item>While a trailer is open and the pointer counts as hidden, the real (Win32) cursor is checked three times a second. If it shows
/// although the pointer hasn't moved, it is hidden again, and the log names the window it showed over (the surface) once per episode.</item>
/// <item>Leaving the foreground (Xbox Guide / Game Bar, a notification, Alt+Tab) shows the pointer as before; coming back during the trailer
/// with the pointer where it was hides it again. 1.65 kept it shown until the next controller press, which playback may not have.</item>
/// <item>The player page's own idle pointer ignores the moves Windows makes up when a window changes under a still pointer.</item>
/// </list>
/// A real mouse move still shows the pointer through the existing paths (window hook, page "realmove"); the check never fights one.
/// </summary>
public partial class MainWindow
{
    private DispatcherTimer? _trailerCursorWatch;
    private bool _trailerCursorSeen;              // the current visible episode is logged once
    private bool _hiddenWhenDeactivated;
    private POINT _deactivatedAt;
    private bool _deactivatedAtKnown;

    /// <summary>The trailer player is open: watch the real cursor while the pointer counts as hidden.</summary>
    private void StartTrailerCursorWatch()
    {
        _trailerCursorSeen = false;
        _trailerCursorWatch ??= new DispatcherTimer(TimeSpan.FromMilliseconds(330), DispatcherPriority.Background, (_, _) => TrailerCursorTick(), Dispatcher);
        _trailerCursorWatch.Start();
    }

    [DllImport("user32.dll")] private static extern nint GetAncestor(nint h, uint flags);

    /// <summary>Verification: the next N checks read a visible arrow at the parked position ("moved": away from it); the isolated test desktop has no visible cursor.</summary>
    internal int DebugFakeCursor;
    internal bool DebugFakeCursorMoved;

    private void TrailerCursorTick()
    {
        if (!MediaOpen || _mediaKind != "trailer") { _trailerCursorWatch?.Stop(); return; }
        if (!_tvPointerHidden) { _trailerCursorSeen = false; return; }
        var ci = new CURSORINFO { cbSize = Marshal.SizeOf<CURSORINFO>() };
        bool fake = DebugHooks && DebugFakeCursor > 0;
        if (fake) { DebugFakeCursor--; ci.flags = 1; ci.hCursor = LoadCursor(0, 32512); ci.pt = DebugFakeCursorMoved ? new POINT { X = _tvPointerAt.X + 40, Y = _tvPointerAt.Y } : _tvPointerAt; }
        else if (!GetCursorInfo(ref ci)) return;
        bool showing = (ci.flags & 1) != 0 && ci.hCursor != 0;
        if (!showing) { _trailerCursorSeen = false; return; }
        if (PointerPolicy.IsRealMove(_tvPointerAt.X, _tvPointerAt.Y, ci.pt.X, ci.pt.Y)) { if (fake) Log.Info("Debug cursorfake: moved pointer left alone"); return; } // a real move: its own path shows the pointer
        // only over VN Library's own window (the player's video is a child window of it from the browser's process); never another app's
        var hwnd = new WindowInteropHelper(this).Handle;
        if (!fake && GetAncestor(WindowFromPoint(ci.pt), 2 /* GA_ROOT */) != hwnd) return;
        if (!_trailerCursorSeen)
            Log.Info($"TV Mode: pointer showed during the trailer without a mouse move ({CursorShape(ci.hCursor)} over {(fake ? "a test arrow" : WindowOwner(ci.pt))}; {(_mFullscreen ? "fullscreen" : "with controls")}, {(_mPaused ? "paused" : "playing")}); hidden again");
        _trailerCursorSeen = true;
        ReassertHiddenPointer("trailer cursor check", log: false); // (logged once per episode above)
    }

    /// <summary>Called before the pointer is shown for leaving the foreground.</summary>
    private void NoteDeactivatedPointer()
    {
        _hiddenWhenDeactivated = _tv && _tvPointerHidden && MediaOpen && _mediaKind == "trailer";
        _deactivatedAtKnown = _hiddenWhenDeactivated && GetCursorPos(out _deactivatedAt);
    }

    private void TrailerPointerOnActivated()
    {
        if (!_hiddenWhenDeactivated) return;
        _hiddenWhenDeactivated = false;
        if (!_tv || _tvPointerHidden || !MediaOpen || _mediaKind != "trailer") return;
        // only a known move keeps it shown (the position can't be read while another desktop has the input, e.g. a test desktop)
        if (_deactivatedAtKnown && GetCursorPos(out var p) && PointerPolicy.IsRealMove(_deactivatedAt.X, _deactivatedAt.Y, p.X, p.Y))
        {
            Log.Info("TV Mode: back in front during the trailer with the mouse moved; the pointer stays shown");
            return;
        }
        HideTvPointer("back in front during the trailer; the pointer hasn't moved");
    }
}
