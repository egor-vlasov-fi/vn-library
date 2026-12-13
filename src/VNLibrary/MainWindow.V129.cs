using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Input;
using VNLibrary.Core.Models;
using VNLibrary.Services;
using VNLibrary.ViewModels;
using VNLibrary.Views;

namespace VNLibrary;

/// <summary>
/// v1.29 TV Continue around the covers: recently played games are one large poster rail driven by Left / Right. The selected cover
/// is large and stays in its place at the left; moving right brings the next cover in from the right and the row moves left
/// (reversed for Left). One title and metadata area above the rail shows the selected game. Play Next is a compact entry below
/// (count and the first covers); A opens the ordered queue posters inside Continue, and a poster's Earlier / Later / Remove live
/// in its X menu. The geometry is <see cref="RailLayout"/> (unit-tested).
/// </summary>
public partial class MainWindow
{
    /// <summary>How many recently played games the TV rail shows.</summary>
    private const int TvRecentMax = 10;

    private readonly List<Button> _railPosters = new();
    private int _railIndex, _railProbe;
    private bool _tvQueueOpen;

    private static readonly RailLayout Rail = new(Width: 300, Height: 428, Small: 0.74, Gap: 34, Left: 92, Top: 24);
    /// <summary>v1.32 the centred carousel (Continue, Library, collections): sized by <see cref="FitCarousel"/>.</summary>
    private static RailLayout CentredRail(double clipWidth, double w, double h) => new RailLayout(w, h, 0.7, 40, Math.Round(clipWidth / 2), 24) { Centered = true };

    /// <summary>v1.31 the shared carousel (also the Library Carousel view and the Discover rail); Continue's covers are its items.</summary>
    private Controls.CoverCarousel? _railCarouselField;
    private Controls.CoverCarousel RailCarousel => _railCarouselField ??= new(() => TvMotion, MotionEase, Dispatcher) { Geometry = Rail with { Centered = true }, KeepBefore = 5, KeepAfter = 5 };

    // ---------- Rail ----------

    /// <summary>Rebuild the rail after the recent list changed (keeps the selected game selected when it is still there).</summary>
    private void RebuildTvRail()
    {
        var keep = _railIndex >= 0 && _railIndex < _railPosters.Count ? _railPosters[_railIndex].DataContext as EntryViewModel : null;
        TvRecentList.Children.Clear();
        _railPosters.Clear();
        foreach (var vm in _tvRecent)
        {
            var b = BuildRailPoster(vm);
            TvRecentList.Children.Add(b);
            _railPosters.Add(b);
        }
        int at = keep is not null ? _tvRecent.IndexOf(keep) : -1;
        if (at < 0 && _vm.Selected is { } sel) at = _tvRecent.IndexOf(sel);
        _railIndex = Math.Max(0, at);
        LayoutTvRail(animate: false, dir: 0);
    }

    private Button BuildRailPoster(EntryViewModel vm)
    {
        var img = new Image { Stretch = Stretch.UniformToFill };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        img.SetBinding(Image.SourceProperty, new Binding(nameof(EntryViewModel.Cover)));
        var b = new Button
        {
            Style = (Style)FindResource("TvRailCover"),
            Tag = "rcover",
            DataContext = vm,
            Width = RailCarousel.Geometry.Width,
            Height = RailCarousel.Geometry.Height,
            Content = new Grid { Children = { img, DemoRibbonFor() } }, // v1.39 DEMO ribbon
        };
        AutomationProperties.SetName(b, vm.Title);
        b.Click += TvRailCover_Click;
        return RailCarousel.Prepare(b);
    }

    private void TvRailCover_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: EntryViewModel vm } b) return;
        int i = _railPosters.IndexOf(b);
        if (i >= 0 && i != _railIndex) { SelectTvRail(i, "click"); return; } // a click on a small cover selects it first
        TvCoverAccept(vm, b); // the TV launch menu (or Play when the menu is off in Settings)
    }

    /// <summary>Place every poster for the selected index; animated per the Motion setting (Off: at once).</summary>
    private void LayoutTvRail(bool animate, int dir)
    {
        int n = _railPosters.Count;
        if (n == 0) { UpdateTvRecentInfo(null, 0); return; }
        _railIndex = Math.Clamp(_railIndex, 0, n - 1);
        var c = RailCarousel;
        if (c.Items.Count != n || !c.Items.SequenceEqual(_railPosters)) { c.Items.Clear(); c.Items.AddRange(_railPosters); c.Resize(); }
        FitContinueCarousel();
        c.Index = _railIndex;
        c.Place(animate);
        UpdateTvRecentInfo(_railPosters[_railIndex].DataContext as EntryViewModel, animate ? dir : 0);
    }

    /// <summary>Select cover <paramref name="index"/> (the row glides; the title area follows) and focus it.</summary>
    private bool SelectTvRail(int index, string how)
    {
        int n = _railPosters.Count;
        if (n == 0) return false;
        index = Math.Clamp(index, 0, n - 1);
        int dir = Math.Sign(index - _railIndex);
        bool moved = index != _railIndex;
        _railIndex = index;
        if (moved) LayoutTvRail(animate: true, dir);
        var p = _railPosters[index];
        if (!p.Focusable) p.Focusable = true;
        PadNavigator.SetFocus(p);
        if (p.DataContext is EntryViewModel vm)
        {
            _tvFocus = (vm.Id, "rcover");
            if (!ReferenceEquals(_vm.Selected, vm)) _vm.Selected = vm;
            QueueDetailsPrefetch(vm); // v1.38.1
        }
        if (moved) Log.Info($"Continue rail: cover {index + 1} of {n} ({how}; {TvMotion})");
        if (moved)
        {
            // Once the glide's time is up, every cover is put exactly at rest (whatever interrupted an animation meanwhile).
            RailCarousel.SettleLater(() =>
            {
                if (_railPosters.Count == 0) return;
                LayoutTvRail(animate: false, dir: 0);
                if (DebugHooks) Log.Info("Continue rail settled: " + RailCarousel.Describe());
            });
        }
        QueueTvHints();
        return true;
    }

    private Button? TvRailPoster(EntryViewModel? vm)
    {
        if (_railPosters.Count == 0) return null;
        if (vm is not null && _railPosters.FirstOrDefault(p => ReferenceEquals(p.DataContext, vm) || (p.DataContext as EntryViewModel)?.Id == vm.Id) is { } hit) return hit;
        return null;
    }

    /// <summary>Focus the rail on <paramref name="vm"/> (else the selected game, else the first cover).</summary>
    private bool FocusTvRail(EntryViewModel? vm)
    {
        if (_railPosters.Count == 0 || TvRecentClip.Visibility != Visibility.Visible) return false; // v1.54 never a hidden cover
        var p = TvRailPoster(vm) ?? TvRailPoster(_vm.Selected) ?? _railPosters[0];
        return SelectTvRail(_railPosters.IndexOf(p), "focus");
    }

    /// <summary>The title and metadata area: the selected game's title, edition, status, play time and last played.</summary>
    private EntryViewModel? _tvRecentInfoFor;

    private void UpdateTvRecentInfo(EntryViewModel? vm, int dir)
    {
        bool changed = !ReferenceEquals(_tvRecentInfoFor, vm);
        _tvRecentInfoFor = vm;
        TvRecentCaption.Show(vm); // v1.32 centred under the cover: title, status · total, last played
        if (vm is null) return;
        AutomationProperties.SetName(TvRecentInfo, System.Windows.Automation.AutomationProperties.GetName(TvRecentCaption));
        // The text changes at once (always readable); with motion it eases in from the side the row moved to.
        if (!changed || dir == 0 || !Animate) { TvRecentInfo.BeginAnimation(OpacityProperty, null); TvRecentInfo.Opacity = 1; TvRecentInfoShift.BeginAnimation(TranslateTransform.XProperty, null); return; }
        var dur = TimeSpan.FromMilliseconds(Motion.Duration(TvMotion, 180));
        TvRecentInfo.BeginAnimation(OpacityProperty, new DoubleAnimation(0.35, 1, dur) { EasingFunction = MotionEase });
        TvRecentInfoShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(Motion.Offset(TvMotion, 10) * dir, 0, dur) { EasingFunction = MotionEase });
    }

    /// <summary>
    /// v1.32 Continue's covers as large as the page allows: the rail, the caption and the Play Next entry fit above the footer at
    /// every screen and TV UI size. The selected cover's centre is the page's centre line (the caption's axis too).
    /// </summary>
    private void FitContinueCarousel()
    {
        // v1.34 the handlers are hooked before the size check. v1.33 hooked them only after a successful fit, so a rail built while
        // Continue was hidden (welcome screen, another tab) never fitted: its geometry kept the placeholder centre (92 px), and the
        // selected cover sat at the far left, half clipped, beside its centred caption until a Left / Right press placed it again.
        if (!_contFitHooked)
        {
            _contFitHooked = true;
            TvRecentClip.SizeChanged += (_, e) => { if (e.WidthChanged && _railPosters.Count > 0) { FitContinueCarousel(); RailCarousel.Place(animate: false); } };
            TvContinueScroll.SizeChanged += (_, e) => { if (e.HeightChanged && _railPosters.Count > 0) { FitContinueCarousel(); RailCarousel.Place(animate: false); } };
            // shown again (tab switch, back from Details): placed for the size it has now, before the first frame the user sees
            TvRecentClip.IsVisibleChanged += (_, _) =>
            {
                if (!TvRecentClip.IsVisible || _railPosters.Count == 0) return;
                TvRecentClip.UpdateLayout();
                FitContinueCarousel();
                RailCarousel.Place(animate: false);
                Log.Info("Continue carousel: placed on show: " + RailCarousel.Describe());
            };
        }
        double w = TvRecentClip.ActualWidth, h = TvContinueScroll.ActualHeight;
        if (w <= 0 || h <= 0) { _contFitted = false; return; }
        var (cw, ch) = RailLayout.Fit(h, reserve: 48 + 200 + 112, min: 380, max: 600);
        var g = CentredRail(w, cw, ch);
        if (g == RailCarousel.Geometry && _contFitted) return;
        _contFitted = true;
        RailCarousel.Geometry = g;
        TvRecentClip.Height = ch + 48;
        RailCarousel.Resize();
        Log.Info($"Continue carousel: covers {cw:0}×{ch:0} centred at {g.Left:0} (page {w:0}×{h:0})");
    }

    private bool _contFitted;

    private bool _contFitHooked;

    /// <summary>A game's data changed (status, play time, running): the title area follows when it shows that game.</summary>
    private void RefreshTvRecentInfo()
    {
        if (_tvRecentInfoFor is { } vm) { _tvRecentInfoFor = null; UpdateTvRecentInfo(vm, 0); }
    }

    /// <summary>D-pad on a rail cover: Left / Right step the rail (the row's end stops), Down goes to Play Next.</summary>
    private bool TvRailMove(FrameworkElement f, NavCommand cmd)
    {
        if (f.Tag is not "rcover" || !TvRecentList.IsAncestorOf(f)) return false;
        switch (cmd)
        {
            case NavCommand.Left:
                if (_railIndex > 0) SelectTvRail(_railIndex - 1, "Left");
                return true;
            case NavCommand.Right:
                if (_railIndex < _railPosters.Count - 1) SelectTvRail(_railIndex + 1, "Right");
                return true;
            case NavCommand.Down:
                FocusTvQueueEntry();
                return true;
            default:
                return false;
        }
    }

    // ---------- Play Next: compact entry, opened posters ----------

    private void FocusTvQueueEntry()
    {
        if (!TvQueueEntry.IsVisible) return;
        PadNavigator.SetFocus(TvQueueEntry);
        OnTvFocus(TvQueueEntry);
        TvReveal(TvQueueEntry);
    }

    private void TvQueueEntry_Click(object sender, RoutedEventArgs e) => SetTvQueueOpen(!_tvQueueOpen, "Play Next entry", focus: true);

    /// <summary>Open (the ordered posters, focus on the first or the remembered one) or close (focus back on the entry) Play Next.</summary>
    /// <summary>v1.54 the Play Next state set without sound, motion or focus (a shelf switch restores the shelf's own state).</summary>
    private void SetTvQueueOpenQuiet(bool open)
    {
        _tvQueueOpen = open;
        TvQueueSection.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        TvRecentInfo.Visibility = TvRecentClip.Visibility = !open && _tvRecent.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        TvQueueEntryChevron.Text = open ? "" : "";
    }

    private void SetTvQueueOpen(bool open, string how, bool focus)
    {
        bool changed = open != _tvQueueOpen;
        _tvQueueOpen = open;
        TvQueueSection.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        // Open, the queue takes the rail's place (the entry moves up under the header); closed, the rail and its title come back.
        bool rail = !open && _tvRecent.Count > 0;
        TvRecentInfo.Visibility = TvRecentClip.Visibility = rail ? Visibility.Visible : Visibility.Collapsed;
        if (changed && !open && rail && Animate)
        {
            var d = TimeSpan.FromMilliseconds(Motion.Duration(TvMotion, 200));
            TvRecentInfo.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, d) { EasingFunction = MotionEase });
            TvRecentInfoShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-Motion.Offset(TvMotion, 16), 0, d) { EasingFunction = MotionEase });
            PanelEntrance(TvRecentClip, 220, -24);
        }
        TvQueueEntryChevron.Text = open ? "" : "";
        AutomationProperties.SetHelpText(TvQueueEntry, open ? "Open: the queue is shown below" : "A shows the queue");
        if (changed)
        {
            Log.Info($"Play Next {(open ? "opened" : "closed")} in Continue ({how}; {_vm.PlayNext.Count} queued)");
            if (open) Cue(UiCue.Confirm, "Play Next opened");
            else Cue(UiCue.Back, "Play Next closed");
        }
        if (open)
        {
            if (changed && Animate) PanelEntrance(TvQueueSection, 200, 24);
            TvRoot.UpdateLayout();
            LayoutTvQueue();
            if (!focus) return;
            Dispatcher.BeginInvoke(() =>
            {
                if (_vm.PlayNext.Count > 0) FocusQueue(_tvFocus is { Part: "qposter", Id: Guid id } && _queue.Contains(id) ? id : null, "qposter");
                else FocusPickButton();
            }, DispatcherPriority.Loaded);
        }
        else
        {
            if (!focus) return;
            FocusTvQueueEntry();
            Dispatcher.BeginInvoke(() => TvContinueScroll.ScrollToVerticalOffset(0), DispatcherPriority.Loaded);
        }
        QueueTvHints();
    }

    /// <summary>The entry's count, the next title and the first two covers (or an invitation when the queue is empty).</summary>
    private void UpdateTvQueueEntry()
    {
        int n = _vm.PlayNext.Count;
        var first = n > 0 ? _vm.PlayNext[0] : null;
        var second = n > 1 ? _vm.PlayNext[1] : null;
        TvQueueEntryText.Text = n switch
        {
            0 => "Nothing queued yet",
            1 => $"1 game · {first!.Title}",
            _ => $"{n} games · next: {first!.Title}",
        };
        TvQueueEntryCover1.Source = first?.Cover;
        TvQueueEntryCover2.Source = second?.Cover;
        TvQueueEntryCover1Host.Visibility = first is null ? Visibility.Collapsed : Visibility.Visible;
        TvQueueEntryCover2Host.Visibility = second is null ? Visibility.Collapsed : Visibility.Visible;
        TvQueueEntryEmptyIcon.Visibility = n == 0 ? Visibility.Visible : Visibility.Collapsed;
        TvQueueEntryCovers.Width = n == 0 ? 44 : n == 1 ? 44 : 78;
        AutomationProperties.SetName(TvQueueEntry, n == 0 ? "Play Next, empty" : $"Play Next, {n} queued");
    }

    /// <summary>
    /// D-pad in Play Next: the entry, the posters (Left / Right in queue order), then Pick something / Pick from my library /
    /// Want to read below them. Up from the entry goes back to the rail.
    /// </summary>
    private bool TvQueueNav(FrameworkElement f, NavCommand cmd)
    {
        if (ReferenceEquals(f, TvQueueEntry))
        {
            switch (cmd)
            {
                case NavCommand.Up:
                    if (_railPosters.Count == 0) return false; // nothing played yet: the header
                    if (_tvQueueOpen) SetTvQueueOpen(false, "Up from Play Next", focus: false);
                    TvRoot.UpdateLayout();
                    FocusTvRail(null);
                    return true;
                case NavCommand.Down:
                    if (!_tvQueueOpen) return true;
                    if (_vm.PlayNext.Count > 0) return FocusQueue(TvQueueRemembered(), "qposter");
                    return FocusPickButton();
                case NavCommand.Right when TvQueueViewButton.IsVisible: // v1.57 the View button beside the entry
                    PadNavigator.SetFocus(TvQueueViewButton); OnTvFocus(TvQueueViewButton); return true;
                case NavCommand.Left or NavCommand.Right: return true;
                default: return false;
            }
        }
        if (ReferenceEquals(f, TvQueueViewButton)) // v1.57 Left back to the entry; Up / Down as from the entry
        {
            switch (cmd)
            {
                case NavCommand.Left: FocusTvQueueEntry(); return true;
                case NavCommand.Right: return true;
                case NavCommand.Up or NavCommand.Down: return TvQueueNav(TvQueueEntry, cmd);
                default: return false;
            }
        }
        if (TvPlayNextHeader.IsAncestorOf(f))
        {
            if (cmd == NavCommand.Up)
            {
                if (_vm.PlayNext.Count > 0) return FocusQueue(TvQueueRemembered(), "qposter");
                FocusTvQueueEntry();
                return true;
            }
            if (cmd == NavCommand.Down) return true; // the last row: stay
            var side = PadNavigator.Move(TvPlayNextHeader, cmd, null, (_, _) => { });
            if (side is not null) OnTvFocus(side);
            return true;
        }
        if (f.Tag is "qposter" && TvPlayNextList.IsAncestorOf(f) && f.DataContext is PlayNextRowViewModel row)
        {
            int n = _vm.PlayNext.Count, i = _vm.PlayNext.IndexOf(row);
            switch (cmd)
            {
                case NavCommand.Left when i > 0: return FocusQueue(_vm.PlayNext[i - 1].Id, "qposter");
                case NavCommand.Right when i < n - 1: return FocusQueue(_vm.PlayNext[i + 1].Id, "qposter");
                case NavCommand.Left or NavCommand.Right: return true; // the row's end: stay
                case NavCommand.Up: FocusTvQueueEntry(); return true;
                case NavCommand.Down:
                    var first = PadNavigator.Collect(TvPlayNextHeader, null).FirstOrDefault(b => b.IsVisible);
                    if (first is not null) { PadNavigator.SetFocus(first); OnTvFocus(first); TvReveal(first); }
                    return true;
            }
        }
        return false;
    }

    /// <summary>The poster Play Next last had focus on (else the first).</summary>
    private Guid? TvQueueRemembered() => _tvQueueLast is Guid id && _queue.Contains(id) ? id : null;
    private Guid? _tvQueueLast;

    // ---------- X on a queue poster: Earlier / Later / Remove ----------

    /// <summary>The queue rows of the game menu (opened from a Play Next poster): position, Earlier, Later, Remove.</summary>
    private IEnumerable<SheetRow> TvQueueRows(Guid rowId, string title)
    {
        int at = _queue.IndexOf(rowId), n = _queue.Count;
        if (at < 0) yield break;
        yield return new SheetRow(null, false, $"Play Next · #{at + 1} of {n}", false, "", () => { }) { Heading = true };
        yield return new SheetRow(null, false, "Move earlier", false, $"Move {title} earlier in Play Next", () => MovePlayNext(rowId, -1, "qposter", "TV game menu: Earlier"))
            { Glyph = "", Enabled = at > 0, Note = at > 0 ? $"to #{at}" : "already first", Key = "qup" };
        yield return new SheetRow(null, false, "Move later", false, $"Move {title} later in Play Next", () => MovePlayNext(rowId, +1, "qposter", "TV game menu: Later"))
            { Glyph = "", Enabled = at < n - 1, Note = at < n - 1 ? $"to #{at + 2}" : "already last", Key = "qdown" };
        yield return new SheetRow(null, false, "Remove from Play Next", false, $"Remove {title} from Play Next", () => RemoveFromPlayNext(rowId, "TV game menu", refocus: true, "qposter"))
            { Glyph = "", Note = "stays in your library", Key = "qremove" };
    }

    /// <summary>A queued game that was deleted from the library (no game menu): only its queue actions.</summary>
    private void OpenTvQueueRowSheet(PlayNextRowViewModel row, FrameworkElement anchor)
    {
        var rows = TvQueueRows(row.Id, row.Title).ToList();
        if (rows.Count == 0) return;
        void Restore() => FocusQueue(_queue.Contains(row.Id) ? row.Id : _queue.Items.FirstOrDefault()?.Id, "qposter");
        OpenTvSheet(row.Title, row.IsRemoved ? "No longer in your library" : row.StateLabel, rows, anchor, "queue poster", onCancel: Restore, width: TvMenuWidth);
    }
}
