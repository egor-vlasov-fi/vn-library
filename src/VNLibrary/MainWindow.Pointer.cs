using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using VNLibrary.Core;
using VNLibrary.Core.Models;

namespace VNLibrary;

/// <summary>
/// v1.20 TV Mode pointer: the first deliberate controller press hides the mouse pointer over VN Library and clears hover
/// highlights and tooltips (the window stops hit-testing while hidden, so nothing under a parked pointer stays lit). A real
/// mouse move or click brings it back. Leaving TV Mode, switching to another app or handing off to a game restores it.
/// Only VN Library's own window is affected (an override cursor applies over its windows only); games never see it.
/// </summary>
public partial class MainWindow
{
    private bool _tvPointerHidden;
    private POINT _tvPointerAt;
    private const int WM_MOUSEMOVE = 0x0200, WM_LBUTTONDOWN = 0x0201, WM_RBUTTONDOWN = 0x0204, WM_MBUTTONDOWN = 0x0207, WM_MOUSEWHEEL = 0x020A, WM_XBUTTONDOWN = 0x020B;

    /// <summary>For diagnostics and the harness.</summary>
    public bool TvPointerHidden => _tvPointerHidden;

    private void InitTvPointer()
    {
        _pad.CommandReceived += (cmd, source) => { if (_tv) HideTvPointer($"controller {cmd} ({source})"); };
        Deactivated += (_, _) => { NoteDeactivatedPointer(); ShowTvPointer("VN Library is no longer in front"); };
        Activated += (_, _) => TrailerPointerOnActivated(); // v1.66
        SourceInitialized += (_, _) => (PresentationSource.FromVisual(this) as HwndSource)?.AddHook(PointerHook);
    }

    /// <summary>Raw mouse messages reach the window even while nothing in it hit-tests (the pointer is hidden).</summary>
    private nint PointerHook(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (!_tvPointerHidden) return 0;
        switch (msg)
        {
            case WM_MOUSEMOVE:
                // Windows also sends moves when the window under a still pointer changes; only a real move counts.
                if (GetCursorPos(out var p) && PointerPolicy.IsRealMove(_tvPointerAt.X, _tvPointerAt.Y, p.X, p.Y))
                    Dispatcher.BeginInvoke(() => ShowTvPointer("mouse moved"));
                break;
            case WM_LBUTTONDOWN or WM_RBUTTONDOWN or WM_MBUTTONDOWN or WM_XBUTTONDOWN or WM_MOUSEWHEEL:
                // v1.65 at once, before WPF handles this message: the window stops hit-testing while the pointer is hidden, and this used
                // to be queued (BeginInvoke), so WPF processed the press with nothing under it and the first click after controller use
                // was lost (the release then landed on a button that never saw a press). Now the press reaches the poster or control.
                ShowTvPointer("mouse button", sync: false);
                Dispatcher.BeginInvoke(() => SetTvPrompts(false, "mouse button")); // (no Mouse.Synchronize: it would re-read the cursor mid-press)
                break;
        }
        return 0;
    }

    private void HideTvPointer(string why)
    {
        GetCursorPos(out _tvPointerAt); // re-anchored on every press, so a pointer moved just before still hides
        if (_tv && _tvPointerHidden) { ReassertHiddenPointer(why); return; } // v1.63 an arrow left by the trailer's window goes on the next press
        if (!_tv || _tvPointerHidden) return;
        _tvPointerHidden = true;
        Mouse.OverrideCursor = Cursors.None;
        RootGrid.IsHitTestVisible = false; // hover and tooltips under the parked pointer end
        Mouse.Synchronize();
        foreach (var tip in OpenToolTips()) tip.IsOpen = false;
        SetCursor(0); PlayerPointerClass(); // v1.63 also over the trailer's own window
        Log.Info($"TV Mode: pointer hidden ({why})");
    }

    private void ShowTvPointer(string why, bool sync = true)
    {
        if (!_tvPointerHidden) return;
        _tvPointerHidden = false;
        Mouse.OverrideCursor = null;
        RootGrid.IsHitTestVisible = true;
        if (sync) Mouse.Synchronize(); // (not inside the window hook: the press being handled re-hit-tests anyway)
        PlayerPointerClass(); // v1.63
        Log.Info($"TV Mode: pointer shown ({why})");
    }

    private static IEnumerable<ToolTip> OpenToolTips() =>
        PresentationSource.CurrentSources.OfType<HwndSource>().Select(s => s.RootVisual).OfType<FrameworkElement>()
            .Select(v => v is ToolTip t ? t : (v as System.Windows.Controls.Primitives.Popup)?.Child as ToolTip ?? FindToolTip(v)).OfType<ToolTip>().Where(t => t.IsOpen).ToList();

    private static ToolTip? FindToolTip(DependencyObject d)
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var c = System.Windows.Media.VisualTreeHelper.GetChild(d, i);
            if (c is ToolTip t) return t;
            if (i < 3 && FindToolTip(c) is { } deeper) return deeper;
        }
        return null;
    }
}
