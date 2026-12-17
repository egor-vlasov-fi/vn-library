using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Models;
using VNLibrary.Core.Vndb;
using VNLibrary.Core.Input;
using VNLibrary.Services;

namespace VNLibrary;

/// <summary>
/// v1.32 Discover Details after the owner's TV test:
/// - every title change starts that title's Details in its normal state (the gallery, the synopsis preview, the labels, the
///   scroll position, the footer and the actions agree); Read more / Y open the full Synopsis in its own room (the gallery,
///   links, actions and the lower rail step aside, the title and art stay where they are); B or Y bring back the previous
///   layout and gallery position with focus on the control that opened it.
/// - verified VNDB links: "Previous work" (an official VNDB prequel) and "Sequel" (an official sequel), nothing inferred. A link
///   opens that work in the same Details screen; B returns to the work it was opened from.
/// - Hide titles in Want to read, when applied, also keeps a title saved after the search out of the rail (by VNDB work id).
/// </summary>
public partial class MainWindow
{
    // ---------- The full Synopsis ----------

    /// <summary>Read more is offered (the preview had to be cut), so Y opens the full Synopsis.</summary>
    private bool DdSynopsisAvailable => TvDdOpen && !_ddReadMore && _ddSynCut && _ddSynFull.Length > 0;
    private FrameworkElement? _ddSynOpener;

    /// <summary>The normal Details layout (no synopsis view), without moving focus.</summary>
    private void ResetDdSynopsisView()
    {
        _ddReadMore = false;
        _ddSynOpener = null;
        TvDdShotsCol.Visibility = Visibility.Visible;
        TvDdRailBlock.Visibility = Visibility.Visible;
        TvDdActions.Visibility = Visibility.Visible;
        TvDdLinks.Visibility = TvDdLinks.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        TvDdSynLabel.Visibility = Visibility.Collapsed;
        TvDdSynStop.Focusable = false;
        TvDdSynScroll.OpacityMask = null;
        TvDdSynBar.Visibility = Visibility.Collapsed;
        TvDdInfo.MaxWidth = double.PositiveInfinity; // v1.34 the text column of the shared Details
        Grid.SetColumnSpan(TvDdInfo, 1);
        TvDdDivider.Visibility = Visibility.Visible;
        TvDdSynScroll.ScrollToTop();
        ApplyDdLayout(); // v1.35 Single title keeps its bar and artwork, never the rail
    }

    /// <summary>Open (focus on the reading position) or close (the earlier layout, gallery position and focus) the full Synopsis.</summary>
    private void SetDdSynopsis(bool open, string how)
    {
        if (!TvDdOpen || open == _ddReadMore) return;
        if (open && DdSingle) { if (_ddSynFull.Length > 0) OpenDdSingleSynopsis(how); return; } // v1.35 the same page, gliding to the rest
        if (open)
        {
            if (_ddSynFull.Length == 0) return;
            var opener = PadNavigator.FocusOf(this) as FrameworkElement;
            _ddReadMore = true;
            ApplyDdExperiment(); // v1.67 the full Synopsis uses the stock arrangement
            _ddSynOpener = opener is not null && TvDdPage.IsAncestorOf(opener) ? opener : null;
            TvDdShotsCol.Visibility = Visibility.Collapsed;      // the gallery keeps its tiles and position (shown again on close)
            TvDdRailBlock.Visibility = Visibility.Collapsed;
            TvDdActions.Visibility = Visibility.Collapsed;
            TvDdLinks.Visibility = Visibility.Collapsed;
            TvDdSynLabel.Visibility = Visibility.Visible;
            TvDdDivider.Visibility = Visibility.Collapsed;
            Grid.SetColumnSpan(TvDdInfo, 3);                     // v1.34 the gallery's room too
            TvDdInfo.MaxWidth = 1240;                            // a comfortable line (about 90 characters) at the screen's left
            TvDdInfo.HorizontalAlignment = HorizontalAlignment.Left;
            TvDdSynopsis.Text = _ddSynFull;
            TvDdSynStop.Focusable = true;
            TvDdSynScroll.ScrollToTop();
            TvDdCard.UpdateLayout();
            LayoutDdSynopsisView();
            PadNavigator.SetFocus(TvDdSynStop);
            Cue(UiCue.Confirm, "Synopsis");
            Log.Info($"TV Discover details: synopsis opened ({how}) for {DdRow?.Result.Vn.Id}; {TvDdSynScroll.ExtentHeight:0} px of text in {TvDdSynScroll.ViewportHeight:0} px; opener {(_ddSynOpener is null ? "none" : System.Windows.Automation.AutomationProperties.GetName(_ddSynOpener))}");
        }
        else
        {
            var back = _ddSynOpener;
            ResetDdSynopsisView();
            TvDdInfo.HorizontalAlignment = HorizontalAlignment.Stretch;
            TvDdCard.UpdateLayout();
            FitDdSynopsis();      // the measured preview again
            LayoutDdBacking();
            Cue(UiCue.Back, "Synopsis closed");
            if (back is { IsVisible: true, Focusable: true } && TvDdPage.IsAncestorOf(back)) PadNavigator.SetFocus(back);
            else if (TvDdActions.Children.OfType<Button>().FirstOrDefault(b => b.Tag as string == "ddmore") is { IsVisible: true } m) PadNavigator.SetFocus(m);
            else FocusDdRail();
            Log.Info($"TV Discover details: synopsis closed ({how}); focus {PadNavigator.DescribeFocus(this)}");
        }
        QueueTvHints();
    }

    /// <summary>The full Synopsis reaches from under the title down to the footer; a thin indicator and a soft edge say there is more.</summary>
    private void LayoutDdSynopsisView()
    {
        if (!_ddReadMore) return;
        TvDdSynopsis.Text = _ddSynFull;
        TvDdSynScroll.MaxHeight = Math.Max(160, TvDdSynHost.ActualHeight - 4); // v1.34 the text column's fill area
        TvDdSynScroll.UpdateLayout();
        UpdateDdSynBar();
        if (!_ddSynHooked) { _ddSynHooked = true; TvDdSynScroll.ScrollChanged += (_, _) => { if (_ddReadMore) UpdateDdSynBar(); }; }
    }

    private bool _ddSynHooked;

    private void UpdateDdSynBar()
    {
        var sv = TvDdSynScroll;
        bool more = sv.ScrollableHeight - sv.VerticalOffset > 1, above = sv.VerticalOffset > 1;
        double h = Math.Max(1, sv.ViewportHeight);
        double ft = above ? Math.Min(0.2, 34 / h) : 0, fb = more ? Math.Min(0.25, 52 / h) : 0;
        // v1.74 one frozen mask per state (top edge, bottom edge, height): 1.32–1.73 made a new brush on every scroll change, so each frame of
        // a scroll rebuilt the mask's layer
        if (_synOff.Contains("mask")) sv.OpacityMask = null;
        else
        {
            var key = (above, more, Math.Round(h));
            if (_synMaskKey != key)
            {
                _synMaskKey = key;
                _synMask = ft == 0 && fb == 0 ? null : Frozen(new LinearGradientBrush(new GradientStopCollection
                {
                    new(above ? Colors.Transparent : Colors.Black, 0), new(Colors.Black, ft), new(Colors.Black, 1 - fb), new(more ? Colors.Transparent : Colors.Black, 1),
                }, new Point(0, 0), new Point(0, 1)));
            }
            if (!ReferenceEquals(sv.OpacityMask, _synMask)) sv.OpacityMask = _synMask;
        }
        bool bar = sv.ScrollableHeight > 1;
        TvDdSynBar.Visibility = bar ? Visibility.Visible : Visibility.Collapsed;
        if (!bar) return;
        TvDdSynBar.Height = h - 4;
        double thumb = Math.Max(36, (h - 4) * h / Math.Max(1, sv.ExtentHeight));
        TvDdSynThumb.Height = thumb;
        TvDdSynThumbShift.Y = (h - 4 - thumb) * (sv.VerticalOffset / sv.ScrollableHeight);
    }

    private void ScrollDdSynopsis(double delta)
    {
        if (!_synOff.Contains("clock")) { SynNudge(delta); return; } // v1.74 a continuous glide (1.32–1.73: an instant 120-unit jump per repeat)
        var sv = TvDdSynScroll;
        sv.ScrollToVerticalOffset(Math.Clamp(sv.VerticalOffset + delta, 0, sv.ScrollableHeight));
    }

    // ---------- Previous work / Sequel ----------

    /// <summary>The works Details was opened from (B goes back one step); the bottom one is the Discover or Want to read list.</summary>
    private readonly Stack<(List<Views.DiscoverRow> List, int Index, List<int> Order, bool Want, string Title, string LinkId, string Label)> _ddTrail = new();
    private string DdTrailLabel => _ddTrail.Count > 0 ? _ddTrail.Peek().Label : "";
    private string? _ddFocusLink;

    private void ClearDdLinks()
    {
        TvDdLinks.Children.Clear();
        TvDdLinks.Visibility = Visibility.Collapsed;
    }

    /// <summary>VNDB's official prequel / sequel of the shown work as compact links (nothing for missing or other relations).</summary>
    private void ShowDdLinks(VndbVn vn)
    {
        ClearDdLinks();
        var links = VndbRelations.Links(vn.Id, vn.Relations);
        if (vn.Relations.Count > 0) Log.Info($"TV Discover details: {vn.Id} relations {string.Join(", ", vn.Relations.Select(r => $"{r.Id}:{r.Relation}{(r.Official ? "" : "(unofficial)")}"))} → links {(links.Count == 0 ? "none" : string.Join(", ", links.Select(l => $"{l.Label} {l.Id}")))}");
        foreach (var l in links)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var label = new TextBlock { Text = l.Label, FontSize = 19, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            label.SetResourceReference(TextBlock.ForegroundProperty, "AccentHoverBrush");
            row.Children.Add(label);
            row.Children.Add(new TextBlock { Text = l.Title, FontSize = 21, MaxWidth = 560, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(new TextBlock { Text = "→", FontSize = 20, Margin = new Thickness(12, -2, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            var b = new Button { Style = (Style)FindResource("TvQuietButton"), Tag = "ddlink", Content = row, Height = 52, Padding = new Thickness(18, 0, 18, 0), Margin = new Thickness(0, 0, 14, DdLinkRowGap), DataContext = l }; // v1.39 a gap below, for a wrapped row
            System.Windows.Automation.AutomationProperties.SetName(b, $"{l.Label}: {l.Title}");
            System.Windows.Automation.AutomationProperties.SetHelpText(b, $"Open {l.Label.ToLowerInvariant()}");
            b.Click += (_, _) => OpenDdLink(l, b);
            TvDdLinks.Children.Add(b);
        }
        // v1.38 the whole series (and other versions) on its own shelf, first in the row
        RememberSeriesWork(vn);
        bool series = vn.Relations.Any(r => r.Official && r.Relation is "seq" or "preq" or "alt" or "side" or "par" or "fan" or "ser");
        if (series) TvDdLinks.Children.Insert(0, SeriesButton(vn.Id, vn.Title, "Details"));
        TvDdLinks.Visibility = (links.Count > 0 || series) && !_ddReadMore ? Visibility.Visible : Visibility.Collapsed;
        if (_ddFocusLink is { } want && TvDdLinks.Children.OfType<Button>().FirstOrDefault(x => (x.DataContext as VndbRelations.Link)?.Id == want) is { } again)
        {
            _ddFocusLink = null;
            Dispatcher.BeginInvoke(() => { PadNavigator.SetFocus(again); QueueTvHints(); }, DispatcherPriority.Loaded);
        }
    }

    /// <summary>The linked work in the same Details screen (its cover, synopsis, screenshots and actions from VNDB).</summary>
    private void OpenDdLink(VndbRelations.Link l, Button from)
    {
        if (DdRow is not { } cur || _ddTrail.Count >= 8) return;
        var vn = new DiscoverVn(l.Id, l.Title);
        var row = new Views.DiscoverRow { Result = new DiscoverResult(vn, 0, $"{l.Label} of {cur.Title}", LibraryEditionsOf(l.Id).Count > 0), IsSaved = Wishlist.Contains(l.Id) };
        // v1.33 a cover already decoded for this work (a suggestion, a step of the trail, a saved title) shows at once
        row.Cover = _dPool.Concat(_ddList).Concat(_ddTrail.SelectMany(t => t.List)).FirstOrDefault(x => x.Result.Vn.Id == l.Id && x.Cover is not null)?.Cover
            ?? (Wishlist.Get(l.Id) is { } saved ? Wishlist.Cover(saved, 460) : null);
        _ddTrail.Push((_ddList, _ddIndex, _ddOrder, _ddWant, cur.Title, l.Id, l.Label));
        _ddList = [row]; _ddIndex = 0; _ddOrder = [0]; _ddWant = false;
        BuildDdRail();
        ShowDd();
        Cue(UiCue.Confirm, "linked work");
        Log.Info($"TV Discover details: {l.Label} {l.Id} '{l.Title}' opened from {cur.Result.Vn.Id} (step {_ddTrail.Count})");
        // Its cover arrives with the work's data (the rail and the art use it).
        if (!_ddVn.TryGetValue(l.Id, out var task) || task.IsFaulted) _ddVn[l.Id] = task = FetchDdVn(l.Id);
        // Its own cover, downloaded through the app's cache when it was never seen. The picture belongs to this row only, so a
        // late answer can never land on another title; the backdrop takes it only while this row is still the one shown.
        task.ContinueWith(t =>
        {
            if (!t.IsCompletedSuccessfully || t.Result is not { } got) { Log.Info($"TV Discover details: {l.Id} cover: work not loaded (fallback kept)"); return; }
            if (got.Image is not { } img) { Log.Info($"TV Discover details: {l.Id} cover: none on VNDB (fallback kept)"); return; }
            if (img.IsHidden) { Log.Info($"TV Discover details: {l.Id} cover: hidden by the content filter (fallback kept)"); return; }
            string? url = new[] { img.Url, img.Thumbnail }.FirstOrDefault(u => u is { Length: > 0 } && Uri.TryCreate(u, UriKind.Absolute, out var uri) && uri.Scheme == "https" && uri.Host.EndsWith("vndb.org"));
            if (url is null) { Log.Info($"TV Discover details: {l.Id} cover: no usable address (fallback kept)"); return; }
            _ = RemoteImages.LoadAsync(url, 460).ContinueWith(c =>
            {
                if (!c.IsCompletedSuccessfully || c.Result is not { } bmp) { Log.Info($"TV Discover details: {l.Id} cover failed to load (fallback kept)"); return; }
                bool shown = ReferenceEquals(DdRow, row) && TvDdOpen;
                row.Cover = bmp;
                if (shown && TvDdArt.Opacity < 1) TvDdArt.Source = bmp;
                Log.Info($"TV Discover details: {l.Id} cover loaded ({(shown ? "shown" : "title no longer shown; kept on its own row only")})");
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }, TaskScheduler.FromCurrentSynchronizationContext());
        Dispatcher.BeginInvoke(() => { FocusDdActions(); }, DispatcherPriority.Loaded);
    }

    /// <summary>B on a linked work: the work it was opened from, as it was, with focus on the link.</summary>
    private void CloseDdLink(string how)
    {
        if (_ddTrail.Count == 0) return;
        var (list, index, order, want, title, linkId, label) = _ddTrail.Pop();
        _ddList = list; _ddIndex = index; _ddOrder = order; _ddWant = want;
        _ddFocusLink = linkId;
        BuildDdRail();
        ShowDd();
        Cue(UiCue.Back, "linked work closed");
        Log.Info($"TV Discover details: back to '{title}' ({how})");
        // v1.38 the part was opened from the Series shelf. v1.70 only for that step: B from a Sequel / Previous work opened on a Series
        // part (e.g. FLOWERS été → automne) returned to the shelf instead of été, so focus never came back to Sequel
        if (label == "Series part" && ReturnToSeries(how)) { _ddFocusLink = null; return; }
        Dispatcher.BeginInvoke(() => { if (_ddFocusLink is not null) FocusDdRail(); }, DispatcherPriority.Loaded);
        RestoreDdLinkFocus(linkId, 8);
    }

    /// <summary>
    /// v1.70 B from a linked work puts focus back on the link it was opened with (Sequel / Previous work), also when the links were rebuilt
    /// after the page settled (the earlier restore could land on a button that was replaced, and focus fell to the rail). Only moves focus
    /// from the rail or nowhere, so input given meanwhile wins; retries briefly while the links arrive.
    /// </summary>
    private void RestoreDdLinkFocus(string linkId, int tries)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (!TvDdOpen || _ddReadMore) return;
            var b = TvDdLinks.Children.OfType<Button>().FirstOrDefault(x => (x.DataContext as VndbRelations.Link)?.Id == linkId && x.IsVisible);
            var f = PadNavigator.FocusOf(this) as FrameworkElement;
            if (b is null)
            {
                if (tries > 0) { var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) }; t.Tick += (_, _) => { t.Stop(); RestoreDdLinkFocus(linkId, tries - 1); }; t.Start(); }
                return;
            }
            if (ReferenceEquals(f, b)) return;
            if (f is not null && f.IsVisible && f.Tag as string is not ("ddrail" or null) && !TvDdLinks.IsAncestorOf(f)) return; // the user moved on
            PadNavigator.SetFocus(b); QueueTvHints();
            Log.Info($"TV Discover details: focus back on the link {linkId} ({PadNavigator.DescribeFocus(this)})");
        }, DispatcherPriority.ContextIdle);
    }

    /// <summary>
    /// v1.70 Up / Down from a link (Series, Previous work, Sequel) or an action: the nearest button in the next row in that direction, by
    /// where the buttons are on screen. A wrapped row (Sequel under Series · Previous work) is a row of its own, so it is reachable with
    /// Down from the row above and Up from the actions. False when there is no such row (the page's own rules continue: tags, rail, strip).
    /// </summary>
    private bool DdRowStep(FrameworkElement? f, NavCommand cmd)
    {
        if (cmd is not (NavCommand.Up or NavCommand.Down) || f is not Button fb || !(TvDdLinks.IsAncestorOf(fb) || TvDdActions.IsAncestorOf(fb))) return false;
        Rect R(FrameworkElement e) => e.TransformToVisual(TvDdPage).TransformBounds(new Rect(0, 0, e.ActualWidth, e.ActualHeight));
        var me = R(fb);
        var cands = TvDdLinks.Children.OfType<Button>().Concat(TvDdActions.Children.OfType<Button>())
            .Where(b => !ReferenceEquals(b, fb) && b.IsVisible && b.IsEnabled && TvDdPage.IsAncestorOf(b))
            .Select(b => (B: b, Rc: R(b))).ToList();
        bool down = cmd == NavCommand.Down;
        double cy = (me.Top + me.Bottom) / 2;
        var dir = cands.Where(c => down ? c.Rc.Top >= me.Bottom - 4 : c.Rc.Bottom <= me.Top + 4).ToList();
        if (dir.Count == 0) return false;
        double rowY = down ? dir.Min(c => c.Rc.Top) : dir.Max(c => c.Rc.Bottom);
        var row = dir.Where(c => down ? c.Rc.Top <= rowY + 12 : c.Rc.Bottom >= rowY - 12).ToList();
        double cx = (me.Left + me.Right) / 2;
        var to = row.OrderBy(c => c.Rc.Left > cx ? c.Rc.Left - cx : c.Rc.Right < cx ? cx - c.Rc.Right : 0).ThenBy(c => c.Rc.Left).First().B;
        PadNavigator.SetFocus(to);
        Cue(UiCue.Navigate, "details row");
        Log.Info($"TV Discover details: {cmd} from '{System.Windows.Automation.AutomationProperties.GetName(fb)}' → '{System.Windows.Automation.AutomationProperties.GetName(to)}' (row {row.Count} button(s))");
        QueueTvHints();
        return true;
    }

    // ---------- Hide titles in Want to read (applied) ----------

    private bool _ddHiddenDirty;

    /// <summary>The applied filters hide saved titles (Refine's pending edits don't count until Find suggestions).</summary>
    private bool DiscoverHideApplied => _discover?.Applied?.State.HideWanted == true;

    /// <summary>The results the rail shows: all of them, or without the titles saved now when Hide titles in Want to read is applied.</summary>
    private List<Views.DiscoverRow> VisibleDiscoverRows(IReadOnlyList<Views.DiscoverRow> rows)
    {
        if (!DiscoverHideApplied) return rows.ToList();
        var saved = Wishlist.Items().Select(i => i.VnId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return rows.Where(r => !saved.Contains(r.Result.Vn.Id)).ToList();
    }

    /// <summary>
    /// After saving or removing titles: the rail follows the applied filter. A title that left goes from the rail and focus moves to
    /// the result after it (else before it); the count and position follow. Returns true when the rail changed and focus was set.
    /// </summary>
    private bool ApplyDiscoverHidden(Views.DiscoverRow? near, string how)
    {
        _ddHiddenDirty = false;
        if (_discover is not { } d || !_tv) return false;
        var all = d.CurrentRows;
        var want = VisibleDiscoverRows(all);
        if (want.Count == _dPool.Count && want.Zip(_dPool).All(p => ReferenceEquals(p.First, p.Second))) return false;
        int at = near is null ? -1 : want.IndexOf(near);
        if (at < 0 && near is not null)
        {
            int orig = all.ToList().IndexOf(near);
            at = want.FindIndex(r => all.ToList().IndexOf(r) > orig);
            if (at < 0) at = want.Count - 1;
        }
        _dPool = want;
        _dOrder = Enumerable.Range(0, _dPool.Count).ToList();
        _dSeq.Clear(); _dSeq.AddRange(_dOrder);
        at = Math.Clamp(at, 0, Math.Max(0, _dPool.Count - 1));
        _dStart = Math.Max(0, Math.Min(at, _dPool.Count - TvDiscoverVisible));
        _dFocus = at;
        RebuildTvDiscoverStrip();
        SetDiscoverX(-_dStart * DPitch);
        if (_dSeq.Count > 0) FocusTvDiscoverPoster(_dFocus); else FocusTvDiscoverStrip();
        Log.Info($"TV Discover: Hide titles in Want to read ({how}): {all.Count - want.Count} of {all.Count} result(s) hidden; focus {(_dPool.Count == 0 ? "the empty strip" : $"'{_dPool[_dFocus].Title}' ({_dFocus + 1} / {_dPool.Count})")}");
        return true;
    }
}
