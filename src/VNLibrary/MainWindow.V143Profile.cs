using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Input;
using VNLibrary.Core.Models;
using VNLibrary.Services;
using VNLibrary.ViewModels;

namespace VNLibrary;

/// <summary>
/// v1.43 My Profile (TV Mode, local only). The round avatar in the TV header opens it: the display name and a local avatar (a
/// game's poster or a picture, cropped to a square copy in the profile folder; Reset goes back to the initial), the reading numbers
/// (<see cref="ProfileStats"/>: per title, statuses the user set, recorded play time), Recently played, and Recently removed with
/// Restore — the v1.42 removal list shared with the phone (<see cref="RecentlyRemoved"/>), so one history serves both. Name and
/// avatar are settings in this profile (preview sidecar); nothing is sent anywhere. Controller: D-pad between controls, A, B back.
/// Mouse: every control clicks, Close top right.
/// </summary>
public partial class MainWindow
{
    private Grid? _profRoot;
    private Grid? _profCard;
    private FrameworkElement? _profFrom;
    private BitmapSource? _avatarBmp;
    private string? _avatarLoaded;

    private bool ProfileOpen => _profRoot is { Visibility: Visibility.Visible };

    private string ProfileDisplayName => string.IsNullOrWhiteSpace(S.Settings.ProfileName) ? "Me" : S.Settings.ProfileName!.Trim();

    private static string Initial(string name) => name.Trim() is { Length: > 0 } n ? char.ToUpper(n.EnumerateRunes().First().ToString()[0]).ToString() : "M";

    // ---------- The avatar (header and page) ----------

    private BitmapSource? AvatarImage()
    {
        var rel = S.Settings.ProfileAvatar;
        if (string.IsNullOrWhiteSpace(rel)) { _avatarBmp = null; _avatarLoaded = null; return null; }
        if (rel == _avatarLoaded) return _avatarBmp;
        _avatarLoaded = rel;
        var full = System.IO.Path.Combine(S.Paths.Root, rel);
        _avatarBmp = File.Exists(full) ? Art.Load(full, 320) : null;
        if (_avatarBmp is null) Log.Warn($"My Profile: avatar {rel} not found or not readable; the initial is shown");
        return _avatarBmp;
    }

    private void UpdateProfileAvatar()
    {
        var bmp = AvatarImage();
        TvAvatarInitial.Text = Initial(ProfileDisplayName);
        TvAvatarImage.Fill = bmp is null ? null : new ImageBrush(bmp) { Stretch = Stretch.UniformToFill };
        TvAvatarImage.Visibility = bmp is null ? Visibility.Collapsed : Visibility.Visible;
        TvAvatarInitial.Visibility = bmp is null ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(TvProfileButton, $"My Profile ({ProfileDisplayName})");
        TvProfileButton.ToolTip = $"My Profile · {ProfileDisplayName}";
    }

    private FrameworkElement AvatarCircle(double size)
    {
        var g = new Grid { Width = size, Height = size };
        var bmp = AvatarImage();
        if (bmp is not null) g.Children.Add(new Ellipse { Fill = new ImageBrush(bmp) { Stretch = Stretch.UniformToFill } });
        else
        {
            var fill = new Ellipse(); fill.SetResourceReference(Shape.FillProperty, "AccentBrush"); g.Children.Add(fill);
            var t = new TextBlock { Text = Initial(ProfileDisplayName), FontSize = size * 0.45, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            t.SetResourceReference(TextBlock.ForegroundProperty, "OnAccentBrush");
            g.Children.Add(t);
        }
        var ring = new Ellipse { StrokeThickness = 2 }; ring.SetResourceReference(Shape.StrokeProperty, "T_40F4ECE7"); g.Children.Add(ring);
        return g;
    }

    // ---------- Open / close ----------

    private void TvProfile_Click(object sender, RoutedEventArgs e) => OpenProfile(sender as FrameworkElement, InputManager.Current.MostRecentInputDevice is MouseDevice ? "click" : "A");

    private void OpenProfile(FrameworkElement? from, string how, string focusKey = "edit")
    {
        if (!_tv || ProfileOpen) return;
        if (TvPageCovered) { Log.Info($"My Profile not opened ({how}): another page is open"); return; } // the header is under it
        var sw = System.Diagnostics.Stopwatch.StartNew();
        _profFrom = from ?? TvProfileButton;
        _ = SyncAccountProfileAsync("My Profile opened", force: DateTime.UtcNow - _acctSyncAt > TimeSpan.FromSeconds(10)); // v1.61.2
        _profTrip = null; // v1.44.2 opened again (back from a page, or from the header): any earlier route is finished
        EnsureProfilePage();
        _profRoot!.Visibility = Visibility.Visible;
        ApplyFooterLook(_profLook); // v1.50 the whole screen, footer included, in the profile's colours from the first frame
        // v1.44 the processed background is in memory after the first time: shown at once, checked again in the background
        _profPreview = null;
        ShowProfileBackdrop(_profBgBmp, _profBgLook, fade: false);
        BuildProfile();
        PrepareProfileShots(null); // v1.44.1 the avatar and background pickers' screenshots, listed in the background
        RefreshProfileBackdrop(show: true, how);
        Cue(UiCue.Confirm, "My Profile opened");
        if (Animate)
        {
            // the page fades in over the TV page and its content rises (one cached texture while it moves); the TV page under it
            // is hidden once the fade has finished (WPF would redraw it under every change on the profile)
            var fade = new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(Core.Models.Motion.Duration(TvMotion, 220))) { EasingFunction = MotionEase };
            fade.Completed += (_, _) => { if (ProfileOpen) CoverTvUnderProfile(true); };
            _profRoot.BeginAnimation(OpacityProperty, fade);
            PanelEntrance(_profCard!, 220, 16, cache: true);
        }
        else { _profRoot.BeginAnimation(OpacityProperty, null); _profRoot.Opacity = 1; CoverTvUnderProfile(true); }
        Dispatcher.BeginInvoke(() => { FocusProfile(focusKey); QueueTvHints(); }, DispatcherPriority.Loaded);
        Log.Info($"My Profile opened ({how}); UI work {sw.ElapsedMilliseconds} ms");
        MeasureOpen("My Profile open", sw);
    }

    private void CloseProfile(string how, bool refocus = true, bool quiet = false)
    {
        if (!ProfileOpen) return;
        DropFriendsTab(); // v1.60.1
        CoverTvUnderProfile(false);
        _profRoot!.BeginAnimation(OpacityProperty, null);
        _profRoot.Visibility = Visibility.Collapsed;
        MinCoverClosed("My Profile"); // v1.58.1
        _profCard!.Children.Clear();
        ApplyFooterLook(null); // v1.50 the Library's palette again (whatever the window's theme is now)
        if (!quiet) Cue(UiCue.Back, "My Profile closed");
        Log.Info($"My Profile closed ({how}); {TvTabName(CurrentTvTab)} under it"); // v1.44.2
        if (!refocus) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (_profFrom is { IsVisible: true } f) { PadNavigator.SetFocus(f); OnTvFocus(f); } else EnsureTvFocus();
            QueueTvHints();
        }, DispatcherPriority.Loaded);
    }

    /// <summary>v1.44 the TV page, header and artwork under My Profile are hidden while it is fully shown (shown again before it goes).</summary>
    private void CoverTvUnderProfile(bool cover)
    {
        var v = cover ? Visibility.Hidden : Visibility.Visible;
        if (TvPages.Visibility == v) return;
        TvPages.Visibility = TvHeader.Visibility = TvArtHost.Visibility = v;
    }

    private void EnsureProfilePage()
    {
        if (_profRoot is not null) return;
        var host = (Grid)TvDdPage.Parent;
        _profRoot = new Grid { Visibility = Visibility.Collapsed, ClipToBounds = true };
        Grid.SetRowSpan(_profRoot, 3);
        AutomationProperties.SetName(_profRoot, "My Profile");
        BuildProfileLayers(); // v1.44 background picture (or the built-in backdrop) and its soft overlays
        _profCard = new Grid { Margin = new Thickness(64, 30, 64, 178) }; // v1.44.1 a little more room for Recently played above the hints
        _profRoot.Children.Add(_profCard);
        // just above the Details page, below the sheets, keyboard and viewer declared after it (they must cover the page)
        host.Children.Insert(host.Children.IndexOf(TvDdPage) + 1, _profRoot);
        Panel.SetZIndex(_profRoot, Panel.GetZIndex(TvDdPage));
    }

    private void RestoreRemoved(string vnId, string title)
    {
        var before = PhoneInbox.Restorable().Select(r => r.VnId).ToList();
        int at = before.IndexOf(vnId);
        var back = PhoneInbox.Restore(vnId);
        if (back is not null) { _vm.SetStatus($"“{back}” is back in Want to read."); Cue(UiCue.Confirm, "Restored"); Log.Info($"My Profile: restored {vnId} '{back}'"); }
        else _vm.SetStatus($"“{title}” couldn't be restored: it is saved again, or its kept copy is gone.", error: true);
        if (WantPageShown) ReloadWant(_wantSelectedId, keepScroll: true);
        if (TvSheetOpen) CloseTvSheet("restored", null);
        if (!ProfileOpen) return;
        BuildProfile();
        // v1.44 back in the list on the next title (or the link when it's empty)
        var left = PhoneInbox.Restorable().Select(r => r.VnId).ToList();
        if (left.Count > 0) OpenRemovedSheet(left[Math.Clamp(at, 0, left.Count - 1)]);
        else Dispatcher.BeginInvoke(() => { FocusProfile("removed"); QueueTvHints(); }, DispatcherPriority.Loaded);
    }

    private List<Button> ProfRows() => _profCard is null ? [] : PadNavigator.Collect(_profCard, null).OfType<Button>().ToList();

    private void FocusProfile(string key)
    {
        var b = ProfRows().FirstOrDefault(x => x.Tag as string == "prof" + key && x.IsVisible) ?? ProfRows().FirstOrDefault(x => x.Tag as string == "profedit" && x.IsVisible) ?? ProfRows().FirstOrDefault(x => x.IsVisible);
        if (b is not null) PadNavigator.SetFocus(b);
    }

    // ---------- Name and avatar ----------

    private void EditProfileName()
    {
        AskName("Display name", S.Settings.ProfileName ?? "", "Save", name =>
        {
            S.Settings.ProfileName = name.Trim().Length == 0 ? null : name.Trim();
            S.SaveSettings();
            UpdateProfileAvatar();
            Log.Info($"My Profile: name → '{ProfileDisplayName}'");
            _vm.SetStatus($"Display name saved: {ProfileDisplayName}.");
            if (ProfileOpen) { BuildProfile(); Dispatcher.BeginInvoke(() => FocusProfile("edit"), DispatcherPriority.Loaded); }
        }, cancelled: () => Dispatcher.BeginInvoke(() => { if (ProfileOpen) OpenEditProfileSheet("name"); }, DispatcherPriority.Loaded), maxLength: 32); // v1.44.2 back to its parent
    }

    private void ResetAvatar(string how)
    {
        var old = S.Settings.ProfileAvatar;
        S.Settings.ProfileAvatar = null;
        S.SaveSettings();
        DeleteOldAvatar(old, null);
        NoteAvatarChanged("reset"); // v1.61.2 the account's avatar follows
        UpdateProfileAvatar();
        Log.Info($"My Profile: avatar reset ({how})");
        _vm.SetStatus("Avatar reset to your initial.");
        if (ProfileOpen) { BuildProfile(); Dispatcher.BeginInvoke(() => FocusProfile("edit"), DispatcherPriority.Loaded); }
    }

    private void DeleteOldAvatar(string? old, string? keep)
    {
        if (string.IsNullOrWhiteSpace(old) || old == keep || !old.StartsWith("profile" + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return;
        try { var full = System.IO.Path.Combine(S.Paths.Root, old); if (File.Exists(full)) File.Delete(full); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn($"My Profile: old avatar not deleted: {ex.Message}"); }
    }

    // ---------- Input ----------

    private void HandleProfilePad(NavCommand cmd)
    {
        if (_profFriends is { } fv) { fv.HandlePad(cmd); QueueTvHints(); return; } // v1.60.1 My Profile › Friends
        var f = PadNavigator.FocusOf(this) as FrameworkElement;
        bool inPage = f is not null && _profCard!.IsAncestorOf(f) && f.IsVisible;
        switch (cmd)
        {
            case NavCommand.Back: CloseProfile("B"); return;
            case NavCommand.Accept when inPage: PadNavigator.Activate(f!); break;
            case NavCommand.Up or NavCommand.Down or NavCommand.Left or NavCommand.Right when inPage:
                var to = PadNavigator.Move(_profCard!, cmd, null, (_, _) => { });
                if (to is not null) OnTvFocus(to);
                break;
            case NavCommand.Accept or NavCommand.Up or NavCommand.Down or NavCommand.Left or NavCommand.Right: FocusProfile("edit"); break;
        }
        QueueTvHints();
    }

    private bool ProfileKey(KeyEventArgs e)
    {
        if (_profFriends is { } fv) { bool used = fv.HandleKey(e); if (used) QueueTvHints(); return used; } // v1.60.1 text boxes keep their keys
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        NavCommand? c = key switch
        {
            Key.Left => NavCommand.Left, Key.Right => NavCommand.Right, Key.Up => NavCommand.Up, Key.Down => NavCommand.Down,
            Key.Enter or Key.Space => NavCommand.Accept, Key.Escape or Key.Back => NavCommand.Back, _ => null,
        };
        if (c is null) return false;
        HandleProfilePad(c.Value);
        return true;
    }

    private IEnumerable<(string Pad, string Key, string Text, Action Run)> ProfileHints()
    {
        if (_profFriends is { } fv)
        {
            yield return ("A", "Enter", PadNavigator.FocusOf(this) is System.Windows.Controls.TextBox ? "Type a username" : "Select", () => fv.HandlePad(NavCommand.Accept));
            yield return ("B", "Esc", fv.ShowingProfile ? "Back to Friends" : "Back to My Profile", () => fv.Back("footer"));
            yield break;
        }
        if (PadNavigator.FocusOf(this) is Button b && _profCard!.IsAncestorOf(b))
            yield return ("A", "Enter", AutomationProperties.GetHelpText(b) is { Length: > 0 } h ? h : AutomationProperties.GetName(b), () => HandleProfilePad(NavCommand.Accept));
        yield return ("B", "Esc", "Back", () => CloseProfile("footer"));
    }
}
