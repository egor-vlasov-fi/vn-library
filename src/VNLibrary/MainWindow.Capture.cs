using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using VNLibrary.Core;
using VNLibrary.Core.Launch;
using VNLibrary.Core.Models;
using VNLibrary.Services;
using VNLibrary.Views;

namespace VNLibrary;

/// <summary>
/// VN Library screenshots: the keyboard shortcut and the controller's Take screenshot binding both end in
/// <see cref="RequestCapture"/>, which captures only when the tracked game is in front, saves a PNG of its client area
/// under the edition's own folder, confirms briefly and refreshes My screenshots.
/// </summary>
public partial class MainWindow
{
    private readonly CaptureHotkey _hotkey = new();
    private int _capturesInFlight;

    /// <summary>Verification hook (VNLIBRARY_DEBUG_WINDOW only): WM_APP+0x51 feeds the shortcut key, WM_APP+0x52 a controller press.</summary>
    private const int WM_APP_DEBUG_KEY = 0x8000 + 0x51, WM_APP_DEBUG_PAD = 0x8000 + 0x52, WM_APP_DEBUG_POINTER = 0x8000 + 0x53;
    private static readonly bool DebugHooks = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("VNLIBRARY_DEBUG_WINDOW"));

    private void InitCapture()
    {
        _hotkey.VirtualKey = S.Settings.ScreenshotKey;
        _hotkey.GameInFront = () => S.ActiveSession is { HasEnded: false } s && CaptureEnabled(s) && s.Tracker.IsForeground();
        _hotkey.Pressed += ignoreForeground => Dispatcher.BeginInvoke(() => RequestCapture("keyboard shortcut", ignoreForeground));
        S.SessionChanged += () => Dispatcher.BeginInvoke(UpdateCaptureHook);
        Closed += (_, _) => _hotkey.Dispose();
        if (DebugHooks)
            SourceInitialized += (_, _) => (PresentationSource.FromVisual(this) as HwndSource)?.AddHook(DebugCaptureHook);
    }

    /// <summary>Capture is on for the edition as currently saved (edits made during a session apply at once).</summary>
    private bool CaptureEnabled(GameSession s) => (_vm.Entries.FirstOrDefault(x => x.Id == s.Entry.Id)?.Model ?? s.Entry).EffectiveCapture;

    /// <summary>The shortcut hook exists only while a capture-enabled game runs.</summary>
    private void UpdateCaptureHook()
    {
        bool want = S.ActiveSession is { HasEnded: false } s && CaptureEnabled(s) && _hotkey.VirtualKey != 0;
        if (want) _hotkey.Install(); else _hotkey.Uninstall();
    }

    /// <summary>Settings changed the shortcut.</summary>
    public void ApplyCaptureSettings()
    {
        _hotkey.Uninstall();
        _hotkey.VirtualKey = S.Settings.ScreenshotKey;
        UpdateCaptureHook();
        UpdateGallery(selectionChanged: false);
    }

    /// <summary>Hook up a new session's controller Take screenshot binding.</summary>
    private void WireSession(GameSession session)
    {
        session.ScreenshotRequested += _ => Dispatcher.BeginInvoke(() => RequestCapture("controller", ignoreForeground: false));
    }

    private void RequestCapture(string origin, bool ignoreForeground)
    {
        var s = S.ActiveSession;
        bool pad = origin.StartsWith("controller", StringComparison.Ordinal);
        // v1.7: a press that reaches the capture action but is blocked says why (log + status line; a toast over the game
        // for controller presses, since nothing else would be visible while playing).
        void Blocked(string why, bool toast)
        {
            Log.Info($"Screenshot ({origin}) not taken: {why}");
            if (!pad) return;
            _vm.SetStatus($"Screenshot ({origin}) not taken: {why}", error: true);
            if (toast && s?.FindGameWindow() is nint h && h != 0) CaptureToast.Show($"Screenshot not taken: {why}", false, WindowRect(h));
        }
        if (s is null || s.HasEnded) { Blocked("no game is running", false); return; }
        var vm = _vm.Entries.FirstOrDefault(x => x.Id == s.Entry.Id);
        if (vm is null || !vm.Model.EffectiveCapture) { Blocked("VN Library screenshots are off for this edition (Controller → VN Library screenshots)", true); return; }
        bool inFront = s.Tracker.IsForeground();
        if (!inFront && !ignoreForeground) { Blocked($"\"{vm.Title}\" isn't the window in front", false); return; }
        var hwnd = s.FindGameWindow();
        if (hwnd == 0)
        {
            Blocked($"the window of \"{vm.Title}\" couldn't be found", false);
            _vm.SetStatus($"Screenshot not taken: the window of \"{vm.Title}\" couldn't be found.", error: true);
            return;
        }
        var path = PersonalScreenshots.NewCapturePath(S.Paths.ScreenshotsDir(vm.Id), DateTime.Now);
        var target = WindowRect(hwnd);
        Interlocked.Increment(ref _capturesInFlight);
        Log.Info($"Screenshot requested ({origin}) for '{vm}'{(ignoreForeground && !inFront ? " [verification: foreground check skipped]" : "")}");
        Task.Run(() => GameCapture.CaptureToPng(hwnd, path, inFront)).ContinueWith(t =>
        {
            Interlocked.Decrement(ref _capturesInFlight);
            var r = t.IsFaulted ? new CaptureResult(false, null, 0, 0, "", t.Exception?.GetBaseException().Message ?? "Capture failed.") : t.Result;
            CaptureToast.Show(r.Ok ? $"{r.Message} · {vm.Title}" : r.Message, r.Ok, target);
            _vm.SetStatus(r.Ok ? $"Screenshot saved ({origin}) for \"{vm.Title}\" ({r.Width}×{r.Height}): {r.Path}" : $"Screenshot ({origin}) not taken: {r.Message}", error: !r.Ok);
            Log.Info(r.Ok ? $"Screenshot saved ({origin}) for '{vm}': {r.Path}" : $"Screenshot ({origin}) failed for '{vm}': {r.Message}");
            if (!r.Ok) return;
            if (S.Settings.ShutterSound) Shutter.Play();
            vm.RefreshPersonal();
            if (ReferenceEquals(vm, _vm.Selected)) { _galleryTab = GalleryTab.Mine; _userPickedMine = true; }
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int L, T, R, B; }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint h, out RECT r);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint h, int attr, out RECT r, int size);

    /// <summary>The window's visible bounds in physical pixels (without the invisible resize border), for the toast.</summary>
    private static (int L, int T, int R, int B) WindowRect(nint hwnd)
    {
        if (DwmGetWindowAttribute(hwnd, 9 /* DWMWA_EXTENDED_FRAME_BOUNDS */, out var r, Marshal.SizeOf<RECT>()) != 0) GetWindowRect(hwnd, out r);
        return (r.L, r.T, r.R, r.B);
    }

    private nint DebugCaptureHook(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == WM_APP_DEBUG_KEY)
        {
            // wParam: 1 = key down (repeats allowed), 0 = key up. lParam: 1 = skip the foreground check (pipeline test only).
            _hotkey.OnKey(wParam != 0, ignoreForeground: lParam == 1);
            handled = true;
        }
        else if (msg == WM_APP_DEBUG_PAD)
        {
            RequestCapture("controller (verification)", ignoreForeground: lParam == 1);
            handled = true;
        }
        else if (msg == WM_APP_DEBUG_POINTER)
        {
            // v1.10 tilt check: wParam 1 = pointer over the selected poster at lParam (x | y << 16, thousandths of its width/height), 0 = leave.
            if (SelectedPoster() is VNLibrary.Controls.TiltPoster tp)
            {
                double nx = (lParam & 0xFFFF) / 1000.0 * 2 - 1, ny = ((lParam >> 16) & 0xFFFF) / 1000.0 * 2 - 1;
                tp.SetPointer(nx, ny, wParam != 0);
            }
            handled = true;
        }
        return 0;
    }
}
