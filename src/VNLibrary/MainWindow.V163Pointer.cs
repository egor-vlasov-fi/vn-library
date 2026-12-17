using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using VNLibrary.Core;

namespace VNLibrary;

/// <summary>
/// v1.63 the pointer stays hidden through the trailer player with the controller only (hands-on finding on 1.62: opening a trailer with
/// the controller showed the arrow, and it stayed after B and while the launcher was driven with the controller, until the mouse moved).
/// <list type="bullet">
/// <item>Cause: the trailer is a WebView2, a window of the browser's own process laid over the launcher. Mouse.OverrideCursor (how the
/// launcher hides the pointer) applies to the launcher's windows only, so the page's own arrow showed when the video window appeared
/// under the parked pointer. When it went away, Windows kept that arrow (the cursor shape changes only on the next WM_SETCURSOR, i.e. the
/// next mouse move), and the launcher's controller presses never set it again because the pointer already counted as hidden.</item>
/// <item>Fix: while the pointer is hidden the player page has its own "pad" class (cursor: none over the whole page, set before its first
/// frame and on every change), and every controller press, the video window appearing or going and fullscreen on / off re-assert the
/// hidden shape with Win32 SetCursor(NULL). A real mouse move (over the launcher, or over the video: the page reports moves of more than a
/// few pixels; the move Windows makes up when a window appears under a still pointer doesn't count) shows the pointer as before.</item>
/// </list>
/// </summary>
public partial class MainWindow
{
    [StructLayout(LayoutKind.Sequential)] private struct CURSORINFO { public int cbSize, flags; public nint hCursor; public POINT pt; }
    [DllImport("user32.dll")] private static extern bool GetCursorInfo(ref CURSORINFO ci);
    [DllImport("user32.dll")] private static extern nint SetCursor(nint h);
    [DllImport("user32.dll")] private static extern nint LoadCursor(nint inst, nint id);
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(POINT p);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint h, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint h, StringBuilder s, int n);

    /// <summary>Sets the hidden shape again now (the arrow a foreign window left behind goes without waiting for a mouse move).</summary>
    private void ReassertHiddenPointer(string why, bool log = true)
    {
        if (!_tvPointerHidden) return;
        if (!ReferenceEquals(Mouse.OverrideCursor, Cursors.None)) Mouse.OverrideCursor = Cursors.None;
        var ci = new CURSORINFO { cbSize = Marshal.SizeOf<CURSORINFO>() };
        bool showing = GetCursorInfo(ref ci) && (ci.flags & 1) != 0 && ci.hCursor != 0;
        SetCursor(0);
        PlayerPointerClass();
        if (showing && log) Log.Info($"TV Mode: pointer hidden again ({why}; it showed {CursorShape(ci.hCursor)} over {WindowOwner(ci.pt)})");
    }

    /// <summary>The player page's "pad" class follows the launcher's hidden pointer.</summary>
    private void PlayerPointerClass()
    {
        if (_mView?.CoreWebView2 is null || _mFailed) return;
        try { _ = _mView.CoreWebView2.ExecuteScriptAsync(_tvPointerHidden ? "document.body.classList.add('pad')" : "document.body.classList.remove('pad')"); }
        catch (InvalidOperationException) { }
    }

    /// <summary>The page reported a real mouse move over the video.</summary>
    private void PlayerRealMove(string where = "") => Dispatcher.BeginInvoke(() => { if (_tvPointerHidden) { ShowTvPointer($"mouse moved over the trailer{(where.Length > 0 ? $", {where}" : "")}"); SetTvPrompts(false, "mouse moved over the trailer"); } });

    /// <summary>Re-assert after the video window appeared or went (Windows' made-up move lands on the new window under the pointer).</summary>
    private void ReassertHiddenPointerSoon(string why)
    {
        if (!_tvPointerHidden) return;
        Dispatcher.BeginInvoke(() => ReassertHiddenPointer(why), DispatcherPriority.Background);
        var t = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (s, _) => { ((DispatcherTimer)s!).Stop(); ReassertHiddenPointer(why); }, Dispatcher);
        t.Start();
    }

    private static string CursorShape(nint h) => h == 0 ? "no cursor" : h == LoadCursor(0, 32512) ? "the arrow" : h == LoadCursor(0, 32649) ? "the hand" : $"a cursor {h:x}";

    private static string WindowOwner(POINT p)
    {
        var w = WindowFromPoint(p);
        if (w == 0) return "nothing";
        GetWindowThreadProcessId(w, out uint pid);
        var sb = new StringBuilder(128); GetClassName(w, sb, sb.Capacity);
        return $"{sb} ({(pid == Environment.ProcessId ? "VN Library" : $"process {pid}")})";
    }

    /// <summary>Verification: the real cursor (Win32), the launcher's hidden state and the page's class.</summary>
    private string DescribeCursor()
    {
        var ci = new CURSORINFO { cbSize = Marshal.SizeOf<CURSORINFO>() };
        bool ok = GetCursorInfo(ref ci);
        bool showing = ok && (ci.flags & 1) != 0 && ci.hCursor != 0;
        return $"{(showing ? "VISIBLE" : "hidden")} ({CursorShape(ci.hCursor)}) at {ci.pt.X},{ci.pt.Y} over {WindowOwner(ci.pt)}; launcher pointer {(_tvPointerHidden ? "hidden" : "shown")}, override {(Mouse.OverrideCursor == Cursors.None ? "None" : Mouse.OverrideCursor?.ToString() ?? "none")}; media {(MediaOpen ? _mediaKind + (_mFullscreen ? "/full" : "") : "closed")}, video window {(_mView is null ? "none" : "shown")}";
    }
}
