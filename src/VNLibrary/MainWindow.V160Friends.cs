using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Inbox;
using VNLibrary.Core.Input;
using VNLibrary.Core.Launch;
using VNLibrary.Core.Models;
using VNLibrary.Core.Native;
using VNLibrary.Services;
using VNLibrary.Views;

namespace VNLibrary;

/// <summary>
/// Friends in the launcher and in game.
/// <list type="bullet">
/// <item>v1.60.1 My Profile › Friends is a tab inside the launcher window (the profile page's own card, backdrop, focus ring and
/// controller routing). v1.60 opened a separate window for it; that is gone.</item>
/// <item>The in-game overlay is a separate companion window (<see cref="FriendsOverlay"/>) over the game's window. v1.60 found in a
/// real session: the focus arbiter saw the overlay as "the launcher in front", put the game behind the launcher window and made the
/// launcher always-on-top, which looked like an Alt+Tab to the launcher. The overlay is now its own foreground owner
/// (<see cref="ForegroundOwner.Overlay"/>) and nothing here touches the launcher window.</item>
/// <item>Shortcuts exist only while a tracked game runs and Add from phone is connected: the keyboard shortcut (FriendsOverlayKey,
/// Ctrl+Shift+F by default) and the optional controller shortcut (FriendsOverlayPad, none by default). Either opens the overlay only
/// while the game itself is in front, and toggles it closed.</item>
/// </list>
/// Supported: games in a window or borderless full screen. Exclusive full screen (QUNS_RUNNING_D3D_FULL_SCREEN) is refused.
/// </summary>
public partial class MainWindow
{
    private const int WM_HOTKEY = 0x0312, OverlayHotKeyId = 0x6060;
    private bool _overlayKeyOn;
    private HwndSource? _hotkeySource;
    private FriendsOverlay? _overlay;
    private FriendsView? _profFriends;

    private InboxHttpApi? FriendsApi() => PhoneInbox.Connection is { } c ? new InboxHttpApi(c) : null;

    // ---------------------------------------------------------------- My Profile › Friends (inside the launcher window)

    private bool FriendsTabOpen => _profFriends is not null && ProfileOpen;

    /// <summary>Shows Friends in My Profile's card (same window, same backdrop); Back returns to My Profile on the Friends tile.</summary>
    private void OpenFriendsTab(string how)
    {
        if (!ProfileOpen || _profCard is null) { Log.Info($"Friends: not opened ({how}): My Profile isn't open"); return; }
        _profFriends?.Stop();
        var card = _profCard;
        card.Children.Clear(); card.RowDefinitions.Clear(); card.ColumnDefinitions.Clear();
        var v = new FriendsView(FriendsApi, large: true, crumb: $"{ProfileDisplayName} · My Profile", closeLabel: "Back to My Profile")
        {
            MaxWidth = 1120, HorizontalAlignment = HorizontalAlignment.Stretch, // one steady column (the list and a profile have the same width)
        };
        v.CloseRequested += why => CloseFriendsTab(why);
        v.AskText = (title, text, done) => AskName(title, text, "Find", s =>
        {
            done(s);
        }, cancelled: () => Dispatcher.BeginInvoke(() => { if (FriendsTabOpen) _profFriends!.FocusInitial("friends-handle"); }, DispatcherPriority.Loaded), maxLength: 32, freeText: true);
        v.Logged += _ => QueueTvHints();
        v.OpenTitle += OpenFriendTitle; // v1.61 a friend's running title → its Details; Back returns to their profile
        _profFriends = v;
        card.Children.Add(v);
        v.Start();
        Cue(UiCue.Confirm, "Friends opened");
        Dispatcher.BeginInvoke(() => { if (ReferenceEquals(_profFriends, v)) { v.FocusInitial(); QueueTvHints(); } }, DispatcherPriority.Loaded);
        Log.Info($"Friends: opened in My Profile ({how}), inside the launcher window; foreground {WindowActivation.Describe(Win32.GetForegroundWindow())}");
    }

    private void CloseFriendsTab(string how)
    {
        if (_profFriends is not { } v) return;
        v.Stop();
        _profFriends = null;
        Cue(UiCue.Back, "Friends closed");
        if (!ProfileOpen) return;
        BuildProfile();
        Dispatcher.BeginInvoke(() => { FocusProfile("friends"); QueueTvHints(); Log.Info($"Friends: back to My Profile ({how}); focus {PadNavigator.DescribeFocus(this)}"); }, DispatcherPriority.Loaded);
    }

    /// <summary>v1.61 Details of the title a friend is playing now: VN Library's Details (VNDB) or Game Shelf's (catalog id). The
    /// existing Save to Want to read / Want to play works there. Back runs <paramref name="back"/> (the friend's profile again).</summary>
    private void OpenFriendTitle(Core.Inbox.LiveTitle t, Action back)
    {
        if (t.GameId is { Length: > 0 } gid && t.VnId is null)
        {
            Log.Info($"Friends: Game Details of {gid} '{t.Title}' from a friend's profile");
            OpenGsDetails(new GdSubject { Id = gid }, null, "a friend's profile", back);
            return;
        }
        if (t.VnId is not { Length: > 0 } vid) return;
        var vn = new Core.Vndb.DiscoverVn(vid, t.Title) { ImageUrl = t.Cover is { Length: > 0 } c && c.StartsWith("https://", StringComparison.Ordinal) ? c : null };
        var row = new Views.DiscoverRow { Result = new Core.Vndb.DiscoverResult(vn, 0, "A friend is reading this now", LibraryEditionsOf(vid).Count > 0), IsSaved = Services.Wishlist.Contains(vid) };
        _ddStandalone = true;
        _ddReturn = back;
        _ddTrail.Clear();
        _ddList = [row]; _ddIndex = 0; _ddOrder = [0]; _ddWant = false;
        Log.Info($"Friends: Details of {vid} '{t.Title}' from a friend's profile");
        OpenDdPage();
        Dispatcher.BeginInvoke(FocusDdActions, DispatcherPriority.Loaded);
    }
    /// <summary>v1.61 where B from a standalone Details goes (a friend's profile); null: the Series shelf as before.</summary>
    private Action? _ddReturn;

    /// <summary>My Profile is closing or being rebuilt: the tab goes with it.</summary>
    private void DropFriendsTab()
    {
        _profFriends?.Stop();
        _profFriends = null;
    }

    // ---------------------------------------------------------------- the in-game overlay: shortcuts

    private void InitFriendsOverlay()
    {
        SourceInitialized += (_, _) =>
        {
            _hotkeySource = PresentationSource.FromVisual(this) as HwndSource;
            _hotkeySource?.AddHook(HotKeyHook);
        };
        Closed += (_, _) => { SetOverlayKey(false, "closing"); SetOverlayPad(false, "closing"); CloseOverlayForExit("VN Library closing"); };
        FriendsOverlay.PadReleased = () => (PadNavigator.LastButtons & ~GamepadSnapshot.Bit(Core.Models.PadButton.Guide)) == 0;
    }

    /// <summary>Called when the running game changes (live activity): the shortcuts exist only while a game runs.</summary>
    private void UpdateOverlayKey(string why)
    {
        bool on = _activity?.Current is not null && S.Settings.FriendsOverlay && PhoneInbox.Connected;
        SetOverlayKey(on, why);
        SetOverlayPad(on, why);
    }

    /// <summary>Settings changed a shortcut: re-register both with the new values.</summary>
    public void ReapplyOverlayShortcuts(string why)
    {
        SetOverlayKey(false, why); SetOverlayPad(false, why);
        UpdateOverlayKey(why);
    }

    private void SetOverlayKey(bool on, string why)
    {
        var h = _hotkeySource?.Handle ?? 0;
        if (h == 0 || on == _overlayKeyOn) return;
        if (!on) { UnregisterHotKey(h, OverlayHotKeyId); _overlayKeyOn = false; Log.Info($"Overlay: keyboard shortcut off ({why})"); return; }
        if (HotKey.Parse(S.Settings.FriendsOverlayKey) is not { } k) { Log.Warn($"Overlay: the shortcut '{S.Settings.FriendsOverlayKey}' isn't usable (needs Ctrl, Alt or Win and one key; not Shift+Tab)"); return; }
        _overlayKeyOn = RegisterHotKey(h, OverlayHotKeyId, k.Modifiers | 0x4000 /* MOD_NOREPEAT */, k.Key);
        Log.Info(_overlayKeyOn ? $"Overlay: keyboard shortcut {k.Text} on ({why})" : $"Overlay: {k.Text} is taken by another program (error {Marshal.GetLastWin32Error()}); the overlay can't be opened with it");
    }

    private IntPtr HotKeyHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && (int)wParam == OverlayHotKeyId) { handled = true; Dispatcher.BeginInvoke(() => ToggleOverlay("keyboard shortcut")); }
        return IntPtr.Zero;
    }

    private IDisposable? _padChordLease;
    private OverlayChord? _padChord;

    /// <summary>
    /// The optional controller shortcut: while a game runs (and only when one is chosen in Settings) VN Library reads the controller
    /// in the background, the same way its remapper does, to see the chord. Nothing is sent to the game and nothing is blocked.
    /// </summary>
    private void SetOverlayPad(bool on, string why)
    {
        var chord = on ? OverlayChord.Parse(S.Settings.FriendsOverlayPad) : null;
        if (chord is null)
        {
            if (Interlocked.Exchange(ref _padChordLease, null) is { } l) { Task.Run(l.Dispose); Log.Info($"Overlay: controller shortcut off ({why})"); }
            _padChord = null;
            return;
        }
        if (_padChordLease is not null && _padChord?.Mask == chord.Mask) return;
        if (Interlocked.Exchange(ref _padChordLease, null) is { } old) Task.Run(old.Dispose);
        _padChord = chord;
        _padChordLease = GamepadService.Shared.Acquire((in GamepadSnapshot snap, double _) =>
        {
            if (chord.Update(snap.Connected, snap.Buttons)) Dispatcher.BeginInvoke(() => ToggleOverlay($"controller shortcut {chord.Text}"), DispatcherPriority.Input);
        });
        Log.Info($"Overlay: controller shortcut {chord.Text} on ({why})");
    }

    /// <summary>The shortcuts as text (the overlay's footer, Settings).</summary>
    private string OverlayShortcutText()
    {
        var key = HotKey.Parse(S.Settings.FriendsOverlayKey)?.Text ?? S.Settings.FriendsOverlayKey;
        return OverlayChord.Parse(S.Settings.FriendsOverlayPad) is { } c ? $"{key} or {c.Text.Split(" (")[0]} toggles" : $"{key} toggles";
    }

    // ---------------------------------------------------------------- the in-game overlay: open / close

    /// <summary>
    /// Opens the overlay over the running game's window, or closes it when open. Opens only while the game itself is in front, in a
    /// window or borderless full screen, visible and not minimized; otherwise the game and the launcher stay exactly as they are
    /// (there is no fallback to Friends in the launcher window).
    /// </summary>
    private void ToggleOverlay(string how)
    {
        if (_overlay is { } open) { open.Dismiss(how, returnFocus: true); return; }
        if (!S.Settings.FriendsOverlay || !PhoneInbox.Connected) { Log.Info($"Overlay: not opened ({how}): {(!S.Settings.FriendsOverlay ? "turned off" : "Add from phone isn't connected")}"); return; }
        var (game, pids, title) = OverlayGame();
        if (game == 0) { Log.Info($"Overlay: not opened ({how}): no window of the running game was found"); return; }
        var fg = Win32.GetForegroundWindow();
        var owner = WindowActivation.Classify(pids);
        if (owner != ForegroundOwner.Game && WindowActivation.RootOf(fg) != game)
        {
            Log.Info($"Overlay: not opened ({how}): the game isn't in front ({owner}: {WindowActivation.Describe(fg)})");
            return;
        }
        int qs = SHQueryUserNotificationState(out int st) == 0 ? st : -1;
        if (qs == 3) { Log.Info($"Overlay: not opened ({how}): the game runs in exclusive full screen (notification state 3); use windowed or borderless"); return; }
        var ov = new FriendsOverlay(FriendsApi, game, title, OverlayShortcutText());
        ov.Finished += why =>
        {
            if (ReferenceEquals(_overlay, ov)) _overlay = null;
            Log.Info($"Overlay: gone ({why}); foreground {WindowActivation.Describe(Win32.GetForegroundWindow())}; launcher {WindowActivation.DescribeWindow(MainHandle)}");
        };
        _overlay = ov;
        if (!ov.Open(out var info)) { _overlay = null; Log.Info($"Overlay: not opened ({how}): {info}; game and launcher left as they were"); return; }
        Log.Info($"Overlay: opened ({how}; notification state {qs}) {info}; launcher {WindowActivation.DescribeWindow(MainHandle)}");
    }

    /// <summary>The running game's window: the awaited session's, then the remapper / tracking sessions'.</summary>
    private (nint Window, IReadOnlyCollection<uint>? Pids, string? Title) OverlayGame()
    {
        foreach (var s in new[] { AwaitedSession(_awaiting), S.ActiveSession, _trackOnly })
        {
            if (s is not { HasEnded: false }) continue;
            var w = s.Tracker.CurrentWindow(out _);
            if (w != 0) return (w, s.Tracker.TrackedPids, (string?)_activity?.Current?["title"] ?? s.Entry.Title);
        }
        return (0, null, null);
    }

    /// <summary>
    /// v1.60.1 safety net next to the overlay's own Deactivated handling (runs on the existing 250 ms session timer, so nothing
    /// extra polls): when anything other than the overlay is the foreground window while it is open, the user is elsewhere and
    /// the overlay closes without taking focus back.
    /// </summary>
    private void WatchOverlay()
    {
        if (_overlay is not { IsClosing: false } ov || ov.Handle == 0) return;
        var fg = Win32.GetForegroundWindow();
        if (fg == 0 || fg == ov.Handle || WindowActivation.RootOf(fg) == ov.Handle) return;
        ov.Dismiss($"{WindowActivation.Describe(fg)} is in front", returnFocus: false);
    }

    /// <summary>The game ended, VN Library is closing, or the launcher resumed after the game: the overlay goes at once without
    /// handing focus anywhere (the normal return-to-launcher path decides that).</summary>
    private void CloseOverlayForExit(string why)
    {
        if (_overlay is { } ov) ov.Dismiss(why, returnFocus: false, immediate: true);
    }

    /// <summary>Verification: VN Library's visible windows and the game's, top to bottom, with always-on-top flags.</summary>
    private string ZOrderReport()
    {
        var (game, _, _) = OverlayGame();
        var parts = new List<string>();
        uint me = (uint)Environment.ProcessId;
        for (nint h = GetTopWindow(0); h != 0; h = GetWindow(h, 2 /* GW_HWNDNEXT */))
        {
            if (!IsWindowVisible(h)) continue;
            Win32.GetWindowThreadProcessId(h, out var pid);
            string? who = h == MainHandle ? "launcher" : h == WindowActivation.OverlayWindow ? "overlay" : _overlay is { DimHandle: var dh } && dh != 0 && h == dh ? "overlay-dim" : h == game ? "game" : pid == me ? $"vn-other[{WindowActivation.ClassName(h)}]" : null;
            if (who is null) continue;
            parts.Add($"{who}{(Win32.IsTopmost(h) ? "(topmost)" : "")}");
        }
        return string.Join(" > ", parts);
    }

    /// <summary>Verification: the resolved text colours in the first friend row (rest and keyboard focus) and its card.</summary>
    private string FriendsInk()
    {
        FrameworkElement? host = FriendsTabOpen ? _profFriends : _overlay?.Content as FrameworkElement;
        if (host is null) return "no Friends view";
        var row = PadNavigator.Collect(host, null).OfType<System.Windows.Controls.Button>().FirstOrDefault(b => b.Tag is string t && t.StartsWith("friend:", StringComparison.Ordinal));
        if (row is null) return "no friend row";
        string Inks()
        {
            var list = new List<string>();
            void Walk(DependencyObject d)
            {
                for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(d); i++)
                {
                    var c = System.Windows.Media.VisualTreeHelper.GetChild(d, i);
                    if (c is System.Windows.Controls.TextBlock { Text.Length: > 0 } tb && tb.Foreground is System.Windows.Media.SolidColorBrush b) list.Add($"'{tb.Text}' {b.Color}");
                    Walk(c);
                }
            }
            Walk(row);
            return string.Join(", ", list);
        }
        var bg = row.Background is System.Windows.Media.SolidColorBrush cb ? cb.Color.ToString() : "?";
        string rest = Inks();
        PadNavigator.SetFocus(row);
        row.UpdateLayout();
        string focused = Inks();
        row.IsEnabled = false; row.UpdateLayout();
        string disabled = $"{Inks()} opacity {row.Opacity:0.00}";
        row.IsEnabled = true;
        PadNavigator.SetFocus(row);
        return $"card {bg}; button foreground {(row.Foreground as System.Windows.Media.SolidColorBrush)?.Color}; rest: {rest}; focused: {focused}; disabled: {disabled}";
    }

    [DllImport("user32.dll")] private static extern nint GetTopWindow(nint h);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint h, uint cmd);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint h);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(nint hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint hWnd, int id);
    [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);
}
