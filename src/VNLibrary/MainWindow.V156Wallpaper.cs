using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Input;
using VNLibrary.Core.Models;
using VNLibrary.Services;
using VNLibrary.ViewModels;

namespace VNLibrary;

/// <summary>
/// v1.56 TV Mode's Wallpaper view (mockups: the approved VN Library and Game Shelf references). Library, My Collections, Continue
/// (Play Next) and Want to read / Want to play can show their titles as one horizontally scrolling poster strip near the bottom,
/// leaving the centre to the scene wallpaper, with the selected title's name and status / play time on a readable surface beside
/// the strip. The page's own toolbar stays at the top (Up reaches it, Down comes back to the poster focused last). The view is
/// chosen per page and shelf (View button, kept in <c>tvPageViews</c>), and the existing card actions are used unchanged:
/// Library A = the cover action, Y Details, X Game menu; Continue A Play, Y Details; Want A Details, X its actions; My Collections
/// A opens the collection, Y / X its menu. The scene, framing, title cross-fade and wallpaper rotation are the existing
/// <see cref="UpdateTvArt"/> path: the strip only changes the selection (rapid moves wait for the selection to rest, as before).
/// </summary>
public partial class MainWindow
{
    private const double WallPW = 176, WallPH = 264, WallGap = 22;

    // ---------- the setting ----------

    private string WallShelfKey => GamesActive ? "games" : "vn";

    /// <summary>The view chosen for a page on the current shelf ("Grid" when none; the Library falls back to the v1.31 setting).</summary>
    private string PageView(string page) =>
        S.Settings.TvPageViews.TryGetValue($"{WallShelfKey}:{page}", out var v) && v.Length > 0 ? v
        : page == "Library" && string.Equals(S.Settings.TvLibraryView, "Carousel", StringComparison.OrdinalIgnoreCase) ? "Carousel"
        : page == "Continue" ? "Rail" : "Grid";

    /// <summary>The page on screen that offers a Wallpaper view (null: Discover, Details pages, the welcome screen…).</summary>
    private string? WallPageName()
    {
        if (!_tv || TvWelcomeOpen) return null;
        if (GsPageShown) return _gsTab == TvTab.Want ? "Want" : null;
        if (DiscoverOpen) return null;
        if (TvCollectionsOpen) return "Collections";
        return _tvPage switch { LibraryPage.Continue => "Continue", LibraryPage.WantToRead => "Want", _ => "Library" };
    }

    /// <summary>The page shown in the Wallpaper view now (null when the page uses another view).</summary>
    private string? WallPage => WallPageName() is { } p && PageView(p) == "Wallpaper" ? p : null;
    private bool WallOn => WallPage is not null;

    private static string PageViewLabel(string page) => page switch { "Collections" => "My Collections", "Continue" => "Play Next", "Want" => "Want list", _ => "Library" };

    /// <summary>View button: the page's layouts, the current one marked; the choice is kept for this page on this shelf.</summary>
    private void OpenPageViewSheet(string page, FrameworkElement anchor)
    {
        string cur = PageView(page);
        string[] views = page switch { "Library" => ["Grid", "Carousel", "Wallpaper"], "Continue" => ["Rail", "Wallpaper"], _ => ["Grid", "Wallpaper"] };
        var rows = views.Select(v => new SheetRow(null, false, v, v == cur, $"View: {v}", () => ApplyPageView(page, v, $"View sheet ({page})"))
        {
            Glyph = v switch { "Carousel" => "", "Wallpaper" => "", "Rail" => "", _ => "" },
            SavedText = "Showing", Key = "view_" + v.ToLowerInvariant(),
            Note = v switch
            {
                "Wallpaper" => "Bottom strip",
                "Carousel" => "Large cover",
                "Rail" => "Recent + queue",
                _ => "Rows",
            },
        }).ToList();
        OpenTvSheet("View", $"{PageViewLabel(page)} · {(GamesActive ? "Game Shelf" : "VN Library")}", rows, anchor, "page view", focusKey: "view_" + cur.ToLowerInvariant());
    }

    private void TvPageView_Click(object sender, RoutedEventArgs e)
    {
        string page = ReferenceEquals(sender, TvColViewButton) ? "Collections" : ReferenceEquals(sender, TvQueueViewButton) ? "Continue" : "Want";
        OpenPageViewSheet(page, (FrameworkElement)sender);
    }

    /// <summary>Changes a page's view on this shelf. The selection, filters and scroll position are kept; focus goes to the selected title.</summary>
    private void ApplyPageView(string page, string view, string how)
    {
        string before = PageView(page);
        var sel = _vm.Selected;
        S.Settings.TvPageViews[$"{WallShelfKey}:{page}"] = view;
        if (page == "Library" && view is "Grid" or "Carousel") S.Settings.TvLibraryView = view; // older previews read this one
        S.SaveSettings();
        Log.Info($"TV view: {WallShelfKey} {page} {before} → {view} ({how}; selected '{sel?.Title}')");
        if (before == view) { QueueTvHints(); return; }
        _wallBuilt = null;
        if (page == "Library") ApplyLibraryLayout(sel);
        else if (page == "Collections" && TvCollectionsOpen) OpenTvCollectionsPage(_tvColLast, "view changed");
        else if (page == "Want" && GsPageShown) { BuildGsPage(); UpdateTvEmptyStates(); }
        else UpdateTvEmptyStates();
        UpdatePageViewButtons();
        Cue(UiCue.Confirm, "page view");
        // focus: the selected title in the new view (switching never loses the selection)
        Dispatcher.BeginInvoke(() =>
        {
            if (!_tv || OverlayOpen && !TvCollectionsOpen && !GsPageShown || TvSheetOpen) return;
            switch (page)
            {
                case "Library": FocusTvGame(sel, "cover"); break;
                case "Continue": FocusTvGame(sel, "qposter"); break;
                case "Collections": FocusTvCollectionTile(_tvColLast); break;
                case "Want" when GsPageShown: GsRestoreFocus(null); break;
                default: FocusWantCard(null); break;
            }
            QueueTvHints();
        }, DispatcherPriority.Loaded);
    }

    private void UpdatePageViewButtons()
    {
        if (!_tv) return;
        TvColViewButtonText.Text = $"View: {PageView("Collections")}";
        TvWantViewButtonText.Text = $"View: {PageView("Want")}";
        TvQueueViewButtonText.Text = $"View: {PageView("Continue")}";
        AutomationProperties.SetName(TvColViewButton, $"Collections view: {PageView("Collections")}");
        AutomationProperties.SetName(TvWantViewButton, $"Want to read view: {PageView("Want")}");
        AutomationProperties.SetName(TvQueueViewButton, $"Continue view: {PageView("Continue")}");
        if (_wallBarView is not null) _wallBarViewText!.Text = $"View: {PageView("Continue")}";
    }

    // ---------- the strip ----------

    private Grid? _wallHost, _wallBody, _wallClip;
    private Border? _wallShade, _wallCaption, _wallEmptyBox;
    private ScrollViewer? _wallScroll;
    private StackPanel? _wallRow, _wallActions;
    private WrapPanel? _wallBar;
    private Button? _wallBarView, _wallPlay, _wallDetails;
    private TextBlock? _wallTitle, _wallLine, _wallEmptyText, _wallBarViewText;
    private readonly List<Button> _wallItems = new();
    private int _wallIndex = -1;
    private string? _wallBuilt;
    private EntryViewModel? _wallArtEntry;
    private readonly Dictionary<string, FrameworkElement> _wallBarLast = new();
    private DispatcherTimer? _wallGlide, _wallSettle;
    private double _wallGlideTo;
    private long _wallLastMove, _wallMovedAt;
    private int _wallMovedTo = -1;

    private void EnsureWallHost()
    {
        if (_wallHost is not null) return;
        _wallHost = new Grid { Visibility = Visibility.Collapsed };
        AutomationProperties.SetName(_wallHost, "Wallpaper view");
        Grid.SetRow(_wallHost, 1); Grid.SetColumnSpan(_wallHost, 2);
        Panel.SetZIndex(_wallHost, 6); // over My Collections and the Game Shelf pages (5), under Details and sheets
        // a subtle local gradient under the strip and caption only (the wallpaper above stays untouched; Dim wallpapers still applies)
        _wallShade = new Border
        {
            VerticalAlignment = VerticalAlignment.Bottom, Height = WallPH + 250, Margin = new Thickness(-72, 0, -72, 0), IsHitTestVisible = false,
            Background = new LinearGradientBrush(new GradientStopCollection
            {
                new(Color.FromArgb(0x00, 0x0E, 0x0A, 0x0C), 0), new(Color.FromArgb(0x52, 0x0E, 0x0A, 0x0C), 0.55), new(Color.FromArgb(0x8C, 0x0E, 0x0A, 0x0C), 1),
            }, new Point(0, 0), new Point(0, 1)),
        };
        _wallHost.Children.Add(_wallShade);
        // Continue's compact toolbar (the page's own toolbar is hidden with the rail): Pick something, Pick from my library, View
        _wallBar = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(20, 0, 0, 0), Visibility = Visibility.Collapsed };
        AutomationProperties.SetName(_wallBar, "Play Next toolbar");
        _wallBar.Children.Add(WallBarButton("Pick something", "", "shuffle", b => Shuffle_Click(b, new RoutedEventArgs()), "TV Wallpaper Pick something"));
        _wallBar.Children.Add(WallBarButton("Pick from my library", "", "pick", b => PickFromLibrary_Click(b, new RoutedEventArgs()), "TV Wallpaper Pick from my library"));
        _wallBarView = WallBarButton("View: Wallpaper", "", "qview", b => OpenPageViewSheet("Continue", b), "Continue view (Wallpaper)", chevron: true);
        _wallBarViewText = ((StackPanel)_wallBarView.Content).Children.OfType<TextBlock>().ElementAt(1);
        _wallBar.Children.Add(_wallBarView);
        _wallHost.Children.Add(_wallBar);

        _wallBody = new Grid { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 18) };
        _wallBody.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _wallBody.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _wallClip = new Grid { ClipToBounds = true, Height = WallPH + 44, HorizontalAlignment = HorizontalAlignment.Left };
        _wallScroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, CanContentScroll = false };
        _wallRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 22, 14, 22) };
        AutomationProperties.SetName(_wallRow, "Wallpaper poster strip");
        _wallScroll.Content = _wallRow;
        _wallClip.Children.Add(_wallScroll);
        _wallBody.Children.Add(_wallClip);
        EnableMouseDragScroll(_wallScroll, "Wallpaper strip"); // sideways, like the other strips
        _wallScroll.PreviewMouseWheel += (_, e) => { StopWallGlide(); _wallScroll.ScrollToHorizontalOffset(_wallScroll.HorizontalOffset - e.Delta); e.Handled = true; };

        // the selected title beside the strip, on a readable surface
        _wallTitle = new TextBlock { FontFamily = (FontFamily)FindResource("SerifDisplayFont"), FontWeight = FontWeights.SemiBold, FontSize = 38, LineHeight = 44, LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.WordEllipsis, MaxHeight = 92, Foreground = Brushes.White };
        AutomationProperties.SetName(_wallTitle, "Selected title");
        _wallLine = new TextBlock { FontSize = 23, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap, MaxHeight = 64, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = new SolidColorBrush(Color.FromRgb(0xEA, 0xDF, 0xD9)) };
        AutomationProperties.SetName(_wallLine, "Selected title status");
        _wallActions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 16, 0, 0), Visibility = Visibility.Collapsed };
        _wallPlay = WallBarButton("Play", "", "wallplay", _ => WallPlaySelected("Play button"), "Play selected", primary: true);
        _wallDetails = WallBarButton("Details", "", "walldetails", b => WallDetailsSelected(b, "Details button"), "Details of selected");
        _wallActions.Children.Add(_wallPlay); _wallActions.Children.Add(_wallDetails);
        _wallCaption = new Border
        {
            Child = new StackPanel { Children = { _wallTitle, _wallLine, _wallActions } },
            VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left, MaxWidth = 640, Margin = new Thickness(10, 0, 0, 26),
            Padding = new Thickness(26, 16, 28, 18), CornerRadius = new CornerRadius(18),
            Background = new SolidColorBrush(Color.FromArgb(0xCC, 0x12, 0x0D, 0x0F)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1),
        };
        AutomationProperties.SetName(_wallCaption, "Wallpaper caption");
        Grid.SetColumn(_wallCaption, 1);
        _wallBody.Children.Add(_wallCaption);
        _wallHost.Children.Add(_wallBody);

        _wallEmptyText = new TextBlock { FontSize = 24, TextWrapping = TextWrapping.Wrap, MaxWidth = 900, Foreground = new SolidColorBrush(Color.FromRgb(0xF8, 0xF1, 0xEC)) };
        _wallEmptyBox = new Border
        {
            Child = _wallEmptyText, VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(20, 0, 0, 60), Padding = new Thickness(28, 18, 30, 20),
            CornerRadius = new CornerRadius(18), Background = new SolidColorBrush(Color.FromArgb(0xE0, 0x12, 0x0D, 0x0F)), Visibility = Visibility.Collapsed,
        };
        AutomationProperties.SetName(_wallEmptyBox, "Wallpaper view empty");
        _wallHost.Children.Add(_wallEmptyBox);
        TvPages.Children.Add(_wallHost);
        _wallHost.SizeChanged += (_, _) => FitWallStrip();
        _wallRow.SizeChanged += (_, _) => FitWallStrip();
    }

    private Button WallBarButton(string text, string glyph, string tag, Action<Button> run, string name, bool primary = false, bool chevron = false)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var ic = new TextBlock { Style = (Style)FindResource("Icon"), Text = glyph, FontSize = 19, Margin = new Thickness(0, 1, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        ic.SetBinding(TextBlock.ForegroundProperty, new Binding("Foreground") { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Button), 1) });
        row.Children.Add(ic);
        row.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        if (chevron) row.Children.Add(new TextBlock { Style = (Style)FindResource("Icon"), Text = "", FontSize = 13, Margin = new Thickness(14, 2, 0, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)FindResource("MutedBrush") });
        var b = new Button { Style = (Style)FindResource(primary ? "TvAccentButton" : "TvButton"), Tag = tag, Content = row, Height = 56, FontSize = 21, Padding = new Thickness(22, 0, 24, 0), Margin = new Thickness(0, 0, 16, 6) };
        AutomationProperties.SetName(b, name);
        b.Click += (_, _) => run(b);
        return b;
    }

    /// <summary>The strip's visible width: up to the page width less room for the caption, so a short strip has its caption right after it.</summary>
    private void FitWallStrip()
    {
        if (_wallHost is null || _wallClip is null || _wallRow is null) return;
        double avail = _wallHost.ActualWidth;
        if (avail <= 0) return;
        double room = Math.Max(WallPW * 2, avail - 560);
        double want = _wallRow.ActualWidth + _wallRow.Margin.Left + _wallRow.Margin.Right;
        _wallClip.Width = Math.Min(room, Math.Max(WallPW, want));
    }

    /// <summary>Called whenever the TV pages change (UpdateTvEmptyStates): shows the strip for the page in the Wallpaper view and hides that page's own grid.</summary>
    private void RefreshWall()
    {
        var page = WallPage;
        UpdatePageViewButtons();
        if (page is null || !_tv)
        {
            if (_wallHost is { Visibility: not Visibility.Collapsed }) { _wallHost.Visibility = Visibility.Collapsed; Log.Info("TV Wallpaper view: off"); }
            _wallBuilt = null;
            _wallArtEntry = null;
            if (_tv) RestorePageChrome();
            return;
        }
        EnsureWallHost();
        // the page's own body gives way to the strip (its toolbar stays)
        int count = WallItemCount(page);
        switch (page)
        {
            case "Library":
                TvLibraryScroll.Visibility = TvLibCarousel.Visibility = Visibility.Collapsed;
                break;
            case "Continue":
                TvContinueScroll.Visibility = TvContinueEmpty.Visibility = Visibility.Collapsed;
                break;
            case "Want" when GsPageShown:
                if (_gsScroll is not null) _gsScroll.Visibility = Visibility.Collapsed;
                if (GsHeadBox() is { } hb) hb.Visibility = Visibility.Collapsed;
                break;
            case "Want":
                TvWantScroll.Visibility = TvWantPanel.Visibility = Visibility.Collapsed;
                break;
            case "Collections":
                TvCollectionsScroll.Visibility = TvCollectionsSub.Visibility = TvCollectionsTitle.Visibility = Visibility.Collapsed;
                break;
        }
        _wallBar!.Visibility = page == "Continue" ? Visibility.Visible : Visibility.Collapsed;
        // nothing to show: the page's own empty state where it has one (Library, Want to read), else a short message here
        string? empty = count > 0 ? null : page switch
        {
            "Continue" => "Play Next is empty. Choose Pick from my library, or add a game from its menu (X › Play Next).",
            "Want" when GsPageShown => "Nothing saved yet. Find games on Discover and save them here.",
            "Collections" => "No collections yet.",
            _ => null,
        };
        bool ownEmpty = count == 0 && empty is null;
        _wallBody!.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _wallShade!.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _wallEmptyBox!.Visibility = empty is not null ? Visibility.Visible : Visibility.Collapsed;
        if (empty is not null) _wallEmptyText!.Text = empty;
        bool show = !ownEmpty || page == "Continue";
        if (!show) { _wallHost!.Visibility = Visibility.Collapsed; return; }
        if (_wallHost!.Visibility == Visibility.Collapsed) { _wallHost.Visibility = Visibility.Visible; Log.Info($"TV Wallpaper view: {WallShelfKey} {page} ({count} item(s))"); }
        string key = $"{WallShelfKey}:{page}:{WallSignature(page)}";
        if (key != _wallBuilt) BuildWall(page, key);
    }

    /// <summary>Back to the normal view: the parts the Wallpaper view hid on pages that are not rebuilt on every visit.</summary>
    private void RestorePageChrome()
    {
        TvCollectionsSub.Visibility = TvCollectionsTitle.Visibility = Visibility.Visible;
        if (TvCollectionsOpen) TvCollectionsScroll.Visibility = Visibility.Visible;
        if (_gsScroll is not null) _gsScroll.Visibility = Visibility.Visible;
        if (GsHeadBox() is { } hb) hb.Visibility = Visibility.Visible;
    }

    private Border? GsHeadBox() => _gsTitle?.Parent is StackPanel sp ? sp.Parent as Border : null;

    private int WallItemCount(string page) => page switch
    {
        "Library" => _tvLibrary.Count,
        "Continue" => _vm.PlayNext.Count,
        "Want" when GsPageShown => _gdoc.Want.Count,
        "Want" => _wantCards.Count,
        "Collections" => CollectionTiles().Count,
        _ => 0,
    };

    /// <summary>What the strip shows, so it is rebuilt only when the list (or its order) changed.</summary>
    private string WallSignature(string page)
    {
        IEnumerable<string> ids = page switch
        {
            "Library" => _tvLibrary.Select(v => v.Id.ToString("N")[..8]),
            "Continue" => _vm.PlayNext.Select(r => r.Id.ToString("N")[..8] + (r.Entry is null ? "x" : "")),
            "Want" when GsPageShown => _gdoc.Want.Select(w => w.Id + (w.CoverFile ?? "")),
            "Want" => _wantCards.Select(c => c.VnId + (c.Cover is null ? "" : "c")),
            "Collections" => CollectionTiles().Select(t => $"{t.Id}:{t.Name}:{t.Count}:{t.Pinned}"),
            _ => [],
        };
        int h = 17;
        int n = 0;
        foreach (var s in ids) { h = unchecked(h * 31 + StringComparer.Ordinal.GetHashCode(s)); n++; }
        return $"{n}:{h:x}";
    }

    private void BuildWall(string page, string key)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        object? keep = _wallIndex >= 0 && _wallIndex < _wallItems.Count ? _wallItems[_wallIndex].DataContext : null;
        _wallRow!.Children.Clear();
        _wallItems.Clear();
        _wallBuilt = key;
        switch (page)
        {
            case "Library":
                foreach (var vm in _tvLibrary) AddWallItem(vm, "cover", WallCoverFace(nameof(EntryViewModel.Cover), nameof(EntryViewModel.Title), entryBadges: true), vm.Title);
                break;
            case "Continue":
                foreach (var row in _vm.PlayNext) AddWallItem(row, "qposter", WallCoverFace(nameof(PlayNextRowViewModel.Cover), nameof(PlayNextRowViewModel.Title)), $"Play Next {row.Position}: {row.Title}");
                break;
            case "Want" when GsPageShown:
                foreach (var w in _gdoc.Want)
                {
                    var card = GsCardFor(w.Id, w.Title, w.Year, w.Note, w.CoverUrl, null, w.CoverFile);
                    AddWallItem(card, "gscard", WallCoverFace(nameof(GsCard.Cover), nameof(GsCard.Title)), card.Title);
                }
                break;
            case "Want":
                foreach (var c in _wantCards) AddWallItem(c, "wcover", WallCoverFace(nameof(WantCard.Cover), nameof(WantCard.Title)), c.Title);
                break;
            case "Collections":
                foreach (var t in CollectionTiles())
                {
                    var tile = BuildCollectionTile(t, tv: true);
                    var face = (UIElement)tile.Content; tile.Content = null;
                    AddWallItem(t, "colcard", face, AutomationProperties.GetName(tile), scale: WallPH / tile.Height, nativeW: tile.Width, nativeH: tile.Height);
                }
                break;
        }
        _wallRow.UpdateLayout();
        FitWallStrip();
        // the same title stays selected (by identity, else by id)
        int at = keep is null ? -1 : _wallItems.FindIndex(b => ReferenceEquals(b.DataContext, keep) || SameWallItem(b.DataContext, keep));
        _wallIndex = at >= 0 ? at : Math.Clamp(WallCurrentIndex(page), 0, Math.Max(0, _wallItems.Count - 1));
        if (_wallItems.Count == 0) _wallIndex = -1;
        MarkWallSelected();
        UpdateWallCaption();
        WallScrollTo(_wallIndex, animate: false);
        Log.Info($"TV Wallpaper view: {WallShelfKey} {page} strip built, {_wallItems.Count} poster(s), selected {_wallIndex + 1} ({sw.ElapsedMilliseconds} ms)");
    }

    private static bool SameWallItem(object? a, object? b) => (a, b) switch
    {
        (EntryViewModel x, EntryViewModel y) => x.Id == y.Id,
        (PlayNextRowViewModel x, PlayNextRowViewModel y) => x.Id == y.Id,
        (WantCard x, WantCard y) => x.VnId == y.VnId,
        (GsCard x, GsCard y) => x.Id == y.Id,
        (CollectionTile x, CollectionTile y) => x.Id == y.Id,
        _ => false,
    };

    /// <summary>The page's own current item (where the other views are): the selected game, the shown saved title, the last tile…</summary>
    private int WallCurrentIndex(string page)
    {
        Func<object?, bool> match = page switch
        {
            "Library" => o => o is EntryViewModel v && v.Id == _vm.Selected?.Id,
            "Continue" => o => o is PlayNextRowViewModel r && (r.Id == _tvQueueLast || r.Entry is { } e && e.Id == _vm.Selected?.Id),
            "Want" when GsPageShown => o => o is GsCard c && c.Id == _gsFocusId.GetValueOrDefault(TvTab.Want),
            "Want" => o => o is WantCard c && ReferenceEquals(c, _want),
            "Collections" => o => o is CollectionTile t && t.Id == _tvColLast,
            _ => _ => false,
        };
        // Continue: a remembered queue row wins over the selected game (both may be in the queue)
        if (page == "Continue" && _tvQueueLast is Guid ql && _wallItems.FindIndex(b => b.DataContext is PlayNextRowViewModel r && r.Id == ql) is var qi and >= 0) return qi;
        return Math.Max(0, _wallItems.FindIndex(b => match(b.DataContext)));
    }

    private UIElement WallCoverFace(string coverPath, string titlePath, bool entryBadges = false)
    {
        var title = new TextBlock { FontFamily = (FontFamily)FindResource("SerifHeadingFont"), FontStyle = FontStyles.Italic, FontSize = 21, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14), Foreground = (Brush)FindResource("MutedBrush") };
        title.SetBinding(TextBlock.TextProperty, new Binding(titlePath));
        var img = new Image { Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        img.SetBinding(Image.SourceProperty, new Binding(coverPath));
        var g = new Grid { Children = { title, img } };
        if (entryBadges) { g.Children.Add(DemoRibbonFor(0.5, 92)); g.Children.Add(CarouselFavoriteBadge()); }
        return g;
    }

    private void AddWallItem(object data, string tag, UIElement face, string name, double scale = 1, double nativeW = WallPW, double nativeH = WallPH)
    {
        // a larger tile (My Collections) is scaled inside the button: a LayoutTransform on the button would clip its focus ring
        if (Math.Abs(scale - 1) > 0.001 && face is FrameworkElement fe) { fe.Width = nativeW; fe.Height = nativeH; face = new Viewbox { Stretch = Stretch.Uniform, Child = fe }; }
        var b = new Button { Style = (Style)FindResource("TvRailCard"), Tag = tag, DataContext = data, Content = face, Width = nativeW * scale, Height = nativeH * scale, Margin = new Thickness(0, 0, WallGap, 0) };
        AutomationProperties.SetName(b, name);
        b.Click += (_, e) => WallClicked(b);
        b.GotFocus += (_, _) => { if (_wallItems.Contains(b)) WallFocused(b, "focus"); };
        _wallRow!.Children.Add(b);
        _wallItems.Add(b);
    }

    private void MarkWallSelected()
    {
        for (int i = 0; i < _wallItems.Count; i++) AutomationProperties.SetItemStatus(_wallItems[i], i == _wallIndex ? "selected" : "");
    }

    /// <summary>A poster got focus (D-pad, keyboard, mouse or a restore): it becomes the page's selection; the scene follows once it rests.</summary>
    private void WallFocused(FrameworkElement f, string how)
    {
        int i = _wallItems.IndexOf(f as Button ?? new Button());
        if (i < 0) return;
        bool moved = i != _wallIndex;
        if (moved) { _wallMovedAt = Environment.TickCount64; _wallMovedTo = i; } // a click that focused this poster only selects it
        _wallIndex = i;
        if (moved) MarkWallSelected();
        UpdateWallCaption();
        WallScrollTo(i, animate: moved);
        long now = Environment.TickCount64;
        bool rapid = moved && now - _wallLastMove < 470;
        if (moved) _wallLastMove = now;
        switch (f.DataContext)
        {
            case EntryViewModel vm:
                _tvFocus = (vm.Id, "cover");
                foreach (var nearby in _wallItems.Skip(Math.Max(0, i - 4)).Take(10).Select(b => b.DataContext).OfType<EntryViewModel>()) RequestSteamCover(nearby);
                if (!ReferenceEquals(_vm.Selected, vm)) _vm.Selected = vm; // the scene, Details and the game menu follow (rapid moves wait to rest)
                QueueDetailsPrefetch(vm);
                break;
            case PlayNextRowViewModel row:
                _tvFocus = (row.Id, "qposter"); _tvQueueLast = row.Id;
                if (row.Entry is { } qvm && !ReferenceEquals(_vm.Selected, qvm)) _vm.Selected = qvm;
                break;
            case WantCard wc:
                _tvFocus = (null, "wcover");
                if (!ReferenceEquals(_want, wc)) WallSettle(rapid, () => { if (ReferenceEquals(WallSelectedData, wc) && !ReferenceEquals(_want, wc)) ShowWant(wc, keepScroll: true); });
                break;
            case GsCard gc:
                _gsFocusId[TvTab.Want] = gc.Id;
                GsArtFollow(gc); // waits for focus to settle (140 ms) itself
                break;
            case CollectionTile t:
                _tvColLast = t.Id;
                var art = t.Games.OrderByDescending(g => g.EffectiveLastPlayedUtc ?? DateTime.MinValue).FirstOrDefault();
                if (!ReferenceEquals(art, _wallArtEntry))
                {
                    _wallArtEntry = art;
                    WallSettle(rapid, () => { if (ReferenceEquals(WallSelectedData, t) || WallSelectedData is CollectionTile ct && ct.Id == t.Id) UpdateTvArtForSelection(); });
                }
                break;
        }
        if (moved && how != "restore") Log.Info($"TV Wallpaper view: {i + 1} of {_wallItems.Count} '{WallTitleOf(f.DataContext)}' ({how})");
        if (DebugHooks && f is Button db && db.Template?.FindName("Ring", db) is FrameworkElement ring) Log.Info($"Debug wall focus: IsFocused {db.IsFocused}, kb {db.IsKeyboardFocused}, ring opacity {ring.Opacity}, ring size {ring.ActualWidth:0}x{ring.ActualHeight:0}");
        QueueTvHints();
    }

    private object? WallSelectedData => _wallIndex >= 0 && _wallIndex < _wallItems.Count ? _wallItems[_wallIndex].DataContext : null;

    /// <summary>Selection-driven work that is heavier than the caption: at once for a single press, after a short rest while a direction is held.</summary>
    private void WallSettle(bool rapid, Action run)
    {
        _wallSettle ??= new DispatcherTimer(TimeSpan.FromMilliseconds(ArtSettleMs), DispatcherPriority.Background, (_, _) => { _wallSettle!.Stop(); (_wallSettle.Tag as Action)?.Invoke(); }, Dispatcher);
        _wallSettle.Stop();
        if (!rapid) { _wallSettle.Tag = null; run(); return; }
        _wallSettle.Tag = run;
        _wallSettle.Start();
    }

    private static string WallTitleOf(object? o) => o switch
    {
        EntryViewModel v => v.Title, PlayNextRowViewModel r => r.Title, WantCard c => c.Title, GsCard g => g.Title, CollectionTile t => t.Name, _ => "",
    };

    private void UpdateWallCaption()
    {
        if (_wallTitle is null) return;
        var o = WallSelectedData;
        string line = "";
        switch (o)
        {
            case EntryViewModel v: line = WallEntryLine(v); break;
            case PlayNextRowViewModel r:
                line = r.Entry is { } e ? WallEntryLine(e) : r.StateLabel;
                if (_wallItems.Count > 1) line = $"Play Next {_wallIndex + 1} of {_wallItems.Count}" + (line.Length > 0 ? " · " + line : "");
                break;
            case WantCard c:
                line = string.Join(" · ", new[] { c.Item.Released?.Length >= 4 ? c.Item.Released[..4] : null, c.StateText.Length > 0 ? c.StateText : "Saved" }.Where(x => !string.IsNullOrEmpty(x)));
                break;
            case GsCard g: line = string.Join(" · ", new[] { g.Line, GsPlayText(g) }.Where(x => !string.IsNullOrEmpty(x))); break;
            case CollectionTile t: line = CollectionMosaic.CountText(t.Count) + (t.Rule is { } rule ? $" · {rule}" : ""); break;
        }
        _wallTitle.Text = WallTitleOf(o);
        _wallLine!.Text = line;
        _wallLine.Visibility = line.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        bool cont = o is PlayNextRowViewModel;
        _wallActions!.Visibility = cont ? Visibility.Visible : Visibility.Collapsed;
        if (cont) _wallPlay!.IsEnabled = o is PlayNextRowViewModel { CanPlay: true };
        _wallCaption!.Visibility = o is null ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>"Reading · 7 h 36 min" (VN Library) or "12 h 40 min played" (Game Shelf), as the mockups show.</summary>
    private static string WallEntryLine(EntryViewModel v)
    {
        string? play = v.CoverPlayDisplayText;
        if (v.HasStatus && !string.IsNullOrEmpty(play)) return $"{v.StatusText} · {play}";
        if (v.HasStatus) return v.StatusText;
        if (!string.IsNullOrEmpty(play)) return play!.Contains("played", StringComparison.OrdinalIgnoreCase) ? play : $"{play} played";
        return v.EditionCue ?? "Not played yet";
    }

    private string? GsPlayText(GsCard g) => GameEntryFor(g.Id) is { } e ? WallEntryLine(e) : null;

    // ---------- scrolling ----------

    /// <summary>Keeps the selected poster in view with one poster of context on each side (a short glide; Motion Off jumps).</summary>
    private void WallScrollTo(int i, bool animate)
    {
        if (_wallScroll is null || i < 0 || i >= _wallItems.Count) return;
        _wallScroll.UpdateLayout();
        var b = _wallItems[i];
        double step = (b.ActualWidth > 0 ? b.ActualWidth : WallPW) + WallGap;
        double left = _wallRow!.Margin.Left + i * step, right = left + step - WallGap;
        double view = _wallScroll.ViewportWidth, off = _glideTarget();
        if (view <= 0) return;
        double pad = Math.Min(step, Math.Max(0, (view - step) / 2));
        double to = off;
        if (left - pad < off) to = left - pad;
        else if (right + pad + _wallRow.Margin.Right > off + view) to = right + pad + _wallRow.Margin.Right - view;
        to = Math.Clamp(to, 0, Math.Max(0, _wallScroll.ExtentWidth - view));
        if (Math.Abs(to - _wallScroll.HorizontalOffset) < 0.5) { StopWallGlide(); return; }
        if (!animate || !Animate || DebugNoFx("wallglide")) { StopWallGlide(); _wallScroll.ScrollToHorizontalOffset(to); return; }
        _wallGlideTo = to;
        _wallGlide ??= new DispatcherTimer(TimeSpan.FromMilliseconds(15), DispatcherPriority.Render, (_, _) =>
        {
            double cur = _wallScroll.HorizontalOffset, d = _wallGlideTo - cur;
            if (Math.Abs(d) < 1) { _wallScroll.ScrollToHorizontalOffset(_wallGlideTo); StopWallGlide(); return; }
            _wallScroll.ScrollToHorizontalOffset(cur + d * 0.32);
        }, Dispatcher);
        _wallGlide.Tag = true;
        _wallGlide.Start();

        double _glideTarget() => _wallGlide is { IsEnabled: true } ? _wallGlideTo : _wallScroll.HorizontalOffset;
    }

    private void StopWallGlide() => _wallGlide?.Stop();

    // ---------- focus ----------

    /// <summary>Focus the strip's selected poster (or <paramref name="data"/>'s); false when the Wallpaper view isn't showing posters.</summary>
    private bool FocusWall(object? data = null, string how = "restore")
    {
        if (!WallOn) return false;
        RefreshWall();
        if (_wallItems.Count == 0 || _wallHost is not { IsVisible: true } && _wallHost?.Visibility != Visibility.Visible) return false;
        int i = data is null ? _wallIndex : _wallItems.FindIndex(b => ReferenceEquals(b.DataContext, data) || SameWallItem(b.DataContext, data));
        if (i < 0) i = Math.Clamp(_wallIndex, 0, _wallItems.Count - 1);
        var b = _wallItems[i];
        TvRoot.UpdateLayout();
        PadNavigator.SetFocus(b);
        WallFocused(b, how);
        return true;
    }

    /// <summary>FocusTvGame / FocusQueue in the Wallpaper view: Library and Continue posters (by game or Play Next row), Continue's Pick button.</summary>
    private bool WallFocusFor(EntryViewModel? vm, string part, Guid? rowId = null)
    {
        var page = WallPage;
        if (page is not ("Library" or "Continue")) return false;
        if (page == "Continue" && part == "pick")
        {
            EnsureWallHost(); RefreshWall();
            var pick = _wallBar!.Children.OfType<Button>().First(b => b.Tag is "pick");
            PadNavigator.SetFocus(pick); OnTvFocus(pick); return true;
        }
        object? data = page == "Library" ? vm
            : (object?)_vm.PlayNext.FirstOrDefault(r => rowId is Guid g ? r.Id == g : vm is not null && r.Entry?.Id == vm.Id);
        if (FocusWall(data)) return true;
        if (page == "Continue" && _vm.PlayNext.Count == 0 && _wallBar is { IsVisible: true })
        {
            var pick = _wallBar.Children.OfType<Button>().First(b => b.Tag is "pick");
            PadNavigator.SetFocus(pick); OnTvFocus(pick); return true;
        }
        return false;
    }

    private bool InWall(FrameworkElement? f) => f is not null && _wallHost is { Visibility: Visibility.Visible } && _wallRow!.IsAncestorOf(f);
    private bool InWallActions(FrameworkElement? f) => f is not null && _wallActions is { IsVisible: true } && _wallActions.IsAncestorOf(f);

    /// <summary>The page toolbar above the strip (Up from a poster goes there; Down from it comes back).</summary>
    private FrameworkElement? WallToolbar(string page) => page switch
    {
        "Library" => TvFilterBar,
        "Continue" => _wallBar,
        "Want" when GsPageShown => _gsBar,
        "Want" => TvWantToolbar,
        "Collections" => TvCollectionsToolbar,
        _ => null,
    };

    private void FocusWallToolbar(string page)
    {
        if (WallToolbar(page) is not { } bar) return;
        var items = PadNavigator.Collect(bar, null).Where(x => x.IsVisible).ToList();
        if (items.Count == 0) { var tab = TvTabButton(CurrentTvTab); PadNavigator.SetFocus(tab); OnTvFocus(tab); return; }
        var last = _wallBarLast.GetValueOrDefault($"{WallShelfKey}:{page}");
        // the View button by default (the control that brought the user here), else the first
        var target = last is not null && items.Contains(last) ? last
            : items.FirstOrDefault(x => x.Tag is "libview" or "wview" or "colview" or "qview" or "gsview") ?? items[0];
        PadNavigator.SetFocus(target);
        OnTvFocus(target);
        Log.Info($"TV Wallpaper view: Up → toolbar ({AutomationProperties.GetName(target)})");
    }

    // ---------- input ----------

    /// <summary>Controller and arrow keys while the Wallpaper view shows: the strip, its Continue actions, and Down from the toolbar.</summary>
    private bool WallPad(FrameworkElement? f, NavCommand cmd)
    {
        var page = WallPage;
        if (page is null || _wallHost is not { Visibility: Visibility.Visible } || f is null) return false;
        if (InWall(f))
        {
            int i = _wallItems.IndexOf((Button)f);
            switch (cmd)
            {
                case NavCommand.Left or NavCommand.Right:
                    int to = i + (cmd == NavCommand.Right ? 1 : -1);
                    if (to >= 0 && to < _wallItems.Count)
                    {
                        var b = _wallItems[to];
                        PadNavigator.SetFocus(b);
                        WallFocused(b, cmd.ToString());
                        Cue(UiCue.Navigate, "wallpaper strip");
                    }
                    else if (cmd == NavCommand.Right && _wallActions!.IsVisible && _wallPlay!.IsEnabled) { PadNavigator.SetFocus(_wallPlay); QueueTvHints(); }
                    else if (cmd == NavCommand.Right && _wallActions!.IsVisible) { PadNavigator.SetFocus(_wallDetails!); QueueTvHints(); }
                    return true;
                case NavCommand.Up:
                    FocusWallToolbar(page);
                    return true;
                case NavCommand.Down:
                    return true; // the strip is the bottom row
                case NavCommand.Accept:
                    WallActivate((Button)f, "A");
                    return true;
                case NavCommand.Details:
                    WallDetailsSelected(f, "Y");
                    return true;
                case NavCommand.Menu:
                    WallMenu(f);
                    return true;
                case NavCommand.Back:
                    WallBack(f, page);
                    return true;
            }
            return false;
        }
        if (InWallActions(f))
        {
            var acts = new[] { _wallPlay!, _wallDetails! }.Where(x => x.IsVisible && x.IsEnabled).ToList();
            int at = acts.IndexOf((Button)f);
            switch (cmd)
            {
                case NavCommand.Left: if (at > 0) PadNavigator.SetFocus(acts[at - 1]); else FocusWall(); return true;
                case NavCommand.Right: if (at >= 0 && at < acts.Count - 1) PadNavigator.SetFocus(acts[at + 1]); return true;
                case NavCommand.Up: FocusWallToolbar(page); return true;
                case NavCommand.Down: return true;
                case NavCommand.Back: FocusWall(); return true;
                case NavCommand.Details: WallDetailsSelected(f, "Y"); return true;
                case NavCommand.Menu: if (_wallItems.ElementAtOrDefault(_wallIndex) is { } sel) WallMenu(sel); return true;
            }
            return false; // A presses the button
        }
        if (cmd == NavCommand.Down && WallToolbar(page) is { } bar && bar.IsAncestorOf(f) && _wallItems.Count > 0 && _wallBody!.IsVisible)
        {
            // Down from the toolbar: its wrapped second line first, else the poster focused last
            var line = PadNavigator.Move(bar, cmd, null, (_, _) => { });
            if (line is not null) { OnTvFocus(line); return true; }
            _wallBarLast[$"{WallShelfKey}:{page}"] = f;
            FocusWall(null, "Down from the toolbar");
            Log.Info($"TV Wallpaper view: Down from the toolbar → {PadNavigator.DescribeFocus(this)}");
            return true;
        }
        return false;
    }

    private void WallClicked(Button b)
    {
        // a click on another poster selects it (the wallpaper follows); a click on the selected one opens it
        int i = _wallItems.IndexOf(b);
        // the press focused it first (GotFocus ran before Click): it became the selection just now, so this click only selects
        bool justSelected = _wallMovedTo == i && Environment.TickCount64 - _wallMovedAt < 400;
        if (i != _wallIndex || justSelected)
        {
            if (i != _wallIndex) { PadNavigator.SetFocus(b); WallFocused(b, "click"); }
            Log.Info($"TV Wallpaper view: click selects '{WallTitleOf(b.DataContext)}' (a second click opens it)");
            return;
        }
        WallActivate(b, "click");
    }

    /// <summary>A / Enter / click on the selected poster: the page's own action.</summary>
    private void WallActivate(Button b, string how)
    {
        switch (b.DataContext)
        {
            case EntryViewModel vm: TvCoverAccept(vm, b); break;
            case PlayNextRowViewModel row when row.Entry is { } e && row.CanPlay: Launch(e, "TV Mode Play Next (Wallpaper view)"); break;
            case PlayNextRowViewModel row: OpenTvGameMenu(b); break;
            case WantCard c: if (!ReferenceEquals(_want, c)) ShowWant(c, keepScroll: true); OpenWantDetails(c, $"Wallpaper view {how}"); break;
            case GsCard g: OpenGsDetailsForCard(g, b, $"Wallpaper view {how}"); break;
            case CollectionTile t: EnterTvCollection(t.Id); break;
        }
        Log.Info($"TV Wallpaper view: {how} on '{WallTitleOf(b.DataContext)}'");
    }

    private void WallPlaySelected(string how)
    {
        if (WallSelectedData is PlayNextRowViewModel { Entry: { } e, CanPlay: true }) { Launch(e, $"TV Mode Play Next (Wallpaper view, {how})"); Log.Info($"TV Wallpaper view: Play '{e.Title}' ({how})"); }
    }

    private void WallDetailsSelected(FrameworkElement from, string how)
    {
        var sel = _wallItems.ElementAtOrDefault(_wallIndex);
        if (sel is null) return;
        switch (sel.DataContext)
        {
            case EntryViewModel or PlayNextRowViewModel:
                if (TvGameOf(sel) is { } vm) OpenTvDetails(vm, sel.Tag as string ?? "cover", how);
                break;
            case WantCard c: if (!ReferenceEquals(_want, c)) ShowWant(c, keepScroll: true); OpenWantDetails(c, how); break;
            case GsCard g: OpenGsDetailsForCard(g, sel, how); break;
            case CollectionTile: OpenTvCollectionMenu(sel); break;
        }
        Log.Info($"TV Wallpaper view: Details ({how}) on '{WallTitleOf(sel.DataContext)}'");
    }

    private void WallMenu(FrameworkElement f)
    {
        switch (f.DataContext)
        {
            case EntryViewModel or PlayNextRowViewModel: OpenTvGameMenu(f); break;
            case WantCard c: if (!ReferenceEquals(_want, c)) ShowWant(c, keepScroll: true); OpenWantMenu(f, "X"); break;
            case GsCard g: OpenGsCardSheet(g, f); break;
            case CollectionTile: OpenTvCollectionMenu(f); break;
        }
    }

    private void WallBack(FrameworkElement f, string page)
    {
        switch (page)
        {
            case "Collections": PadNavigator.SetFocus(TvDesktopButton); Log.Info("TV My Collections (Wallpaper view): B → header"); break;
            case "Want" when GsPageShown:
                if (_gsFromProfile) GsBackToProfile("B");
                else FocusWallToolbar(page);
                break;
            default: TvBack(f, inTv: true); break;
        }
        QueueTvHints();
    }

    /// <summary>Footer hints for the strip and the Continue actions (null: not in the Wallpaper view).</summary>
    private bool WallHints(FrameworkElement? f, Action<string, string, string, Action> add)
    {
        if (!InWall(f) && !InWallActions(f)) return false;
        Action Cmd(NavCommand c) => () => HandleTvPad(c);
        var sel = WallSelectedData;
        if (InWallActions(f)) add("A", "Enter", ReferenceEquals(f, _wallPlay) ? "Play" : "Details", Cmd(NavCommand.Accept));
        else
            add("A", "Enter", sel switch
            {
                EntryViewModel => S.Settings.TvLaunchSheet ? "Choose" : "Play",
                PlayNextRowViewModel { CanPlay: true } => "Play",
                PlayNextRowViewModel => "Actions",
                CollectionTile => "Show its games",
                _ => "Details",
            }, Cmd(NavCommand.Accept));
        if (sel is EntryViewModel or PlayNextRowViewModel { Entry: not null }) add("Y", "I", "Details", Cmd(NavCommand.Details));
        if (sel is CollectionTile) add("Y", "I", "Collection menu", Cmd(NavCommand.Details));
        add("X", "Menu", sel is EntryViewModel or PlayNextRowViewModel ? "Game menu" : sel is CollectionTile ? "" : "Actions", Cmd(NavCommand.Menu));
        add("LB", "Ctrl+Shift+Tab", "", Cmd(NavCommand.PrevTab));
        add("RB", "Ctrl+Tab", "", Cmd(NavCommand.NextTab));
        add("B", "Esc", "Back", Cmd(NavCommand.Back));
        return true;
    }
}
