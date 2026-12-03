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
        Deactivated += (_, _) => ShowTvPointer("VN Library is no longer in front");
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
                Dispatcher.BeginInvoke(() => { ShowTvPointer("mouse button"); SetTvPrompts(false, "mouse button"); });
                break;
        }
        return 0;
    }

    private void HideTvPointer(string why)
    {
        GetCursorPos(out _tvPointerAt); // re-anchored on every press, so a pointer moved just before still hides
        if (!_tv || _tvPointerHidden) return;
        _tvPointerHidden = true;
        Mouse.OverrideCursor = Cursors.None;
        RootGrid.IsHitTestVisible = false; // hover and tooltips under the parked pointer end
        Mouse.Synchronize();
        foreach (var tip in OpenToolTips()) tip.IsOpen = false;
        Log.Info($"TV Mode: pointer hidden ({why})");
    }

    private void ShowTvPointer(string why)
    {
        if (!_tvPointerHidden) return;
        _tvPointerHidden = false;
        Mouse.OverrideCursor = null;
        RootGrid.IsHitTestVisible = true;
        Mouse.Synchronize();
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
