using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using VNLibrary.Controls;
using VNLibrary.Core;
using VNLibrary.Core.Launch;
using VNLibrary.Core.Models;
using VNLibrary.Core.Steam;
using VNLibrary.Core.Vndb;
using VNLibrary.Services;
using VNLibrary.ViewModels;
using VNLibrary.Views;

namespace VNLibrary;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm = new();
    private readonly DispatcherTimer _sessionTimer;
    private readonly Dictionary<int, DispatcherTimer> _steamWatches = new();
    /// <summary>Times confirmed sessions; see <see cref="PlaySessionClock"/>.</summary>
    private readonly PlaySessionClock _playClock = new();
    private AppServices S => App.Services;

    public MainWindow()
    {
        InitializeComponent();
        DarkWindow.Apply(this);
        // Gradient stops bind to tint brushes; point them at this window's animatable copies.
        foreach (var key in new[] { "HeroLeftShade", "HeroRightShade", "HeroBottomShade" }) ThemeService.TrackGradient(Resources[key] as GradientBrush);
        ThemeService.TrackGradient(BaseLayer.Background as GradientBrush);
        ThemeService.TrackGradient(BgShade.Background as GradientBrush);
        ThemeService.TrackGradient(DetailsSurface.Background as GradientBrush);
        ThemeService.TrackGradient(HeroSeamFeather.Background as GradientBrush);
        DataContext = _vm;
        _vm.TiltEnabled = S.Settings.TiltEnabled;
        _vm.PosterWidth = S.Settings.EffectivePosterWidth;
        _vm.ShelfPosterWidth = _vm.PosterWidth;
        _vm.ShowContinueBanner = S.Settings.ShowContinueBanner;

        foreach (var e in S.Store.Load()) _vm.Entries.Add(new EntryViewModel(e));
        // The shelf shows the filtered, sorted editions followed by the Add tile.
        Library.ItemsSource = new System.Windows.Data.CompositeCollection
        {
            new System.Windows.Data.CollectionContainer { Collection = _vm.View },
            _vm.AddTile,
        };
        _vm.SetStatus(_vm.IsEmpty ? $"Data folder: {S.Paths.Root}" : $"Loaded {_vm.CountText} from {S.Paths.Root}");
        if (S.Settings.LastSelectedEntry is Guid last)
            _vm.Selected = _vm.Entries.FirstOrDefault(x => x.Id == last);
        _vm.Selected ??= _vm.View.Cast<EntryViewModel>().FirstOrDefault();

        if (S.Settings.WindowWidth is double w && S.Settings.WindowHeight is double h && w >= MinWidth && h >= MinHeight)
        { Width = w; Height = h; }
        if (S.Settings.WindowMaximized) WindowState = WindowState.Maximized;
        ApplyDebugPlacement();

        _sessionTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(400), DispatcherPriority.Background, (_, _) => UpdateSessionUi(), Dispatcher);
        S.SessionChanged += () => Dispatcher.BeginInvoke(UpdateSessionUi);

        PreviewKeyDown += OnPreviewKeyDown;
        Closing += (_, _) => { CloseOpenClocks("VN Library closed"); SaveWindowState(); };
        Loaded += (_, _) =>
        {
            if (_vm.Selected is not null) Library.ScrollIntoView(_vm.Selected);
            Library.Focus();
            UpdateHero();
            UpdateMainLayout();
        };
        SourceInitialized += (_, _) => { ApplyTransparency(); InitChrome(); };
        // "Played 5 min ago" labels stay current.
        _clock = new DispatcherTimer(TimeSpan.FromMinutes(1), DispatcherPriority.Background, (_, _) => { foreach (var e in _vm.Entries) e.RefreshTimes(); }, Dispatcher);
        _clock.Start();
        if (DryRunLaunch) Log.Info("VNLIBRARY_DEBUG_NO_LAUNCH is set: Play logs and records the launch without starting Steam or the game (no play time is counted).");
        _settingsSave = new DispatcherTimer(TimeSpan.FromMilliseconds(600), DispatcherPriority.Background, (_, _) => { _settingsSave!.Stop(); S.SaveSettings(); }, Dispatcher);
        _vm.PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(MainViewModel.Selected):
                    // A search or filter hid the selected edition: show the first one still on the shelf instead of a blank area.
                    if (_vm.Selected is null && !_vm.IsEmpty)
                        Dispatcher.BeginInvoke(() => { if (_vm.Selected is null) _vm.Selected = _vm.View.Cast<EntryViewModel>().FirstOrDefault(); }, DispatcherPriority.Background);
                    CloseOverlays();
                    _languagesExpanded = false;
                    WatchSelectedGallery();
                    UpdateHero();
                    UpdateHeroText();
                    _vm.Selected?.EnsureShotsLoaded();
                    _vm.Selected?.RefreshPersonal();
                    UpdateGallery(selectionChanged: true);
                    break;
                case nameof(MainViewModel.PosterWidth):
                    S.Settings.PosterWidth = _vm.PosterWidth;
                    _settingsSave.Stop(); _settingsSave.Start(); // saved shortly after the slider stops moving
                    UpdateMainLayout();
                    break;
                case nameof(MainViewModel.ShowContinueBanner):
                    S.Settings.ShowContinueBanner = _vm.ShowContinueBanner;
                    S.SaveSettings();
                    Log.Info($"Continue Playing banner {(_vm.ShowContinueBanner ? "shown" : "hidden")}");
                    break;
                case nameof(MainViewModel.ShowContinueStrip):
                    Dispatcher.BeginInvoke(UpdateMainLayout, DispatcherPriority.Loaded);
                    break;
            }
        };
        _vm.Selected?.EnsureShotsLoaded();
        WatchSelectedGallery();
        _vm.Selected?.RefreshPersonal();
        Loaded += (_, _) => UpdateGallery(selectionChanged: true);
        // Steam (or another tool) may have added screenshots while VN Library was in the background.
        Activated += (_, _) => _vm.Selected?.RefreshPersonal();
        InitCapture();
    }

    private readonly DispatcherTimer _settingsSave;

    // ---------- Screenshot gallery (VNDB / My screenshots) ----------

    private enum GalleryTab { Vndb, Mine }
    private GalleryTab _galleryTab = GalleryTab.Vndb;
    private bool _userPickedMine;
    private bool _syncingTabs;
    private EntryViewModel? _galleryWatched;

    private void WatchSelectedGallery()
    {
        if (_galleryWatched is not null) _galleryWatched.PropertyChanged -= OnSelectedGalleryChanged;
        _galleryWatched = _vm.Selected;
        if (_galleryWatched is not null) _galleryWatched.PropertyChanged += OnSelectedGalleryChanged;
    }

    private void OnSelectedGalleryChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(EntryViewModel.PersonalThumbs) or nameof(EntryViewModel.ShotThumbs) or nameof(EntryViewModel.HasScreenshots))
        {
            UpdateGallery(selectionChanged: false);
            UpdateHeroText();
        }
    }

    /// <summary>Show the selected edition's VNDB or personal screenshots; hidden when it has neither.</summary>
    private void UpdateGallery(bool selectionChanged)
    {
        var vm = _vm.Selected;
        bool any = vm is not null && (vm.HasScreenshots || vm.HasPersonal);
        ScreenshotsBlock.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        if (vm is null || !any) return;
        if (selectionChanged || (_galleryTab == GalleryTab.Vndb && !vm.HasScreenshots) || (_galleryTab == GalleryTab.Mine && !vm.HasPersonal && !_userPickedMine))
            _galleryTab = (_userPickedMine && vm.HasPersonal) || !vm.HasScreenshots ? GalleryTab.Mine : GalleryTab.Vndb;
        _syncingTabs = true;
        GalleryTabVndb.IsChecked = _galleryTab == GalleryTab.Vndb;
        GalleryTabMine.IsChecked = _galleryTab == GalleryTab.Mine;
        _syncingTabs = false;

        bool mine = _galleryTab == GalleryTab.Mine;
        var thumbs = mine ? vm.PersonalThumbs : vm.ShotThumbs;
        int count = mine ? vm.Personal.Count : vm.Gallery.Count;
        UpdateGalleryItems();
        ShotStrip.Visibility = thumbs.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        GalleryEmpty.Visibility = thumbs.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
        GalleryEmpty.Text = mine
            ? vm.Model.EffectiveCapture
                ? S.Settings.ScreenshotKey != 0
                    ? $"No screenshots yet. Press {CaptureHotkey.KeyName(S.Settings.ScreenshotKey)} in the game (or your controller's Take screenshot button: View by default) to save one here."
                    : "No screenshots yet. Assign a screenshot key in Settings or a controller button under Controller."
                : vm.IsSteam ? "No screenshots yet. Steam's screenshot key (F12 by default) saves them; they show here, labelled Steam."
                : "No screenshots yet. VN Library capture is off for this edition (Controller → Screenshots)."
            : "No suitable VNDB screenshots for this edition.";
        ShotsFolderButton.Visibility = mine ? Visibility.Visible : Visibility.Collapsed;
        ViewAllButton.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ViewAllText.Text = count > 1 ? $"View all ({count})" : "View all";
    }

    private object? _shotSourceKey;

    /// <summary>The first one or two thumbnails of the selected tab; clicking one opens the viewer at that picture.</summary>
    private void UpdateGalleryItems()
    {
        if (_vm.Selected is not { } vm) return;
        var thumbs = _galleryTab == GalleryTab.Mine ? vm.PersonalThumbs : vm.ShotThumbs;
        var key = (thumbs, _galleryTiles);
        if (Equals(_shotSourceKey, key)) return;
        _shotSourceKey = key;
        ShotStrip.ItemsSource = thumbs.Take(_galleryTiles).ToList();
    }

    private void GalleryTab_Checked(object sender, RoutedEventArgs e)
    {
        if (_syncingTabs) return;
        _galleryTab = ReferenceEquals(sender, GalleryTabMine) ? GalleryTab.Mine : GalleryTab.Vndb;
        _userPickedMine = _galleryTab == GalleryTab.Mine;
        UpdateGallery(selectionChanged: false);
    }

    private void ShotsFolder_Click(object sender, RoutedEventArgs e) { if (_vm.Selected is { } vm) OpenShotsFolder(vm); }

    /// <summary>
    /// The edition's VN Library capture folder (created on first use). A Steam edition without VN Library captures opens
    /// Steam's own screenshot folder instead (read-only use: VN Library never changes Steam's files).
    /// </summary>
    private void OpenShotsFolder(EntryViewModel vm)
    {
        var dir = S.Paths.ScreenshotsDir(vm.Id);
        bool hasOwn = Directory.Exists(dir) && Directory.EnumerateFiles(dir, "*.png").Any();
        if (!hasOwn && vm.SteamShotsFolder is { } steam && Directory.Exists(steam)) dir = steam;
        else Directory.CreateDirectory(dir);
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) { Log.Warn(ex.Message); _vm.SetStatus($"Couldn't open {dir}: {ex.Message}", error: true); }
    }

    // ---------- Favorites, reading status, filters ----------

    private void PosterMenu_Opened(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu menu) return;
        var vm = menu.DataContext as EntryViewModel ?? (menu.PlacementTarget as FrameworkElement)?.DataContext as EntryViewModel;
        if (vm is null) return;
        foreach (var item in menu.Items.OfType<MenuItem>())
        {
            if (item.Tag is "fav")
            {
                item.Header = vm.IsFavorite ? "Remove from favorites" : "Add to favorites";
                if (item.Icon is TextBlock star) { star.Text = vm.IsFavorite ? "\uE735" : "\uE734"; star.Foreground = vm.IsFavorite ? (Brush)FindResource("AccentBrush") : (Brush)FindResource("MutedBrush"); }
            }
            else if (item.Tag is string t && t.StartsWith("status:"))
            {
                var status = ParseStatus(t);
                bool current = vm.Status == status;
                item.Icon = current ? new TextBlock { Style = (Style)FindResource("Icon"), Text = "\uE73E", FontSize = 13, Foreground = (Brush)FindResource("AccentBrush") } : null;
                item.FontWeight = current ? FontWeights.SemiBold : FontWeights.Normal;
            }
        }
    }

    private static ReadingStatus? ParseStatus(string tag) =>
        Enum.TryParse<ReadingStatus>(tag["status:".Length..], out var s) ? s : null;

    private void MenuFavorite_Click(object sender, RoutedEventArgs e)
    {
        if (MenuTarget(sender) is not { } target || _vm.Entries.FirstOrDefault(x => x.Id == target.Id) is not { } vm) return;
        vm.Model.Favorite = !vm.Model.Favorite;
        vm.Refresh();
        _vm.OnEntryChanged();
        if (SaveLibrary()) _vm.SetStatus(vm.Model.Favorite ? $"Added \"{vm.Title}\" to favorites." : $"Removed \"{vm.Title}\" from favorites.");
    }

    private void MenuStatus_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string tag } || MenuTarget(sender) is not { } target || _vm.Entries.FirstOrDefault(x => x.Id == target.Id) is not { } vm) return;
        vm.Model.ReadingStatus = ParseStatus(tag);
        vm.Refresh();
        _vm.OnEntryChanged();
        if (SaveLibrary()) _vm.SetStatus($"\"{vm.Title}\": {ReadingStatusText.Name(vm.Model.ReadingStatus)}.");
    }

    private void MenuShotsFolder_Click(object sender, RoutedEventArgs e) { if (MenuTarget(sender) is { } vm) OpenShotsFolder(vm); }

    /// <summary>One menu for every shelf filter: favorites, then reading statuses (any of the ticked ones).</summary>
    private void FilterButton_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { Style = (Style)FindResource("VnContextMenu"), PlacementTarget = FilterButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        MenuItem Item(string header, bool on, Action toggle, string? auto = null)
        {
            var mi = new MenuItem { Header = header, Style = (Style)FindResource("VnMenuItem"), StaysOpenOnClick = true };
            void Paint(bool v)
            {
                mi.Icon = new TextBlock { Style = (Style)FindResource("Icon"), Text = v ? "\uE73E" : "", FontSize = 13, Foreground = (Brush)FindResource("AccentBrush") };
                mi.FontWeight = v ? FontWeights.SemiBold : FontWeights.Normal;
            }
            Paint(on);
            mi.Click += (_, _) => { toggle(); Paint(!on); on = !on; };
            System.Windows.Automation.AutomationProperties.SetName(mi, auto ?? header);
            return mi;
        }
        var f = _vm.Filter;
        menu.Items.Add(Item("Favorites only", f.FavoritesOnly, () => _vm.Filter = _vm.Filter with { FavoritesOnly = !_vm.Filter.FavoritesOnly }, "Filter: Favorites only"));
        menu.Items.Add(new MenuItem { Style = (Style)FindResource("VnMenuTitle"), Header = "Reading status", Tag = "Shows editions with any ticked status" });
        foreach (ReadingStatus? st in new ReadingStatus?[] { ReadingStatus.NotStarted, ReadingStatus.Reading, ReadingStatus.OnHold, ReadingStatus.Completed, null })
        {
            var status = st;
            bool on = f.Statuses?.Contains(status) == true;
            menu.Items.Add(Item(ReadingStatusText.Name(status), on, () =>
            {
                var set = new HashSet<ReadingStatus?>(_vm.Filter.Statuses ?? new HashSet<ReadingStatus?>());
                if (!set.Remove(status)) set.Add(status);
                _vm.Filter = _vm.Filter with { Statuses = set.Count == 0 ? null : set };
            }, $"Filter: {ReadingStatusText.Name(status)}"));
        }
        menu.Items.Add(new Separator());
        var clear = new MenuItem { Header = "Clear filters", Style = (Style)FindResource("VnMenuItem") };
        clear.Icon = new TextBlock { Style = (Style)FindResource("Icon"), Text = "\uE711", FontSize = 12 };
        clear.Click += (_, _) => ClearFilter_Click(clear, new RoutedEventArgs());
        System.Windows.Automation.AutomationProperties.SetName(clear, "Filter: Clear filters");
        menu.Items.Add(clear);
        menu.Closed += (_, _) => Log.Info($"Shelf filter: {_vm.Filter.Describe()}");
        menu.IsOpen = true;
    }

    private void ClearFilter_Click(object sender, RoutedEventArgs e)
    {
        _vm.Filter = LibraryFilter.None;
        Log.Info("Shelf filter cleared");
    }
    private readonly DispatcherTimer _clock;

    /// <summary>Verification hook (like VNLIBRARY_DEBUG_ART_DELAY_MS): Play records a successful launch without starting anything.</summary>
    private static readonly bool DryRunLaunch = Environment.GetEnvironmentVariable("VNLIBRARY_DEBUG_NO_LAUNCH") == "1";

    /// <summary>
    /// Verification hook: VNLIBRARY_DEBUG_WINDOW="left,top,width,height" opens the window at that position (e.g. on a
    /// secondary monitor) without activating it, so UI checks don't take focus from other windows.
    /// </summary>
    private void ApplyDebugPlacement()
    {
        var spec = Environment.GetEnvironmentVariable("VNLIBRARY_DEBUG_WINDOW");
        if (string.IsNullOrWhiteSpace(spec)) return;
        var p = spec.Split(',').Select(x => double.TryParse(x, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : double.NaN).ToArray();
        if (p.Length != 4 || p.Any(double.IsNaN)) return;
        WindowState = WindowState.Normal;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = p[0]; Top = p[1]; Width = Math.Max(MinWidth, p[2]); Height = Math.Max(MinHeight, p[3]);
        ShowActivated = false;
        Log.Info($"Debug window placement {Left},{Top} {Width}x{Height} (not activated)");
    }

    // ---------- Layout ----------

    private double? _heroAspect;
    private (double, double, double, double, bool, bool) _lastLayout;
    private bool _heroCropped;

    private void ContentGrid_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateMainLayout();

    /// <summary>
    /// Splits the window between the featured artwork and the shelf (see <see cref="MainLayout"/>), then fits the text
    /// columns: the title steps down in size only when needed, and the description loses lines before anything shrinks.
    /// </summary>
    private void UpdateMainLayout()
    {
        double width = ContentGrid.ActualWidth, height = ContentGrid.ActualHeight;
        if (width <= 0 || height <= 0) return;
        double strip = _vm.WantsContinueStrip ? ContinueStrip.Height + ContinueStrip.Margin.Top : 0;
        double status = 24, shelfMargins = ShelfArea.Margin.Top;
        // v1.7: the artwork column crops wide art by height, so the area no longer takes the banner's shape.
        var r = MainLayout.ComputeWithBanner(width, height - status - shelfMargins, null, _vm.PosterWidth, strip);
        _vm.ContinueStripFits = r.BannerFits;
        var sig = (Math.Round(width), Math.Round(height), r.HeroHeight, r.PosterWidth, r.BannerFits, _vm.WantsContinueStrip);
        if (sig != _lastLayout) { _lastLayout = sig; Log.Info($"Layout {sig.Item1}x{sig.Item2}: hero {r.HeroHeight}{(r.HeroCropped ? " (cropped)" : "")}, posters {r.PosterWidth}, banner {(_vm.WantsContinueStrip ? (r.BannerFits ? "shown" : "hidden: too short") : "off")}"); }
        _heroCropped = r.HeroCropped;
        if (Math.Abs(HeroRow.Height.Value - r.HeroHeight) > 0.5) HeroRow.Height = new GridLength(r.HeroHeight);
        _vm.ShelfPosterWidth = r.PosterWidth;

        // v1.7: two real columns. Artwork + title/Play/Controller ~60 %, details ~40 % on their own opaque surface.
        double detailsW = Math.Round(Math.Clamp(width * 0.40, 380, 760));
        double artW = width - detailsW;
        double leftW = Math.Round(Math.Clamp(artW * 0.42, 360, 500));
        HeroArtHost.Width = artW;
        DetailsSurface.Width = detailsW;
        HeroLeftColumn.Width = new GridLength(leftW + HeroLeft.Margin.Left);
        HeroRightColumn.Width = new GridLength(detailsW);
        double middle = artW - leftW - HeroLeft.Margin.Left;
        ArtworkButton.Visibility = middle > 140 ? Visibility.Visible : Visibility.Collapsed;
        // The subject point goes to the middle of the open part of the artwork column, with room before the divider.
        double titleEnd = HeroLeft.Margin.Left + leftW;
        double target = Math.Clamp((titleEnd + artW) / 2 / artW, 0.5, 0.85);
        HeroA.ContentCenterX = HeroB.ContentCenterX = target * artW;
        BannerTargetFraction = target;
        UpdateHeroShades(artW, titleEnd);
        UpdateHeroText();
    }

    /// <summary>Where (0..1 of the artwork column) the banner's subject point is placed; the Edit preview uses the same value.</summary>
    public double BannerTargetFraction { get; private set; } = 0.72;

    /// <summary>The title shade covers the title column only (the details column never darkens the art).</summary>
    private void UpdateHeroShades(double artW, double titleEnd)
    {
        if (artW <= 0) return;
        double e = Math.Clamp((titleEnd + 10) / artW, 0.3, 0.75);
        if (FindResource("HeroLeftShade") is LinearGradientBrush l && !l.IsFrozen && l.GradientStops.Count == 4)
        { l.GradientStops[1].Offset = e * 0.40; l.GradientStops[2].Offset = e * 0.70; l.GradientStops[3].Offset = e; }
    }

    private const double DescLineHeight = 24;
    /// <summary>Screenshot tile slot shape (width / height). Every tile has this slot; the picture keeps its own shape inside.</summary>
    private const double TileAspect = 1.6;
    private const double TileGap = 12;
    /// <summary>Below this width two thumbnails stop being useful; one larger preview with View all (N) is shown instead.</summary>
    private const double MinTwoTileWidth = 210;
    private const double LangLineHeight = 26;

    /// <summary>Fit the left and right hero columns into the current hero height.</summary>
    private void UpdateHeroText()
    {
        var vm = _vm.Selected;
        double heroH = HeroRow.Height.Value, avail = heroH - 18;
        if (vm is null || avail <= 0) return;
        // Short window: the work languages share the Read more · VNDB line (their label moves to the tooltip).
        _langCompact = avail < 280;
        double innerW = HeroRightColumn.Width.Value - HeroRight.Margin.Left - HeroRight.Margin.Right;
        LanguagesBlock.Width = _langCompact ? double.NaN : innerW;
        LanguagesBlock.Margin = _langCompact ? new Thickness(14, 6, 0, 0) : new Thickness(0, 6, 0, 0);
        LanguagesBlock.ToolTip = _langCompact ? vm.WorkLanguagesPrefix.TrimEnd(':') : null;
        ReadMoreText.FontSize = VndbText.FontSize = LanguagesBlock.FontSize = _langCompact ? 14 : 15.5;
        BuildLanguages(vm);

        // Left: the largest title size whose wrapped height leaves room for the actions and the play-time line.
        double leftW = HeroLeftColumn.Width.Value - HeroLeft.Margin.Left;
        double fixedLeft = (vm.HasEditionSubtitle ? 40 : 0) + 24 + 50 + (vm.HasPlayLine ? 38 : 0) + (vm.IsRunning ? 30 : 0);
        double chosen = 34;
        foreach (var size in new double[] { 62, 56, 50, 45, 40, 36, 34 })
        {
            int lines = TitleLines(vm.Title, size, leftW);
            int maxLines = size >= 50 ? 2 : 3;
            if (lines <= maxLines && lines * size * 0.97 + fixedLeft <= avail) { chosen = size; break; }
        }
        HeroTitle.FontSize = chosen;
        HeroTitle.LineHeight = Math.Round(chosen * 0.97);
        HeroTitle.MaxHeight = Math.Round(chosen * 0.97) * 3 + 4;

        // Right: the excerpt gets shorter first, then the About heading goes, then the thumbnails get smaller; when two
        // thumbnails would be too small, one larger preview is shown with View all (N).
        double rightW = HeroRightColumn.Width.Value - HeroRight.Margin.Left - HeroRight.Margin.Right;
        bool gallery = vm.HasScreenshots || vm.HasPersonal;
        double fullTextH = vm.HasDescription ? MeasureText(vm.Description, rightW) : 0;
        // The Read more · VNDB line and the work languages share a wrap panel: measure what it really needs.
        ReadMoreButton.Visibility = vm.HasDescription && fullTextH > DescLineHeight * 2 + 1 ? Visibility.Visible : Visibility.Collapsed;
        LinksLangRow.Measure(new Size(rightW, double.PositiveInfinity));
        double linksH = Math.Max(32, LinksLangRow.DesiredSize.Height);
        double langH = (vm.HasEditionLanguages ? 8 + 24 : 0) + (vm.HasLanguageNote ? 24 : 0);
        AboutHeading.FontSize = avail < 280 ? 21 : 27;
        double aboutH = avail < 280 ? 30 : 40;
        double TextH(int lines, bool about) => (about ? aboutH : 0)
                       + (vm.HasDescription ? Math.Min(lines * DescLineHeight, fullTextH) + 4 : 28)
                       + linksH + langH;
        // Short hero (minimum window): a tighter gallery header leaves more room for the preview.
        bool compactGallery = avail < 280;
        GalleryHeader.Height = compactGallery ? 30 : 36;
        ScreenshotsBlock.Margin = new Thickness(0, compactGallery ? 6 : 12, 0, 0);
        double galleryChrome = (compactGallery ? 6 + 30 : 12 + 36) + 6;
        double twoFull = (rightW - TileGap) / 2;

        (int Lines, bool About, int Tiles, double TileW) pick = (1, false, 1, 80);
        bool found = false;
        // v1.7: the About heading always stays; the excerpt gets shorter instead (compact heading in short windows).
        var ladder = new (int Lines, bool About)[] { (4, true), (3, true), (2, true) };
        // 1) Two full-width thumbnails; 2) two smaller ones (never below MinTwoTileWidth); 3) one larger preview.
        foreach (double scale in new[] { 1.0, 0.85 })
        {
            foreach (var (lines, about) in ladder)
            {
                double tileW = twoFull * scale;
                double h = TextH(lines, about) + (gallery ? galleryChrome + tileW / TileAspect : 0);
                if (h <= avail && (!gallery || tileW >= MinTwoTileWidth)) { pick = (lines, about, 2, tileW); found = true; break; }
            }
            if (found) break;
        }
        if (!found && gallery)
        {
            foreach (var (lines, about) in ladder.Append((1, true)))
            {
                double room = avail - TextH(lines, about) - galleryChrome;
                double tileW = Math.Min(rightW, room * TileAspect);
                if (tileW >= Math.Min(MinTwoTileWidth, twoFull) || (lines == 1 && tileW > 80)) { pick = (lines, about, 1, Math.Max(80, tileW)); found = true; break; }
            }
        }
        if (!found)
        {
            if (gallery)
            {
                // Very short: one-line excerpt and the largest preview that still fits (never below 80 px wide).
                double room = avail - TextH(1, true) - galleryChrome;
                pick = (1, true, 1, Math.Clamp(room * TileAspect, 80, rightW));
            }
            else
                foreach (var (lines, about) in ladder.Append((1, true)))
                    if (TextH(lines, about) <= avail || lines == 1) { pick = (lines, about, 2, 80); break; }
        }

        AboutHeading.Visibility = pick.About ? Visibility.Visible : Visibility.Collapsed;
        DescriptionText.MaxHeight = pick.Lines * DescLineHeight;
        ReadMoreButton.Visibility = vm.HasDescription && fullTextH > pick.Lines * DescLineHeight + 1 ? Visibility.Visible : Visibility.Collapsed;
        // Tiles: each slot is TileW wide; the gap trails every tile, hence the negative right margin.
        _galleryTiles = pick.Tiles;
        ShotStrip.Tag = pick.Tiles;
        ShotStrip.Width = Math.Round(pick.TileW * pick.Tiles + TileGap * pick.Tiles);
        ShotStrip.Margin = new Thickness(0, 6, -TileGap, 0);
        GalleryEmpty.MaxWidth = rightW;
        // Narrow column: the tabs carry the meaning, the serif heading steps aside so View all (N) is never clipped.
        ScreenshotsHeading.Visibility = rightW >= 500 ? Visibility.Visible : Visibility.Collapsed;
        UpdateGalleryItems();
    }

    /// <summary>1 or 2 thumbnails beside the description (see <see cref="UpdateHeroText"/>).</summary>
    private int _galleryTiles = 2;
    private string? _languagesKey;
    private bool _langCompact;
    private bool _languagesExpanded;

    /// <summary>
    /// The work's languages: English and Russian first (else the first available), then a "+N" button that reveals the
    /// rest inline. The button is a real, focusable button (Enter/Space toggles it) with an expanded/collapsed name.
    /// The installed edition's languages, when known, get their own line so the two are never confused.
    /// </summary>
    private void BuildLanguages(EntryViewModel vm)
    {
        var lead = vm.WorkLanguagesLead; var rest = vm.WorkLanguagesRest; var edition = vm.EditionLanguages;
        string key = $"{vm.Id}|{_langCompact}|{vm.WorkLanguagesPrefix}|{string.Join(",", lead)}|{string.Join(",", rest)}|{string.Join(",", edition)}|{_languagesExpanded}";
        if (key == _languagesKey) return;
        bool hadFocus = LanguagesBlock.IsKeyboardFocusWithin;
        _languagesKey = key;
        var muted = (Brush)FindResource("T_B3EADFD9");

        EditionLanguagesBlock.Inlines.Clear();
        if (edition.Count > 0)
        {
            EditionLanguagesBlock.Inlines.Add(new System.Windows.Documents.Run("Installed edition:  ") { Foreground = muted, FontSize = 14 });
            EditionLanguagesBlock.Inlines.Add(new System.Windows.Documents.Run(string.Join("  ·  ", edition)) { FontWeight = FontWeights.SemiBold });
        }

        LanguagesBlock.Inlines.Clear();
        if (lead.Count == 0 && rest.Count == 0) return;
        if (!_langCompact) LanguagesBlock.Inlines.Add(new System.Windows.Documents.Run(vm.WorkLanguagesPrefix + "  ") { Foreground = muted, FontSize = 14 });
        var shown = _languagesExpanded ? lead.Concat(rest) : lead;
        LanguagesBlock.Inlines.Add(new System.Windows.Documents.Run(string.Join("  ·  ", shown)));
        if (rest.Count > 0)
        {
            var more = new Button
            {
                Style = (Style)FindResource("LangMoreButton"),
                Content = _languagesExpanded ? "Show fewer" : $"+{rest.Count}",
                Margin = new Thickness(10, 0, 0, 0),
                ToolTip = _languagesExpanded ? "Show only the first languages" : string.Join(", ", rest),
            };
            System.Windows.Automation.AutomationProperties.SetName(more, _languagesExpanded
                ? "Show fewer languages" : $"Show {rest.Count} more {(rest.Count == 1 ? "language" : "languages")}: {string.Join(", ", rest)}");
            more.Click += (_, _) =>
            {
                _languagesExpanded = !_languagesExpanded;
                Log.Info($"Languages {(_languagesExpanded ? "expanded" : "collapsed")} for '{vm}'");
                _languagesKey = null;
                UpdateHeroText();
            };
            LanguagesBlock.Inlines.Add(new System.Windows.Documents.InlineUIContainer(more) { BaselineAlignment = BaselineAlignment.Center });
            if (hadFocus) Dispatcher.BeginInvoke(() => more.Focus(), DispatcherPriority.Input);
        }
        LanguagesBlock.Measure(new Size(HeroRightColumn.Width.Value - HeroRight.Margin.Left - HeroRight.Margin.Right, double.PositiveInfinity));
    }

    private int TitleLines(string text, double size, double width)
    {
        var ft = MakeText(text, HeroTitle.FontFamily, FontStyles.Italic, FontWeights.SemiBold, size, width);
        ft.LineHeight = size * 0.97;
        return Math.Max(1, (int)Math.Round(ft.Height / (size * 0.97)));
    }

    private double MeasureText(string text, double width)
    {
        var ft = MakeText(text, DescriptionText.FontFamily, FontStyles.Normal, FontWeights.Normal, DescriptionText.FontSize, width);
        ft.LineHeight = DescLineHeight;
        return ft.Height;
    }

    private double MeasureLine(string text, double width)
    {
        var ft = MakeText(text, DescriptionText.FontFamily, FontStyles.Normal, FontWeights.Normal, 15, width);
        ft.LineHeight = 22;
        return ft.Height;
    }

    private FormattedText MakeText(string text, FontFamily family, FontStyle style, FontWeight weight, double size, double width) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(family, style, weight, FontStretches.Normal), size, Brushes.White,
            VisualTreeHelper.GetDpi(this).PixelsPerDip) { MaxTextWidth = Math.Max(10, width), Trimming = TextTrimming.None };

    /// <summary>Size of the featured artwork area, so the Edit window's crop previews match what the library shows.</summary>
    public Size HeroViewport => HeroArtHost.ActualWidth > 0 ? new Size(HeroArtHost.ActualWidth, HeroArtHost.ActualHeight) : new Size(2, 1);
    /// <summary>Kept for the Edit window: the background is now shown in the featured artwork area.</summary>
    public Size BackgroundViewport => HeroViewport;

    // ---------- Visual effects (optional) ----------

    /// <summary>Re-apply background and transparency settings (called after Settings changes).</summary>
    public void ApplyVisualSettings()
    {
        ApplyTransparency();
        if (!FollowArtwork) ThemeService.Apply(ThemePalette.Warm);
        _heroKey = null;
        UpdateHero();
    }

    private bool FollowArtwork => S.Settings.Theme == AppThemeMode.FollowArtwork;

    /// <summary>Palettes extracted per artwork file (the work is done once per picture, off the UI thread).</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, ThemePalette> PaletteCache = new(StringComparer.OrdinalIgnoreCase);

    private static ThemePalette ThemeFor(string? path)
    {
        if (path is null) return ThemePalette.Neutral;
        return PaletteCache.GetOrAdd(path, p =>
        {
            var sw = Stopwatch.StartNew();
            var pal = ThemePalette.Neutral;
            try
            {
                if (Art.Load(p, 64) is { } small)
                {
                    var bgra = new FormatConvertedBitmap(small, PixelFormats.Bgra32, null, 0);
                    int w = bgra.PixelWidth, h = bgra.PixelHeight;
                    var px = new byte[w * h * 4];
                    bgra.CopyPixels(px, w * 4, 0);
                    pal = ThemeColors.Extract(px, w, h);
                }
            }
            catch (Exception ex) { Log.Warn($"Palette extraction failed for {Path.GetFileName(p)}: {ex.Message}"); }
            Log.Info($"Theme palette for {Path.GetFileName(p)}: {pal.Name} accent {pal.AccentHue:0}°/{pal.AccentSaturation:0.00}, base {pal.BaseHue:0}°×{pal.BaseSaturationScale:0.00}, lift {pal.SurfaceLift:0.00} ({sw.ElapsedMilliseconds} ms)");
            return pal;
        });
    }

    private (bool Transparent, bool Blur)? _backdropState;
    private static readonly System.Windows.Media.Effects.DropShadowEffect TextHalo = CreateHalo();

    private static System.Windows.Media.Effects.DropShadowEffect CreateHalo()
    {
        var e = new System.Windows.Media.Effects.DropShadowEffect { Color = Colors.Black, ShadowDepth = 0, BlurRadius = 7, Opacity = 0.85, RenderingBias = System.Windows.Media.Effects.RenderingBias.Performance };
        e.Freeze();
        return e;
    }
    public BackdropMode BackdropMode { get; private set; } = BackdropMode.Solid;

    /// <summary>
    /// Window transparency: the backdrop, the artwork and the bars become translucent so the desktop shows through;
    /// text, controls and covers stay opaque. Cheap to call repeatedly (live preview while dragging the slider).
    /// </summary>
    public void ApplyTransparency()
    {
        int percent = S.Settings.EffectiveTransparency;
        var state = (percent > 0, S.Settings.AcrylicEnabled);
        if (_backdropState != state)
        {
            _backdropState = state;
            BackdropMode = Backdrop.Apply(this, state.Item1, state.Item2);
            Log.Info($"Window transparency {percent}%: {BackdropMode}{(state.Item1 && BackdropMode == BackdropMode.Solid ? $" (solid fallback: {Backdrop.Unavailable ?? "DWM refused"})" : "")}");
        }
        double t = BackdropMode == BackdropMode.Solid ? 0 : percent / 100.0;
        BackdropHost.Opacity = 1 - t;
        HeroArtHost.Opacity = 1 - t * 0.6;
        // The bar takes the theme's base colour (BgBrush follows the theme) at the transparency's opacity.
        TopBarFill.Opacity = 0.95 * (1 - t * 0.6);
        // Text drawn straight on the backdrop gets a soft dark halo while the window is see-through.
        Resources["TextHalo"] = t > 0 ? TextHalo : null;
    }

    // ---------- Featured artwork ----------

    private int _heroVersion;
    private string? _heroKey;
    private bool _heroFrontIsA = true;
    private readonly Dictionary<string, BitmapSource> _bgCache = new();
    private readonly LinkedList<string> _bgOrder = new();

    /// <summary>
    /// Pick and fade in the selected edition's artwork (<see cref="HeroArt.Pick"/>): custom background, wide banner, an
    /// eligible VNDB screenshot (downloaded once into the screenshot cache), the cover at its own shape, or the neutral
    /// gradient. Decoding runs off the UI thread and a newer selection always wins, so rapid clicking never shows stale art.
    /// </summary>
    private void UpdateHero()
    {
        int v = ++_heroVersion;
        var entry = _vm.Selected?.Model;
        if (entry is null)
        {
            if (FollowArtwork) ThemeService.Apply(ThemePalette.Neutral);
            ShowHero(ThemedNeutral(), null, null);
            return;
        }
        string? background = S.Paths.ResolveArt(entry.BackgroundFile), banner = S.Paths.ResolveArt(entry.BannerFile), cover = S.Paths.ResolveArt(entry.EffectiveCoverFile);
        var bgFraming = entry.BackgroundFraming;
        var bannerFraming = entry.BannerFraming;
        var shots = entry.Vndb?.Screenshots?.ToList();
        var dpi = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        int decodeWidth = (int)Math.Clamp(Math.Max(ActualWidth, 1280) * dpi, 1280, 3840);
        bool glow = S.Settings.BackgroundEnabled;
        bool follow = FollowArtwork;
        string title = entry.Title;
        Task.Run(() =>
        {
            if (Art.DebugDelayMs > 0) Thread.Sleep(Art.DebugDelayMs);
            if (v != Volatile.Read(ref _heroVersion)) return null;
            static ImageSize? Size(string? p) => Art.PixelSize(p) is { } s ? new ImageSize(s.Width, s.Height) : null;
            var choice = HeroArt.Pick(background, Size(background), bgFraming, banner, Size(banner), bannerFraming, shots, cover, Size(cover));
            string? path = choice.Path;
            if (choice.Kind == HeroArtKind.Screenshot)
            {
                path = S.Screenshots.GetAsync(choice.ScreenshotUrl!).GetAwaiter().GetResult();
                if (path is null) // offline: fall back to the next choice
                {
                    choice = HeroArt.Pick(background, Size(background), bgFraming, banner, Size(banner), bannerFraming, null, cover, Size(cover));
                    path = choice.Path;
                }
            }
            if (v != Volatile.Read(ref _heroVersion)) return null;
            BitmapSource? bmp = path is null ? null : LoadCached(path, choice.Display == HeroDisplay.Portrait ? 1000 : decodeWidth);
            var (left, mid, right) = Palette(path);
            // The soft shelf glow is for wide art only: a portrait cover is never repeated as a blurred wallpaper.
            BitmapSource? soft = glow && path is not null && choice.Display == HeroDisplay.Wide ? LoadCached(path, 0) : null;
            var theme = follow ? ThemeFor(bmp is null ? null : path) : null;
            double? subject = choice.Display == HeroDisplay.Wide ? SubjectFor(path) : null;
            return new HeroLoad(choice with { Path = path }, bmp, left, mid, right, soft, theme, subject);
        }).ContinueWith(t =>
        {
            if (t.IsFaulted) { Log.Warn($"Artwork for '{title}' failed: {t.Exception?.GetBaseException().Message}"); return; }
            if (t.Result is not { } r || v != _heroVersion) return; // a newer selection is already loading: never apply its palette late
            var c = r.Choice;
            if (r.Theme is { } theme && FollowArtwork)
            {
                try { ThemeService.Apply(theme); } catch (Exception ex) { Log.Error("Applying the artwork theme failed", ex); }
            }
            var visual = r.Image is null
                ? ThemedNeutral()
                : new HeroVisual(c.Display, r.Image, c.Framing, r.Left, r.Mid, r.Right, $"{c.Path}|{c.Display}", r.Subject);
            Log.Info($"Artwork for '{title}': {c.Kind} {(c.Path is null ? "" : Path.GetFileName(c.Path))} ({c.Size.Width}x{c.Size.Height}, {c.Display}{(c.Framing?.Fit == ArtFit.Fit ? ", Fit" : "")})");
            ShowHero(visual, c.Aspect, r.Soft);
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private sealed record HeroLoad(HeroArtChoice Choice, BitmapSource? Image, Color Left, Color Mid, Color Right, BitmapSource? Soft, ThemePalette? Theme, double? Subject);

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, double?> SubjectCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Automatic subject position of a wide picture (0..1 of its width), used while its focus point is still centred.
    /// Computed once per file from a small decode; the Edit preview uses the same value.
    /// </summary>
    public static double? SubjectFor(string? path)
    {
        if (path is null) return null;
        return SubjectCache.GetOrAdd(path, p =>
        {
            try
            {
                if (Art.Load(p, 192) is not { } small) return null;
                var bgra = new FormatConvertedBitmap(small, PixelFormats.Bgra32, null, 0);
                int w = bgra.PixelWidth, h = bgra.PixelHeight;
                var px = new byte[w * h * 4];
                bgra.CopyPixels(px, w * 4, 0);
                var x = ArtSubject.EstimateX(px, w, h);
                Log.Info($"Artwork subject for {Path.GetFileName(p)}: {(x is double v ? $"{v:0.00} of the width" : "unclear (centre)")}");
                return x;
            }
            catch (Exception ex) { Log.Warn($"Subject estimate failed for {Path.GetFileName(p)}: {ex.Message}"); return null; }
        });
    }

    /// <summary>The no-artwork gradient in the current theme (warm-dark, or neutral grey when following artwork).</summary>
    private static HeroVisual ThemedNeutral()
    {
        var n = HeroVisual.Neutral;
        var p = ThemeService.Current;
        return n with { Left = ThemeService.Map(n.Left), Mid = ThemeService.Map(n.Mid), Right = ThemeService.Map(n.Right), Key = $"neutral|{p.Name}|{p.AccentHue:0}|{p.BaseHue:0}" };
    }

    /// <summary>Gradient colours from the artwork itself (neutral when there is none).</summary>
    private static (Color Left, Color Mid, Color Right) Palette(string? path)
    {
        var n = HeroVisual.Neutral;
        if (path is null || Art.Load(path, 48) is not { } small) return (n.Left, n.Mid, n.Right);
        try
        {
            var bgra = new FormatConvertedBitmap(small, PixelFormats.Bgra32, null, 0);
            int w = bgra.PixelWidth, h = bgra.PixelHeight;
            var px = new byte[w * h * 4];
            bgra.CopyPixels(px, w * 4, 0);
            var (l, m, r) = ArtPalette.Sample(px, w, h);
            static Color C(ArtPalette.Rgb x) => Color.FromRgb(x.R, x.G, x.B);
            return (C(l), C(m), C(r));
        }
        catch { return (n.Left, n.Mid, n.Right); }
    }

    /// <summary>Decoded artwork, most recent first. Width 0 = the small pre-blurred version used for the shelf glow.</summary>
    private BitmapSource? LoadCached(string path, int width)
    {
        string key = $"{path}|{width}";
        lock (_bgCache)
            if (_bgCache.TryGetValue(key, out var hit)) { _bgOrder.Remove(key); _bgOrder.AddFirst(key); return hit; }
        var bmp = width == 0 ? Art.LoadSoft(path) : Art.Load(path, width);
        if (bmp is null) return null;
        lock (_bgCache)
        {
            _bgCache[key] = bmp; _bgOrder.AddFirst(key);
            while (_bgOrder.Count > 8) { _bgCache.Remove(_bgOrder.Last!.Value); _bgOrder.RemoveLast(); }
        }
        return bmp;
    }

    private void ShowHero(HeroVisual visual, double? aspect, BitmapSource? soft)
    {
        bool aspectChanged = !Nullable.Equals(_heroAspect, aspect);
        _heroAspect = aspect;
        if (aspectChanged) UpdateMainLayout();
        ShowGlow(soft);

        var front = _heroFrontIsA ? HeroA : HeroB;
        var back = _heroFrontIsA ? HeroB : HeroA;
        if (visual.Key == _heroKey) { front.Visual = visual; return; } // same picture: just reframe
        _heroKey = visual.Key;
        var fade = new Duration(TimeSpan.FromMilliseconds(360));
        var ease = new QuadraticEase { EasingMode = EasingMode.EaseInOut };
        back.Visual = visual;
        back.BeginAnimation(OpacityProperty, new DoubleAnimation(1, fade) { EasingFunction = ease });
        front.BeginAnimation(OpacityProperty, new DoubleAnimation(0, fade) { EasingFunction = ease });
        _heroFrontIsA = !_heroFrontIsA;
    }

    private bool _glowFrontIsA;
    private BitmapSource? _glowShown;

    /// <summary>Soft, pre-blurred glow of the artwork behind the shelf (Settings → background). Fades between editions.</summary>
    private void ShowGlow(BitmapSource? soft)
    {
        if (ReferenceEquals(soft, _glowShown)) return;
        _glowShown = soft;
        var front = _glowFrontIsA ? BgA : BgB;
        var back = _glowFrontIsA ? BgB : BgA;
        var fade = new Duration(TimeSpan.FromMilliseconds(380));
        if (soft is null)
        {
            front.BeginAnimation(OpacityProperty, new DoubleAnimation(0, fade));
            back.BeginAnimation(OpacityProperty, new DoubleAnimation(0, fade));
        }
        else
        {
            back.Source = soft;
            back.BeginAnimation(OpacityProperty, new DoubleAnimation(0.55, fade));
            front.BeginAnimation(OpacityProperty, new DoubleAnimation(0, fade));
            _glowFrontIsA = !_glowFrontIsA;
        }
        BgShade.BeginAnimation(OpacityProperty, new DoubleAnimation(soft is null ? 0 : 1, fade));
    }

    // ---------- Description and screenshot overlays ----------

    private void ReadMore_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Selected is null) return;
        DescriptionScroll.ScrollToTop();
        DescriptionOverlay.Visibility = Visibility.Visible;
        DescriptionCloseButton.Focus();
        Log.Info($"Read more: '{_vm.Selected}'");
    }

    /// <summary>One picture in the viewer: a VNDB screenshot (via the screenshot cache) or a personal file.</summary>
    private sealed record ViewerItem(VndbImage? Vndb, PersonalShot? Personal);
    private List<ViewerItem> _viewerItems = new();
    private int _viewerIndex, _viewerVersion;
    private IInputElement? _focusBeforeOverlay;

    private void Shot_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ViewModels.ShotItem item }) OpenViewer(item.Index, item.IsPersonal);
    }

    private void ViewAll_Click(object sender, RoutedEventArgs e) => OpenViewer(0, _galleryTab == GalleryTab.Mine);

    /// <summary>Open the large viewer at one picture of the selected edition's VNDB or personal screenshots.</summary>
    public void OpenViewer(int index, bool personal = false)
    {
        if (_vm.Selected is not { } sel) return;
        var items = personal
            ? sel.Personal.Select(p => new ViewerItem(null, p)).ToList()
            : sel.Gallery.Select(g => new ViewerItem(g, null)).ToList();
        if (items.Count == 0) return;
        _focusBeforeOverlay = Keyboard.FocusedElement;
        _viewerItems = items;
        _viewerIndex = Math.Clamp(index, 0, items.Count - 1);
        ViewerOverlay.Visibility = Visibility.Visible;
        ViewerClose.Focus();
        ShowViewerImage();
        Log.Info($"Viewer: {(personal ? "my screenshots" : "VNDB")} {_viewerIndex + 1}/{items.Count} for '{sel}'");
    }

    private void ShowViewerImage()
    {
        int v = ++_viewerVersion;
        var item = _viewerItems[_viewerIndex];
        ViewerPrev.IsEnabled = _viewerIndex > 0;
        ViewerNext.IsEnabled = _viewerIndex < _viewerItems.Count - 1;
        ViewerLoading.Visibility = Visibility.Visible;
        ViewerLoading.Text = "Loading…";
        var dpi = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        int decode = (int)Math.Clamp(ActualWidth * dpi, 960, 3840);
        string counter = $"{_viewerIndex + 1} / {_viewerItems.Count}";
        if (item.Vndb is { } shot)
        {
            ViewerCaption.Text = $"{counter}   ·   {shot.Width}×{shot.Height}   ·   from VNDB";
            // The cached thumbnail shows at once; the full image replaces it when ready.
            var thumbPath = shot.Thumbnail is { } tu ? S.Screenshots.TryGet(tu) : null;
            ViewerImage.Source = thumbPath is null ? null : Art.Load(thumbPath, 480);
        }
        else
        {
            var p = item.Personal!;
            ViewerCaption.Text = $"{counter}   ·   {(p.FromSteam ? "Steam screenshot" : "VN Library capture")}   ·   {p.TakenUtc.ToLocalTime():g}";
            ViewerImage.Source = null;
        }
        Task.Run(async () =>
        {
            if (item.Vndb is { } sh)
            {
                var path = await S.Screenshots.GetAsync(sh.Url);
                return path is null ? null : Art.Load(path, Math.Min(decode, sh.Width));
            }
            var full = Art.Load(item.Personal!.Path, 0); // native size: the capture's own resolution
            return full is { PixelWidth: > 0 } && full.PixelWidth > decode ? Art.Load(item.Personal.Path, decode) : full;
        }).ContinueWith(t =>
        {
            if (v != _viewerVersion || ViewerOverlay.Visibility != Visibility.Visible) return;
            if (t.IsFaulted || t.Result is null)
            {
                ViewerLoading.Text = item.Vndb is null ? "Couldn't open this screenshot file." : "Couldn't load this screenshot. You may be offline.";
                return;
            }
            ViewerImage.Source = t.Result;
            ViewerLoading.Visibility = Visibility.Collapsed;
            if (item.Personal is { } pp)
            {
                var (w, h) = Art.PixelSize(pp.Path) ?? (t.Result.PixelWidth, t.Result.PixelHeight);
                ViewerCaption.Text = $"{counter}   ·   {w}×{h}   ·   {(pp.FromSteam ? "Steam screenshot" : "VN Library capture")}   ·   {pp.TakenUtc.ToLocalTime():g}";
            }
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private void ViewerPrev_Click(object sender, RoutedEventArgs e) => StepViewer(-1);
    private void ViewerNext_Click(object sender, RoutedEventArgs e) => StepViewer(+1);

    private void StepViewer(int delta)
    {
        int next = Math.Clamp(_viewerIndex + delta, 0, _viewerItems.Count - 1);
        if (next == _viewerIndex) return;
        _viewerIndex = next;
        ShowViewerImage();
    }

    private void CloseOverlay_Click(object sender, RoutedEventArgs e) => CloseOverlays();
    private void Overlay_BackgroundClick(object sender, MouseButtonEventArgs e) { CloseOverlays(); e.Handled = true; }


    private void CloseOverlays()
    {
        bool wasDescription = DescriptionOverlay.Visibility == Visibility.Visible;
        bool wasViewer = ViewerOverlay.Visibility == Visibility.Visible;
        bool wasDetails = DetailsOverlay.Visibility == Visibility.Visible;
        if (!wasDescription && !wasViewer && !wasDetails) return;
        DetailsOverlay.Visibility = Visibility.Collapsed;
        DescriptionOverlay.Visibility = Visibility.Collapsed;
        ViewerOverlay.Visibility = Visibility.Collapsed;
        ++_viewerVersion;
        ViewerImage.Source = null;
        if (wasDescription && ReadMoreButton.IsVisible) ReadMoreButton.Focus();
        else if ((wasViewer || wasDetails) && _focusBeforeOverlay is UIElement { IsVisible: true } f) f.Focus();
        else Library.Focus();
    }

    // ---------- VNDB ----------

    private void OpenVndb_Click(object sender, RoutedEventArgs e) => OpenVndbPage(_vm.Selected?.VndbUrl);

    private static void OpenVndbPage(string? url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == "https" && (u.Host == "vndb.org" || u.Host.EndsWith(".vndb.org")))
            try { Process.Start(new ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true })?.Dispose(); } catch (Exception ex) { Log.Warn(ex.Message); }
    }

    /// <summary>
    /// One-step VNDB link for one edition: search, pick the work, Link. Saved immediately; only VNDB fields change
    /// (custom artwork, description, launch and controller settings are kept). See <see cref="VndbLink"/>.
    /// </summary>
    private void LinkVndb(EntryViewModel target)
    {
        var vm = _vm.Entries.FirstOrDefault(x => x.Id == target.Id);
        if (vm is null) return;
        Log.Info($"VNDB link for {vm.Id} ('{vm}'), currently {VndbLink.Describe(vm.Model)}");
        var dlg = new VndbWindow(vm.Model.Clone()) { Owner = this };
        if (dlg.ShowDialog() != true || dlg.Result is not { } r) return;
        var updated = vm.Model.Clone();
        try { VndbLink.Apply(updated, vm.Model, r, S.Store); }
        catch (Exception ex)
        {
            Log.Error("Applying the VNDB link failed", ex);
            _vm.SetStatus($"Couldn't apply the VNDB link: {ex.Message}", error: true);
            return;
        }
        vm.Update(updated);
        _vm.OnEntryChanged();
        if (ReferenceEquals(vm, _vm.Selected)) { _heroKey = null; UpdateHero(); UpdateHeroText(); vm.EnsureShotsLoaded(); }
        if (SaveLibrary()) _vm.SetStatus($"Linked \"{vm.Title}\" to VNDB: {VndbLink.Describe(updated)}.");
    }

    // ---------- Persistence ----------

    private bool SaveLibrary()
    {
        try
        {
            S.Store.Save(_vm.Entries.Select(e => e.Model));
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("Saving library failed", ex);
            _vm.SetStatus($"Couldn't save the library: {ex.Message}", error: true);
            return false;
        }
    }

    private void SaveWindowState()
    {
        S.Settings.LastSelectedEntry = _vm.Selected?.Id;
        S.Settings.WindowMaximized = WindowState == WindowState.Maximized;
        S.Settings.PosterWidth = _vm.PosterWidth;
        S.Settings.ShowContinueBanner = _vm.ShowContinueBanner;
        if (WindowState == WindowState.Normal) { S.Settings.WindowWidth = Width; S.Settings.WindowHeight = Height; }
        S.SaveSettings();
    }

    // ---------- Commands ----------

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (ViewerOverlay.Visibility == Visibility.Visible)
        {
            if (e.Key == Key.Escape) { CloseOverlays(); e.Handled = true; }
            else if (e.Key == Key.Left) { StepViewer(-1); e.Handled = true; }
            else if (e.Key == Key.Right) { StepViewer(+1); e.Handled = true; }
            return;
        }
        if (DescriptionOverlay.Visibility == Visibility.Visible || DetailsOverlay.Visibility == Visibility.Visible)
        {
            if (e.Key == Key.Escape) { CloseOverlays(); e.Handled = true; }
            return;
        }
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) { SearchBox.Focus(); SearchBox.SelectAll(); e.Handled = true; }
        else if (e.Key == Key.Escape && SearchBox.IsKeyboardFocused) { _vm.SearchText = ""; Library.Focus(); e.Handled = true; }
        else if (e.Key == Key.F2 && _vm.Selected is not null) { Edit_Click(this, e); e.Handled = true; }
        else if (e.Key == Key.Enter && Library.IsKeyboardFocusWithin && _vm.Selected is not null) { Launch(_vm.Selected, "Enter key"); e.Handled = true; }
    }

    private void Library_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && e.OriginalSource is DependencyObject d
            && ItemsControl.ContainerFromElement(Library, d) is FrameworkElement { DataContext: EntryViewModel vm })
            Launch(vm, "double-click");
    }

    /// <summary>The shelf scrolls sideways with the mouse wheel (it has no vertical scrolling).</summary>
    private void Shelf_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (Library.Template.FindName("ShelfScroll", Library) is not ScrollViewer sv || sv.ScrollableWidth <= 0) return;
        sv.ScrollToHorizontalOffset(Math.Clamp(sv.HorizontalOffset - e.Delta * 0.9, 0, sv.ScrollableWidth));
        e.Handled = true;
    }

    // ---------- Navigation ----------

    private void Nav_Click(object sender, RoutedEventArgs e)
    {
        if (Library.Template.FindName("ShelfScroll", Library) is ScrollViewer sv) sv.ScrollToHorizontalOffset(0);
        Log.Info($"Navigate to {_vm.Page}");
    }

    private void AddButton_Click(object sender, RoutedEventArgs e) => OpenAddMenu((FrameworkElement)sender);
    private void AddTile_Click(object sender, RoutedEventArgs e) => OpenAddMenu((FrameworkElement)sender);

    private void OpenAddMenu(FrameworkElement target)
    {
        var menu = (ContextMenu)FindResource("AddMenu");
        menu.PlacementTarget = target;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    /// <summary>The hero's ⋯ button: the poster menu for the selected edition.</summary>
    private void More_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Selected is not { } sel) return;
        var menu = (ContextMenu)FindResource("PosterMenu");
        menu.DataContext = sel;
        menu.PlacementTarget = MoreButton;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    /// <summary>New editions belong to the Library page; switch there so they're visible.</summary>
    private void ShowInLibrary(EntryViewModel vm)
    {
        if (_vm.Page != LibraryPage.Library) _vm.Page = LibraryPage.Library;
        _vm.Selected = vm;
        Library.ScrollIntoView(vm);
    }

    private void AddLocal_Click(object sender, RoutedEventArgs e)
    {
        var entry = new LibraryEntry { Source = EntrySource.Local, Edition = "Standalone" };
        var dlg = new EditEntryWindow(entry, isNew: true) { Owner = this };
        if (dlg.ShowDialog() != true || dlg.Result is null) return;
        var vm = new EntryViewModel(dlg.Result);
        _vm.Entries.Add(vm);
        ShowInLibrary(vm);
        if (SaveLibrary()) _vm.SetStatus($"Added \"{vm.Title}\" ({vm.Edition}).");
    }

    private void ImportSteam_Click(object sender, RoutedEventArgs e)
    {
        var existing = _vm.Entries.Where(x => x.IsSteam && x.Model.SteamAppId is not null).Select(x => x.Model.SteamAppId!.Value).ToHashSet();
        var dlg = new SteamImportWindow(existing) { Owner = this };
        if (dlg.ShowDialog() != true || dlg.Imported.Count == 0) return;
        EntryViewModel? first = null;
        foreach (var entry in dlg.Imported)
        {
            entry.ImportedTitle ??= entry.Title; // the Steam name stays searchable after a rename
            var vm = new EntryViewModel(entry);
            _vm.Entries.Add(vm);
            first ??= vm;
        }
        if (first is not null) ShowInLibrary(first);
        if (SaveLibrary()) _vm.SetStatus($"Imported {dlg.Imported.Count} Steam {(dlg.Imported.Count == 1 ? "title" : "titles")}.");
    }

    private void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Selected is { } sel) EditEntry(sel, EditSection.Details);
    }

    /// <summary>Open the editor for one edition (not necessarily the selected one) at the given section.</summary>
    private void EditEntry(EntryViewModel target, EditSection section)
    {
        // Resolve by id, never by title: two editions may share a title.
        var vm = _vm.Entries.FirstOrDefault(x => x.Id == target.Id);
        if (vm is null) return;
        Log.Info($"Edit {vm.Id} ('{vm}') at {section}{(ReferenceEquals(vm, _vm.Selected) ? "" : " (not the selected edition)")}");
        var dlg = new EditEntryWindow(vm.Model.Clone(), isNew: false, section) { Owner = this };
        var ok = dlg.ShowDialog() == true;
        if (dlg.Deleted)
        {
            if (S.ActiveSession?.Entry.Id == vm.Id) S.SetSession(null);
            _playClock.Abandon(vm.Id);
            bool wasSelected = ReferenceEquals(vm, _vm.Selected);
            int idx = _vm.View.Cast<EntryViewModel>().ToList().IndexOf(vm);
            _vm.Entries.Remove(vm);
            S.Store.DeleteEntryData(vm.Id);
            if (wasSelected)
            {
                var remaining = _vm.View.Cast<EntryViewModel>().ToList();
                _vm.Selected = remaining.Count == 0 ? null : remaining[Math.Clamp(idx, 0, remaining.Count - 1)];
            }
            if (SaveLibrary()) _vm.SetStatus($"Removed \"{vm.Title}\" from the library. Game files were not touched.");
            return;
        }
        if (!ok || dlg.Result is null) return;
        // Play history is owned by the library (a session may have ended while the dialog was open).
        dlg.Result.LastPlayedUtc = vm.Model.LastPlayedUtc;
        dlg.Result.PlayTimeSeconds = vm.Model.PlayTimeSeconds;
        vm.Update(dlg.Result);
        if (ReferenceEquals(vm, _vm.Selected))
        {
            _heroKey = null; // artwork or framing may have changed
            UpdateHero();
            UpdateHeroText();
            vm.EnsureShotsLoaded();
        }
        _vm.OnEntryChanged();
        Library.ScrollIntoView(vm);
        if (SaveLibrary()) _vm.SetStatus($"Saved \"{vm.Title}\".");
    }

    // ---------- Poster right-click menu ----------

    /// <summary>Right-click opens the menu without changing the selection: the menu targets the poster under the cursor.</summary>
    private void Card_PreviewRightDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBoxItem item) { item.Focus(); e.Handled = true; }
    }

    private void Card_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (sender is not ListBoxItem item) return;
        item.Tag = "menu";
        // Menu key / Shift+F10: open beside the poster instead of over it; mouse: at the cursor.
        bool keyboard = e.CursorLeft < 0 && e.CursorTop < 0;
        ContextMenuService.SetPlacement(item, keyboard
            ? System.Windows.Controls.Primitives.PlacementMode.Right : System.Windows.Controls.Primitives.PlacementMode.MousePoint);
        ContextMenuService.SetHorizontalOffset(item, keyboard ? 8 : 0);
    }

    private void Card_ContextMenuClosing(object sender, ContextMenuEventArgs e)
    {
        if (sender is ListBoxItem item) item.Tag = null;
    }

    /// <summary>The edition whose poster (or the hero's ⋯ button) the menu was opened on.</summary>
    private static EntryViewModel? MenuTarget(object sender) =>
        sender is MenuItem { Parent: ContextMenu menu }
            ? (menu.DataContext as EntryViewModel ?? (menu.PlacementTarget as FrameworkElement)?.DataContext as EntryViewModel)
            : null;

    private void MenuPlay_Click(object sender, RoutedEventArgs e) { if (MenuTarget(sender) is { } vm) Launch(vm, "poster menu"); }
    private void MenuEdit_Click(object sender, RoutedEventArgs e) { if (MenuTarget(sender) is { } vm) EditEntry(vm, EditSection.Details); }
    private void MenuVndb_Click(object sender, RoutedEventArgs e) { if (MenuTarget(sender) is { } vm) LinkVndb(vm); }
    private void MenuArtwork_Click(object sender, RoutedEventArgs e) { if (MenuTarget(sender) is { } vm) EditEntry(vm, EditSection.Artwork); }
    private void MenuController_Click(object sender, RoutedEventArgs e) { if (MenuTarget(sender) is { } vm) OpenController(vm); }
    private void MenuDetails_Click(object sender, RoutedEventArgs e) { if (MenuTarget(sender) is { } vm) ShowDetails(vm); }

    /// <summary>AppID, install folder, executable, VNDB ids: shown for the exact edition the menu was opened on.</summary>
    private void ShowDetails(EntryViewModel vm)
    {
        _focusBeforeOverlay = Keyboard.FocusedElement;
        DetailsOverlay.DataContext = vm;
        DetailsOverlay.Visibility = Visibility.Visible;
        DetailsCloseButton.Focus();
    }

    private void DetailVndb_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Selected is { } sel) LinkVndb(sel);
    }

    private void DetailArtwork_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Selected is { } sel) EditEntry(sel, EditSection.Artwork);
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SettingsWindow { Owner = this };
        dlg.ShowDialog();
        _vm.TiltEnabled = S.Settings.TiltEnabled;
        _vm.PosterWidth = S.Settings.EffectivePosterWidth;
        _vm.ShowContinueBanner = S.Settings.ShowContinueBanner;
        ApplyVisualSettings();
        ApplyCaptureSettings();
    }

    private void Controller_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Selected is { } sel) OpenController(sel);
    }

    /// <summary>Controller settings (and, for Steam editions, the mode selector) for one edition.</summary>
    private void OpenController(EntryViewModel target)
    {
        var vm = _vm.Entries.FirstOrDefault(x => x.Id == target.Id);
        if (vm is null) return;
        Log.Info($"Controller settings for {vm.Id} ('{vm}'){(ReferenceEquals(vm, _vm.Selected) ? "" : " (not the selected edition)")}");
        var dlg = new ControllerWindow(vm.Model) { Owner = this };
        if (dlg.ShowDialog() == true && dlg.EntryChanged)
        {
            vm.Refresh();
            SaveLibrary();
            UpdateCaptureHook();
            UpdateGallery(selectionChanged: false);
        }
    }

    private void StopRemapper_Click(object sender, RoutedEventArgs e)
    {
        S.ActiveSession?.StopRemapper();
        _vm.SetStatus("Remapper stopped. All injected input was released; the game keeps running.");
        UpdateSessionUi();
    }

    // ---------- Play ----------

    /// <summary>Featured Play (and Enter): the selected edition.</summary>
    private void Play_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Selected is { } sel) Launch(sel, "featured Play");
    }

    /// <summary>Continue Playing: the last launched edition, whatever is selected. Launches normally (no save loading).</summary>
    private void FeaturePlay_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Featured is { } f) Launch(f, "Continue Playing");
    }

    private void FeatureDetails_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Featured is not { } f) return;
        _vm.Selected = f;
        Library.ScrollIntoView(f);
    }

    /// <summary>Start one edition, resolved by id (two editions may share a title).</summary>
    private void Launch(EntryViewModel target, string origin)
    {
        var vm = _vm.Entries.FirstOrDefault(x => x.Id == target.Id);
        if (vm is null) return;
        Log.Info($"Play {vm.Id} ('{vm}') from {origin}{(ReferenceEquals(vm, _vm.Selected) ? "" : " (not the selected edition)")}");
        if (DryRunLaunch)
        {
            MarkPlayed(vm); // dry runs record the launch history only; no play time is ever counted
            _vm.SetStatus($"Dry run: \"{vm.Title}\" ({vm.Edition}) would start {(vm.IsSteam ? $"through Steam (steam://run/{vm.Model.SteamAppId})" : "directly")}.");
            return;
        }
        if (vm.IsSteam) PlaySteam(vm); else PlayLocal(vm);
    }

    private void PlaySteam(EntryViewModel vm)
    {
        var entry = vm.Model;
        var appId = entry.SteamAppId ?? 0;
        bool remap = entry.SteamControllerMode == SteamControllerMode.VnLibrary;
        if (remap && !entry.SteamInputDisabledConfirmed && !ConfirmSteamInputDisabled(vm)) return;

        var launched = DateTime.UtcNow;
        try
        {
            // Same official flow in both modes: Steam starts the game by AppID and owns playtime and presence.
            SteamLauncher.Launch(appId, S.DetectSteamRoot());
        }
        catch (SteamUnavailableException ex)
        {
            Log.Warn(ex.Message);
            _vm.SetStatus(ex.Message, error: true);
            MessageBox.Show(this, ex.Message, "Steam unavailable", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        MarkPlayed(vm);

        if (remap)
        {
            GameSession session;
            try
            {
                session = GameSession.AttachSteam(entry, S.Store.LoadProfile(entry.Id), launched, () => SteamLauncher.GetRunningAppId() == appId);
            }
            catch (LaunchException ex)
            {
                _vm.SetStatus(ex.Message, error: true);
                MessageBox.Show(this, ex.Message, "Controller mapping unavailable", MessageBoxButton.OK, MessageBoxImage.Warning);
                WatchSteam(vm, appId, remap: false);
                return;
            }
            CloseReplacedSessionClock(entry.Id);
            WireSession(session);
            S.SetSession(session);
            _sessionTimer.Start();
            UpdateSessionUi();
            _vm.SetStatus($"Handed \"{vm.Title}\" to Steam (steam://run/{appId}). VN Library's remapper starts once the game window appears.");
        }
        else
        {
            bool running = SteamLauncher.IsClientRunning();
            _vm.SetStatus(running
                ? $"Handed \"{vm.Title}\" to Steam (steam://run/{appId}). Steam manages the session and controller input."
                : $"Starting Steam for \"{vm.Title}\" (steam://run/{appId})…");
            if (entry.EffectiveCapture)
            {
                // VN Library screenshots for this Steam edition: track the game window only; Steam Input keeps the controller.
                try
                {
                    var tracking = GameSession.AttachSteam(entry, null, launched, () => SteamLauncher.GetRunningAppId() == appId);
                    CloseReplacedSessionClock(entry.Id);
                    WireSession(tracking);
                    S.SetSession(tracking);
                    _sessionTimer.Start();
                    UpdateSessionUi();
                }
                catch (LaunchException ex) { Log.Warn($"VN Library screenshots unavailable for this Steam launch: {ex.Message}"); }
            }
        }
        WatchSteam(vm, appId, remap);
    }

    /// <summary>Asked once before the first launch in VN Library mode; the answer is saved per edition.</summary>
    private bool ConfirmSteamInputDisabled(EntryViewModel vm)
    {
        var r = MessageBox.Show(this,
            $"\"{vm.Title}\" is set to use VN Library's controller remapper.\n\n" +
            "So Steam Input and VN Library don't both translate your controller, disable Steam Input for this game only:\n\n" +
            "  1. In Steam, open your Library.\n" +
            $"  2. Right-click {vm.Title} and choose Properties…\n" +
            "  3. Open Controller and set the override to \"Disable Steam Input\".\n\n" +
            "VN Library doesn't change Steam settings. Steam still starts the game by AppID and tracks playtime and presence.\n\n" +
            "Have you disabled Steam Input for this game?\n\nYes: launch now (you won't be asked again for this edition).\nNo: don't launch yet.",
            "Disable Steam Input for this game", MessageBoxButton.YesNo, MessageBoxImage.Information, MessageBoxResult.No);
        if (r != MessageBoxResult.Yes)
        {
            _vm.SetStatus($"Not launched. Disable Steam Input for \"{vm.Title}\" in Steam, or switch it back to Steam Input under Controller.");
            return false;
        }
        vm.Model.SteamInputDisabledConfirmed = true;
        Log.Info($"User confirmed Steam Input is disabled for AppID {vm.Model.SteamAppId}");
        SaveLibrary();
        return true;
    }

    /// <summary>
    /// Report when the Steam client confirms the AppID is running (or doesn't). The play-time clock runs from Steam's
    /// confirmation to the moment Steam stops reporting the AppID; a launch Steam never confirms is not counted.
    /// </summary>
    private void WatchSteam(EntryViewModel vm, int appId, bool remap)
    {
        if (_steamWatches.Remove(appId, out var old)) old.Stop();
        var started = DateTime.UtcNow;
        bool confirmed = false;
        DispatcherTimer? timer = null;
        timer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) =>
        {
            int running = SteamLauncher.GetRunningAppId();
            var elapsed = DateTime.UtcNow - started;
            if (!confirmed && running == appId)
            {
                confirmed = true;
                StartClock(vm, "Steam confirmed RunningAppID");
                _vm.SetStatus(remap
                    ? $"Steam reports \"{vm.Title}\" (AppID {appId}) is running. Steam manages playtime and presence; VN Library maps the controller."
                    : $"Steam reports \"{vm.Title}\" (AppID {appId}) is running. Steam manages playtime, presence and Steam Input.");
                Log.Info($"Steam confirmed RunningAppID {appId}");
            }
            else if (confirmed && running != appId)
            {
                StopClock(vm.Id, $"Steam no longer reports AppID {appId}");
                _vm.SetStatus($"\"{vm.Title}\" closed.");
                timer!.Stop();
                _steamWatches.Remove(appId);
            }
            else if (!confirmed && elapsed > TimeSpan.FromSeconds(90))
            {
                _vm.SetStatus($"Steam hasn't reported AppID {appId} as running yet. Check the Steam window for prompts (updates, launch options, sign-in).", error: true);
                timer!.Stop();
                _steamWatches.Remove(appId);
            }
        }, Dispatcher);
        _steamWatches[appId] = timer;
        timer.Start();
    }

    private void PlayLocal(EntryViewModel vm)
    {
        var entry = vm.Model;
        ControllerProfile? profile = entry.RemapperEnabled ? S.Store.LoadProfile(entry.Id) : null;
        GameSession session;
        try
        {
            session = GameSession.Start(entry, profile);
        }
        catch (LaunchException ex)
        {
            // Failed launches are never timed.
            _vm.SetStatus(ex.Message.Replace("\n", " "), error: true);
            MessageBox.Show(this, ex.Message, "Couldn't start the game", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        CloseReplacedSessionClock(entry.Id);
        WireSession(session);
        S.SetSession(session);
        MarkPlayed(vm);
        StartClock(vm, $"process {session.RootPid} started");
        var id = vm.Id;
        session.Ended += _ => Dispatcher.BeginInvoke(() => StopClock(id, "game processes exited"));
        if (session.Elevated && profile is not null && !DarkWindow.IsProcessElevated())
            _vm.SetStatus("This game runs as administrator. Windows blocks VN Library's controller input unless VN Library is also run as administrator.", error: true);
        else
            _vm.SetStatus(profile is null
                ? $"Started \"{vm.Title}\" directly (remapper off)."
                : $"Started \"{vm.Title}\" directly. Controller mapping applies while its window is in the foreground.");
        _sessionTimer.Start();
        UpdateSessionUi();
    }

    /// <summary>Records a successful launch; this is the history Continue Playing reads.</summary>
    private void MarkPlayed(EntryViewModel vm)
    {
        vm.Model.LastPlayedUtc = DateTime.UtcNow;
        vm.Refresh();
        _vm.OnEntryChanged();
        SaveLibrary();
        if (ReferenceEquals(vm, _vm.Selected)) UpdateHeroText();
    }

    // ---------- Play time ----------

    private void StartClock(EntryViewModel vm, string why)
    {
        if (DryRunLaunch) return;
        bool started = _playClock.Start(vm.Id, DateTime.UtcNow);
        Log.Info(started ? $"Play time: session started for '{vm}' ({why})" : $"Play time: '{vm}' already has an open session; keeping its start ({why})");
    }

    private void StopClock(Guid entryId, string why)
    {
        bool wasOpen = _playClock.IsOpen(entryId);
        var counted = _playClock.Stop(entryId, DateTime.UtcNow);
        var vm = _vm.Entries.FirstOrDefault(x => x.Id == entryId);
        if (!wasOpen || vm is null) return;
        if (counted is not { } d)
        {
            Log.Info($"Play time: session for '{vm}' not counted (shorter than {PlaySessionClock.MinSession.TotalSeconds:0} s; {why})");
            return;
        }
        PlaySessionClock.Record(vm.Model, d);
        Log.Info($"Play time: +{d.TotalMinutes:0.0} min for '{vm}' ({why}); total {vm.Model.PlayTimeSeconds} s");
        vm.Refresh();
        SaveLibrary();
        if (ReferenceEquals(vm, _vm.Selected)) UpdateHeroText();
    }

    /// <summary>A new standalone/remapper session replaces the old one, whose exit can then no longer be observed: count it up to now.</summary>
    private void CloseReplacedSessionClock(Guid newEntryId)
    {
        if (S.ActiveSession is { HasEnded: false } old && old.Entry.Id != newEntryId && !old.IsSteam)
            StopClock(old.Entry.Id, "replaced by another launch (time counted up to now)");
    }

    /// <summary>On exit, sessions still running are counted up to now (the time was observed; the rest can't be).</summary>
    private void CloseOpenClocks(string why)
    {
        foreach (var id in _playClock.OpenEntries.ToList()) StopClock(id, why);
    }

    private void UpdateSessionUi()
    {
        var session = S.ActiveSession;
        foreach (var e in _vm.Entries)
        {
            bool mine = session is not null && session.Entry.Id == e.Id && !session.HasEnded;
            e.IsRunning = mine;
            e.RemapperRunning = mine && session!.RemapperEnabled;
            if (!mine) continue;
            string text;
            if (!session!.RemapperEnabled)
                text = session.IsSteam ? "Running through Steam · Steam Input manages the controller" : "Running · remapper off";
            else if (session.IsSteam && !session.GameWindowFound)
                text = "Waiting for the game window · the remapper stays idle until Steam has started the game";
            else if (session.IsSteam && session.PausedForOverlay)
                text = "Paused · Xbox button pressed (the Steam overlay may be open). Press it again to resume.";
            else if (!session.MappingActive && !session.ControllerConnected && GamepadServiceStatusRunning())
                text = "Running · no controller connected";
            else if (!session.ControllerConnected)
                text = "Running · waiting for a controller";
            else if (session.LastInjectionError == 5)
                text = "Running · Windows blocked input (game is elevated)";
            else if (session.GameInForeground)
                text = session.IsSteam ? "Running through Steam · VN Library controller mapping active" : "Running · controller mapping active";
            else
                text = "Running · mapping paused (game not in foreground)";
            if (e.Model.EffectiveCapture && S.Settings.ScreenshotKey != 0) text += $" · {CaptureHotkey.KeyName(S.Settings.ScreenshotKey)} saves a screenshot";
            e.SessionText = text;
        }
        if (session is null) _sessionTimer.Stop();
    }

    private static bool GamepadServiceStatusRunning() => Core.Input.GamepadService.Shared.Status.Running;
}
