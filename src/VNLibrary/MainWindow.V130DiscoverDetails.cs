using System.Diagnostics;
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
    private Views.DiscoverRow? DdRow => _ddIndex >= 0 && _ddIndex < _ddOrder.Count && _ddOrder[_ddIndex] < _dPool.Count ? _dPool[_ddOrder[_ddIndex]] : null;

    private void OpenTvDiscoverDetails(Views.DiscoverRow r, string how)
    {
        if (TvDdOpen || _dPool.Count == 0) return;
        int pool = _dPool.IndexOf(r);
        if (pool < 0) return;
        _ddOrder = _dOrder.Count == _dPool.Count ? _dOrder.ToList() : Enumerable.Range(0, _dPool.Count).ToList();
        _ddIndex = Math.Max(0, _ddOrder.IndexOf(pool));
        BuildDdRail();
        TvDdPage.Visibility = Visibility.Visible;
        ShowDd();
        Cue(UiCue.Confirm, "Discover details opened");
        if (Animate) PanelEntrance(TvDdCard, 170, 12);
        Dispatcher.BeginInvoke(() => { FocusDdRail(); QueueTvHints(); }, DispatcherPriority.Loaded);
        Log.Info($"TV Discover: Details for {r.Result.Vn.Id} '{r.Title}' ({how}); {_ddOrder.Count} suggestion(s)");
    }

    /// <summary>B: back on the same title in the normal rail (brought into view if it was off screen); filters and results kept.</summary>
    private void CloseTvDiscoverDetails(string how)
    {
        if (!TvDdOpen) return;
        _ddVersion++;
        int pool = _ddOrder.ElementAtOrDefault(_ddIndex);
        TvDdPage.Visibility = Visibility.Collapsed;
        TvDdRail.Children.Clear(); TvDdShots.Children.Clear(); TvDdArt.Source = null;
        Cue(UiCue.Back, "Discover details closed");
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
        for (int i = 0; i < _ddOrder.Count; i++)
        {
            var r = _dPool[_ddOrder[i]];
            var cover = r.Cover is not null ? TvDiscoverCover(r) : null;
            var face = new Grid { Background = (Brush)FindResource("T_B30E0A0B") };
            if (cover is not null) face.Children.Add(new Image { Source = cover, Stretch = Stretch.UniformToFill });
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
        TvDdSynScroll.MaxHeight = 128; TvDdSynScroll.ScrollToTop();
        TvDdCount.Text = $"{_ddIndex + 1} of {_ddOrder.Count} suggestions";
        TvDdTitle.Text = r.Title;
        TvDdTags.Text = r.Reason;
        TvDdSynopsis.Text = "Getting the synopsis from VNDB…";
        TvDdArt.Source = TvDiscoverCover(r); // the cover until a wide screenshot is ready
        TvDdArt.Opacity = 0.55;
        _ddShots = [];
        TvDdShots.Children.Clear();
        TvDdShotsNote.Text = "Loading…";
        BuildDdActions(r, null);
        PlaceDdRail();
        if (!_ddVn.TryGetValue(id, out var task) || task.IsFaulted) _ddVn[id] = task = FetchDdVn(id);
        task.ContinueWith(t =>
        {
            if (version != _ddVersion || !TvDdOpen) return; // another title is shown now: drop this answer
            var vn = t.IsCompletedSuccessfully ? t.Result : null;
            if (vn is null)
            {
                TvDdSynopsis.Text = t.IsFaulted ? "VNDB can't be reached right now. The title, its cover and the actions still work." : "No synopsis on VNDB.";
                TvDdShotsNote.Text = "No screenshots";
                TvDdShotsHead.Visibility = Visibility.Collapsed;
                return;
            }
            var tags = vn.Tags.Where(x => x.Spoiler == 0 && x.Category == "cont").OrderByDescending(x => x.Rating).Take(3).Select(x => x.Name).ToList();
            TvDdTags.Text = tags.Count > 0 ? string.Join("  ·  ", tags) : r.Reason;
            string syn = Core.Vndb.VndbText.Clean(vn.Description);
            TvDdSynopsis.Text = syn.Length > 0 ? syn : "No synopsis on VNDB.";
            BuildDdActions(r, syn);
            // Read more only when the synopsis is cut: measured once the new text has been laid out.
            Dispatcher.BeginInvoke(() => { if (version == _ddVersion) BuildDdActions(r, syn); }, DispatcherPriority.Loaded);
            ShowDdShots(vn, version);
        }, TaskScheduler.FromCurrentSynchronizationContext());
        QueueTvHints();
    }

    private static Task<VndbVn?> FetchDdVn(string id) => App.Services.Vndb.GetVnAsync(id);

    /// <summary>Permitted screenshots (the library's content filter); thumbnails load as needed, full size only in the viewer.</summary>
    private void ShowDdShots(VndbVn vn, int version)
    {
        _ddShots = ScreenshotPicker.Gallery(vn.Screenshots).ToList();
        TvDdShots.Children.Clear();
        TvDdShotsHead.Visibility = _ddShots.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        TvDdShotsHead.Text = _ddShots.Count == 1 ? "Screenshots  ·  1 picture" : $"Screenshots  ·  {_ddShots.Count} pictures";
        TvDdShotsNote.Text = _ddShots.Count == 0 ? "No screenshots" : "";
        for (int i = 0; i < _ddShots.Count; i++)
        {
            var s = _ddShots[i];
            var img = new Image { Stretch = Stretch.UniformToFill };
            var b = new Button { Style = (Style)FindResource("TvFrame"), Tag = "ddshot", Width = 300, Height = 170, Margin = new Thickness(0, 0, 22, 0), Padding = new Thickness(0),
                Content = new Border { CornerRadius = new CornerRadius(10), ClipToBounds = true, Background = (Brush)FindResource("T_B30E0A0B"), Child = img } };
            System.Windows.Automation.AutomationProperties.SetName(b, $"Screenshot {i + 1} of {_ddShots.Count}");
            int at = i;
            b.Click += (_, _) => OpenDdViewer(at, b);
            b.Visibility = i < 3 ? Visibility.Visible : Visibility.Collapsed;
            TvDdShots.Children.Add(b);
            if (i < 3) LoadDdThumb(s, img, version);
        }
        // Wide artwork: the first screenshot the backdrop rule allows (fetched now: it is what the page shows).
        if (ScreenshotPicker.HeroCandidate(vn.Screenshots) is { } hero)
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
            if (version != _ddVersion || !t.IsCompletedSuccessfully || t.Result is not { } p) return;
            Task.Run(() => Art.Load(p, 400)).ContinueWith(a => { if (version == _ddVersion) img.Source = a.Result; }, TaskScheduler.FromCurrentSynchronizationContext());
        }, TaskScheduler.FromCurrentSynchronizationContext());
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
            if (show && tiles[i].Content is Border { Child: Image { Source: null } img }) LoadDdThumb(_ddShots[i], img, _ddVersion);
        }
    }

    private void OpenDdViewer(int index, Button from)
    {
        if (_ddShots.Count == 0) return;
        _focusBeforeOverlay = from;
        _viewerEntryId = Guid.Empty; // not a library edition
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
        void Add(string key, string text, string name, bool primary, Action run)
        {
            var b = new Button { Style = (Style)FindResource(primary ? "TvAccentButton" : "TvButton"), Tag = "dd" + key, Content = text, Height = 62, FontSize = 23, Padding = new Thickness(26, 0, 26, 0), Margin = new Thickness(0, 0, 16, 14) };
            System.Windows.Automation.AutomationProperties.SetName(b, name);
            b.Click += (_, _) => run();
            TvDdActions.Children.Add(b);
        }
        Add("save", saved ? "Saved · Remove" : "Save to Want to read", saved ? $"Remove {r.Title} from Want to read" : $"Save {r.Title} to Want to read", !saved, () =>
        {
            _discover?.ToggleSave(r); RefreshTvDiscoverBadges(); UpdateWishlistCount();
            Log.Info($"TV Discover details: {(Wishlist.Contains(id) ? "saved" : "removed")} {id}");
            BuildDdActions(r, synopsis);
        });
        if (synopsis is { Length: > 0 } && (_ddReadMore || TvDdSynopsis.ActualHeight > 130))
            Add("more", _ddReadMore ? "Show less" : "Read more", "Read more of the synopsis", false, ToggleDdReadMore);
        if (mine.FirstOrDefault() is { } play) // an edition in the library (Launch reports a missing game itself)
            Add("play", "Play", $"Play {play.Title}", false, () => Launch(play, "Discover details (TV)"));
        if (mine.Count > 0)
        {
            var e = mine.FirstOrDefault(x => _queue.Contains(x.Id)) ?? mine[0];
            if (!_queue.Contains(e.Id)) Add("queue", "Add to Play Next", "Add to Play Next", false, () => { AddToPlayNext(e, "Discover details (TV)"); BuildDdActions(r, synopsis); });
        }
        Add("vndb", "Open on VNDB", "Open on VNDB in the browser", false, () => _discover?.OpenOnVndb(r));
        if (mine.FirstOrDefault(e => e.Model.SteamAppId is int) is { Model.SteamAppId: int app })
            Add("steam", "View on Steam", "View on Steam in the browser", false, () =>
            {
                Log.Info($"TV Discover details: opening the Steam store page of app {app}");
                try { Process.Start(new ProcessStartInfo($"https://store.steampowered.com/app/{app}/") { UseShellExecute = true })?.Dispose(); } catch (Exception ex) { Log.Warn(ex.Message); }
            });
        if (keep is not null && TvDdActions.Children.OfType<Button>().FirstOrDefault(b => b.Tag as string == keep) is { } again)
            Dispatcher.BeginInvoke(() => PadNavigator.SetFocus(again), DispatcherPriority.Loaded);
    }

    private void ToggleDdReadMore()
    {
        _ddReadMore = !_ddReadMore;
        TvDdSynScroll.MaxHeight = _ddReadMore ? 330 : 128;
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
        var actions = TvDdActions.Children.OfType<Button>().ToList();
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
                    int to = Math.Clamp(_ddIndex + (cmd == NavCommand.Right ? 1 : -1), 0, _ddOrder.Count - 1);
                    if (to != _ddIndex) { _ddIndex = to; ShowDd(); FocusDdRail(); }
                    return;
                case NavCommand.Up: FocusDdActions(); return;
                case NavCommand.Accept: FocusDdActions(); return;
                case NavCommand.Menu: if (DdRow is { } r && DdRailButton(_ddIndex) is { } b) OpenTvDiscoverSheet(r, b); return;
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
