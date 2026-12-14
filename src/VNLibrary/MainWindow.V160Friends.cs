using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using VNLibrary.Core;
using VNLibrary.Core.Inbox;
using VNLibrary.Services;
using VNLibrary.Views;

namespace VNLibrary;

/// <summary>
/// v1.60 Friends in the launcher (My Profile › Friends: a panel sliding up from the lower right) and the lightweight in-game overlay
/// that reuses it. The overlay's shortcut (Settings: FriendsOverlayKey, default Ctrl+Shift+F, never Steam's Shift+Tab) is registered
/// only while a tracked game is running and Add from phone is connected; the overlay is closed until it is pressed.
/// Supported: games in a window or borderless full screen (a normal top-most window above the game; nothing is injected). Exclusive
/// full-screen games can't show another window on top: Windows switches away from the game instead, so the overlay isn't offered
/// there (see <see cref="ToggleOverlay"/>).
/// </summary>
public partial class MainWindow
{
    private FriendsPanel? _friendsPanel;
    private const int WM_HOTKEY = 0x0312, OverlayHotKeyId = 0x6060;
    private bool _overlayKeyOn;
    private HwndSource? _hotkeySource;

    private InboxHttpApi? FriendsApi() => PhoneInbox.Connection is { } c ? new InboxHttpApi(c) : null;

    /// <summary>Opens (or brings back) the launcher's Friends panel at the lower right of this window.</summary>
    private void OpenFriendsPanel(string origin)
    {
        if (_friendsPanel is { IsOverlay: false, IsVisible: true } open) { open.Activate(); return; }
        _friendsPanel?.Dismiss("replaced");
        var p = new FriendsPanel(FriendsApi) { Owner = this };
        var area = WindowState == WindowState.Maximized || IsTvFullScreen() ? SystemParameters.WorkArea : new Rect(Left, Top, ActualWidth, ActualHeight);
        if (WindowState == WindowState.Maximized || IsTvFullScreen())
        {
            // this window's own display (not always the primary one)
            var tl = PointToScreen(new Point(0, 0));
            var src = PresentationSource.FromVisual(this);
            var m = src?.CompositionTarget?.TransformFromDevice ?? System.Windows.Media.Matrix.Identity;
            var dip = m.Transform(tl);
            area = new Rect(dip.X, dip.Y, ActualWidth, ActualHeight);
        }
        p.PlaceIn(area);
        p.Closed += (_, _) => { if (ReferenceEquals(_friendsPanel, p)) _friendsPanel = null; RefocusAfterFriends(origin); };
        _friendsPanel = p;
        Log.Info($"Friends panel: opened from {origin}");
        p.Show();
        p.Activate();
    }

    private bool IsTvFullScreen() => WindowStyle == WindowStyle.None;

    private void RefocusAfterFriends(string origin)
    {
        if (origin == "My Profile" && ProfAnchor("friends") is FrameworkElement f && f.IsVisible) PadNavigator.SetFocus(f);
    }

    // ---------------------------------------------------------------- the in-game overlay

    private void InitFriendsOverlay()
    {
        SourceInitialized += (_, _) =>
        {
            _hotkeySource = PresentationSource.FromVisual(this) as HwndSource;
            _hotkeySource?.AddHook(HotKeyHook);
        };
        Closed += (_, _) => SetOverlayKey(false, "closing");
    }

    /// <summary>Called when the running game changes (live activity): the shortcut exists only while a game runs.</summary>
    private void UpdateOverlayKey(string why) => SetOverlayKey(_activity?.Current is not null && S.Settings.FriendsOverlay && PhoneInbox.Connected, why);

    private void SetOverlayKey(bool on, string why)
    {
        var h = _hotkeySource?.Handle ?? 0;
        if (h == 0 || on == _overlayKeyOn) return;
        if (!on) { UnregisterHotKey(h, OverlayHotKeyId); _overlayKeyOn = false; Log.Info($"Overlay: shortcut off ({why})"); return; }
        if (HotKey.Parse(S.Settings.FriendsOverlayKey) is not { } k) { Log.Warn($"Overlay: the shortcut '{S.Settings.FriendsOverlayKey}' isn't usable (needs Ctrl, Alt or Win and one key; not Shift+Tab)"); return; }
        _overlayKeyOn = RegisterHotKey(h, OverlayHotKeyId, k.Modifiers | 0x4000 /* MOD_NOREPEAT */, k.Key);
        Log.Info(_overlayKeyOn ? $"Overlay: shortcut {k.Text} on ({why})" : $"Overlay: {k.Text} is taken by another program (error {Marshal.GetLastWin32Error()}); the overlay can't be opened with it");
    }

    private IntPtr HotKeyHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && (int)wParam == OverlayHotKeyId) { handled = true; Dispatcher.BeginInvoke(() => ToggleOverlay("shortcut")); }
        return IntPtr.Zero;
    }

    /// <summary>Opens the overlay over the running game (or closes it when open).</summary>
    private void ToggleOverlay(string how)
    {
        if (_friendsPanel is { IsOverlay: true } open) { open.Dismiss(how); return; }
        var session = S.ActiveSession is { HasEnded: false } a ? a : _trackOnly is { HasEnded: false } t ? t : null;
        nint game = session?.FindGameWindow() ?? 0;
        if (game == 0 && Core.Native.Win32.GetForegroundWindowRaw() is var fg && fg != 0 && !WindowActivation.OwnsForeground()) game = fg; // a running game we only know through Steam
        if (game == 0) { Log.Info($"Overlay: no game window to show it over ({how})"); return; }
        if (IsExclusiveFullScreen(game)) { Log.Info("Overlay: the game seems to run in exclusive full screen; not opened (use windowed or borderless)"); return; }
        string? title = (string?)_activity?.Current?["title"];
        var p = new FriendsPanel(FriendsApi, game, title);
        p.SourceInitialized += (_, _) => p.PlaceOverGame();
        p.Closed += (_, _) => { if (ReferenceEquals(_friendsPanel, p)) _friendsPanel = null; };
        _friendsPanel?.Dismiss("replaced by the overlay");
        _friendsPanel = p;
        Log.Info($"Overlay: opened over the game ({how})");
        p.Show();
        WindowActivation.BringForward(new WindowInteropHelper(p).Handle);
        p.Activate();
    }

    /// <summary>Windows reports a Direct3D exclusive full-screen app in front (QUNS_RUNNING_D3D_FULL_SCREEN): another window can't be
    /// shown on top of it without leaving the game, so the overlay isn't opened there.</summary>
    private static bool IsExclusiveFullScreen(nint game) => SHQueryUserNotificationState(out int st) == 0 && st == 4;

    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(nint hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint hWnd, int id);
    [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);
}
