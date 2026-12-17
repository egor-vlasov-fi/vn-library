using System.Collections.Specialized;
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

namespace VNLibrary;

/// <summary>
/// v1.31 the Continue carousel elsewhere. TV Library gets a Carousel view beside Grid (View button in its filter bar; the choice is
/// kept): the same list as the grid (search, status, collection, sort), the same cover actions (A launch menu, X game menu, Y
/// Details) and the selected title kept when switching views. The Discover rail keeps its own sets (Next, Shuffle, order) and
/// gets the carousel's emphasis: the selected poster full size, its neighbours smaller and softer, gliding per the Motion level.
/// Both use <see cref="Controls.CoverCarousel"/>, the code Continue runs on.
/// </summary>
public partial class MainWindow
{
    private bool LibCarousel => string.Equals(PageView("Library"), "Carousel", StringComparison.OrdinalIgnoreCase); // v1.56 per shelf
    private Controls.CoverCarousel? _libCarouselField;
    private Controls.CoverCarousel LibCar => _libCarouselField ??= new(() => TvMotion, MotionEase, Dispatcher) { Geometry = Rail with { Centered = true }, KeepBefore = 6, KeepAfter = 6 };
    private bool _libCarHooked, _libCarDirty = true;

    private void HookLibCarousel()
    {
        if (_libCarHooked) return;
        _libCarHooked = true;
        HookLibCarouselDrag(); // v1.65
        _tvLibrary.CollectionChanged += (_, _) =>
        {
            _libCarDirty = true;
            if (LibCarousel && _tv) Dispatcher.BeginInvoke(() => { if (_libCarDirty) RebuildLibCarousel(); }, DispatcherPriority.Background);
        };
        TvLibCarouselClip.SizeChanged += (_, e) => { if (e.WidthChanged) { CentreLibCarousel(); LibCar.Place(animate: false); } };
        TvLibCarousel.SizeChanged += (_, e) => { if (e.HeightChanged) { CentreLibCarousel(); LibCar.Place(animate: false); } };
        // v1.34 as on Continue: built while hidden, it is fitted and placed when it shows (never with the placeholder centre)
        TvLibCarouselClip.IsVisibleChanged += (_, _) =>
        {
            if (!TvLibCarouselClip.IsVisible || LibCar.Items.Count == 0) return;
            TvLibCarouselClip.UpdateLayout();
            CentreLibCarousel(); LibCar.Place(animate: false);
        };
    }

    /// <summary>
    /// v1.32 the selected cover centred on the page's centre line, which is also the caption's axis (v1.31 put it left of the centre,
    /// so the centred title drifted beside it: Tsui no Sora Remake, a one-title collection). Covers as large as the page allows.
    /// </summary>
    private void CentreLibCarousel()
    {
        double w = TvLibCarouselClip.ActualWidth, h = TvLibCarousel.ActualHeight;
        if (w <= 0 || h <= 0) return;
        var (cw, ch) = Rail.Width > 0 ? RailLayout.Fit(h, reserve: 48 + 214, min: 380, max: 620) : (Rail.Width, Rail.Height);
        var g = CentredRail(w, cw, ch);
        if (g == LibCar.Geometry) return;
        LibCar.Geometry = g;
        TvLibCarouselClip.Height = ch + 48;
        LibCar.Resize();
        Log.Info($"TV Library carousel: covers {cw:0}×{ch:0} centred at {g.Left:0} (page {w:0}×{h:0})");
    }

    private int _libCarouselStart;
    private long _libCarLastMove;
    private int _libCarouselCount;
    private bool LibCarouselNeedsRebuild => _libCarDirty || _libCarouselCount != _tvLibrary.Count;

    private void RebuildLibCarousel(int? selectedIndex = null)
    {
        HookLibCarousel();
        _libCarDirty = false;
        var keep = LibCar.Items.ElementAtOrDefault(LibCar.Index)?.DataContext as EntryViewModel ?? _vm.Selected;
        TvLibCarouselCanvas.Children.Clear();
        LibCar.Items.Clear();
        CentreLibCarousel();
        const int window = 23;
        _libCarouselCount = _tvLibrary.Count;
        int selected = Math.Max(0, selectedIndex ?? (keep is null ? 0 : _tvLibrary.IndexOf(keep)));
        _libCarouselStart = Math.Clamp(selected - window / 2, 0, Math.Max(0, _libCarouselCount - window));
        foreach (var vm in _tvLibrary.Skip(_libCarouselStart).Take(window))
        {
            var img = new Image { Stretch = Stretch.UniformToFill };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            img.SetBinding(Image.SourceProperty, new Binding(nameof(EntryViewModel.Cover)));
            // v1.34 the Grid's favourite star in the cover's top-right corner (every cover, neighbours too; bound, so it follows edits)
            var face = new Grid { Children = { img, DemoRibbonFor(), CarouselFavoriteBadge() } }; // v1.39 DEMO ribbon (top-left)
            var b = new Button { Style = (Style)FindResource("TvRailCover"), Tag = "cover", DataContext = vm, Width = LibCar.Geometry.Width, Height = LibCar.Geometry.Height, Content = face };
            AutomationProperties.SetName(b, vm.Title);
            b.Click += LibCarousel_Click;
            LibCar.Prepare(b);
            TvLibCarouselCanvas.Children.Add(b);
            LibCar.Items.Add(b);
        }
        LibCar.Index = selected - _libCarouselStart;
        LibCar.Place(animate: false);
        UpdateLibCarouselInfo();
        Log.Info($"TV Library carousel: {_libCarouselCount} cover(s), selected {_libCarouselStart + LibCar.Index + 1}");
    }

    /// <summary>v1.39 the DEMO ribbon in a poster's upper-left corner, bound to the edition (shown only for demos; every cover, neighbours too).</summary>
    private FrameworkElement DemoRibbonFor(double fraction = 0.50, double max = 230)
    {
        // v1.40 larger and bolder in TV carousels (was 0.36 / 120): readable on a neighbouring poster at 0.7 scale
        var r = new Controls.DemoRibbon { Fraction = fraction, Size = max, Bold = true };
        r.SetBinding(VisibilityProperty, new Binding(nameof(EntryViewModel.IsDemo)) { Converter = (IValueConverter)FindResource("BoolVis") });
        return r;
    }

    /// <summary>v1.34 the same badge as the TV Grid's favourite (a dark disc with a light outline and the accent star).</summary>
    private FrameworkElement CarouselFavoriteBadge()
    {
        var star = new TextBlock { Style = (Style)FindResource("Icon"), Text = "", FontSize = 18, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        star.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
        var disc = new Border
        {
            Width = 38, Height = 38, CornerRadius = new CornerRadius(19), Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x10, 0x0C, 0x0E)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0xB3, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1.5),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 10, 10, 0), IsHitTestVisible = false, Child = star,
        };
        AutomationProperties.SetName(disc, "Favorite");
        disc.SetBinding(VisibilityProperty, new Binding(nameof(EntryViewModel.IsFavorite)) { Converter = (IValueConverter)FindResource("BoolVis") });
        return disc;
    }

    private void LibCarousel_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: EntryViewModel vm } b) return;
        int i = LibCar.Items.IndexOf(b);
        if (i >= 0 && i != LibCar.Index) { SelectLibCarousel(_libCarouselStart + i, "click"); return; } // a click on a small cover selects it first
        TvCoverAccept(vm, b);
    }

    private FrameworkElement? LibCarouselFocusTarget(EntryViewModel vm)
    {
        int i = _tvLibrary.IndexOf(vm);
        if (LibCarouselNeedsRebuild || i < _libCarouselStart || i >= _libCarouselStart + LibCar.Items.Count)
            RebuildLibCarousel(i < 0 ? null : i);
        if (i < 0) return LibCar.Items.FirstOrDefault();
        i -= _libCarouselStart;
        if (i != LibCar.Index) { LibCar.Index = i; LibCar.Place(animate: false); UpdateLibCarouselInfo(); }
        var p = LibCar.Items[i];
        p.Focusable = true;
        return p;
    }

    /// <summary>Left / Right on a carousel cover; Up / Down leave it the normal way. Down from the View button: the selected title.</summary>
    private bool LibCarouselMove(FrameworkElement f, NavCommand cmd)
    {
        if (cmd == NavCommand.Down && (ReferenceEquals(f, TvLibViewButton) || ReferenceEquals(f, TvLibSortButton)) && _tvLibrary.Count > 0) { FocusTvGame(_vm.Selected, "cover"); return true; }
        // v1.36 Up from a cover: the filter bar's View button (its pair: Down from it comes back here); Sort is one Right away
        if (cmd == NavCommand.Up && TvLibCarouselCanvas.IsAncestorOf(f) && TvLibViewButton.IsVisible) { PadNavigator.SetFocus(TvLibViewButton); OnTvFocus(TvLibViewButton); QueueTvHints(); return true; }
        if (cmd is not (NavCommand.Left or NavCommand.Right) || !TvLibCarouselCanvas.IsAncestorOf(f)) return false;
        SelectLibCarousel(_libCarouselStart + LibCar.Index + (cmd == NavCommand.Right ? 1 : -1), cmd.ToString());
        return true;
    }

    /// <param name="fromDrag">v1.65 a mouse drag ended: the covers glide from where the pointer left them (also back to the same
    /// cover), and the strip isn't rebuilt around the new selection now (that would replace the glide with a jump; the next step does it)</param>
    private void SelectLibCarousel(int index, string how, bool fromDrag = false)
    {
        int n = _tvLibrary.Count;
        if (n == 0) return;
        index = Math.Clamp(index, 0, n - 1);
        bool moved = index != _libCarouselStart + LibCar.Index;
        int relative = index - _libCarouselStart;
        bool recenter = !fromDrag && ((_libCarouselStart > 0 && relative < 4)
            || (_libCarouselStart + LibCar.Items.Count < n && relative >= LibCar.Items.Count - 4));
        // v1.53 held or reversed input (moves under 260 ms apart) glides briefly, so the cover keeps up with the controller
        long nowTick = Environment.TickCount64;
        bool rapid = moved && !fromDrag && nowTick - _libCarLastMove < 470 && !Services.PadNavigator.V152Queue; // the previous glide (460 ms) still in flight, the hold delay (400 ms) included
        if (moved) _libCarLastMove = nowTick;
        if (recenter) RebuildLibCarousel(index);
        else
        {
            LibCar.Index = relative;
            if (moved || fromDrag) LibCar.Place(animate: true, rapid: rapid);
        }
        if (moved) CarouselLag.Moved(LibCar, rapid);
        var p = LibCar.Items[LibCar.Index];
        p.Focusable = true;
        PadNavigator.SetFocus(p);
        OnTvFocus(p);
        if (p.DataContext is EntryViewModel vm) { _tvFocus = (vm.Id, "cover"); if (!ReferenceEquals(_vm.Selected, vm)) _vm.Selected = vm; }
        UpdateLibCarouselInfo();
        if (moved || fromDrag)
        {
            if (moved) Cue(UiCue.Navigate, "library carousel");
            Log.Info($"TV Library carousel: cover {index + 1} of {n} ({how}; {TvMotion})");
            LibCar.SettleLater(() =>
            {
                LibCar.Place(animate: false);
                // v1.65 after a drag: the strip is rebuilt around the selection once it rests (drawn the same at rest), so the next drag
                // or press has covers on both sides
                int rel = index - _libCarouselStart;
                if (fromDrag && LibCarousel && ((_libCarouselStart > 0 && rel < 6) || (_libCarouselStart + LibCar.Items.Count < _tvLibrary.Count && rel >= LibCar.Items.Count - 6))
                    && _tvLibrary.ElementAtOrDefault(index) is { } sel)
                {
                    bool had = LibCar.Items.Any(x => x.IsKeyboardFocusWithin || ReferenceEquals(PadNavigator.FocusOf(this), x));
                    RebuildLibCarousel(index);
                    if (had && LibCarouselFocusTarget(sel) is { } ft) PadNavigator.SetFocus(ft);
                    Log.Info($"TV Library carousel: re-centred around cover {index + 1} after the drag");
                }
                if (DebugHooks) Log.Info("Library carousel settled: " + LibCar.Describe());
            });
        }
        QueueTvHints();
    }

    private void UpdateLibCarouselInfo()
    {
        var vm = LibCar.Items.ElementAtOrDefault(LibCar.Index)?.DataContext as EntryViewModel;
        // v1.32 the same figures as Details: total play time (Steam's own total for Steam editions; v1.31 showed VN Library's count,
        // so a short latest session read like the total) and last played on its own line. The position counts the list on screen
        // (the collection when one is open) and is left out when there is one title (the header already says so).
        int n = _libCarouselCount;
        int index = _libCarouselStart + LibCar.Index;
        foreach (var nearby in _tvLibrary.Skip(Math.Max(0, index - 3)).Take(7)) RequestSteamCover(nearby);
        TvLibCarCaption.Show(vm, n > 1 ? $"{index + 1} / {n}" : null);
    }

    /// <summary>v1.56 View: a choice of Grid, Carousel and Wallpaper (MainWindow.V156Wallpaper.cs).</summary>
    private void TvLibView_Click(object sender, RoutedEventArgs e) => OpenPageViewSheet("Library", (FrameworkElement)sender);

    /// <summary>Switch the Library between Grid and Carousel (Wallpaper is applied by <see cref="ApplyPageView"/>); the selected title stays selected.</summary>
    private void ApplyLibraryLayout(EntryViewModel? sel)
    {
        if (LibCarousel) { RebuildLibCarousel(); if (sel is not null) LibCarouselFocusTarget(sel); }
        UpdateTvEmptyStates();
        if (!LibCarousel && !WallOn && sel is not null && TvPart(TvLibraryList, sel, "cover") is { } g) TvReveal(g);
    }

    private void UpdateLibViewButton()
    {
        string v = PageView("Library");
        TvLibViewText.Text = $"View: {v}";
        TvLibViewIcon.Text = v switch { "Carousel" => "", "Wallpaper" => "", "Minimal" => "", _ => "" };
        AutomationProperties.SetName(TvLibViewButton, $"Library view: {v}. Press to choose Grid, Carousel, Wallpaper or Minimal");
    }

    // ---------- Discover rail: the carousel's emphasis on the selected poster ----------

    /// <summary>v1.34 the compact rail: the selected card outlined and clear, its neighbours darker (over the picture; never transparent).</summary>
    private void EmphasizeTvDiscover() => MarkRailCards(TvDiscoverStrip, _dFocus);
}
