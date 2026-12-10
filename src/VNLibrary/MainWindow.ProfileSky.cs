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
        var stats = ProfileStats.Compute(models, Wishlist.Items(), Play);
        EntryViewModel? fav = null; long favSecs = 0;
        if (ProfileStats.FavoriteEdition(models, S.Settings.ProfileFavorite, Last) is { } fe && byId.TryGetValue(fe.Id, out var fvm))
        {
            fav = fvm;
            favSecs = ProfileStats.WorkPlaySeconds(models.Where(m => string.Equals(ProfileStats.WorkKey(m), S.Settings.ProfileFavorite, StringComparison.OrdinalIgnoreCase)), Play);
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
        _profBgImg = new Image { Stretch = Stretch.UniformToFill, Opacity = 0, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        RenderOptions.SetBitmapScalingMode(_profBgImg, BitmapScalingMode.HighQuality);
        _profRoot.Children.Add(_profBgImg);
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
        var brand = ProfLine("VN Library", 34, "AccentBrush", FontWeights.SemiBold, display: true);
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
        var editRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(26, 0, 28, 0) };
        var pen = new TextBlock { Style = (Style)FindResource("Icon"), Text = "\uE70F", FontSize = 20, Margin = new Thickness(0, 1, 14, 0), VerticalAlignment = VerticalAlignment.Center };
        editRow.Children.Add(pen);
        editRow.Children.Add(new TextBlock { Text = "Edit profile", FontSize = 23, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        var edit = ProfTile("edit", editRow, "Edit profile", "Name, avatar, Favorite VN and background", () => OpenEditProfileSheet());
        edit.Height = 62; edit.HorizontalAlignment = HorizontalAlignment.Left; edit.HorizontalContentAlignment = HorizontalAlignment.Center; edit.Margin = new Thickness(0, 14, 0, 0);
        edit.SetResourceReference(BackgroundProperty, "T_B3150F11");
        who.Children.Add(edit);
        Grid.SetColumn(who, 1); hero.Children.Add(who);
        hero.Children.Add(SkyFavorite(m));
        Grid.SetRow(hero, 1); card.Children.Add(hero);

        // one strip of numbers
        var strip = new Border { CornerRadius = new CornerRadius(20), BorderThickness = new Thickness(1.2), Padding = new Thickness(0, 16 * k, 0, 18 * k), Margin = new Thickness(0, 0, 0, 30 * k) };
        strip.SetResourceReference(Border.BackgroundProperty, "ProfStripBrush"); strip.SetResourceReference(Border.BorderBrushProperty, "T_4DF4ECE7");
        var cols = new Grid();
        string play = m.Stats.PlaySeconds > 0 ? PlayTimeText.Duration(TimeSpan.FromSeconds(m.Stats.PlaySeconds)) : "0 min";
        var cells = new[] { (m.Stats.Completed.ToString(), "Completed"), (m.Stats.Reading.ToString(), "Reading"), (m.Stats.WantToRead.ToString(), "Want to read"), (play, "Playtime") };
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
        low.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.92, GridUnitType.Star) });
        low.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
        low.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.08, GridUnitType.Star) });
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
        var poster = ProfTile("fav", art, fav is null ? "Favorite VN: not chosen. Choose one" : $"Favorite VN: {fav.Title}",
            fav is null ? "Choose your Favorite VN" : "Details", fav is null ? () => OpenFavoriteSheet(back: null) : () => OpenProfileEntry(fav, "fav"));
        double pk = _profDense ? 0.78 : 1; poster.Width = Math.Round(176 * pk); poster.Height = Math.Round(246 * pk); poster.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(poster);
        // the text sits on a soft, feathered backing (the art behind it can be bright)
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(ProfLine("Favorite VN", 22, "T_FFEADFD9"));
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
            var sp = new StackPanel { Margin = new Thickness(14, 12, 14, 12) };
            int i = 0;
            foreach (var (vm, last) in m.Recent)
            {
                var row = new Grid { Margin = _profDense ? new Thickness(18, 8, 20, 8) : new Thickness(20, 12, 22, 12) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var thumb = new Border { Width = _profDense ? 56 : 74, Height = _profDense ? 76 : 100, CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 24, 0) };
                if (!vm.CoverIsPlaceholder && vm.Cover is { } c) thumb.Background = new ImageBrush(c) { Stretch = Stretch.UniformToFill };
                else thumb.SetResourceReference(Border.BackgroundProperty, "T_40F4ECE7");
                row.Children.Add(thumb);
                var tx = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                tx.Children.Add(ProfLine(vm.Title, 30, weight: FontWeights.SemiBold, display: true));
                string sub = RelativeTime.FormatLong(last, DateTime.UtcNow);
                if (vm.EffectivePlaySeconds is long sec && sec > 0) sub += $"  ·  {PlayTimeText.Duration(TimeSpan.FromSeconds(sec))} played";
                if (vm.Model.IsDemo) sub += "  ·  Demo";
                var subT = ProfLine(sub, 21, "T_FFEADFD9"); subT.Margin = new Thickness(0, 4, 0, 0);
                tx.Children.Add(subT);
                Grid.SetColumn(tx, 1); row.Children.Add(tx);
                var v = vm; string key = "played" + i;
                var b = ProfTile(key, row, $"Recently played: {vm.Title}, {sub}", "Details", () => OpenProfileEntry(v, key));
                b.Margin = new Thickness(0, 0, 0, 16);
                b.GotFocus += (_, _) => b.BringIntoView(new Rect(0, -26, b.ActualWidth, b.ActualHeight + 52));
                sp.Children.Add(b);
                i++;
            }
            body = new ScrollViewer { Content = sp, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Margin = new Thickness(-14, -12, -14, 0) };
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
        tiles.Children.Add(SkyTile("favorites", "Favorites", m.FavoritesCount, "Your favorites in Library", () => { CloseProfile("Favorites", refocus: false); OpenCollectionInLibrary(SmartCollections.Favorites.Id, "My Profile › Favorites"); }));
        tiles.Children.Add(SkyTile("queue", "Play Next", m.QueueCount, "Play Next on Continue", () =>
        {
            CloseProfile("Play Next", refocus: false);
            if (_tvPage != LibraryPage.Continue) TvSwitch(LibraryPage.Continue, "My Profile › Play Next");
            Dispatcher.BeginInvoke(() => SetTvQueueOpen(true, "My Profile", focus: true), DispatcherPriority.Loaded);
        }));
        tiles.Children.Add(SkyTile("want", "Want to read", m.Stats.WantToRead, "Want to read", () => { CloseProfile("Want to read", refocus: false); OpenWishlist(null, "My Profile › Want to read"); }));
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
        Grid.SetRow(link, 2); col.Children.Add(link);
        return col;
    }

    private Button SkyTile(string key, string label, int count, string help, Action run)
    {
        var g = new Grid();
        var img = new Image { Stretch = Stretch.UniformToFill, Opacity = 0 };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        var fill = new Border();
        fill.Background = new LinearGradientBrush(Color.FromArgb(0x66, _profLook.Glow.R, _profLook.Glow.G, _profLook.Glow.B), Color.FromArgb(0x33, _profLook.Surface.R, _profLook.Surface.G, _profLook.Surface.B), 60);
        g.Children.Add(fill);
        g.Children.Add(img);
        var shade = new Border
        {
            Background = new LinearGradientBrush(new GradientStopCollection { new(Color.FromArgb(0, 0, 0, 0), 0.35), new(Color.FromArgb(0xB8, (byte)(_profLook.Surface.R / 2), (byte)(_profLook.Surface.G / 2), (byte)(_profLook.Surface.B / 2)), 1) }, new Point(0, 0), new Point(0, 1)),
        };
        g.Children.Add(shade);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(22, 0, 16, 16) };
        text.Children.Add(ProfLine(label, 30, weight: FontWeights.SemiBold, display: true));
        g.Children.Add(text);
        var b = ProfTile(key, g, $"{label}, {count}", help, run);
        b.Height = _profDense ? 150 : 200; b.Margin = new Thickness(0, 0, 22, 0);
        b.BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF));
        LoadTileArt(key, img);
        return b;
    }

    /// <summary>A tile's artwork (a library or saved title's wide art, else its cover), decoded small off the UI thread; it fades in.</summary>
    private void LoadTileArt(string key, Image target)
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
            string? path = null;
            if (entry is not null)
            {
                var choice = ResolveHeroArt(entry, paths, shots, allowDownload: false);
                path = choice.Display == HeroDisplay.Wide ? choice.Path : null;
                path ??= paths.ResolveArt(entry.EffectiveCoverFile);
            }
            else if (want is not null)
            {
                path = WantPage.ArtCandidates(want).Select(a => shots.TryGet(a.Url)).FirstOrDefault(p => p is not null);
                path ??= paths.ResolveArt(want.CoverFile);
            }
            return path is not null && File.Exists(path) ? Art.Load(path, 520) : null;
        }).ContinueWith(t =>
        {
            if (!t.IsCompletedSuccessfully || t.Result is not { } bmp) return;
            target.Source = bmp;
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
        LibraryEntry? fav = custom is null ? ProfileStats.FavoriteEdition(_vm.Entries.Select(e => e.Model), S.Settings.ProfileFavorite, e => e.LastPlayedUtc) : null;
        string dir = ProfileCacheDir;
        var sw = System.Diagnostics.Stopwatch.StartNew();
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
            var fi = new FileInfo(path);
            string key = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes($"{path}|{fi.Length}|{fi.LastWriteTimeUtc.Ticks}|{portrait}|v1")))[..16].ToLowerInvariant();
            if (key == _profBgKey && _profBgBmp is not null) return (Key: key, Bmp: _profBgBmp, Look: _profLook, Made: false);
            var (bmp, look, made) = LoadOrMakeProfileBackdrop(path, dir, key, portrait);
            return (Key: bmp is null ? null : key, Bmp: bmp, Look: bmp is null ? ProfileLook.Neutral : look, Made: made);
        }).ContinueWith(t =>
        {
            if (ver != _profBgVer || !t.IsCompletedSuccessfully) return;
            var (key, bmp, look, made) = t.Result;
            bool changed = key != _profBgKey || (key is null && _profBgBmp is not null);
            if (changed || made) Log.Info($"My Profile: background {(key is null ? "built-in (no artwork)" : $"{key} ({(made ? "processed now" : "from the cache")})")} in {sw.ElapsedMilliseconds} ms ({why}); look {look.Name}, panels {look.SurfaceAlpha:0.00}, scrim {look.ScrimAlpha:0.00}");
            _profBgKey = key; _profBgBmp = bmp;
            if (!show || _profRoot is null) { _profLook = look; return; }
            ShowProfileBackdrop(bmp, look, fade: changed && Animate && ProfileOpen);
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private void ShowProfileBackdrop(BitmapSource? bmp, ProfileLook look, bool fade)
    {
        bool lookChanged = look != _profLook;
        if (lookChanged) ApplyProfileLook(look);
        if (_profBgImg is null) return;
        _profBgImg.BeginAnimation(OpacityProperty, null);
        _profBgImg.Source = bmp;
        if (bmp is null) { _profBgImg.Opacity = 0; }
        else if (fade) _profBgImg.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(Motion.Duration(TvMotion, 320))) { EasingFunction = MotionEase });
        else _profBgImg.Opacity = 1;
        if (lookChanged && ProfileOpen) { var key = (PadNavigator.FocusOf(this) as FrameworkElement)?.Tag as string; BuildProfile(); if (key is not null) Dispatcher.BeginInvoke(() => FocusProfile(key[4..]), DispatcherPriority.Loaded); }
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
            foreach (var old in new DirectoryInfo(dir).GetFiles("bg-*.jpg").OrderByDescending(f => f.LastWriteTimeUtc).Skip(6))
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
        CloseProfile("Details", refocus: false, quiet: true);
        _detailsFromProfile = true;
        OpenTvDetails(vm, "cover", "My Profile");
        _tvDetailsReturn = () => OpenProfile(TvProfileButton, "back from Details", focusKey: key);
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
            new(null, false, "Favorite VN", false, "Choose Favorite VN", () => OpenFavoriteSheet(back: () => OpenEditProfileSheet("fav"))) { Glyph = "\uE734", Note = m.Favorite?.Title ?? "Not chosen", Opens = true, Key = "fav" },
            new(null, false, "Background", false, "Choose background", () => OpenBackgroundSheet()) { Glyph = "\uE91B", Note = BackgroundNote(m), Opens = true, Key = "bg" },
        };
        OpenTvSheet("Edit profile", "Kept on this PC only; nothing is uploaded.", rows, (FrameworkElement?)ProfAnchor("edit") ?? _profCard!, "edit profile", focusKey: focusKey, onCancel: () => FocusProfile("edit"), width: TvMenuWidth + 160);
    }

    private string BackgroundNote(ProfileModel m) =>
        S.Settings.ProfileBackground is { Length: > 0 } ? S.Settings.ProfileBackgroundLabel ?? "A picture you chose"
        : m.Favorite is { } f ? $"Automatic: {f.Title}" : "Automatic (built-in until you choose a Favorite VN)";

    private void OpenFavoriteSheet(Action? back)
    {
        var current = S.Settings.ProfileFavorite;
        var works = _vm.Entries.GroupBy(e => ProfileStats.WorkKey(e.Model), StringComparer.OrdinalIgnoreCase)
            .Select(g => (Key: g.Key, Vm: g.OrderBy(e => e.Model.IsDemo).ThenByDescending(e => e.EffectiveLastPlayedUtc ?? DateTime.MinValue).First()))
            .OrderByDescending(w => w.Vm.EffectiveLastPlayedUtc ?? w.Vm.Model.AddedUtc).Take(80).ToList();
        var rows = works.Select(w => new SheetRow(null, false, w.Vm.Title, string.Equals(w.Key, current, StringComparison.OrdinalIgnoreCase), $"Favorite VN: {w.Vm.Title}",
            () => SetProfileFavorite(w.Key, w.Vm.Title)) { SavedText = "Favorite", Key = w.Key }).ToList();
        if (rows.Count == 0) rows.Add(new SheetRow(null, false, "Your library is empty", false, "No titles", () => { }) { Enabled = false });
        if (!string.IsNullOrWhiteSpace(current))
            rows.Add(new SheetRow(null, false, "Clear Favorite VN", false, "Clear Favorite VN", () => SetProfileFavorite(null, null)) { Glyph = "\uE894", Key = "clear" });
        OpenTvSheet("Favorite VN", "Shown beside your name. Its artwork is the automatic background.", rows, (FrameworkElement?)ProfAnchor("edit") ?? _profCard!, "profile favorite",
            back: back, focusKey: current, onCancel: () => FocusProfile("edit"), width: TvMenuWidth + 160);
    }

    private void SetProfileFavorite(string? key, string? title)
    {
        S.Settings.ProfileFavorite = key;
        S.SaveSettings();
        Log.Info($"My Profile: Favorite VN → {(key is null ? "none" : $"{key} '{title}'")}");
        _vm.SetStatus(key is null ? "Favorite VN cleared." : $"Favorite VN: {title}.");
        if (!ProfileOpen) return;
        BuildProfile();
        RefreshProfileBackdrop(show: true, "Favorite VN changed");
        Dispatcher.BeginInvoke(() => FocusProfile("fav"), DispatcherPriority.Loaded);
    }

    private void OpenBackgroundSheet(string? focusKey = null)
    {
        var m = BuildProfileModel();
        bool custom = S.Settings.ProfileBackground is { Length: > 0 };
        var rows = new List<SheetRow>
        {
            new(null, false, "Automatic", !custom, "Background: automatic", () => SetProfileBackground(null, null, "automatic"))
                { SavedText = "Chosen", Note = m.Favorite is { } f ? $"Artwork of {f.Title}" : "Built-in until you choose a Favorite VN", Key = "auto" },
            new(null, false, "A screenshot from my library…", false, "Background: a screenshot from my library", OpenBgShotSheet) { Glyph = "\uE722", Opens = true, Key = "shots" },
            new(null, false, "A picture on this PC…", false, "Background: a picture on this PC", OpenBgPictureSheet) { Glyph = "\uEB9F", Opens = true, Key = "pics" },
        };
        if (custom) rows.Add(new SheetRow(null, false, "Reset to automatic", false, "Reset background", () => SetProfileBackground(null, null, "reset")) { Glyph = "\uE72C", Key = "reset" });
        string sub = custom ? $"Now: {S.Settings.ProfileBackgroundLabel ?? "a picture you chose"}. The page's colours follow the background." : "The page's colours follow the background.";
        OpenTvSheet("Background", sub, rows, (FrameworkElement?)ProfAnchor("edit") ?? _profCard!, "profile background", back: () => OpenEditProfileSheet("bg"), focusKey: focusKey, onCancel: () => FocusProfile("edit"), width: TvMenuWidth + 160);
    }

    private void OpenBgShotSheet()
    {
        var shots = _vm.Entries.SelectMany(e => PersonalScreenshots.List(S.Paths.ScreenshotsDir(e.Id), null).Select(s => (Shot: s, e.Title)))
            .OrderByDescending(x => x.Shot.TakenUtc).Take(30).ToList();
        var rows = shots.Select(x => new SheetRow(null, false, x.Title, false, $"Screenshot of {x.Title}, {x.Shot.TakenUtc.ToLocalTime():d MMM yyyy HH:mm}",
            () => SetProfileBackground(x.Shot.Path, $"Screenshot of {x.Title}", "library screenshot")) { Glyph = "\uE722", Note = x.Shot.TakenUtc.ToLocalTime().ToString("d MMM yyyy, HH:mm"), Key = x.Shot.Path }).ToList();
        if (rows.Count == 0) rows.Add(new SheetRow(null, false, "No screenshots yet", false, "No screenshots", () => { }) { Enabled = false, Note = "Take one while playing (the screenshot key)" });
        OpenTvSheet("A screenshot from my library", "Screenshots VN Library took while you played, newest first.", rows, (FrameworkElement?)ProfAnchor("edit") ?? _profCard!, "profile background shots",
            back: () => OpenBackgroundSheet("shots"), onCancel: () => FocusProfile("edit"), width: TvMenuWidth + 160);
    }

    private void OpenBgPictureSheet()
    {
        var rows = RecentPictures().Select(f => { var p = f.FullName; return new SheetRow(null, false, f.Name, false, $"Picture {f.Name}", () => SetProfileBackground(p, $"Picture: {System.IO.Path.GetFileNameWithoutExtension(p)}", "picture")) { Glyph = "\uEB9F", Note = f.LastWriteTime.ToString("d MMM yyyy"), Key = p }; }).ToList();
        rows.Add(new SheetRow(null, false, "Browse for a picture…", false, "Browse for a picture", BrowseBackground) { Glyph = "\uE838", Key = "browse", Note = "Mouse or keyboard" });
        OpenTvSheet("A picture on this PC", "From Pictures, Pictures › Screenshots and Pictures › VN Library. A copy is kept in this profile.", rows, (FrameworkElement?)ProfAnchor("edit") ?? _profCard!, "profile background pictures",
            back: () => OpenBackgroundSheet("pics"), onCancel: () => FocusProfile("edit"), width: TvMenuWidth + 160);
    }

    private void BrowseBackground()
    {
        if (DebugEnv("VNLIBRARY_DEBUG_PICK_IMAGE") is { Length: > 0 } dbg) { SetProfileBackground(dbg, $"Picture: {System.IO.Path.GetFileNameWithoutExtension(dbg)}", "debug pick"); return; } // verification only
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Choose a background", Filter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.webp|All files|*.*", InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures) };
        if (dlg.ShowDialog(this) == true) SetProfileBackground(dlg.FileName, $"Picture: {System.IO.Path.GetFileNameWithoutExtension(dlg.FileName)}", "browsed");
        else Dispatcher.BeginInvoke(() => { if (ProfileOpen) FocusProfile("edit"); }, DispatcherPriority.Loaded);
    }

    /// <summary>A custom background (a copy in the profile folder, so moving or deleting the original doesn't matter), or automatic
    /// (null). The Favorite VN is not touched.</summary>
    private void SetProfileBackground(string? source, string? label, string how)
    {
        var old = S.Settings.ProfileBackground;
        string? rel = null;
        if (source is not null)
        {
            try
            {
                if (Art.Load(source, 64) is null) throw new IOException("not a picture VN Library can read");
                var dir = System.IO.Path.Combine(S.Paths.Root, "profile");
                Directory.CreateDirectory(dir);
                rel = System.IO.Path.Combine("profile", $"background-{DateTime.UtcNow:yyyyMMddHHmmss}{System.IO.Path.GetExtension(source).ToLowerInvariant()}");
                File.Copy(source, System.IO.Path.Combine(S.Paths.Root, rel), overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
            {
                Log.Warn($"My Profile: background from {how} not saved: {ex.Message}");
                _vm.SetStatus($"That picture couldn't be used: {ex.Message}", error: true);
                return;
            }
        }
        S.Settings.ProfileBackground = rel;
        S.Settings.ProfileBackgroundLabel = rel is null ? null : label;
        S.SaveSettings();
        if (old != rel) DeleteOldAvatar(old, rel); // the same "only our own copies in profile\" rule as the avatar
        Log.Info($"My Profile: background → {(rel is null ? "automatic" : $"{rel} ({label})")} ({how})");
        _vm.SetStatus(rel is null ? "Background: automatic." : "Background saved.");
        if (!ProfileOpen) return;
        RefreshProfileBackdrop(show: true, "background changed");
        BuildProfile();
        Dispatcher.BeginInvoke(() => FocusProfile("edit"), DispatcherPriority.Loaded);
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
