using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using VNLibrary.Core;
using VNLibrary.Core.Native;

namespace VNLibrary.Services;

/// <summary>
/// v1.19 test-launch guard. Unattended verification launches (VNLIBRARY_DEBUG_WINDOW set, or VNLIBRARY_NO_ACTIVATE=1) must never
/// cover or activate the user's working desktop. The guard:
///  - creates every VN Library top-level window with WS_EX_NOACTIVATE (Windows won't hand it the foreground on show/click);
///  - logs the managed call stack whenever one of its windows is activated anyway, so the trigger can be identified;
///  - hands the foreground straight back to the window the user had in front.
/// VNLIBRARY_ACTIVATION_GUARD=trace keeps normal activation (no WS_EX_NOACTIVATE) but still logs and gives the foreground back,
/// which is how the startup activation was reproduced. Normal user launches are untouched.
/// </summary>
public static class ActivationGuard
{
    [DllImport("user32.dll")] private static extern nint GetWindowLongPtrW(nint h, int idx);
    [DllImport("user32.dll")] private static extern nint SetWindowLongPtrW(nint h, int idx, nint v);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint h);
    [DllImport("user32.dll")] private static extern bool IsWindow(nint h);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint h);
    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_NOACTIVATE = 0x08000000;
    private const int WM_ACTIVATE = 0x0006, WM_ACTIVATEAPP = 0x001C, WM_MOUSEACTIVATE = 0x0021, MA_NOACTIVATE = 3;

    private static readonly string Mode = (Environment.GetEnvironmentVariable("VNLIBRARY_ACTIVATION_GUARD") ?? "").Trim().ToLowerInvariant();

    /// <summary>The guard runs for verification launches only.</summary>
    public static readonly bool Enabled = Mode != "off" &&
        (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("VNLIBRARY_DEBUG_WINDOW")) || Environment.GetEnvironmentVariable("VNLIBRARY_NO_ACTIVATE") == "1");

    /// <summary>Block (WS_EX_NOACTIVATE) unless only tracing was asked for.</summary>
    public static bool Blocking => Enabled && Mode != "trace";

    private static readonly uint OwnPid = (uint)Environment.ProcessId;
    private static nint _userForeground;
    private static Timer? _sampler;
    private static int _activations;

    /// <summary>Number of times a VN Library window was activated during this run (tests read it from the log).</summary>
    public static int Activations => _activations;

    /// <summary>Start remembering which non-VN Library window the user has in front.</summary>
    public static void Start()
    {
        if (!Enabled || _sampler is not null) return;
        if (Blocking)
        {
            // Menus and popups (context menus, submenus, combo drop-downs) normally take Win32 focus when they open, which
            // activates their popup window. In test launches they work on WPF focus alone.
            HwndSource.DefaultAcquireHwndFocusInMenuMode = false;
            Keyboard.DefaultRestoreFocusMode = RestoreFocusMode.None;
        }
        Sample();
        Log.Info($"Activation guard on ({(Blocking ? "block" : "trace")}); user foreground at start: {WindowActivation.Describe(_userForeground)}");
        _sampler = new Timer(_ => Sample(), null, 200, 200);
    }

    private static nint _lastStolen;

    private static void Sample()
    {
        var fg = Win32.GetForegroundWindowRaw();
        if (fg == 0) return;
        Win32.GetWindowThreadProcessId(fg, out var pid);
        if (pid != OwnPid) { _userForeground = fg; _lastStolen = 0; return; }
        // Safety net for anything the window hooks don't see (a popup or menu window, a message box): give the foreground
        // straight back to the user's window.
        if (!Blocking || _userForeground == 0 || !IsWindow(_userForeground) || !IsWindowVisible(_userForeground)) return;
        bool ok = SetForegroundWindow(_userForeground);
        if (fg != _lastStolen)
        {
            Interlocked.Increment(ref _activations);
            Log.Warn($"Activation guard: VN Library window {WindowActivation.Describe(fg)} was in front; foreground {(ok ? "returned to" : "could not be returned to")} {WindowActivation.Describe(_userForeground)}");
        }
        _lastStolen = fg;
    }

    /// <summary>Hook a window (main window, dialogs) at creation.</summary>
    public static void Attach(Window w)
    {
        if (!Enabled) return;
        w.ShowActivated = false;
        w.SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(w).Handle;
            if (Blocking)
            {
                var ex = GetWindowLongPtrW(h, GWL_EXSTYLE);
                SetWindowLongPtrW(h, GWL_EXSTYLE, (nint)((long)ex | WS_EX_NOACTIVATE));
            }
            HwndSource.FromHwnd(h)?.AddHook((nint hwnd, int msg, nint wParam, nint lParam, ref bool handled) =>
            {
                if (msg == WM_MOUSEACTIVATE && Blocking) { handled = true; return MA_NOACTIVATE; }
                if ((msg == WM_ACTIVATE && (wParam & 0xFFFF) != 0) || (msg == WM_ACTIVATEAPP && wParam != 0))
                    OnActivated(w, hwnd, msg == WM_ACTIVATE ? "WM_ACTIVATE" : "WM_ACTIVATEAPP");
                return 0;
            });
        };
    }

    private static void OnActivated(Window w, nint hwnd, string msg)
    {
        int n = Interlocked.Increment(ref _activations);
        var back = _userForeground;
        // The stack shows the managed call that asked for activation when it came from this thread (SetFocus/SetActiveWindow,
        // ShowWindow, a WindowState change...); a stack with only the message pump means Windows or another process did it.
        var stack = string.Join(" <- ", Environment.StackTrace.Split('\n')
            .Select(l => l.Trim()).Where(l => l.StartsWith("at ") && !l.Contains("ActivationGuard") && !l.Contains("System.Environment"))
            .Select(l => l[3..].Split(" in ")[0]).Take(14));
        Log.Warn($"Activation guard: VN Library window \"{w.Title}\" ({w.GetType().Name}) activated ({msg}, #{n}); user foreground was {WindowActivation.Describe(back)}; stack: {stack}");
        if (back == 0 || !IsWindow(back) || !IsWindowVisible(back)) return;
        // Give it back right away (VN Library is in front now, so Windows allows the switch).
        w.Dispatcher.BeginInvoke(() =>
        {
            Win32.GetWindowThreadProcessId(Win32.GetForegroundWindowRaw(), out var pid);
            if (pid != OwnPid) return;
            bool ok = SetForegroundWindow(back);
            Log.Info($"Activation guard: foreground {(ok ? "returned to" : "could not be returned to")} {WindowActivation.Describe(back)}");
        }, System.Windows.Threading.DispatcherPriority.Send);
    }
}
