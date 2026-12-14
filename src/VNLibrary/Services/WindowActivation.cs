using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using VNLibrary.Core;
using VNLibrary.Core.Launch;
using VNLibrary.Core.Native;

namespace VNLibrary.Services;

/// <summary>
/// v1.14: bringing VN Library back after a game closes, and telling who owns the foreground while a game runs. No synthetic
/// keyboard or mouse input is used.
/// </summary>
public static class WindowActivation
{
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint h);
    [DllImport("user32.dll")] private static extern bool BringWindowToTop(nint h);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint h, int cmd);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint h);
    [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint a, uint b, bool attach);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(nint h, StringBuilder sb, int max);
    [DllImport("user32.dll")] private static extern bool FlashWindowEx(ref FLASHWINFO info);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint h, uint flags);

    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LASTINPUTINFO info);
    [StructLayout(LayoutKind.Sequential)] private struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }

    /// <summary>Tick count (Environment.TickCount, 32-bit) of the last keyboard or mouse input anywhere; controllers don't count.</summary>
    public static uint LastInputTick()
    {
        var li = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        return GetLastInputInfo(ref li) ? li.dwTime : 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FLASHWINFO { public uint cbSize; public nint hwnd; public uint dwFlags; public uint uCount; public uint dwTimeout; }

    private const int SW_RESTORE = 9;
    private static readonly uint OwnPid = (uint)Environment.ProcessId;

    public static string ClassName(nint h)
    {
        var sb = new StringBuilder(128);
        GetClassNameW(h, sb, sb.Capacity);
        return sb.ToString();
    }

    /// <summary>True when the foreground window belongs to VN Library (main window, a dialog, a menu or a message box).</summary>
    public static bool OwnsForeground() => Win32.GetForegroundProcessId() == OwnPid;

    /// <summary>Brings the window to the front (restoring it if minimized). Returns whether it is now in front.</summary>
    public static bool Activate(Window w)
    {
        var h = new WindowInteropHelper(w).Handle;
        if (h == 0) return false;
        // v1.19: unattended test launches never take the user's foreground, not even for the return from a game.
        if (ActivationGuard.Enabled) { Log.Info($"Activation guard: bringing \"{w.Title}\" to the front was skipped (test launch)"); return true; }
        if (IsIconic(h)) ShowWindow(h, SW_RESTORE);
        if (SetForegroundWindow(h) && Win32.GetForegroundWindowRaw() == h) return true;
        // Windows limits background processes; joining the foreground thread's input queue for the call is the standard way.
        var fg = Win32.GetForegroundWindowRaw();
        uint fgThread = fg == 0 ? 0 : Win32.GetWindowThreadProcessId(fg, out _);
        uint me = GetCurrentThreadId();
        bool attached = fgThread != 0 && fgThread != me && AttachThreadInput(me, fgThread, true);
        try
        {
            BringWindowToTop(h);
            SetForegroundWindow(h);
        }
        finally { if (attached) AttachThreadInput(me, fgThread, false); }
        bool ok = Win32.GetForegroundWindowRaw() == h;
        if (!ok) Flash(w);
        return ok;
    }

    /// <summary>Bring another window of a game VN Library started to the front (VN Library is in front, so Windows allows it).</summary>
    public static bool BringForward(nint h)
    {
        // v1.38: a verification launch with a stand-in foreground "hands over" by moving the stand-in (nothing real is activated).
        if (ActivationGuard.Enabled && ForegroundDebug.Override is not null) { ForegroundDebug.Override = () => h; Log.Info("Activation guard: foreground stand-in moved to the game window (test launch)"); return true; }
        if (ActivationGuard.Enabled) { Log.Info("Activation guard: bringing a game window forward was skipped (test launch)"); return true; }
        if (IsIconic(h)) ShowWindow(h, SW_RESTORE);
        return SetForegroundWindow(h);
    }

    /// <summary>v1.60.1 the in-game Friends overlay's window while it is open (0 otherwise): it counts as part of playing the game,
    /// never as the launcher being in front.</summary>
    public static nint OverlayWindow { get; set; }

    /// <summary>
    /// v1.60.1 gives the in-game overlay keyboard focus over the game. Only the overlay's own window is activated: the main launcher
    /// window is never restored, activated or raised. Returns whether the overlay is now the foreground window.
    /// </summary>
    public static bool ActivateOverlay(nint h)
    {
        if (ActivationGuard.Enabled && ForegroundDebug.Override is not null) { ForegroundDebug.Override = () => h; Log.Info("Activation guard: foreground stand-in moved to the overlay (test launch)"); return true; }
        if (ActivationGuard.Enabled) { Log.Info("Activation guard: activating the overlay was skipped (test launch)"); return false; }
        if (SetForegroundWindow(h) && Win32.GetForegroundWindowRaw() == h) return true;
        // a controller shortcut has no keyboard event behind it: join the game's input queue for the call (standard approach)
        var fg = Win32.GetForegroundWindowRaw();
        uint fgThread = fg == 0 ? 0 : Win32.GetWindowThreadProcessId(fg, out _);
        uint me = GetCurrentThreadId();
        bool attached = fgThread != 0 && fgThread != me && AttachThreadInput(me, fgThread, true);
        try { SetForegroundWindow(h); }
        finally { if (attached) AttachThreadInput(me, fgThread, false); }
        return Win32.GetForegroundWindowRaw() == h;
    }

    public static nint RootOf(nint h) => GetAncestor(h, 2 /* GA_ROOT */) is var r && r != 0 ? r : h;

    /// <summary>v1.38 diagnostics: a window with its place and the styles that decide stacking.</summary>
    public static string DescribeWindow(nint h)
    {
        if (h == 0 || !Win32.IsWindow(h)) return "(gone)";
        Win32.GetWindowRect(h, out var r);
        return $"{Describe(h)} {r.Right - r.Left}x{r.Bottom - r.Top} at {r.Left},{r.Top}{(Win32.IsTopmost(h) ? ", always-on-top" : "")}{(Win32.IsIconic(h) ? ", minimized" : "")}{(Win32.IsHungAppWindow(h) ? ", not responding" : "")}";
    }

    /// <summary>Flash the taskbar button until the window is activated (used instead of stealing the foreground).</summary>
    public static void Flash(Window w)
    {
        var h = new WindowInteropHelper(w).Handle;
        if (h == 0) return;
        var fi = new FLASHWINFO { cbSize = (uint)Marshal.SizeOf<FLASHWINFO>(), hwnd = h, dwFlags = 0x2 | 0xC /* TRAY | TIMERNOFG */, uCount = 3 };
        FlashWindowEx(ref fi);
    }

    /// <summary>Who owns the foreground right now, relative to a game session's processes.</summary>
    public static ForegroundOwner Classify(IReadOnlyCollection<uint>? gamePids)
    {
        var fg = Win32.GetForegroundWindow();
        if (fg == 0) return ForegroundOwner.None;
        Win32.GetWindowThreadProcessId(fg, out var pid);
        if (pid == OwnPid) return OverlayWindow != 0 && (fg == OverlayWindow || GetAncestor(fg, 2) == OverlayWindow) ? ForegroundOwner.Overlay : ForegroundOwner.Launcher;
        if (gamePids is not null && gamePids.Contains(pid)) return ForegroundOwner.Game;
        var root = GetAncestor(fg, 2 /* GA_ROOT */);
        var cls = ClassName(root == 0 ? fg : root);
        if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "TopLevelWindowForOverflowXamlIsland"
            or "Windows.UI.Core.CoreWindow" or "XamlExplorerHostIslandWindow" or "MultitaskingViewFrame" or "ForegroundStaging")
            return ForegroundOwner.Shell;
        var path = Win32.GetProcessImagePath(pid);
        var name = path is null ? "" : System.IO.Path.GetFileName(path);
        if (GameProcessTracker.SteamProcessNames.Contains(name)) return ForegroundOwner.Steam;
        return ForegroundOwner.Other;
    }

    public static string Describe(nint hwnd)
    {
        if (hwnd == 0) return "(none)";
        Win32.GetWindowThreadProcessId(hwnd, out var pid);
        var path = Win32.GetProcessImagePath(pid);
        return $"\"{Win32.GetWindowTitle(hwnd)}\" ({(path is null ? "?" : System.IO.Path.GetFileName(path))}, {ClassName(hwnd)})";
    }

    public static void LogForeground(string when) => Log.Info($"{when}: foreground {Describe(Win32.GetForegroundWindow())}");
}
