using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Models;
using VNLibrary.Services;
using VNLibrary.ViewModels;

namespace VNLibrary;

/// <summary>
/// v1.44 My Profile, redesigned (the "Sky" layout): a wide hero (avatar, name, Edit profile | the Favorite VN's poster, title and play
/// time), one strip of numbers, Recently played on the left and artwork tiles for Favorites, Play Next and Want to read on the right,
/// with Recently removed (and Restore) one step away. The page's data is gathered into a <see cref="ProfileModel"/> first and the
/// layout only draws it, so another layout (a style selector) can be added beside <see cref="BuildSkyProfile"/> later.
///
/// The background is the Favorite VN's artwork (automatic) or a picture the user chose; it is processed once per picture off the UI
/// thread (scaled, softened, saved under cache\profile with its <see cref="ProfileLook"/>) and the page's colours — accent, glow,
/// tinted translucent surfaces, overlay strength — come from it. Nothing is blurred or analysed while navigating: the page shows a
/// cached bitmap under static gradient overlays. No artwork gives the built-in airy blue-grey backdrop.
/// </summary>
public partial class MainWindow
{
    private sealed record ProfileModel(string Name, ProfileStats Stats, EntryViewModel? Favorite, long FavoriteSeconds,
        List<(EntryViewModel Vm, DateTime Last)> Recent, int Removed, int FavoritesCount, int QueueCount);

    /// <summary>The layout My Profile is drawn with. Only "Sky" exists now; a future style setting picks another builder here.</summary>
    private const string ProfileLayout = "Sky";

    private Image? _profBgImg;
    private Border? _profBgFallback;
    private Rectangle? _profVeil, _profLeftScrim, _profBottomScrim, _profLight;
    private ProfileLook _profLook = ProfileLook.Neutral;
    /// <summary>v1.44.1 the look of the background in use (<see cref="_profLook"/> is what the page shows, a preview included).</summary>
    private ProfileLook _profBgLook = ProfileLook.Neutral;
    private BitmapSource? _profBgBmp;
    private string? _profBgKey;
    private int _profBgVer;
    private bool _detailsFromProfile;

    // ---------- Data ----------

    private ProfileModel BuildProfileModel()
    {
        var byId = _vm.Entries.ToDictionary(e => e.Id);
        var models = _vm.Entries.Select(e => e.Model).ToList();
        long? Play(LibraryEntry m) => byId.TryGetValue(m.Id, out var vm) ? vm.EffectivePlaySeconds : m.PlayTimeSeconds;
        DateTime? Last(LibraryEntry m) => byId.TryGetValue(m.Id, out var vm) ? vm.EffectiveLastPlayedUtc : m.LastPlayedUtc;
        var stats = GamesActive ? GameProfileStats(models, Play) : ProfileStats.Compute(models, Wishlist.Items(), Play); // v1.45 each shelf its own numbers
        EntryViewModel? fav = null; long favSecs = 0;
        if (ProfileStats.FavoriteEdition(models, ProfileFavoriteKey, Last) is { } fe && byId.TryGetValue(fe.Id, out var fvm))
        {
            fav = fvm;
            favSecs = ProfileStats.WorkPlaySeconds(models.Where(m => string.Equals(ProfileStats.WorkKey(m), ProfileFavoriteKey, StringComparison.OrdinalIgnoreCase)), Play);
        }
        var recent = ProfileStats.RecentlyPlayed(models, Last).Where(p => byId.ContainsKey(p.Entry.Id)).Select(p => (byId[p.Entry.Id], p.Last)).ToList();
        return new ProfileModel(ProfileDisplayName, stats, fav, favSecs, recent, PhoneInbox.Restorable().Count, models.Count(m => m.Favorite), _queue.Items.Count);
    }

    // ---------- The page's layers ----------

    private void BuildProfileLayers()
    {
        // the built-in backdrop: an airy blue-grey with a light from the upper right (also under a picture that is still loading)
        _profBgFallback = new Border
        {
            Background = new LinearGradientBrush(new GradientStopCollection
            {
                new(Color.FromRgb(0x3A, 0x52, 0x74), 0), new(Color.FromRgb(0x25, 0x35, 0x4F), 0.45), new(Color.FromRgb(0x14, 0x1C, 0x2B), 1),
            }, new Point(0.85, 0), new Point(0.2, 1)),
        };
        _profRoot!.Children.Add(_profBgFallback);
        BuildProfileBgLayer(); // v1.44.2 the picture placed by its framing (and the soft field Fit leaves)
        // soft overlays (static gradients; colours from the look)
        _profVeil = new Rectangle { IsHitTestVisible = false };
        _profLeftScrim = new Rectangle { IsHitTestVisible = false };
        _profBottomScrim = new Rectangle { IsHitTestVisible = false };
        _profLight = new Rectangle { IsHitTestVisible = false };
        foreach (var r in new[] { _profVeil, _profLeftScrim, _profBottomScrim, _profLight }) _profRoot.Children.Add(r);
        ApplyProfileLook(_profLook);
    }

    /// <summary>The look's colours as the page's own resources (the shared TV styles inside it pick them up) and its overlays.</summary>
    private void ApplyProfileLook(ProfileLook look)
    {
        _profLook = look;
        if (_profRoot is null) return;
        // v1.61 Muted: the page keeps its picture, but its surfaces and accent are the theme's dusk slate and blue (the Friends mockup)
        if (MutedOn && TvAppearance.AccentOf(S.Settings.TvAccent).Hex is null)
            look = MtChosen // v1.69 muted TEST: plum surface, dusty rose accent
                ? look with { Surface = new Argb(0xFF, 0x24, 0x20, 0x2B), Accent = new Argb(0xFF, 0xDC, 0xA0, 0xB3), OnAccent = new Argb(0xFF, 0x18, 0x15, 0x1D) }
                : look with { Surface = new Argb(0xFF, 0x12, 0x18, 0x27), Accent = new Argb(0xFF, 0x9C, 0xC8, 0xEC), OnAccent = new Argb(0xFF, 0x0E, 0x17, 0x24) };
        else if (MutedOn) { var sc = Dusk(Color.FromArgb(0xFF, 0x12, 0x18, 0x27)); look = look with { Surface = new Argb(sc.A, sc.R, sc.G, sc.B) }; }
        static Color C(Argb a, double alpha = 1) => Color.FromArgb((byte)Math.Round(a.A * alpha), a.R, a.G, a.B);
        SolidColorBrush B(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
        var r = _profRoot.Resources;
        r["AccentBrush"] = B(C(look.Accent));
        r["AccentHoverBrush"] = B(C(look.Accent));
        r["OnAccentBrush"] = B(C(look.OnAccent));
        r["TextBrush"] = B(C(look.Text));
        r["T_FFF8F1EC"] = B(C(look.Text));
        r["T_FFEADFD9"] = B(C(look.Muted));
        r["MutedBrush"] = B(C(look.Muted));
        r["T_66150F11"] = B(C(look.Surface, look.SurfaceAlpha));
        r["T_B3150F11"] = B(C(look.Surface, Math.Min(0.95, look.SurfaceAlpha + 0.12)));
        r["ProfStripBrush"] = B(C(look.Surface, look.SurfaceAlpha));
        r["T_40F4ECE7"] = B(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF));
        r["T_4DF4ECE7"] = B(Color.FromArgb(0x4D, 0xFF, 0xFF, 0xFF));
        r["T_8CF4ECE7"] = B(Color.FromArgb(0x8C, 0xFF, 0xFF, 0xFF));
        double s = look.ScrimAlpha;
        // a light even veil keeps the picture airy; the text side (left) and the lists (bottom) get the solved overlay
        _profVeil!.Fill = B(C(look.Surface, s * 0.32));
        var left = new LinearGradientBrush(new GradientStopCollection { new(C(look.Surface, s), 0), new(C(look.Surface, s * 0.7), 0.32), new(C(look.Surface, 0), 0.62) }, new Point(0, 0), new Point(1, 0));
        left.Freeze(); _profLeftScrim!.Fill = left;
        var bottom = new LinearGradientBrush(new GradientStopCollection { new(C(look.Surface, 0), 0.3), new(C(look.Surface, s * 0.75), 0.62), new(C(look.Surface, s), 1) }, new Point(0, 0), new Point(0, 1));
        bottom.Freeze(); _profBottomScrim!.Fill = bottom;
        var light = new RadialGradientBrush(new GradientStopCollection { new(C(look.Glow, 0.30), 0), new(C(look.Glow, 0), 1) })
        { Center = new Point(0.72, 0.08), GradientOrigin = new Point(0.72, 0.08), RadiusX = 0.55, RadiusY = 0.7 };
        light.Freeze(); _profLight!.Fill = light;
        if (ProfileOpen) ApplyFooterLook(look); // v1.50 the footer is outside the page: it takes the same look while My Profile shows
    }

    /// <summary>
    /// v1.50 the key-hint / status footer in My Profile's colours (its own resources, so a late artwork load of the page under it,
    /// which changes the window's theme, can't recolour it); null = back to the window's theme (the Library's palette).
    /// </summary>
    private void ApplyFooterLook(ProfileLook? look)
    {
        var r = TvFooter.Resources;
        if (look is null) { if (r.Count > 0) { r.Clear(); Log.Info("TV footer: back to the window's theme"); } return; }
        static Color C(Argb a, double alpha = 1) => Color.FromArgb((byte)Math.Round(a.A * alpha), a.R, a.G, a.B);
        SolidColorBrush B(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
        r["T_E6150F11"] = B(C(look.Surface, 0.9));
        r["T_1FF2A488"] = B(C(look.Accent, 0.14));
        r["AccentBrush"] = B(C(look.Accent));
        r["AccentHoverBrush"] = B(C(look.Accent));
        r["OnAccentBrush"] = B(C(look.OnAccent));
        r["T_FFF8F1EC"] = B(C(look.Text));
        r["T_FFEADFD9"] = B(C(look.Muted));
        r["MutedBrush"] = B(C(look.Muted));
        r["TextBrush"] = B(C(look.Text));
        Log.Info($"TV footer: My Profile look '{look.Name}' (surface {look.Surface})");
    }

    // ---------- The layout ----------

    private void BuildProfile()
    {
        var model = BuildProfileModel();
        switch (ProfileLayout)
        {
            default: BuildSkyProfile(model); break;
        }
        Log.Info($"My Profile ({ProfileLayout}): completed {model.Stats.Completed}, reading {model.Stats.Reading}, want {model.Stats.WantToRead}, play {model.Stats.PlaySeconds} s; " +
                 $"favorite {(model.Favorite is { } f ? $"'{f.Title}'" : "none")}; {model.Recent.Count} recently played; {model.Removed} recently removed");
    }

    private TextBlock ProfLine(string text, double size, string brush = "T_FFF8F1EC", FontWeight? weight = null, bool display = false, bool wrap = false)
    {
        var t = new TextBlock { Text = text, FontSize = size, FontWeight = weight ?? FontWeights.Normal, TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis };
        if (display) t.FontFamily = (FontFamily)FindResource("DisplayFont");
        t.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return t;
    }

    private Button ProfTile(string key, object content, string name, string help, Action run)
    {
        var b = new Button { Style = (Style)FindResource("TvProfileTile"), Tag = "prof" + key, Content = content };
        AutomationProperties.SetName(b, name);
        AutomationProperties.SetHelpText(b, help);
        b.Click += (_, _) => run();
        return b;
    }

    /// <summary>Large UI sizes (or a short window) leave less room: the hero, the numbers and the tiles get smaller, so everything
    /// still fits without scrolling (only a long Recently played list scrolls).</summary>
    private bool _profDense;

    private void BuildSkyProfile(ProfileModel m)
    {
        DropFriendsTab(); // v1.60.1 a rebuild shows My Profile itself
        var card = _profCard!;
        double room = _profRoot?.Parent is FrameworkElement host && host.ActualHeight > 0 ? host.ActualHeight - card.Margin.Top - card.Margin.Bottom : 950;
        _profDense = room < 900;
        double k = _profDense ? 0.8 : 1;
        Log.Info($"My Profile: {room:0} px tall for the page ({(_profDense ? "dense" : "roomy")})");
        card.Children.Clear(); card.RowDefinitions.Clear(); card.ColumnDefinitions.Clear();
        foreach (var h in new[] { GridLength.Auto, GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star) }) card.RowDefinitions.Add(new RowDefinition { Height = h });

        // top bar: where you are, and Close (the mouse's way out; B / Esc / right click also go back)
        var top = new Grid { Margin = new Thickness(0, 0, 0, 18) };
        var crumb = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var brand = ProfLine(Core.Games.ShelfNames.Name(_shelf), 34, "AccentBrush", FontWeights.SemiBold, display: true);
        crumb.Children.Add(brand);
        var bar = new Border { Width = 1.5, Height = 30, Margin = new Thickness(24, 2, 24, 0) }; bar.SetResourceReference(Border.BackgroundProperty, "T_8CF4ECE7");
        crumb.Children.Add(bar);
        var tv = ProfLine("TV MODE", 17, "T_FFEADFD9", FontWeights.SemiBold); tv.VerticalAlignment = VerticalAlignment.Center; tv.Margin = new Thickness(0, 3, 0, 0);
        crumb.Children.Add(tv);
        var chev = new TextBlock { Style = (Style)FindResource("Icon"), Text = "\uE76C", FontSize = 16, Margin = new Thickness(18, 4, 18, 0), VerticalAlignment = VerticalAlignment.Center };
        chev.SetResourceReference(TextBlock.ForegroundProperty, "T_FFEADFD9");
        crumb.Children.Add(chev);
        var here = ProfLine("My Profile", 26, display: true); here.VerticalAlignment = VerticalAlignment.Center;
        crumb.Children.Add(here);
        top.Children.Add(crumb);
        var closeRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(22, 0, 24, 0), VerticalAlignment = VerticalAlignment.Center };
        closeRow.Children.Add(new TextBlock { Style = (Style)FindResource("Icon"), Text = "\uE711", FontSize = 16, Margin = new Thickness(0, 1, 12, 0), VerticalAlignment = VerticalAlignment.Center });
        closeRow.Children.Add(new TextBlock { Text = "Close", FontSize = 21, VerticalAlignment = VerticalAlignment.Center });
        var close = ProfTile("close", closeRow, "Close", "Close My Profile", () => CloseProfile("Close button"));
        close.Height = 52; close.HorizontalAlignment = HorizontalAlignment.Right; close.HorizontalContentAlignment = HorizontalAlignment.Center;
        close.SetResourceReference(BackgroundProperty, "T_66150F11");
        top.Children.Add(close);
        card.Children.Add(top);

        // hero: who | Favorite VN
        var hero = new Grid { Margin = new Thickness(0, 0, 0, 30 * k) };
        hero.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        hero.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 300 });
        hero.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.25, GridUnitType.Star) });
        var avatar = AvatarCircle(Math.Round(196 * k)); avatar.Margin = new Thickness(6, 0, 40, 0); avatar.VerticalAlignment = VerticalAlignment.Center;
        hero.Children.Add(avatar);
        var who = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        who.Children.Add(ProfLine(m.Name, Math.Round(76 * k), weight: FontWeights.SemiBold, display: true));
        if (S.Settings.ProfileHandle is { Length: > 0 } handle && PhoneInbox.Connected) // v1.61.2 the account's @username (none set: no line)
        {
            var hl = ProfLine("@" + handle, Math.Round(30 * k), "T_FFEADFD9");
            hl.Margin = new Thickness(4, 2, 0, 4);
            System.Windows.Automation.AutomationProperties.SetName(hl, $"Username @{handle}");
            who.Children.Add(hl);
        }
        var editRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(26, 0, 28, 0) };
        var pen = new TextBlock { Style = (Style)FindResource("Icon"), Text = "\uE70F", FontSize = 20, Margin = new Thickness(0, 1, 14, 0), VerticalAlignment = VerticalAlignment.Center };
        editRow.Children.Add(pen);
        editRow.Children.Add(new TextBlock { Text = "Edit profile", FontSize = 23, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        var edit = ProfTile("edit", editRow, "Edit profile", $"Name, avatar, {FavoriteLabel} and background", () => OpenEditProfileSheet());
        edit.Height = 62; edit.HorizontalAlignment = HorizontalAlignment.Left; edit.HorizontalContentAlignment = HorizontalAlignment.Center; edit.Margin = new Thickness(0, 14, 0, 0);
        edit.SetResourceReference(BackgroundProperty, "T_B3150F11");
        // v1.60.1 Friends: a tab inside My Profile (the same paired account as the Mini App)
        var frRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(26, 0, 28, 0) };
        frRow.Children.Add(new TextBlock { Style = (Style)FindResource("Icon"), Text = "\uE716", FontSize = 20, Margin = new Thickness(0, 1, 14, 0), VerticalAlignment = VerticalAlignment.Center });
        frRow.Children.Add(new TextBlock { Text = "Friends", FontSize = 23, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        var friends = ProfTile("friends", frRow, "Friends", "Friends, requests and Add friend (your VN Inbox account)", () => OpenFriendsTab("Friends tile"));
        friends.Height = 62; friends.HorizontalContentAlignment = HorizontalAlignment.Center; friends.Margin = new Thickness(16, 14, 0, 0);
        friends.SetResourceReference(BackgroundProperty, "T_B3150F11");
        var profActions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
        profActions.Children.Add(edit); profActions.Children.Add(friends);
        who.Children.Add(profActions);
        Grid.SetColumn(who, 1); hero.Children.Add(who);
        hero.Children.Add(SkyFavorite(m));
        Grid.SetRow(hero, 1); card.Children.Add(hero);

        // one strip of numbers
        var strip = new Border { CornerRadius = new CornerRadius(20), BorderThickness = new Thickness(1.2), Padding = new Thickness(0, 16 * k, 0, 18 * k), Margin = new Thickness(0, 0, 0, 30 * k) };
        strip.SetResourceReference(Border.BackgroundProperty, "ProfStripBrush"); strip.SetResourceReference(Border.BorderBrushProperty, "T_4DF4ECE7");
        var cols = new Grid();
        string play = m.Stats.PlaySeconds > 0 ? PlayTimeText.Duration(TimeSpan.FromSeconds(m.Stats.PlaySeconds)) : "0 min";
        var cells = GamesActive // v1.45 Game Shelf: games, played, Want to play, play time
            ? new[] { (m.Stats.Editions.ToString(), "Games"), (m.Stats.Completed.ToString(), "Played"), (m.Stats.WantToRead.ToString(), "Want to play"), (play, "Playtime") }
            : new[] { (m.Stats.Completed.ToString(), "Completed"), (m.Stats.Reading.ToString(), "Reading"), (m.Stats.WantToRead.ToString(), "Want to read"), (play, "Playtime") };
        for (int i = 0; i < cells.Length; i++)
        {
            cols.ColumnDefinitions.Add(new ColumnDefinition());
            var sp = new StackPanel { Margin = new Thickness(56, 0, 20, 0) };
            sp.Children.Add(ProfLine(cells[i].Item1, Math.Round(46 * k), weight: FontWeights.SemiBold, display: true));
            sp.Children.Add(ProfLine(cells[i].Item2, 22, "T_FFEADFD9"));
            AutomationProperties.SetName(sp, $"{cells[i].Item2}: {cells[i].Item1}");
            Grid.SetColumn(sp, i); cols.Children.Add(sp);
            if (i > 0)
            {
                var sep = new Border { Width = 1.2, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 6) };
                sep.SetResourceReference(Border.BackgroundProperty, "T_40F4ECE7");
                Grid.SetColumn(sep, i); cols.Children.Add(sep);
            }
        }
        strip.Child = cols;
        strip.ToolTip = ProfileStats.Explanation;
        Grid.SetRow(strip, 2); card.Children.Add(strip);

        // Recently played | Collections
        var low = new Grid();
        // v1.44.1 Recently played gets more of the width (long titles were cut early); the tiles keep their size class
        low.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.04, GridUnitType.Star) });
        low.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
        low.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.96, GridUnitType.Star) });
        low.Children.Add(SkyRecent(m));
        var right = SkyCollections(m); Grid.SetColumn(right, 2); low.Children.Add(right);
        Grid.SetRow(low, 3); card.Children.Add(low);
    }

    private FrameworkElement SkyFavorite(ProfileModel m)
    {
        var g = new Grid { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(g, 2);
        var fav = m.Favorite;
        FrameworkElement art;
        if (fav is { CoverIsPlaceholder: false, Cover: { } cover })
            art = new Image { Source = cover, Stretch = Stretch.UniformToFill };
        else
        {
            var empty = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            var plus = new TextBlock { Style = (Style)FindResource("Icon"), Text = fav is null ? "\uE710" : "\uE8B9", FontSize = 40, HorizontalAlignment = HorizontalAlignment.Center };
            plus.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
            empty.Children.Add(plus);
            var hint = ProfLine(fav is null ? "Choose" : fav.Title, 19, "T_FFEADFD9", wrap: true); hint.TextAlignment = TextAlignment.Center; hint.Margin = new Thickness(12, 10, 12, 0);
            empty.Children.Add(hint);
            art = empty;
        }
        if (art is Image img) RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        var poster = ProfTile("fav", art, fav is null ? $"{FavoriteLabel}: not chosen. Choose one" : $"{FavoriteLabel}: {fav.Title}",
            fav is null ? $"Choose your {FavoriteLabel}" : "Details", fav is null ? () => OpenFavoriteSheet(back: null) : () => OpenProfileEntry(fav, "fav"));
        double pk = _profDense ? 0.78 : 1; poster.Width = Math.Round(176 * pk); poster.Height = Math.Round(246 * pk); poster.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(poster);
        // the text sits on a soft, feathered backing (the art behind it can be bright)
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(ProfLine(FavoriteLabel, 22, "T_FFEADFD9"));
        var title = ProfLine(fav?.Title ?? "Not chosen yet", (fav is null ? 36 : 46) * pk, weight: FontWeights.SemiBold, display: true, wrap: true);
        title.MaxHeight = 128 * pk; title.Margin = new Thickness(0, 4, 0, 6);
        text.Children.Add(title);
        text.Children.Add(ProfLine(fav is null ? "Choose one in Edit profile" : m.FavoriteSeconds > 0 ? $"{PlayTimeText.Duration(TimeSpan.FromSeconds(m.FavoriteSeconds))} played" : "Not played yet", 23, "T_FFEADFD9"));
        var back = new Border { Child = text, Padding = new Thickness(30, 18, 90, 18), Margin = new Thickness(14, 0, 0, 0), CornerRadius = new CornerRadius(22), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
        var s = _profLook;
        var feather = new LinearGradientBrush(new GradientStopCollection
        {
            new(Color.FromArgb((byte)(s.ScrimAlpha * 0.85 * 255), s.Surface.R, s.Surface.G, s.Surface.B), 0),
            new(Color.FromArgb((byte)(s.ScrimAlpha * 0.55 * 255), s.Surface.R, s.Surface.G, s.Surface.B), 0.6),
            new(Color.FromArgb(0, s.Surface.R, s.Surface.G, s.Surface.B), 1),
        }, new Point(0, 0), new Point(1, 0));
        feather.Freeze();
        back.Background = feather;
        Grid.SetColumn(back, 1); g.Children.Add(back);
        return g;
    }

    private FrameworkElement SkyRecent(ProfileModel m)
    {
        var col = new Grid();
        col.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        col.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var head = ProfLine("Recently played", _profDense ? 30 : 36, weight: FontWeights.SemiBold, display: true); head.Margin = new Thickness(2, 0, 0, _profDense ? 8 : 16);
        col.Children.Add(head);
        FrameworkElement body;
        if (m.Recent.Count == 0)
        {
            var e = ProfLine("Nothing played yet. Games you start from VN Library show here.", 22, "T_FFEADFD9", wrap: true);
            e.FontStyle = FontStyles.Italic;
            body = new Border { Child = e, Padding = new Thickness(26, 22, 26, 22), CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(1.2), VerticalAlignment = VerticalAlignment.Top };
            ((Border)body).SetResourceReference(Border.BackgroundProperty, "T_66150F11"); ((Border)body).SetResourceReference(Border.BorderBrushProperty, "T_40F4ECE7");
        }
        else
        {
            // v1.44.1 the list shows whole rows only: as many as fit in the room left (the room under the list counts too), and the
            // focused row's whole outline and glow stay inside the view while the controller scrolls it one row at a time
            const double glow = 24;
            // the gap between rows is the glow's room, so the band above / below the visible rows never shows a sliver of the next one
            // rows grow or shrink a little (between minH and maxH) so the room holds whole rows with no leftover band
            double minH = _profDense ? 78 : 86, maxH = _profDense ? 96 : 116, rowH = maxH, gap = glow, pitch = rowH + gap;
            var buttons = new List<Button>(); var thumbs = new List<Border>();
            var sp = new StackPanel { Margin = new Thickness(glow) };
            var sv = new ScrollViewer { Content = sp, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false,
                Margin = new Thickness(-glow, -glow, -glow, 0), VerticalAlignment = VerticalAlignment.Top };
            int shown = 1, first = 0, count = m.Recent.Count;
            void Show(int index)
            {
                if (index < first) first = index; else if (index >= first + shown) first = index - shown + 1;
                first = Math.Clamp(first, 0, Math.Max(0, count - shown));
                sv.ScrollToVerticalOffset(first * pitch);
                ShowWindow();
            }
            // v1.44.2 the stray line under the last whole row was the NEXT row's top border: the view ends one glow below the last
            // shown row, exactly where the next row (one gap = one glow further) begins, and at 4K / fractional scales its 1.2 px
            // anti-aliased edge landed inside the view. Rows outside the shown window are not drawn at all (still focusable, so
            // the controller reaches them and Show scrolls them in), whatever the scale or rounding.
            void ShowWindow()
            {
                for (int j = 0; j < buttons.Count; j++) buttons[j].Opacity = j >= first && j < first + shown ? 1 : 0;
            }
            sp.RequestBringIntoView += (_, e) => e.Handled = true; // only Show scrolls (whole rows)
            sv.PreviewMouseWheel += (_, e) => { e.Handled = true; first = Math.Clamp(first - Math.Sign(e.Delta), 0, Math.Max(0, count - shown)); sv.ScrollToVerticalOffset(first * pitch); ShowWindow(); };
            var room = new Grid { ClipToBounds = false };
            room.SizeChanged += (_, e) =>
            {
                // rows + the glow under the last one must fit in the room: as many whole rows as fit at the smallest height, then
                // as tall as that many allow (never taller than maxH)
                double avail = e.NewSize.Height - glow + gap;
                shown = Math.Clamp((int)Math.Floor(avail / (minH + gap)), 1, Math.Max(1, count));
                rowH = Math.Clamp(Math.Floor(avail / shown - gap), minH, maxH);
                pitch = rowH + gap;
                foreach (var bt in buttons) bt.Height = rowH;
                foreach (var th in thumbs) { th.Height = rowH - 18; th.Width = Math.Round((rowH - 18) * 0.74); }
                sv.Height = glow + shown * pitch - gap + glow;
                Show(Math.Clamp(first, 0, count - 1));
                Log.Info($"My Profile: Recently played shows {shown} of {count} row(s), {rowH:0} px each ({e.NewSize.Height:0} px)");
            };
            room.Children.Add(sv);
            int i = 0;
            foreach (var (vm, last) in m.Recent)
            {
                var row = new Grid { Margin = _profDense ? new Thickness(14, 0, 16, 0) : new Thickness(16, 0, 16, 0) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var thumb = new Border { Width = Math.Round((rowH - 18) * 0.74), Height = rowH - 18, CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 18, 0) };
                thumbs.Add(thumb);
                if (!vm.CoverIsPlaceholder && vm.Cover is { } c) thumb.Background = new ImageBrush(c) { Stretch = Stretch.UniformToFill };
                else thumb.SetResourceReference(Border.BackgroundProperty, "T_40F4ECE7");
                row.Children.Add(thumb);
                var tx = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                tx.Children.Add(ProfLine(vm.Title, _profDense ? 26 : 29, weight: FontWeights.SemiBold, display: true));
                string sub = RelativeTime.FormatLong(last, DateTime.UtcNow);
                if (vm.EffectivePlaySeconds is long sec && sec > 0) sub += $"  ·  {PlayTimeText.Duration(TimeSpan.FromSeconds(sec))} played";
                if (vm.Model.IsDemo) sub += "  ·  Demo";
                var subT = ProfLine(sub, _profDense ? 19 : 21, "T_FFEADFD9"); subT.Margin = new Thickness(0, 4, 0, 0);
                tx.Children.Add(subT);
                Grid.SetColumn(tx, 1); row.Children.Add(tx);
                var v = vm; string key = "played" + i; int at = i;
                var b = ProfTile(key, row, $"Recently played: {vm.Title}, {sub}", "Details", () => OpenProfileEntry(v, key));
                b.Height = rowH;
                buttons.Add(b);
                b.Margin = new Thickness(0, 0, 0, i == count - 1 ? 0 : gap);
                b.GotFocus += (_, _) => Show(at);
                sp.Children.Add(b);
                i++;
            }
            body = room;
        }
        Grid.SetRow(body, 1); col.Children.Add(body);
        return col;
    }

    private FrameworkElement SkyCollections(ProfileModel m)
    {
        var col = new Grid();
        col.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        col.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        col.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var head = ProfLine("Collections", _profDense ? 30 : 36, weight: FontWeights.SemiBold, display: true); head.Margin = new Thickness(2, 0, 0, _profDense ? 8 : 16);
        col.Children.Add(head);
        var tiles = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3, Rows = 1, Margin = new Thickness(0, 12, 0, 0) };
        // v1.44.2 each opens its page with a way back: B / Esc at that page's top level returns here, on the same tile
        tiles.Children.Add(SkyTile("favorites", "Favorites", m.FavoritesCount, "Your favorites in Library",
            () => StartProfTrip("favorites", "Favorites", () => OpenCollectionInLibrary(SmartCollections.Favorites.Id, "My Profile › Favorites"))));
        tiles.Children.Add(SkyTile("queue", "Play Next", m.QueueCount, "Play Next on Continue", () => StartProfTrip("queue", "Play Next", () =>
        {
            if (_tvPage != LibraryPage.Continue) TvSwitch(LibraryPage.Continue, "My Profile › Play Next");
            Dispatcher.BeginInvoke(() => SetTvQueueOpen(true, "My Profile", focus: true), DispatcherPriority.Loaded);
        })));
        if (GamesActive) // v1.45 Game Shelf's own Want to play; B at its top level comes back to this tile
            tiles.Children.Add(SkyTile("gwant", "Want to play", m.Stats.WantToRead, "Want to play", () =>
            {
                CloseProfile("Want to play", refocus: false, quiet: true);
                GoTvTab(TvTab.Want, "My Profile › Want to play");
                _gsFromProfile = true;
                QueueTvHints();
            }));
        else
        tiles.Children.Add(SkyTile("want", "Want to read", m.Stats.WantToRead, "Want to read",
            () => StartProfTrip("want", "Want to read", () => OpenWishlist(null, "My Profile › Want to read"))));
        Grid.SetRow(tiles, 1); col.Children.Add(tiles);
        var linkRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(22, 0, 22, 0) };
        var lt = ProfLine(m.Removed > 0 ? $"Recently removed ({m.Removed})" : "Recently removed", 23); lt.TextDecorations = TextDecorations.Underline; lt.VerticalAlignment = VerticalAlignment.Center;
        linkRow.Children.Add(lt);
        var ch = new TextBlock { Style = (Style)FindResource("Icon"), Text = "\uE76C", FontSize = 16, Margin = new Thickness(14, 3, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        ch.SetResourceReference(TextBlock.ForegroundProperty, "T_FFF8F1EC");
        linkRow.Children.Add(ch);
        var link = ProfTile("removed", linkRow, m.Removed > 0 ? $"Recently removed, {m.Removed}" : "Recently removed", "Titles removed from Want to read in the last 30 days, with Restore", () => OpenRemovedSheet(null));
        link.Background = Brushes.Transparent; link.BorderBrush = Brushes.Transparent; link.Height = 54; link.HorizontalAlignment = HorizontalAlignment.Left;
        link.HorizontalContentAlignment = HorizontalAlignment.Left; link.Margin = new Thickness(-8, _profDense ? 8 : 16, 0, 0);
        if (!GamesActive) { Grid.SetRow(link, 2); col.Children.Add(link); } // Recently removed is Want to read's history
        return col;
    }

    private Button SkyTile(string key, string label, int count, string help, Action run)
    {
        var g = new Grid();
        // v1.44.1 the picture is a brush whose Viewbox keeps the subject in the frame (UniformToFill cropped the middle: the
        // Favorites tile showed mostly hair); the Viewbox always has the frame's proportions, so nothing is stretched
        var img = new Border { Opacity = 0 };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        var fill = new Border();
        fill.Background = new LinearGradientBrush(Color.FromArgb(0x66, _profLook.Glow.R, _profLook.Glow.G, _profLook.Glow.B), Color.FromArgb(0x33, _profLook.Surface.R, _profLook.Surface.G, _profLook.Surface.B), 60);
        g.Children.Add(fill);
        g.Children.Add(img);
        // v1.44.1 the same band behind every label: a fixed-height gradient from the bottom (not a share of the picture's
        // brightness), so the label reads the same on a bright sky and a dark scene
        var ink = Color.FromRgb((byte)(_profLook.Surface.R * 0.45), (byte)(_profLook.Surface.G * 0.45), (byte)(_profLook.Surface.B * 0.45));
        var shade = new Border
        {
            Height = 118, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false,
            Background = new LinearGradientBrush(new GradientStopCollection
            {
                new(Color.FromArgb(0, ink.R, ink.G, ink.B), 0), new(Color.FromArgb(0x7A, ink.R, ink.G, ink.B), 0.45), new(Color.FromArgb(0xC4, ink.R, ink.G, ink.B), 1),
            }, new Point(0, 0), new Point(0, 1)),
        };
        g.Children.Add(shade);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(22, 0, 16, 16) };
        text.Children.Add(ProfLine(label, 30, weight: FontWeights.SemiBold, display: true));
        g.Children.Add(text);
        var b = ProfTile(key, g, $"{label}, {count}", help, run);
        b.Height = _profDense ? 150 : 200; b.Margin = new Thickness(0, 0, 22, 0);
        b.BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF));
        // v1.56 the members' own posters (custom covers and saved framing included), up to three portrait covers; none: a clear empty state
        g.Children.Insert(g.Children.IndexOf(img) + 1, SkyTilePosters(key));
        return b;
    }

    /// <summary>v1.56 the posters a wide Collections tile shows: the same covers the shelves and the My Collections mosaic use
    /// (EntryViewModel.Cover, Wishlist.Cover, the Game Shelf card cover), bound so a late cover still arrives.</summary>
    private FrameworkElement SkyTilePosters(string key)
    {
        var covers = new List<(object Source, string Path, string Title)>();
        switch (key)
        {
            case "favorites":
                foreach (var e in _vm.Entries.Where(e => e.Model.Favorite).OrderByDescending(e => e.EffectiveLastPlayedUtc ?? e.Model.AddedUtc).Take(3)) covers.Add((e, nameof(EntryViewModel.Cover), e.Title));
                break;
            case "queue":
                foreach (var e in _queue.Items.Select(q => _vm.Entries.FirstOrDefault(x => x.Id == q.Id)).OfType<EntryViewModel>().Take(3)) covers.Add((e, nameof(EntryViewModel.Cover), e.Title));
                break;
            case "want":
                foreach (var w in SortedWishlist().Take(3))
                {
                    var card = _wantCards.FirstOrDefault(c => c.VnId == w.VnId);
                    if (card?.Cover is not null) covers.Add((card, nameof(WantCard.Cover), w.Title));
                    else covers.Add((new WantCard { Item = w, Cover = Wishlist.Cover(w, 300) }, nameof(WantCard.Cover), w.Title));
                }
                break;
            case "gwant":
                foreach (var w in _gdoc.Want.Take(3)) { var c = GsCardFor(w.Id, w.Title, w.Year, w.Note, w.CoverUrl, null, w.CoverFile); covers.Add((c, nameof(GsCard.Cover), w.Title)); }
                break;
        }
        var host = new Grid { IsHitTestVisible = false, ClipToBounds = true };
        if (covers.Count == 0)
        {
            var empty = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 18, 22, 0), Opacity = 0.85 };
            empty.Children.Add(new TextBlock { Style = (Style)FindResource("Icon"), Text = key == "queue" ? "\uE8B1" : key == "favorites" ? "\uE734" : "\uE8A4", FontSize = 34, HorizontalAlignment = HorizontalAlignment.Right, Foreground = Brushes.White });
            empty.Children.Add(new TextBlock { Text = "Empty", FontSize = 20, Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Right, Foreground = Brushes.White });
            System.Windows.Automation.AutomationProperties.SetName(empty, "No titles yet");
            host.Children.Add(empty);
            Log.Info($"My Profile: {key} tile → empty state");
            return host;
        }
        // portrait covers along the right side of the tile (the label keeps the lower left); each keeps the 2:3 poster shape
        // v1.58 one member: a larger poster centred in the tile, whole (Uniform: never cropped or stretched); two or three: evenly
        // sized along the right side. The label keeps the lower left on every tile.
        bool single = covers.Count == 1;
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = single ? HorizontalAlignment.Left : HorizontalAlignment.Right, Margin = single ? new Thickness(0, 10, 0, 10) : new Thickness(0, 12, 12, 12) };
        void Fit()
        {
            double h = Math.Max(40, host.ActualHeight - (single ? 20 : 24)), w = host.ActualWidth;
            double cw = h * 2 / 3;
            int n = row.Children.Count;
            if (w > 0) cw = Math.Min(cw, (w - 24 - (n - 1) * 8) / Math.Max(1, n));
            foreach (FrameworkElement c in row.Children) { c.Width = Math.Max(20, cw); c.Height = cw * 1.5; }
            if (single && w > 0)
            {
                // centred in the room to the right of the label (the label keeps its lower-left place and is never covered)
                var lbl = (host.Parent as Grid)?.Children.OfType<StackPanel>().FirstOrDefault(s => s.VerticalAlignment == VerticalAlignment.Bottom);
                double from = lbl is null ? 0 : lbl.Margin.Left + lbl.ActualWidth + 16;
                double room = w - from - 12;
                if (room < cw) { from = Math.Max(0, w - 12 - cw); room = cw; }
                row.Margin = new Thickness(Math.Round(from + (room - cw) / 2), 10, 0, 10);
            }
        }
        for (int i = 0; i < covers.Count; i++)
        {
            var (src, path, title) = covers[i];
            var img = new Image { Stretch = single ? Stretch.Uniform : Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            img.SetBinding(Image.SourceProperty, new System.Windows.Data.Binding(path) { Source = src });
            var face = new Grid { Background = new SolidColorBrush(Color.FromArgb(single ? (byte)0x00 : (byte)0xCC, 0x15, 0x0F, 0x11)) };
            face.Children.Add(new TextBlock { Text = title, FontSize = 14, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6), Foreground = Brushes.White, Opacity = 0.8 });
            face.Children.Add(img);
            var card = new Border { CornerRadius = new CornerRadius(8), Margin = new Thickness(i == 0 ? 0 : 8, 0, 0, 0), BorderBrush = new SolidColorBrush(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(single ? 0 : 1),
                Child = face, VerticalAlignment = VerticalAlignment.Top };
            Controls.RoundClip.SetRadius(card, 8);
            System.Windows.Automation.AutomationProperties.SetName(card, $"Poster: {title}");
            row.Children.Add(card);
        }
        host.Children.Add(row);
        host.SizeChanged += (_, _) => Fit();
        Log.Info($"My Profile: {key} tile → {covers.Count} member poster(s): {string.Join(" | ", covers.Select(c => c.Title))}");
        return host;
    }

    /// <summary>A tile's artwork (a library or saved title's wide art, else its cover), decoded small off the UI thread; it fades in.
    /// v1.44.1 framed on its subject: the artwork's saved framing, else the automatic subject estimate the banners use; a cover keeps
    /// its upper part.</summary>
    private void LoadTileArt(string key, Border target)
    {
        var paths = S.Paths; var shots = S.Screenshots;
        LibraryEntry? entry = key switch
        {
            "favorites" => _vm.Entries.Where(e => e.Model.Favorite).OrderByDescending(e => e.EffectiveLastPlayedUtc ?? e.Model.AddedUtc).FirstOrDefault()?.Model,
            "queue" => _queue.Items.Select(q => _vm.Entries.FirstOrDefault(e => e.Id == q.Id)).FirstOrDefault(e => e is not null)?.Model,
            _ => null,
        };
        WantToReadItem? want = key == "want" ? SortedWishlist().FirstOrDefault() : null;
        if (entry is null && want is null) return;
        Task.Run(() =>
        {
            string? path = null; ArtFraming? framing = null; bool cover = false;
            if (entry is not null)
            {
                var choice = ResolveHeroArt(entry, paths, shots, allowDownload: false);
                if (choice.Display == HeroDisplay.Wide && choice.Path is not null) { path = choice.Path; framing = choice.Framing; }
                if (path is null) return ((BitmapSource Bmp, double Fx, double Fy, string Name)?)null; // v1.58 a portrait cover is never spread across the wide tile (its posters show it whole)
            }
            else if (want is not null)
            {
                path = WantPage.ArtCandidates(want).Select(a => shots.TryGet(a.Url)).FirstOrDefault(p => p is not null);
                if (path is null) { path = paths.ResolveArt(want.CoverFile); cover = true; }
            }
            if (path is null || !File.Exists(path) || Art.Load(path, 640) is not { } bmp) return ((BitmapSource Bmp, double Fx, double Fy, string Name)?)null;
            double fx, fy;
            if (framing is { IsCentered: false } f) { fx = f.FocusX; fy = f.FocusY; }
            else if (cover || bmp.PixelHeight > bmp.PixelWidth) { fx = 0.5; fy = 0.18; }
            else { fx = SubjectFor(path) ?? 0.5; fy = 0.4; }
            return ((BitmapSource Bmp, double Fx, double Fy, string Name)?)(bmp, fx, fy, System.IO.Path.GetFileName(path));
        }).ContinueWith(t =>
        {
            if (!t.IsCompletedSuccessfully || t.Result is not { } r) return;
            var bmp = r.Bmp;
            var brush = new ImageBrush(bmp) { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.RelativeToBoundingBox };
            void Frame() { if (target.ActualWidth > 0 && target.ActualHeight > 0) brush.Viewbox = TileViewbox(bmp.PixelWidth, bmp.PixelHeight, target.ActualWidth, target.ActualHeight, r.Fx, r.Fy); }
            Frame();
            target.SizeChanged += (_, _) => Frame();
            target.Background = brush;
            Log.Info($"My Profile: {key} tile art {r.Name} ({bmp.PixelWidth}x{bmp.PixelHeight}), subject {r.Fx:0.00},{r.Fy:0.00}");
            if (Animate) target.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(Motion.Duration(TvMotion, 220))));
            else target.Opacity = 1;
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    // ---------- Background: processed once per picture, cached ----------

    private string ProfileCacheDir => System.IO.Path.Combine(S.Paths.Root, "cache", "profile");

    /// <summary>
    /// Resolves the background (custom picture, else the Favorite VN's wide artwork, else its cover, else none), and shows it with
    /// its colours: from memory at once when it is the one already shown, else from the cache folder, else processed now (all off
    /// the UI thread). <paramref name="show"/> false only prepares it (TV Mode start-up), so the first open is instant.
    /// </summary>
    private void RefreshProfileBackdrop(bool show, string why)
    {
        int ver = ++_profBgVer;
        var paths = S.Paths; var shots = S.Screenshots;
        string? custom = S.Settings.ProfileBackground is { Length: > 0 } rel ? System.IO.Path.Combine(paths.Root, rel) : null;
        LibraryEntry? fav = custom is null ? ProfileStats.FavoriteEdition(_vm.Entries.Select(e => e.Model), ProfileFavoriteKey, e => e.LastPlayedUtc) : null;
        string dir = ProfileCacheDir;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var framing = BgFramingInUse; // v1.44.2 the colours of the part that shows
        double rfw = _profRoot is { ActualWidth: > 0 } pr0 ? pr0.ActualWidth : 1920, rfh = _profRoot is { ActualHeight: > 0 } pr1 ? pr1.ActualHeight : 1080;
        Task.Run(() =>
        {
            string? path = null; bool portrait = false;
            if (custom is not null && File.Exists(custom)) path = custom;
            else if (fav is not null)
            {
                var choice = ResolveHeroArt(fav, paths, shots, allowDownload: false);
                if (choice.Display == HeroDisplay.Wide && choice.Path is not null && File.Exists(choice.Path)) path = choice.Path;
                else if (paths.ResolveArt(fav.EffectiveCoverFile) is { } cp && File.Exists(cp)) { path = cp; portrait = true; }
            }
            if (path is null) return (Key: (string?)null, Bmp: (BitmapSource?)null, Look: ProfileLook.Neutral, Made: false);
            string key = ProfileBgKey(path, portrait);
            if (key == _profBgKey && _profBgBmp is not null) return (Key: key, Bmp: _profBgBmp, Look: _profBgLook, Made: false);
            var (bmp, look, made) = LoadOrMakeProfileBackdrop(path, dir, key, portrait);
            if (bmp is not null && path == custom && !framing.IsDefault) look = LookFor(PicInfoFor(bmp), framing, bmp.PixelWidth, bmp.PixelHeight, rfw, rfh);
            return (Key: bmp is null ? null : key, Bmp: bmp, Look: bmp is null ? ProfileLook.Neutral : look, Made: made);
        }).ContinueWith(t =>
        {
            if (ver != _profBgVer || !t.IsCompletedSuccessfully) return;
            var (key, bmp, look, made) = t.Result;
            bool changed = key != _profBgKey || (key is null && _profBgBmp is not null);
            if (changed || made) Log.Info($"My Profile: background {(key is null ? "built-in (no artwork)" : $"{key} ({(made ? "processed now" : "from the cache")})")} in {sw.ElapsedMilliseconds} ms ({why}); look {look.Name}, panels {look.SurfaceAlpha:0.00}, scrim {look.ScrimAlpha:0.00}");
            _profBgKey = key; _profBgBmp = bmp; _profBgLook = look;
            if (!show || _profRoot is null) { _profLook = look; return; }
            if (_profPreview is not null) return; // v1.44.1 a preview is on the page: Cancel brings this one back
            ShowProfileBackdrop(bmp, look, fade: changed && Animate && ProfileOpen);
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private void ShowProfileBackdrop(BitmapSource? bmp, ProfileLook look, bool fade, ArtFraming? framing = null)
    {
        bool lookChanged = look != _profLook;
        if (lookChanged) ApplyProfileLook(look);
        if (_profBgImg is null || _profBgLayer is null) return;
        _profBgShown = framing ?? BgFramingInUse; // v1.44.2 the picture's framing (Fill / Fit, zoom, position)
        _profBgLayer.BeginAnimation(OpacityProperty, null);
        _profBgImg.Source = bmp;
        PlaceProfileBg();
        if (bmp is null) { _profBgLayer.Opacity = 0; }
        else if (fade) _profBgLayer.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(Motion.Duration(TvMotion, 320))) { EasingFunction = MotionEase });
        else _profBgLayer.Opacity = 1;
        if (lookChanged && ProfileOpen)
        {
            // v1.44.1 only focus that was on the page comes back to its tile; focus in a sheet (a preview) stays there
            var fe = PadNavigator.FocusOf(this) as FrameworkElement;
            var key = fe is not null && _profCard!.IsAncestorOf(fe) ? fe.Tag as string : null;
            BuildProfile();
            if (key is { Length: > 4 } k && k.StartsWith("prof", StringComparison.Ordinal)) Dispatcher.BeginInvoke(() => FocusProfile(k[4..]), DispatcherPriority.Loaded);
        }
    }

    /// <summary>Off the UI thread: the cached processed picture and its look, or made now (scaled to at most 1600 px, softened —
    /// a cover much more, so it becomes a colour field — saved as JPEG with its look beside it). Old cached pictures are trimmed.</summary>
    private static (BitmapSource? Bmp, ProfileLook Look, bool Made) LoadOrMakeProfileBackdrop(string path, string dir, string key, bool portrait)
    {
        string jpg = System.IO.Path.Combine(dir, $"bg-{key}.jpg"), lookFile = System.IO.Path.Combine(dir, $"bg-{key}.look");
        try
        {
            if (File.Exists(jpg) && File.Exists(lookFile) && ProfileLook.Parse(File.ReadAllText(lookFile)) is { } saved && Art.Load(jpg, 0) is { } cached)
                return (cached, saved, false);
            var src = Art.LoadUpTo(path, portrait ? 480 : 1600);
            if (src is null) return (null, ProfileLook.Neutral, false);
            var bgra = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
            int w = bgra.PixelWidth, h = bgra.PixelHeight, stride = w * 4;
            var px = new byte[stride * h];
            bgra.CopyPixels(px, stride, 0);
            BoxBlur.Apply(px, w, h, portrait ? 16 : Math.Max(1, w / 640));
            var soft = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, stride);
            soft.Freeze();
            var thumb = new TransformedBitmap(soft, new ScaleTransform(72.0 / w, 72.0 / w));
            var tb = new FormatConvertedBitmap(thumb, PixelFormats.Bgra32, null, 0);
            int tw = tb.PixelWidth, th = tb.PixelHeight;
            var tpx = new byte[tw * th * 4];
            tb.CopyPixels(tpx, tw * 4, 0);
            var look = ProfileLook.From(tpx, tw, th);
            Directory.CreateDirectory(dir);
            var enc = new JpegBitmapEncoder { QualityLevel = 90 };
            enc.Frames.Add(BitmapFrame.Create(soft));
            using (var fs = File.Create(jpg)) enc.Save(fs);
            File.WriteAllText(lookFile, look.Serialize());
            foreach (var old in new DirectoryInfo(dir).GetFiles("bg-*.jpg").OrderByDescending(f => f.LastWriteTimeUtc).Skip(12)) // v1.44.1 room for previews
            {
                try { old.Delete(); File.Delete(System.IO.Path.ChangeExtension(old.FullName, ".look")); } catch (IOException) { }
            }
            return (soft, look, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or InvalidOperationException)
        {
            Log.Warn($"My Profile: background {System.IO.Path.GetFileName(path)} not processed: {ex.Message}");
            return (null, ProfileLook.Neutral, false);
        }
    }

    // ---------- Details from the profile, and back ----------

    /// <summary>The favorite's or a recently played title's Details (the Library's own page); B comes back to My Profile, on the same tile.</summary>
    private void OpenProfileEntry(EntryViewModel vm, string key)
    {
        var from = _profFrom; // v1.44.1 closing My Profile later still goes back to what opened it
        CloseProfile("Details", refocus: false, quiet: true);
        if (GamesActive) { OpenGsDetailsForEntry(vm, null, "My Profile", back: () => OpenProfile(from ?? TvProfileButton, "back from Details", focusKey: key)); return; } // v1.45
        _detailsFromProfile = true;
        OpenTvDetails(vm, "cover", "My Profile");
        _tvDetailsReturn = () => OpenProfile(from ?? TvProfileButton, "back from Details", focusKey: key);
    }

    /// <summary>v1.44.1 the part of a picture (relative Viewbox) shown in a frame: the frame's proportions, around the subject point,
    /// never past the picture's edges.</summary>
    private static Rect TileViewbox(double iw, double ih, double fw, double fh, double fx, double fy)
    {
        var r = ArtFramingMath.CropBox(iw, ih, fw, fh, fx, fy);
        return new Rect(r.X, r.Y, r.Width, r.Height);
    }

    /// <summary>v1.44.1 the cache key of a processed background (one place, so a previewed picture's copy is found again).</summary>
    private static string ProfileBgKey(string path, bool portrait)
    {
        var fi = new FileInfo(path);
        return Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes($"{path}|{fi.Length}|{fi.LastWriteTimeUtc.Ticks}|{portrait}|v1")))[..16].ToLowerInvariant();
    }

    // ---------- Edit profile ----------

    private Button? ProfAnchor(string key) => ProfRows().FirstOrDefault(b => b.Tag as string == "prof" + key);

    private void OpenEditProfileSheet(string? focusKey = null)
    {
        if (!ProfileOpen) return;
        var m = BuildProfileModel();
        var rows = new List<SheetRow>
        {
            new(null, false, "Display name", false, "Edit display name", EditProfileName) { Glyph = "\uE70F", Note = ProfileDisplayName, Opens = true, Key = "name" },
            new(null, false, "Avatar", false, "Choose avatar", OpenAvatarSheet) { Glyph = "\uE77B", Note = string.IsNullOrWhiteSpace(S.Settings.ProfileAvatar) ? "Your initial" : "A picture", Opens = true, Key = "avatar" },
            new(null, false, FavoriteLabel, false, $"Choose {FavoriteLabel}", () => OpenFavoriteSheet(back: () => OpenEditProfileSheet("fav"))) { Glyph = "\uE734", Note = m.Favorite?.Title ?? "Not chosen", Opens = true, Key = "fav" },
            new(null, false, "Background", false, "Choose background", () => OpenBackgroundSheet()) { Glyph = "\uE91B", Note = BackgroundNote(m), Opens = true, Key = "bg" },
        };
        OpenTvSheet("Edit profile", "Kept on this PC only; nothing is uploaded.", rows, (FrameworkElement?)ProfAnchor("edit") ?? _profCard!, "edit profile", focusKey: focusKey, onCancel: () => FocusProfile("edit"), width: TvMenuWidth + 160);
    }

    private string BackgroundNote(ProfileModel m) =>
        S.Settings.ProfileBackground is { Length: > 0 } ? S.Settings.ProfileBackgroundLabel ?? "A picture you chose"
        : m.Favorite is { } f ? $"Automatic: {f.Title}" : $"Automatic (built-in until you choose a {FavoriteLabel})";

    private void OpenFavoriteSheet(Action? back)
    {
        if (_tv) // v1.61.2 list + floating preview (the sheet below stays for Desktop Mode): after the sheet it was chosen from has closed
        {
            Dispatcher.BeginInvoke(() => { if (TvSheetOpen) CloseTvSheet("favorite picker", null); if (ProfileOpen) OpenFavoritePicker(back); }, DispatcherPriority.ContextIdle);
            return;
        }
        var current = ProfileFavoriteKey;
        var works = _vm.Entries.GroupBy(e => ProfileStats.WorkKey(e.Model), StringComparer.OrdinalIgnoreCase)
            .Select(g => (Key: g.Key, Vm: g.OrderBy(e => e.Model.IsDemo).ThenByDescending(e => e.EffectiveLastPlayedUtc ?? DateTime.MinValue).First()))
            .OrderByDescending(w => w.Vm.EffectiveLastPlayedUtc ?? w.Vm.Model.AddedUtc).Take(80).ToList();
        var rows = works.Select(w => new SheetRow(null, false, w.Vm.Title, string.Equals(w.Key, current, StringComparison.OrdinalIgnoreCase), $"{FavoriteLabel}: {w.Vm.Title}",
            () => SetProfileFavorite(w.Key, w.Vm.Title)) { SavedText = "Favorite", Key = w.Key }).ToList();
        if (rows.Count == 0) rows.Add(new SheetRow(null, false, "Your library is empty", false, "No titles", () => { }) { Enabled = false });
        if (!string.IsNullOrWhiteSpace(current))
            rows.Add(new SheetRow(null, false, $"Clear {FavoriteLabel}", false, $"Clear {FavoriteLabel}", () => SetProfileFavorite(null, null)) { Glyph = "\uE894", Key = "clear" });
        OpenTvSheet(FavoriteLabel, "Shown beside your name. Its artwork is the automatic background.", rows, (FrameworkElement?)ProfAnchor("edit") ?? _profCard!, "profile favorite",
            back: back, focusKey: current, onCancel: () => FocusProfile(back is null ? "fav" : "edit"), width: TvMenuWidth + 160); // v1.44.2 from the empty tile: back on it
    }

    private void SetProfileFavorite(string? key, string? title)
    {
        ProfileFavoriteKey = key;
        S.SaveSettings();
        Log.Info($"My Profile: {FavoriteLabel} → {(key is null ? "none" : $"{key} '{title}'")}");
        _vm.SetStatus(key is null ? $"{FavoriteLabel} cleared." : $"{FavoriteLabel}: {title}.");
        if (!ProfileOpen) return;
        BuildProfile();
        RefreshProfileBackdrop(show: true, $"{FavoriteLabel} changed");
        Dispatcher.BeginInvoke(() => FocusProfile("fav"), DispatcherPriority.Loaded);
    }

    // ---------- Recently removed (with Restore) ----------

    private void OpenRemovedSheet(string? focusKey)
    {
        var now = DateTime.UtcNow;
        var removed = PhoneInbox.Restorable();
        var rows = removed.Select(r =>
        {
            string title = r.Title ?? r.Stash?.Title ?? r.VnId, vnId = r.VnId;
            string where = RecentlyRemoved.IsFromPc(r) ? "Removed on this PC" : "Removed from phone";
            return new SheetRow(null, false, title, false, $"Recently removed: {title}. {where} {Ago(r.UpdatedUtc)}. Restore",
                () => RestoreRemoved(vnId, title)) { Glyph = "\uE7A7", Note = $"{where} {Ago(r.UpdatedUtc)}  ·  {RecentlyRemoved.TimeLeft(r, now)}", Key = vnId, Stay = true };
        }).ToList();
        if (rows.Count == 0) rows.Add(new SheetRow(null, false, "Nothing removed in the last 30 days", false, "Nothing removed", () => { }) { Enabled = false });
        string sub = rows.Count > 0 && removed.Count > 0 ? "A puts the title back in Want to read, as it was (cover, artwork, notes). Removed here or on your phone; kept 30 days." : "Titles you remove from Want to read, here or on your phone, can be restored for 30 days.";
        OpenTvSheet("Recently removed", sub, rows, (FrameworkElement?)ProfAnchor("removed") ?? _profCard!, "recently removed", focusKey: focusKey, onCancel: () => FocusProfile("removed"), width: TvMenuWidth + 200);
    }
}
