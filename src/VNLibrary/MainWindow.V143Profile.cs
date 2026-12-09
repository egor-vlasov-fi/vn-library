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

    private void OpenProfile(FrameworkElement? from, string how)
    {
        if (!_tv || ProfileOpen) return;
        if (TvPageCovered) { Log.Info($"My Profile not opened ({how}): another page is open"); return; } // the header is under it
        _profFrom = from ?? TvProfileButton;
        EnsureProfilePage();
        _profRoot!.Visibility = Visibility.Visible;
        BuildProfile();
        Cue(UiCue.Confirm, "My Profile opened");
        if (Animate) PanelEntrance(_profCard!, 170, 12);
        Dispatcher.BeginInvoke(() => { FocusProfile("name"); QueueTvHints(); }, DispatcherPriority.Loaded);
        Log.Info($"My Profile opened ({how})");
    }

    private void CloseProfile(string how, bool refocus = true)
    {
        if (!ProfileOpen) return;
        _profRoot!.Visibility = Visibility.Collapsed;
        _profCard!.Children.Clear();
        Cue(UiCue.Back, "My Profile closed");
        Log.Info($"My Profile closed ({how})");
        if (!refocus) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (_profFrom is { IsVisible: true } f) { PadNavigator.SetFocus(f); OnTvFocus(f); } else EnsureTvFocus();
            QueueTvHints();
        }, DispatcherPriority.Loaded);
    }

    private void EnsureProfilePage()
    {
        if (_profRoot is not null) return;
        var host = (Grid)TvDdPage.Parent;
        _profRoot = new Grid { Visibility = Visibility.Collapsed };
        Grid.SetRowSpan(_profRoot, 2);
        AutomationProperties.SetName(_profRoot, "My Profile");
        _profRoot.Children.Add(new Border { Background = new SolidColorBrush(Color.FromRgb(0x0B, 0x08, 0x09)) });
        _profCard = new Grid { Margin = new Thickness(72, 26, 72, 104) };
        _profRoot.Children.Add(_profCard);
        // just above the Details page, below the sheets, keyboard and viewer declared after it (they must cover the page)
        host.Children.Insert(host.Children.IndexOf(TvDdPage) + 1, _profRoot);
        Panel.SetZIndex(_profRoot, Panel.GetZIndex(TvDdPage));
    }

    // ---------- The page ----------

    private TextBlock ProfText(string text, double size, string brush = "T_FFF8F1EC", FontWeight? weight = null)
    {
        var t = new TextBlock { Text = text, FontSize = size, FontWeight = weight ?? FontWeights.Normal, TextWrapping = TextWrapping.Wrap };
        t.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return t;
    }

    private Button ProfButton(string key, string glyph, string text, string help, Action run, bool accent = false)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var icon = new TextBlock { Style = (Style)FindResource("Icon"), Text = glyph, FontSize = 19, Margin = new Thickness(0, 1, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        icon.SetBinding(TextBlock.ForegroundProperty, new System.Windows.Data.Binding("Foreground") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Button), 1) });
        row.Children.Add(icon);
        row.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        var b = new Button { Style = (Style)FindResource(accent ? "TvAccentButton" : "TvButton"), Tag = "prof" + key, Content = row, Height = 56, FontSize = 21, Padding = new Thickness(22, 0, 22, 0), Margin = new Thickness(0, 0, 14, 0) };
        AutomationProperties.SetName(b, text);
        AutomationProperties.SetHelpText(b, help);
        b.Click += (_, _) => run();
        return b;
    }

    private void BuildProfile()
    {
        var card = _profCard!;
        card.Children.Clear(); card.RowDefinitions.Clear();
        foreach (var h in new[] { GridLength.Auto, GridLength.Auto, GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star) }) card.RowDefinitions.Add(new RowDefinition { Height = h });

        // crumb and Close (the mouse's way out; B / Esc / right click also go back)
        var crumbRow = new Grid();
        crumbRow.Children.Add(ProfText("MY PROFILE", 20, "T_FFEADFD9", FontWeights.SemiBold));
        var close = ProfButton("close", "", "Close", "Close My Profile", () => CloseProfile("Close button"));
        close.HorizontalAlignment = HorizontalAlignment.Right; close.Margin = new Thickness(0); close.Height = 48;
        crumbRow.Children.Add(close);
        card.Children.Add(crumbRow);

        // who: avatar, name, the three actions
        var who = new Grid { Margin = new Thickness(0, 10, 0, 22) };
        who.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        who.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var avatar = AvatarCircle(150); avatar.Margin = new Thickness(0, 0, 34, 0); avatar.VerticalAlignment = VerticalAlignment.Center;
        who.Children.Add(avatar);
        var whoText = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var name = ProfText(ProfileDisplayName, 58, weight: FontWeights.SemiBold);
        name.FontFamily = (FontFamily)FindResource("DisplayFont"); name.TextWrapping = TextWrapping.NoWrap; name.TextTrimming = TextTrimming.CharacterEllipsis;
        whoText.Children.Add(name);
        whoText.Children.Add(ProfText("A local profile on this PC. Your name and avatar stay here; nothing is uploaded or synced.", 21, "T_FFEADFD9"));
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 18, 0, 0) };
        actions.Children.Add(ProfButton("name", "", "Edit name", "Edit your display name", EditProfileName));
        actions.Children.Add(ProfButton("avatar", "", "Choose avatar", "Choose an avatar: a game's poster or a picture", OpenAvatarSheet));
        if (!string.IsNullOrWhiteSpace(S.Settings.ProfileAvatar))
            actions.Children.Add(ProfButton("avatarreset", "", "Reset avatar", "Back to your initial", () => ResetAvatar("Reset avatar")));
        whoText.Children.Add(actions);
        Grid.SetColumn(whoText, 1); who.Children.Add(whoText);
        Grid.SetRow(who, 1); card.Children.Add(who);

        // the numbers
        var byId = _vm.Entries.ToDictionary(e => e.Id);
        var models = _vm.Entries.Select(e => e.Model).ToList();
        var stats = ProfileStats.Compute(models, Wishlist.Items(), m => byId.TryGetValue(m.Id, out var vm) ? vm.EffectivePlaySeconds : m.PlayTimeSeconds);
        var tiles = new System.Windows.Controls.Primitives.UniformGrid { Columns = 4, Rows = 1 };
        void Tile(string number, string label)
        {
            var sp = new StackPanel();
            sp.Children.Add(ProfText(number, 50, weight: FontWeights.SemiBold));
            sp.Children.Add(ProfText(label, 22, "T_FFEADFD9"));
            var bd = new Border { Child = sp, Padding = new Thickness(26, 16, 26, 18), Margin = new Thickness(0, 0, 18, 0), CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(1.5) };
            bd.SetResourceReference(Border.BackgroundProperty, "T_B3150F11"); bd.SetResourceReference(Border.BorderBrushProperty, "T_40F4ECE7");
            AutomationProperties.SetName(bd, $"{label}: {number}");
            tiles.Children.Add(bd);
        }
        Tile(stats.Completed.ToString(), "Completed");
        Tile(stats.Reading.ToString(), "Currently reading");
        Tile(stats.WantToRead.ToString(), "Want to read");
        Tile(stats.PlaySeconds > 0 ? PlayTimeText.Duration(TimeSpan.FromSeconds(stats.PlaySeconds)) : "0 min", "Total playtime");
        Grid.SetRow(tiles, 2); card.Children.Add(tiles);
        string demos = stats.DemoOnly == 0 ? "" : $" and {stats.DemoOnly} demo{(stats.DemoOnly == 1 ? "" : "s")} without the full game";
        var explain = ProfText($"{stats.Works} title{(stats.Works == 1 ? "" : "s")} in your library ({stats.Editions} edition{(stats.Editions == 1 ? "" : "s")}){demos}. {ProfileStats.Explanation}", 19, "T_FFEADFD9");
        explain.Margin = new Thickness(2, 12, 0, 20);
        Grid.SetRow(explain, 3); card.Children.Add(explain);
        Log.Info($"My Profile: completed {stats.Completed}, reading {stats.Reading}, want {stats.WantToRead}, play {stats.PlaySeconds} s; {stats.Works} works, {stats.Editions} editions, {stats.DemoOnly} demo-only");

        // Recently played | Recently removed
        var lists = new Grid();
        lists.ColumnDefinitions.Add(new ColumnDefinition());
        lists.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
        lists.ColumnDefinitions.Add(new ColumnDefinition());
        var played = ProfileStats.RecentlyPlayed(models, m => byId.TryGetValue(m.Id, out var vm) ? vm.EffectiveLastPlayedUtc : m.LastPlayedUtc);
        lists.Children.Add(ProfList("Recently played", played.Count == 0 ? "Nothing played yet. Games you start from VN Library show here." : null,
            played.Select(p => ProfPlayedRow(byId[p.Entry.Id], p.Last)).ToList()));
        var removed = PhoneInbox.Restorable();
        var rem = ProfList("Recently removed", removed.Count == 0 ? "Nothing removed in the last 30 days. Titles you remove from Want to read, here or on your phone, can be restored for 30 days." : null,
            removed.Select(ProfRemovedRow).ToList(), "Removed from Want to read on this PC or on your phone. Restore puts back the same entry (cover, artwork, notes).");
        Grid.SetColumn(rem, 2); lists.Children.Add(rem);
        Grid.SetRow(lists, 4); card.Children.Add(lists);
    }

    private FrameworkElement ProfList(string heading, string? empty, List<Button> rows, string? note = null)
    {
        var g = new Grid();
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var head = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        var h = ProfText(heading.ToUpperInvariant(), 19, "AccentBrush", FontWeights.SemiBold);
        head.Children.Add(h);
        if (note is not null && rows.Count > 0) { var n = ProfText(note, 18, "T_FFEADFD9"); n.Margin = new Thickness(0, 4, 0, 0); head.Children.Add(n); }
        g.Children.Add(head);
        FrameworkElement body;
        if (rows.Count == 0) { var e = ProfText(empty ?? "", 21, "T_FFEADFD9"); e.FontStyle = FontStyles.Italic; body = e; }
        else
        {
            var sp = new StackPanel { Margin = new Thickness(12, 10, 12, 10) };
            foreach (var r in rows) sp.Children.Add(r);
            body = new ScrollViewer { Content = sp, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Margin = new Thickness(-12, -10, -12, 0) };
        }
        Grid.SetRow(body, 1); g.Children.Add(body);
        return g;
    }

    private Button ProfRow(string key, ImageSource? thumb, string title, string sub, string? pill, string name, string help, Action run)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        if (thumb is not null)
        {
            var img = new Border { Width = 44, Height = 66, CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 0, 18, 0), Background = new ImageBrush(thumb) { Stretch = Stretch.UniformToFill } };
            grid.Children.Add(img);
        }
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var t = ProfText(title, 24, weight: FontWeights.SemiBold); t.TextWrapping = TextWrapping.NoWrap; t.TextTrimming = TextTrimming.CharacterEllipsis;
        var s = ProfText(sub, 18, "T_FFEADFD9"); s.TextWrapping = TextWrapping.NoWrap; s.TextTrimming = TextTrimming.CharacterEllipsis;
        text.Children.Add(t); text.Children.Add(s);
        Grid.SetColumn(text, 1); grid.Children.Add(text);
        if (pill is not null)
        {
            var p = new Border { CornerRadius = new CornerRadius(16), Padding = new Thickness(16, 5, 16, 7), Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, BorderThickness = new Thickness(1.5) };
            p.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
            var pt = ProfText(pill, 19, "AccentBrush", FontWeights.SemiBold); pt.TextWrapping = TextWrapping.NoWrap;
            p.Child = pt;
            Grid.SetColumn(p, 2); grid.Children.Add(p);
        }
        var b = new Button { Style = (Style)FindResource("TvSheetRow"), Height = 90, Content = grid, Tag = "prof" + key };
        AutomationProperties.SetName(b, name);
        AutomationProperties.SetHelpText(b, help);
        b.Click += (_, _) => run();
        b.GotFocus += (_, _) => b.BringIntoView(new Rect(0, -26, b.ActualWidth, b.ActualHeight + 52));
        return b;
    }

    private Button ProfPlayedRow(EntryViewModel vm, DateTime last)
    {
        var sub = RelativeTime.FormatLong(last, DateTime.UtcNow);
        if (vm.EffectivePlaySeconds is long s && s > 0) sub += $"  ·  {PlayTimeText.Duration(TimeSpan.FromSeconds(s))} played";
        if (vm.Model.IsDemo) sub += "  ·  Demo";
        var id = vm.Id;
        return ProfRow("played", vm.CoverIsPlaceholder ? null : vm.Cover, vm.Title, sub, null, $"Recently played: {vm.Title}, {sub}", "Show in Library",
            () => { CloseProfile("Recently played", refocus: false); OpenLibraryEntry(id, "My Profile › Recently played"); });
    }

    private Button ProfRemovedRow(Core.Inbox.InboxRemoval r)
    {
        var now = DateTime.UtcNow;
        string where = RecentlyRemoved.IsFromPc(r) ? "Removed on this PC" : "Removed from phone";
        string sub = $"{where} {Ago(r.UpdatedUtc)}  ·  {RecentlyRemoved.TimeLeft(r, now)}";
        var thumb = r.Stash is { } kept ? Wishlist.Cover(kept, 120) : null;
        string title = r.Title ?? r.Stash?.Title ?? r.VnId;
        string vnId = r.VnId;
        var row = ProfRow("removed", thumb, title, sub, "Restore", $"Recently removed: {title}. {sub}", "Restore to Want to read", () => RestoreRemoved(vnId, title));
        row.DataContext = vnId;
        return row;
    }

    private void RestoreRemoved(string vnId, string title)
    {
        int at = ProfRows().Where(b => b.Tag is "profremoved").ToList().FindIndex(b => b.DataContext as string == vnId);
        var back = PhoneInbox.Restore(vnId);
        if (back is not null) { _vm.SetStatus($"“{back}” is back in Want to read."); Cue(UiCue.Confirm, "Restored"); }
        else _vm.SetStatus($"“{title}” couldn't be restored: it is saved again, or its kept copy is gone.", error: true);
        if (WantPageShown) ReloadWant(_wantSelectedId, keepScroll: true);
        BuildProfile();
        Dispatcher.BeginInvoke(() =>
        {
            var removed = ProfRows().Where(b => b.Tag is "profremoved").ToList();
            if (removed.Count > 0) PadNavigator.SetFocus(removed[Math.Clamp(at, 0, removed.Count - 1)]);
            else FocusProfile("name");
            QueueTvHints();
        }, DispatcherPriority.Loaded);
    }

    private List<Button> ProfRows() => _profCard is null ? [] : PadNavigator.Collect(_profCard, null).OfType<Button>().ToList();

    private void FocusProfile(string key)
    {
        var b = ProfRows().FirstOrDefault(x => x.Tag as string == "prof" + key && x.IsVisible) ?? ProfRows().FirstOrDefault(x => x.IsVisible);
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
            if (ProfileOpen) { BuildProfile(); Dispatcher.BeginInvoke(() => FocusProfile("name"), DispatcherPriority.Loaded); }
        }, cancelled: () => Dispatcher.BeginInvoke(() => { if (ProfileOpen) FocusProfile("name"); }, DispatcherPriority.Loaded), maxLength: 32);
    }

    private void OpenAvatarSheet()
    {
        if (!ProfileOpen) return;
        var anchor = ProfRows().FirstOrDefault(b => b.Tag is "profavatar") ?? (FrameworkElement)_profCard!;
        var rows = new List<SheetRow>
        {
            new(null, false, "A game's poster", false, "Use a game's poster", OpenAvatarGameSheet) { Glyph = "", Opens = true, Key = "games", Note = "From your library" },
        };
        var pics = RecentPictures();
        if (pics.Count > 0)
        {
            rows.Add(new SheetRow(null, false, "Recent pictures", false, "Recent pictures", () => { }) { Heading = true });
            foreach (var f in pics) { var path = f.FullName; rows.Add(new SheetRow(null, false, f.Name, false, $"Use picture {f.Name}", () => SetAvatarFrom(path, "picture")) { Glyph = "", Note = f.LastWriteTime.ToString("d MMM yyyy"), Key = path }); }
        }
        rows.Add(new SheetRow(null, false, "Browse for a picture…", false, "Browse for a picture", BrowseAvatar) { Glyph = "", Key = "browse", Note = "Mouse or keyboard" });
        if (!string.IsNullOrWhiteSpace(S.Settings.ProfileAvatar))
            rows.Add(new SheetRow(null, false, "Reset to my initial", false, "Reset avatar", () => ResetAvatar("sheet")) { Glyph = "", Key = "reset" });
        string sub = pics.Count > 0 ? "Pictures come from Pictures, Pictures › Screenshots and Pictures › VN Library. A square copy is kept in this profile." : "Put a picture in Pictures (or Pictures › VN Library) to see it here, or use a game's poster.";
        OpenTvSheet("Choose avatar", sub, rows, anchor, "profile avatar", onCancel: () => FocusProfile("avatar"), width: TvMenuWidth + 120);
    }

    private void OpenAvatarGameSheet()
    {
        var rows = _vm.Entries.Where(e => e.Cover is not null && !e.CoverIsPlaceholder)
            .GroupBy(e => ProfileStats.WorkKey(e.Model), StringComparer.OrdinalIgnoreCase).Select(g => g.OrderBy(e => e.Model.IsDemo).First())
            .OrderByDescending(e => e.EffectiveLastPlayedUtc ?? e.Model.AddedUtc).Take(60)
            .Select(e => new SheetRow(null, false, e.Title, false, $"Use the poster of {e.Title}", () => SetAvatarFromEntry(e)) { Glyph = "", Key = e.Id.ToString() }).ToList();
        if (rows.Count == 0) rows.Add(new SheetRow(null, false, "No posters in your library yet", false, "No posters", () => { }) { Enabled = false });
        var anchor = ProfRows().FirstOrDefault(b => b.Tag is "profavatar") ?? (FrameworkElement)_profCard!;
        OpenTvSheet("A game's poster", "The top of the poster becomes your round avatar.", rows, anchor, "profile avatar games", back: OpenAvatarSheet, onCancel: () => FocusProfile("avatar"), width: TvMenuWidth + 120);
    }

    private static List<FileInfo> RecentPictures()
    {
        var pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        var exts = new[] { ".png", ".jpg", ".jpeg", ".bmp", ".webp" };
        return new[] { pictures, System.IO.Path.Combine(pictures, "Screenshots"), System.IO.Path.Combine(pictures, "VN Library") }.Where(Directory.Exists)
            .SelectMany(d => { try { return Directory.EnumerateFiles(d).ToList(); } catch (Exception) { return new List<string>(); } })
            .Where(f => exts.Contains(System.IO.Path.GetExtension(f).ToLowerInvariant())).Select(f => new FileInfo(f)).OrderByDescending(f => f.LastWriteTimeUtc).Take(8).ToList();
    }

    private void BrowseAvatar()
    {
        if (DebugEnv("VNLIBRARY_DEBUG_PICK_IMAGE") is { Length: > 0 } dbg) { SetAvatarFrom(dbg, "debug pick"); return; } // verification only
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Choose avatar", Filter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.webp|All files|*.*", InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures) };
        if (dlg.ShowDialog(this) == true) SetAvatarFrom(dlg.FileName, "browsed");
        else Dispatcher.BeginInvoke(() => { if (ProfileOpen) FocusProfile("avatar"); }, DispatcherPriority.Loaded);
    }

    private void SetAvatarFromEntry(EntryViewModel e)
    {
        var path = S.Paths.ResolveArt(e.Model.EffectiveCoverFile);
        if (path is null || !File.Exists(path)) { _vm.SetStatus($"The poster of “{e.Title}” isn't saved on this PC.", error: true); return; }
        SetAvatarFrom(path, $"poster of '{e.Title}'", portrait: true);
    }

    /// <summary>A square crop (centred; a tall poster keeps its upper part, where faces usually are) saved as a 320 px PNG in the profile.</summary>
    private void SetAvatarFrom(string source, string how, bool portrait = false)
    {
        try
        {
            var bmp = Art.Load(source, 900) ?? throw new IOException("not a picture VN Library can read");
            int w = bmp.PixelWidth, h = bmp.PixelHeight, side = Math.Min(w, h);
            int x = (w - side) / 2, y = h > w ? (int)((h - side) * (portrait ? 0.12 : 0.5)) : 0;
            BitmapSource sq = new CroppedBitmap(bmp, new Int32Rect(x, y, side, side));
            if (side > 320) sq = new TransformedBitmap(sq, new ScaleTransform(320.0 / side, 320.0 / side));
            var dir = System.IO.Path.Combine(S.Paths.Root, "profile");
            Directory.CreateDirectory(dir);
            var rel = System.IO.Path.Combine("profile", $"avatar-{DateTime.UtcNow:yyyyMMddHHmmss}.png");
            var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(sq));
            using (var fs = File.Create(System.IO.Path.Combine(S.Paths.Root, rel))) enc.Save(fs);
            var old = S.Settings.ProfileAvatar;
            S.Settings.ProfileAvatar = rel;
            S.SaveSettings();
            DeleteOldAvatar(old, rel);
            UpdateProfileAvatar();
            Log.Info($"My Profile: avatar set from {how} ({w}x{h} → {rel})");
            _vm.SetStatus("Avatar saved.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or InvalidOperationException)
        {
            Log.Warn($"My Profile: avatar from {how} not saved: {ex.Message}");
            _vm.SetStatus($"That picture couldn't be used: {ex.Message}", error: true);
        }
        if (ProfileOpen) BuildProfile();
    }

    private void ResetAvatar(string how)
    {
        var old = S.Settings.ProfileAvatar;
        S.Settings.ProfileAvatar = null;
        S.SaveSettings();
        DeleteOldAvatar(old, null);
        UpdateProfileAvatar();
        Log.Info($"My Profile: avatar reset ({how})");
        _vm.SetStatus("Avatar reset to your initial.");
        if (ProfileOpen) { BuildProfile(); Dispatcher.BeginInvoke(() => FocusProfile("avatar"), DispatcherPriority.Loaded); }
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
            case NavCommand.Accept or NavCommand.Up or NavCommand.Down or NavCommand.Left or NavCommand.Right: FocusProfile("name"); break;
        }
        QueueTvHints();
    }

    private bool ProfileKey(KeyEventArgs e)
    {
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
        if (PadNavigator.FocusOf(this) is Button b && _profCard!.IsAncestorOf(b))
            yield return ("A", "Enter", AutomationProperties.GetHelpText(b) is { Length: > 0 } h ? h : AutomationProperties.GetName(b), () => HandleProfilePad(NavCommand.Accept));
        yield return ("B", "Esc", "Back", () => CloseProfile("footer"));
    }
}
