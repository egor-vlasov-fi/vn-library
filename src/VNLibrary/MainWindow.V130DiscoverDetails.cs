using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Input;
using VNLibrary.Core.Models;
using VNLibrary.Core.Vndb;
using VNLibrary.Services;
using VNLibrary.ViewModels;

namespace VNLibrary;

/// <summary>
/// v1.30 Details for a Discover suggestion (reference: _work\v1.30\refs\discover-details-lantern-beyond.jpeg). Upper part: the
/// title, a short synopsis, actions and its own screenshots over its artwork; lower part: the suggestions rail, where Left /
/// Right switch titles. Up goes to the actions, Right from the actions to the screenshots (Left / Right browse them, A opens
/// the shared viewer). B from a child view returns to its opener; B from Details returns to the same title in the normal rail.
/// Every load is tagged with the title it was for, so a late answer never shows another title's synopsis, art or screenshots.
/// </summary>
public partial class MainWindow
{
    private const double DdW = 150, DdH = 214, DdPitch = DdW + 26;
    private bool TvDdOpen => TvDdPage.Visibility == Visibility.Visible;
    private List<int> _ddOrder = [];
    private int _ddIndex, _ddVersion;
    private readonly Dictionary<string, Task<VndbVn?>> _ddVn = new(StringComparer.OrdinalIgnoreCase);
    private List<VndbImage> _ddShots = [];
    private bool _ddReadMore;
    /// <summary>v1.31 the whole synopsis, and whether the preview had to be cut (Read more then shows it all).</summary>
    private string _ddSynFull = "";
    private bool _ddSynCut;
    /// <summary>v1.31 the titles Details steps through: Discover's results (in rail order) or the Want to read shelf.</summary>
    private List<Views.DiscoverRow> _ddList = [];
    /// <summary>v1.31 Details for saved titles (Want to read): cached data first, Manage saved title, back to the shelf.</summary>
    private bool _ddWant;
    private Views.DiscoverRow? DdRow => _ddIndex >= 0 && _ddIndex < _ddList.Count ? _ddList[_ddIndex] : null;

    private void OpenTvDiscoverDetails(Views.DiscoverRow r, string how)
    {
        if (TvDdOpen || _dPool.Count == 0) return;
        int pool = _dPool.IndexOf(r);
        if (pool < 0) return;
        _ddOrder = _dOrder.Count == _dPool.Count ? _dOrder.ToList() : Enumerable.Range(0, _dPool.Count).ToList();
        _ddIndex = Math.Max(0, _ddOrder.IndexOf(pool));
        _ddList = _ddOrder.Select(i => _dPool[i]).ToList();
        _ddWant = false;
        OpenDdPage();
        Log.Info($"TV Discover: Details for {r.Result.Vn.Id} '{r.Title}' ({how}); {_ddOrder.Count} suggestion(s)");
    }

    /// <summary>v1.31 Want to read: the same Details screen for a saved title, stepping through the shelf.</summary>
    private void OpenWantDetails(WantCard? c, string how)
    {
        if (TvDdOpen || c is null || _wantCards.Count == 0) return;
        _ddList = _wantCards.Select(w => WantDdRow(w.Item)).ToList();
        _ddIndex = Math.Max(0, _wantCards.IndexOf(c));
        _ddWant = true;
        OpenDdPage();
        Log.Info($"TV Want to read: Details for {c.VnId} '{c.Title}' ({how}); {_ddList.Count} saved");
    }

    /// <summary>A saved title as a Details row (its poster — the user's own when set — and what was saved; nothing fetched).</summary>
    private Views.DiscoverRow WantDdRow(WantToReadItem i)
    {
        var vn = new Core.Vndb.DiscoverVn(i.VnId, i.Title) { AltTitle = i.AltTitle, Released = i.Released, Languages = i.Languages, ImageUrl = i.ImageUrl, Rating = i.Rating, VoteCount = i.VoteCount, LengthCategory = i.LengthCategory, LengthMinutes = i.LengthMinutes };
        return new Views.DiscoverRow { Result = new Core.Vndb.DiscoverResult(vn, 0, i.Reason ?? "", WantLinks(i).Matches.Count > 0), Cover = Wishlist.Cover(i, 460), IsSaved = true };
    }

    private void OpenDdPage()
    {
        BuildDdRail();
        if (!_ddHooked) { _ddHooked = true; TvDdPage.SizeChanged += (_, _) => { if (TvDdOpen) { FitDdSynopsis(); LayoutDdBacking(); } }; }
        TvDdPage.Visibility = Visibility.Visible;
        ShowDd();
        Cue(UiCue.Confirm, "Discover details opened");
        if (Animate) PanelEntrance(TvDdCard, 170, 12);
        Dispatcher.BeginInvoke(() => { FocusDdRail(); QueueTvHints(); }, DispatcherPriority.Loaded);
    }

    /// <summary>B: back on the same title in the normal rail (brought into view if it was off screen); filters and results kept.</summary>
    private void CloseTvDiscoverDetails(string how)
    {
        if (!TvDdOpen) return;
        _ddVersion++;
        var shown = DdRow;
        TvDdPage.Visibility = Visibility.Collapsed;
        TvDdRail.Children.Clear(); TvDdShots.Children.Clear(); TvDdArt.Source = null;
        Cue(UiCue.Back, "Discover details closed");
        if (_ddWant)
        {
            // v1.31 back on the shelf, on the title that was shown
            var card = _wantCards.FirstOrDefault(c => c.VnId == shown?.Result.Vn.Id) ?? _want;
            Dispatcher.BeginInvoke(() => { FocusWantCard(card); QueueTvHints(); }, DispatcherPriority.Loaded);
            Log.Info($"TV Want to read: Details closed ({how}) → '{card?.Title}' on the shelf");
            return;
        }
        int pool = shown is null ? -1 : _dPool.IndexOf(shown);
        if (pool < 0) pool = _ddOrder.ElementAtOrDefault(_ddIndex);
        int v = TvDiscoverVisible;
        int seq = -1;
        for (int k = _dStart; k < Math.Min(_dSeq.Count, _dStart + v); k++) if (_dSeq[k] == pool) { seq = k; break; }
        if (seq < 0)
        {
            // Not in view: the rail moves so that title is first (no new posters are built for it if it's already in the strip).
            seq = _dSeq.FindIndex(_dStart, x => x == pool);
            if (seq < 0) { _dSeq.Add(pool); TvDiscoverStrip.Children.Add(BuildTvDiscoverPoster(_dPool[pool])); RefreshTvDiscoverBadges(); seq = _dSeq.Count - 1; }
            if (_dSeq.Count < seq + v) AppendTvDiscover(seq + v - _dSeq.Count);
            _dStart = seq;
            GlideTvDiscover();
        }
        _dFocus = seq;
        UpdateTvDiscoverFocusable();
        Dispatcher.BeginInvoke(() => { FocusTvDiscoverPoster(_dFocus); QueueTvHints(); }, DispatcherPriority.Loaded);
        Log.Info($"TV Discover: Details closed ({how}) → '{_dPool[pool].Title}' in the rail (poster {seq - _dStart + 1} of the view)");
    }

    // ---------- The lower rail ----------

    private void BuildDdRail()
    {
        TvDdRail.Children.Clear();
        for (int i = 0; i < _ddList.Count; i++)
        {
            var r = _ddList[i];
            var face = new Grid { Background = (Brush)FindResource("T_B30E0A0B") };
            if (r.HasCover)
            {
                var img = new Image { Stretch = Stretch.UniformToFill };
                img.SetBinding(Image.SourceProperty, new System.Windows.Data.Binding(nameof(Views.DiscoverRow.Cover)) { Source = r });
                face.Children.Add(img);
            }
            else face.Children.Add(new TextBlock { Text = r.Title, FontSize = 18, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10), Foreground = (Brush)FindResource("T_FFEADFD9") });
            int idx = i;
            var b = new Button { Style = (Style)FindResource("TvCover"), Width = DdW, Height = DdH, Tag = "ddrail", Content = face, DataContext = r };
            System.Windows.Automation.AutomationProperties.SetName(b, $"Suggestion: {r.Title}");
            b.Click += (_, _) => { if (idx != _ddIndex) { _ddIndex = idx; ShowDd(); FocusDdRail(); } else FocusDdActions(); };
            var title = new TextBlock { Text = r.Title, FontSize = 19, Margin = new Thickness(0, 10, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center, Foreground = (Brush)FindResource("T_FFF8F1EC") };
            var bar = new Border { Height = 3, CornerRadius = new CornerRadius(1.5), Margin = new Thickness(6, 6, 6, 0), Opacity = 0 };
            bar.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
            TvDdRail.Children.Add(new StackPanel { Width = DdW, Margin = new Thickness(0, 0, DdPitch - DdW, 0), Children = { b, title, bar } });
        }
    }

    private Button? DdRailButton(int i) => (TvDdRail.Children.Cast<UIElement>().ElementAtOrDefault(i) as StackPanel)?.Children[0] as Button;

    private void FocusDdRail()
    {
        if (DdRailButton(_ddIndex) is { } b) PadNavigator.SetFocus(b);
        QueueTvHints();
    }

    /// <summary>The current title second from the left (as in the reference), gliding with the strip's motion setting.</summary>
    private void PlaceDdRail()
    {
        for (int i = 0; i < TvDdRail.Children.Count; i++)
            if (TvDdRail.Children[i] is StackPanel sp && sp.Children[2] is Border bar) bar.Opacity = i == _ddIndex ? 1 : 0;
        double to = -Math.Max(0, _ddIndex - 1) * DdPitch;
        int ms = Motion.StripGlide(TvMotion);
        if (ms == 0) { TvDdRail.BeginAnimation(Canvas.LeftProperty, null); Canvas.SetLeft(TvDdRail, to); return; }
        TvDdRail.BeginAnimation(Canvas.LeftProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = MotionEase });
    }

    // ---------- The upper part: one title ----------

    private void ShowDd()
    {
        if (DdRow is not { } r) return;
        int version = ++_ddVersion;
        string id = r.Result.Vn.Id;
        _ddReadMore = false;
        _ddSynFull = ""; _ddSynCut = false; _ddFailed = false;
        TvDdSynScroll.ScrollToTop();
        TvDdCount.Text = _ddWant ? $"{_ddIndex + 1} of {_ddList.Count} saved" : $"{_ddIndex + 1} of {_ddOrder.Count} suggestions";
        TvDdCrumb.Text = _ddWant ? "Want to read  /  Details" : "Discover  /  Details";
        TvDdRailHead.Text = _ddWant ? "Want to read" : "Suggestions";
        TvDdTitle.Text = r.Title;
        TvDdTags.Text = r.Reason;
        TvDdSynopsis.Text = "Getting the synopsis from VNDB…";
        TvDdSynScroll.MaxHeight = 160;
        TvDdArt.Source = TvDiscoverCover(r); // the cover until a wide screenshot is ready
        TvDdArt.Opacity = 0.55;
        _ddShots = [];
        ShowDdShotsLoading();
        BuildDdActions(r, null);
        PlaceDdRail();
        Dispatcher.BeginInvoke(() => { if (version == _ddVersion) LayoutDdBacking(); }, DispatcherPriority.Loaded);
        if (_ddWant && Wishlist.Get(id) is { DetailsUtc: not null } saved) { ShowDdSaved(r, saved, version); QueueTvHints(); return; } // v1.31 offline first
        if (!_ddVn.TryGetValue(id, out var task) || task.IsFaulted) _ddVn[id] = task = FetchDdVn(id);
        task.ContinueWith(t =>
        {
            if (version != _ddVersion || !TvDdOpen) return; // another title is shown now: drop this answer
            var vn = t.IsCompletedSuccessfully ? t.Result : null;
            if (vn is null)
            {
                bool failed = t.IsFaulted;
                TvDdSynopsis.Text = failed ? "VNDB can't be reached right now. The title, its cover and the actions still work." : "No synopsis on VNDB.";
                TvDdShots.Children.Clear();
                TvDdShotsHead.Visibility = Visibility.Visible;
                TvDdShotsHead.Text = "Screenshots";
                TvDdShotsNote.Text = failed ? "Couldn't load screenshots: VNDB can't be reached. Retry is with the actions." : "VNDB has no entry details for this title.";
                if (failed) _ddVn.Remove(id); // the next visit (or Retry) asks again
                _ddFailed = failed;
                BuildDdActions(r, null);
                Log.Info($"TV Discover details: {id} {(failed ? "failed to load" : "has no details")}");
                return;
            }
            _ddFailed = false;
            var tags = vn.Tags.Where(x => x.Spoiler == 0 && x.Category == "cont").OrderByDescending(x => x.Rating).Take(3).Select(x => x.Name).ToList();
            TvDdTags.Text = tags.Count > 0 ? string.Join("  ·  ", tags) : r.Reason;
            string syn = Core.Vndb.VndbText.Clean(vn.Description);
            _ddSynFull = syn.Length > 0 ? syn : "No synopsis on VNDB."; // only what VNDB gives: a short description stays short
            TvDdSynopsis.Text = _ddSynFull;
            BuildDdActions(r, syn);
            // The preview is measured once the title, tags and actions have their real size at this width and UI size.
            Dispatcher.BeginInvoke(() => { if (version != _ddVersion) return; FitDdSynopsis(); BuildDdActions(r, syn); LayoutDdBacking(); }, DispatcherPriority.Loaded);
            ShowDdShots(vn.Id, vn.Screenshots, version);
        }, TaskScheduler.FromCurrentSynchronizationContext());
        QueueTvHints();
    }

    /// <summary>
    /// v1.31 a saved title from what Want to read keeps (works offline): facts, synopsis, its screenshots (thumbnails from the cache,
    /// fetched as needed), and its background — the user's own, framed, when set.
    /// </summary>
    private void ShowDdSaved(Views.DiscoverRow r, WantToReadItem i, int version)
    {
        var facts = new List<string>();
        if (i.Developers.Count > 0) facts.Add(string.Join(", ", i.Developers.Take(2)));
        if (i.LengthCategory is int lc) facts.Add(VndbDiscovery.LengthName(lc));
        if (i.Rating is double rt) facts.Add($"Rated {rt / 10:0.0}");
        TvDdTags.Text = facts.Count > 0 ? string.Join("  ·  ", facts) : r.Reason;
        _ddSynFull = i.Description is { Length: > 0 } d ? d : "VNDB has no synopsis for this work.";
        TvDdSynopsis.Text = _ddSynFull;
        BuildDdActions(r, i.Description);
        Dispatcher.BeginInvoke(() => { if (version != _ddVersion) return; FitDdSynopsis(); BuildDdActions(r, i.Description); LayoutDdBacking(); }, DispatcherPriority.Loaded);
        bool own = i.BackgroundArt is { } ba && File.Exists(Path.Combine(S.Paths.Root, ba.File));
        ShowDdShots(i.VnId, i.Screenshots, version, heroFromList: !own);
        if (own)
        {
            var own2 = i.BackgroundArt!;
            var full = Path.Combine(S.Paths.Root, own2.File);
            double aspect = TvDdArtHost.ActualWidth > 0 && TvDdArtHost.ActualHeight > 0 ? TvDdArtHost.ActualWidth / TvDdArtHost.ActualHeight : 2.6;
            Task.Run(() => Art.Load(full, 2400)).ContinueWith(a =>
            {
                if (version != _ddVersion || a.Result is not { } src) return;
                TvDdArt.Source = Art.Framed(src, aspect, own2.Framing, 1800); TvDdArt.Opacity = 1;
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }
        Log.Info($"TV Want to read details: {i.VnId} from the saved data ({(own ? "own background" : "automatic background")}, {i.Screenshots.Count} screenshot(s) known)");
    }

    /// <summary>v1.31 Manage saved title from Details (the same sheet as the shelf's X); focus comes back to Details.</summary>
    private void OpenDdWantMenu(FrameworkElement anchor)
    {
        if (DdRow is not { } r || _wantCards.FirstOrDefault(c => c.VnId == r.Result.Vn.Id) is not { } card) return;
        if (!ReferenceEquals(_want, card)) ShowWant(card, keepScroll: true);
        OpenWantMenu(anchor, "Details");
    }

    private static async Task<VndbVn?> FetchDdVn(string id)
    {
        // Verification only (debug-window launches): VNLIBRARY_DEBUG_DD_FAIL=1 fails like an unreachable VNDB.
        if (Environment.GetEnvironmentVariable("VNLIBRARY_DEBUG_WINDOW") is { Length: > 0 } && Environment.GetEnvironmentVariable("VNLIBRARY_DEBUG_DD_FAIL") == "1")
        {
            await Task.Delay(300);
            throw new VndbException(VndbErrorKind.Offline, "VNDB couldn't be reached (simulated for testing)");
        }
        return await App.Services.Vndb.GetVnAsync(id);
    }

    /// <summary>Permitted screenshots (the library's content filter); thumbnails load as needed, full size only in the viewer.</summary>
    private void ShowDdShots(string vnId, IReadOnlyList<VndbImage> all, int version, bool heroFromList = true)
    {
        _ddShots = ScreenshotPicker.Gallery(all).ToList();
        TvDdShots.Children.Clear();
        TvDdShotsHead.Visibility = Visibility.Visible;
        TvDdShotsHead.Text = _ddShots.Count == 0 ? "Screenshots" : _ddShots.Count == 1 ? "Screenshots  ·  1 picture" : $"Screenshots  ·  {_ddShots.Count} pictures";
        // v1.31 three different states: none on VNDB, none that the artwork filters allow, or pictures
        TvDdShotsNote.Text = all.Count == 0 ? "VNDB has no screenshots for this title."
            : _ddShots.Count == 0 ? $"None of its {all.Count} screenshots pass your artwork filters." : "";
        Log.Info($"TV Discover details: {vnId} screenshots {_ddShots.Count} shown of {all.Count}");
        for (int i = 0; i < _ddShots.Count; i++)
        {
            var s = _ddShots[i];
            var img = new Image { Stretch = Stretch.UniformToFill };
            var tile = new Grid();
            tile.Children.Add(new Border { CornerRadius = new CornerRadius(10), ClipToBounds = true, Background = (Brush)FindResource("T_B30E0A0B"), Child = img });
            tile.Children.Add(new TextBlock { FontSize = 18, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed, Foreground = (Brush)FindResource("T_FFEADFD9") });
            var b = new Button { Style = (Style)FindResource("TvFrame"), Tag = "ddshot", Width = 300, Height = 170, Margin = new Thickness(0, 0, 22, 0), Padding = new Thickness(0), Content = tile };
            System.Windows.Automation.AutomationProperties.SetName(b, $"Screenshot {i + 1} of {_ddShots.Count}");
            int at = i;
            b.Click += (_, _) => OpenDdViewer(at, b);
            b.Visibility = i < 3 ? Visibility.Visible : Visibility.Collapsed;
            TvDdShots.Children.Add(b);
            if (i < 3) LoadDdThumb(s, img, version);
        }
        // Wide artwork: the first screenshot the backdrop rule allows (fetched now: it is what the page shows).
        if (heroFromList && ScreenshotPicker.HeroCandidate(all) is { } hero)
            S.Screenshots.GetAsync(hero.Url).ContinueWith(t =>
            {
                if (version != _ddVersion || !t.IsCompletedSuccessfully || t.Result is not { } p) return;
                Task.Run(() => Art.Load(p, 1600)).ContinueWith(a => { if (version == _ddVersion && a.Result is { } bmp) { TvDdArt.Source = bmp; TvDdArt.Opacity = 1; } }, TaskScheduler.FromCurrentSynchronizationContext());
            }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private void LoadDdThumb(VndbImage s, Image img, int version)
    {
        if (s.Thumbnail is not { } url) return;
        S.Screenshots.GetAsync(url).ContinueWith(t =>
        {
            if (version != _ddVersion) { Log.Info($"TV Discover details: thumb {url} dropped (title changed)"); return; } // never show another title's picture
            if (!t.IsCompletedSuccessfully || t.Result is not { } p) { DdThumbNote(img, "Couldn't load"); return; }
            Task.Run(() => Art.Load(p, 400)).ContinueWith(a => { if (version != _ddVersion) return; if (a.Result is { } bmp) img.Source = bmp; else DdThumbNote(img, "Couldn't load"); }, TaskScheduler.FromCurrentSynchronizationContext());
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private static void DdThumbNote(Image img, string text)
    {
        if (img.Parent is Border { Parent: Grid g } && g.Children.OfType<TextBlock>().FirstOrDefault() is { } t) { t.Text = text; t.Visibility = Visibility.Visible; }
    }

    /// <summary>v1.31 while the title's gallery is fetched: the heading and three quiet placeholder tiles (not focusable).</summary>
    private void ShowDdShotsLoading()
    {
        TvDdShots.Children.Clear();
        TvDdShotsHead.Visibility = Visibility.Visible;
        TvDdShotsHead.Text = "Screenshots";
        TvDdShotsNote.Text = "Loading screenshots…";
        for (int i = 0; i < 3; i++)
            TvDdShots.Children.Add(new Border { Width = 300, Height = 170, Margin = new Thickness(0, 0, 22, 0), CornerRadius = new CornerRadius(10), Background = new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF)) });
    }

    private bool _ddFailed, _ddHooked;

    /// <summary>
    /// v1.31 as many synopsis lines as fit between the tags and the actions (2–7), the preview cut at a word with "…" by measuring
    /// at the real width and UI size; Read more shows all of it.
    /// </summary>
    private void FitDdSynopsis()
    {
        if (_ddSynFull.Length == 0) return;
        const double lh = 40;
        double room = 0;
        if (TvDdInfo.Parent is Grid host)
            room = host.ActualHeight - TvDdTitle.ActualHeight - TvDdTitle.Margin.Top - TvDdTags.ActualHeight - TvDdTags.Margin.Top - TvDdSynScroll.Margin.Top
                   - Math.Max(76, TvDdActions.ActualHeight) - TvDdActions.Margin.Top - 8;
        int lines = Math.Clamp((int)Math.Floor(room / lh), 2, 7);
        if (_ddReadMore)
        {
            // The whole synopsis in the same room (whole lines, the actions stay in view); the right stick / Up scroll it, and a
            // soft lower edge says there is more.
            TvDdSynopsis.Text = _ddSynFull;
            TvDdSynScroll.MaxHeight = Math.Max(lines, 3) * lh + 4;
            TvDdSynScroll.OpacityMask = new LinearGradientBrush(new GradientStopCollection { new(Colors.Black, 0), new(Colors.Black, 0.82), new(Color.FromArgb(0x30, 0, 0, 0), 1) }, 90);
            return;
        }
        TvDdSynScroll.OpacityMask = null;
        double width = TvDdSynopsis.ActualWidth > 50 ? TvDdSynopsis.ActualWidth : TvDdInfo.MaxWidth - 2;
        var (preview, cut) = Controls.SynopsisFit.Fit(_ddSynFull, TvDdSynopsis, width, lines);
        TvDdSynopsis.Text = preview;
        _ddSynCut = cut;
        TvDdSynScroll.MaxHeight = lines * lh + 4;
        Log.Info($"TV Discover details: synopsis {(cut ? $"cut to {lines} line(s)" : "complete")} at width {width:0} (room {room:0})");
    }

    /// <summary>v1.31 the dark backing reaches past the text column (measured) and then blends into the art, whatever the art's brightness.</summary>
    private void LayoutDdBacking()
    {
        double w = TvDdArtHost.ActualWidth;
        if (w <= 0 || TvDdBacking.Background is not LinearGradientBrush br) return;
        double right;
        try { right = TvDdInfo.TranslatePoint(new Point(TvDdInfo.ActualWidth, 0), TvDdArtHost).X; } catch (InvalidOperationException) { return; }
        double solid = Math.Clamp((right + 40) / w, 0.2, 0.9), blend = Math.Clamp((right + 460) / w, solid + 0.05, 0.98);
        if (br.IsFrozen) TvDdBacking.Background = br = br.Clone();
        br.GradientStops[1].Offset = solid; br.GradientStops[2].Offset = blend;
    }

    /// <summary>Three screenshots show at a time; Left / Right past the edge show the next ones (loaded then).</summary>
    private void ShowDdShotWindow(int first)
    {
        var tiles = TvDdShots.Children.OfType<Button>().ToList();
        first = Math.Clamp(first, 0, Math.Max(0, tiles.Count - 3));
        for (int i = 0; i < tiles.Count; i++)
        {
            bool show = i >= first && i < first + 3;
            tiles[i].Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (show && tiles[i].Content is Grid { Children: [Border { Child: Image { Source: null } img }, ..] }) LoadDdThumb(_ddShots[i], img, _ddVersion);
        }
    }

    private void OpenDdViewer(int index, Button from)
    {
        if (_ddShots.Count == 0) return;
        _focusBeforeOverlay = from;
        _viewerEntryId = Guid.Empty; // not a library edition
        _viewerWantId = DdRow?.Result.Vn.Id; // v1.31 artwork actions when this title is saved
        UpdateViewerArtActions();
        _viewerItems = _ddShots.Select(g => new ViewerItem(g, null)).ToList();
        _viewerIndex = Math.Clamp(index, 0, _viewerItems.Count - 1);
        ViewerOverlay.Visibility = Visibility.Visible;
        if (Animate) PanelEntrance(ViewerOverlay, 150, 0);
        ResetViewerChrome();
        ViewerSetBanner.Visibility = Visibility.Collapsed;
        PadNavigator.SetFocus(ViewerClose);
        ShowViewerImage();
        QueueTvHints();
        Log.Info($"Viewer: Discover screenshots {_viewerIndex + 1}/{_viewerItems.Count} for {DdRow?.Result.Vn.Id}");
    }

    private void BuildDdActions(Views.DiscoverRow r, string? synopsis)
    {
        var keep = PadNavigator.FocusOf(this) is FrameworkElement { Tag: string k } f && TvDdActions.IsAncestorOf(f) ? k : null;
        TvDdActions.Children.Clear();
        string id = r.Result.Vn.Id;
        bool saved = Wishlist.Contains(id);
        var mine = LibraryEditionsOf(id);
        void Add(string key, object text, string name, bool primary, Action run)
        {
            var b = new Button { Style = (Style)FindResource(primary ? "TvAccentButton" : "TvButton"), Tag = "dd" + key, Content = text, Height = 62, FontSize = 23, Padding = new Thickness(26, 0, 26, 0), Margin = new Thickness(0, 0, 16, 14),
                VerticalContentAlignment = VerticalAlignment.Center };
            System.Windows.Automation.AutomationProperties.SetName(b, name);
            if (key == "save") b.Width = 300; // v1.31 one width for both labels (the two styles differ slightly in size)
            b.Click += (_, _) => run();
            TvDdActions.Children.Add(b);
        }
        if (_ddWant)
        {
            // v1.31 a saved title: its main action (as on the shelf's panel), Read more, Manage saved title (link, import, artwork,
            // remove), Open on VNDB.
            var card = _wantCards.FirstOrDefault(c => c.VnId == id);
            if (card is not null)
            {
                var (matches, importable) = WantLinks(card.Item);
                var primary = WantPage.Primary(matches.Count, importable.Count, card.Item.SteamAppIds.Count);
                string ptext = primary switch { WantPrimary.OpenInLibrary => "Open in Library", WantPrimary.ImportFromSteam => "Import from Steam…", WantPrimary.ViewOnSteam => "View on Steam", _ => "Open on VNDB" };
                Add("wprimary", ptext, ptext, true, () => { if (!ReferenceEquals(_want, card)) ShowWant(card, keepScroll: true); if (primary == WantPrimary.OpenInLibrary) CloseTvDiscoverDetails("Open in Library"); WantPrimary_Click(this, new RoutedEventArgs()); });
                if (synopsis is { Length: > 0 } && (_ddReadMore || _ddSynCut))
                    Add("more", _ddReadMore ? "Show less" : "Read more", "Read more of the synopsis", false, ToggleDdReadMore);
                Add("manage", "Manage saved title", "Manage saved title", false, () => { if (TvDdActions.Children.OfType<Button>().FirstOrDefault(b => b.Tag as string == "ddmanage") is { } mb) OpenDdWantMenu(mb); });
                // Open on VNDB / View on Steam stay one press away in Manage saved title (four buttons would wrap at Large UI)
            }
            if (keep is not null && TvDdActions.Children.OfType<Button>().FirstOrDefault(b => b.Tag as string == keep) is { } wagain)
                Dispatcher.BeginInvoke(() => PadNavigator.SetFocus(wagain), DispatcherPriority.Loaded);
            return;
        }
        // v1.31 both labels are laid out (one hidden), so the button keeps one width and the actions never move when it toggles
        var both = new Grid();
        both.Children.Add(new TextBlock { Text = "Save to Want to read", Visibility = saved ? Visibility.Hidden : Visibility.Visible, HorizontalAlignment = HorizontalAlignment.Center });
        both.Children.Add(new TextBlock { Text = "Saved · Remove", Visibility = saved ? Visibility.Visible : Visibility.Hidden, HorizontalAlignment = HorizontalAlignment.Center });
        Add("save", new Viewbox { Child = both, Stretch = Stretch.None }, saved ? $"Remove {r.Title} from Want to read" : $"Save {r.Title} to Want to read", !saved, () =>
        {
            _discover?.ToggleSave(r); RefreshTvDiscoverBadges(); UpdateWishlistCount();
            Log.Info($"TV Discover details: {(Wishlist.Contains(id) ? "saved" : "removed")} {id}");
            BuildDdActions(r, synopsis);
        });
        if (synopsis is { Length: > 0 } && (_ddReadMore || _ddSynCut))
            Add("more", _ddReadMore ? "Show less" : "Read more", "Read more of the synopsis", false, ToggleDdReadMore);
        if (mine.FirstOrDefault() is { } play) // an edition in the library (Launch reports a missing game itself)
            Add("play", "Play", $"Play {play.Title}", false, () => Launch(play, "Discover details (TV)"));
        if (mine.Count > 0)
        {
            var e = mine.FirstOrDefault(x => _queue.Contains(x.Id)) ?? mine[0];
            if (!_queue.Contains(e.Id)) Add("queue", "Add to Play Next", "Add to Play Next", false, () => { AddToPlayNext(e, "Discover details (TV)"); BuildDdActions(r, synopsis); });
        }
        Add("vndb", "Open on VNDB", "Open on VNDB in the browser", false, () => _discover?.OpenOnVndb(r));
        // v1.31 last, so it never moves the other actions
        if (_ddFailed) Add("retry", "Retry", "Retry loading from VNDB", false, () => { Log.Info("TV Discover details: Retry"); ShowDd(); Dispatcher.BeginInvoke(FocusDdActions, DispatcherPriority.Loaded); });

        if (mine.FirstOrDefault(e => e.Model.SteamAppId is int) is { Model.SteamAppId: int app })
            Add("steam", "View on Steam", "View on Steam in the browser", false, () =>
            {
                Log.Info($"TV Discover details: opening the Steam store page of app {app}");
                try { Process.Start(new ProcessStartInfo($"https://store.steampowered.com/app/{app}/") { UseShellExecute = true })?.Dispose(); } catch (Exception ex) { Log.Warn(ex.Message); }
            });
        Dispatcher.BeginInvoke(() =>
        {
            try
            {
                // v1.31 one row only (Large UI / 4K: the text column is narrow): a secondary action that wrapped is hidden here — it
                // stays in X Actions on the rail — so nothing sits clipped under the separator where focus could land unseen.
                foreach (var b in TvDdActions.Children.OfType<Button>().Where(b => b.Tag is "ddvndb" or "ddsteam" or "ddqueue" or "ddmanage").ToList())
                    if (b.IsVisible && b.TranslatePoint(new Point(), TvDdActions).Y > 4) { b.Visibility = Visibility.Collapsed; Log.Info($"TV Discover details: {b.Tag} moved to X Actions (no room on the row)"); }
                Log.Info("TV Discover details: actions " + string.Join(" | ", TvDdActions.Children.OfType<Button>().Where(b => b.IsVisible).Select(b => $"{b.Tag} x{b.TranslatePoint(new Point(), TvDdActions).X:0} w{b.ActualWidth:0} h{b.ActualHeight:0}")));
            }
            catch (InvalidOperationException) { }
        }, DispatcherPriority.Loaded);
        if (keep is not null && TvDdActions.Children.OfType<Button>().FirstOrDefault(b => b.Tag as string == keep) is { } again)
            Dispatcher.BeginInvoke(() => PadNavigator.SetFocus(again), DispatcherPriority.Loaded);
    }

    private void ToggleDdReadMore()
    {
        _ddReadMore = !_ddReadMore;
        FitDdSynopsis(); // open: the whole synopsis, scrollable; closed: the measured preview again
        TvDdSynScroll.ScrollToTop();
        TvDdShots.Parent.SetValue(VisibilityProperty, _ddReadMore ? Visibility.Hidden : Visibility.Visible);
        if (TvDdActions.Children.OfType<Button>().FirstOrDefault(b => b.Tag as string == "ddmore") is { } m) m.Content = _ddReadMore ? "Show less" : "Read more";
        Log.Info($"TV Discover details: synopsis {(_ddReadMore ? "expanded" : "collapsed")}");
        QueueTvHints();
    }

    private void FocusDdActions()
    {
        if (TvDdActions.Children.OfType<Button>().FirstOrDefault() is { } b) PadNavigator.SetFocus(b);
        QueueTvHints();
    }

    // ---------- Input ----------

    private void HandleTvDdPad(NavCommand cmd)
    {
        var f = PadNavigator.FocusOf(this) as FrameworkElement;
        string tag = f?.Tag as string ?? "";
        var actions = TvDdActions.Children.OfType<Button>().Where(b => b.Visibility == Visibility.Visible).ToList(); // v1.31 hidden (no room) skipped
        var shots = TvDdShots.Children.OfType<Button>().ToList();
        if (cmd == NavCommand.Back)
        {
            if (_ddReadMore) { ToggleDdReadMore(); if (actions.FirstOrDefault(b => b.Tag as string == "ddmore") is { } m) PadNavigator.SetFocus(m); return; }
            CloseTvDiscoverDetails("B");
            return;
        }
        if (cmd is NavCommand.PrevTab or NavCommand.NextTab) return; // Details first: the tabs stay where they are
        if (tag == "ddrail")
        {
            switch (cmd)
            {
                case NavCommand.Left or NavCommand.Right:
                    int to = Math.Clamp(_ddIndex + (cmd == NavCommand.Right ? 1 : -1), 0, _ddList.Count - 1);
                    if (to != _ddIndex) { _ddIndex = to; ShowDd(); FocusDdRail(); }
                    return;
                case NavCommand.Up: FocusDdActions(); return;
                case NavCommand.Accept: FocusDdActions(); return;
                case NavCommand.Menu:
                    if (_ddWant) { if (DdRailButton(_ddIndex) is { } wb) OpenDdWantMenu(wb); return; } // v1.31 Manage saved title
                    if (DdRow is { } r && DdRailButton(_ddIndex) is { } b) OpenTvDiscoverSheet(r, b);
                    return;
            }
            return;
        }
        if (tag == "ddshot")
        {
            int i = shots.IndexOf((Button)f!);
            int firstShown = shots.FindIndex(s => s.IsVisible);
            switch (cmd)
            {
                case NavCommand.Left when i == 0 || i == firstShown && i == 0: if (actions.Count > 0) PadNavigator.SetFocus(actions[^1]); break;
                case NavCommand.Left or NavCommand.Right:
                    int to = Math.Clamp(i + (cmd == NavCommand.Right ? 1 : -1), 0, shots.Count - 1);
                    if (to == i) break;
                    if (to < firstShown) ShowDdShotWindow(to); else if (to >= firstShown + 3) ShowDdShotWindow(to - 2);
                    PadNavigator.SetFocus(shots[to]);
                    break;
                case NavCommand.Down: FocusDdRail(); break;
                case NavCommand.Accept: PadNavigator.Activate(f!); break;
            }
            QueueTvHints();
            return;
        }
        if (TvDdActions.IsAncestorOf(f ?? (DependencyObject)TvDdPage))
        {
            int i = actions.IndexOf((Button)f!);
            switch (cmd)
            {
                case NavCommand.Left when i > 0: PadNavigator.SetFocus(actions[i - 1]); break;
                case NavCommand.Right when i < actions.Count - 1: PadNavigator.SetFocus(actions[i + 1]); break;
                case NavCommand.Right when shots.FirstOrDefault(s => s.IsVisible) is { } s0 && !_ddReadMore: PadNavigator.SetFocus(s0); break;
                case NavCommand.Up when _ddReadMore: TvDdSynScroll.ScrollToVerticalOffset(TvDdSynScroll.VerticalOffset - 120); break;
                case NavCommand.Down: FocusDdRail(); break;
                case NavCommand.Accept: PadNavigator.Activate(f!); break;
            }
            QueueTvHints();
            return;
        }
        FocusDdRail();
    }

    private IEnumerable<(string Pad, string Key, string Text, Action Run)> TvDdHints()
    {
        var f = PadNavigator.FocusOf(this) as FrameworkElement;
        string tag = f?.Tag as string ?? "";
        if (tag == "ddrail")
        {
            yield return ("A", "Enter", "Select", () => HandleTvDdPad(NavCommand.Accept));
            yield return ("", "←/→", "Browse", () => { });
            yield return ("X", "", "Actions", () => HandleTvDdPad(NavCommand.Menu));
        }
        else if (tag == "ddshot")
        {
            yield return ("A", "Enter", "View screenshot", () => HandleTvDdPad(NavCommand.Accept));
            if (_ddShots.Count > 1) yield return ("", "←/→", "Screenshots", () => { });
        }
        else if (f is Button b && TvDdActions.IsAncestorOf(b))
            yield return ("A", "Enter", System.Windows.Automation.AutomationProperties.GetName(b), () => HandleTvDdPad(NavCommand.Accept));
        if (_ddReadMore) yield return ("RS", "PgUp/PgDn", "Scroll", () => { });
        yield return ("B", "Esc", _ddReadMore ? "Show less" : "Close details", () => HandleTvDdPad(NavCommand.Back));
    }

    private bool TvDdKey(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        NavCommand? c = key switch
        {
            Key.Escape or Key.Back => NavCommand.Back, Key.Up => NavCommand.Up, Key.Down => NavCommand.Down, Key.Left => NavCommand.Left, Key.Right => NavCommand.Right,
            Key.Enter or Key.Space => NavCommand.Accept, Key.I => NavCommand.Back, _ => null,
        };
        if (c is null) return key is Key.PageUp or Key.PageDown && PageKeyScroll(key);
        HandleTvDdPad(c.Value);
        return true;
    }
}
