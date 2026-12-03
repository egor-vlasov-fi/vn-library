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
    private bool LibCarousel => string.Equals(S.Settings.TvLibraryView, "Carousel", StringComparison.OrdinalIgnoreCase);
    private Controls.CoverCarousel? _libCarouselField;
    private Controls.CoverCarousel LibCar => _libCarouselField ??= new(() => TvMotion, MotionEase, Dispatcher) { Geometry = Rail with { Centered = true }, KeepBefore = 6, KeepAfter = 6 };
    private bool _libCarHooked, _libCarDirty = true;

    private void HookLibCarousel()
    {
        if (_libCarHooked) return;
        _libCarHooked = true;
        _tvLibrary.CollectionChanged += (_, _) =>
        {
            _libCarDirty = true;
            if (LibCarousel && _tv) Dispatcher.BeginInvoke(() => { if (_libCarDirty) RebuildLibCarousel(); }, DispatcherPriority.Background);
        };
        TvLibCarouselClip.SizeChanged += (_, e) => { if (e.WidthChanged) { CentreLibCarousel(); LibCar.Place(animate: false); } };
        TvLibCarousel.SizeChanged += (_, e) => { if (e.HeightChanged) { CentreLibCarousel(); LibCar.Place(animate: false); } };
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

    private void RebuildLibCarousel()
    {
        HookLibCarousel();
        _libCarDirty = false;
        var keep = LibCar.Items.ElementAtOrDefault(LibCar.Index)?.DataContext as EntryViewModel ?? _vm.Selected;
        TvLibCarouselCanvas.Children.Clear();
        LibCar.Items.Clear();
        CentreLibCarousel();
        foreach (var vm in _tvLibrary)
        {
            var img = new Image { Stretch = Stretch.UniformToFill };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            img.SetBinding(Image.SourceProperty, new Binding(nameof(EntryViewModel.Cover)));
            var b = new Button { Style = (Style)FindResource("TvRailCover"), Tag = "cover", DataContext = vm, Width = LibCar.Geometry.Width, Height = LibCar.Geometry.Height, Content = img };
            AutomationProperties.SetName(b, vm.Title);
            b.Click += LibCarousel_Click;
            LibCar.Prepare(b);
            TvLibCarouselCanvas.Children.Add(b);
            LibCar.Items.Add(b);
        }
        LibCar.Index = Math.Max(0, keep is null ? 0 : _tvLibrary.IndexOf(keep));
        LibCar.Place(animate: false);
        UpdateLibCarouselInfo();
        Log.Info($"TV Library carousel: {LibCar.Items.Count} cover(s), selected {LibCar.Index + 1}");
    }

    private void LibCarousel_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: EntryViewModel vm } b) return;
        int i = LibCar.Items.IndexOf(b);
        if (i >= 0 && i != LibCar.Index) { SelectLibCarousel(i, "click"); return; } // a click on a small cover selects it first
        TvCoverAccept(vm, b);
    }

    private FrameworkElement? LibCarouselFocusTarget(EntryViewModel vm)
    {
        if (_libCarDirty || LibCar.Items.Count != _tvLibrary.Count) RebuildLibCarousel();
        int i = _tvLibrary.IndexOf(vm);
        if (i < 0) return LibCar.Items.FirstOrDefault();
        if (i != LibCar.Index) { LibCar.Index = i; LibCar.Place(animate: false); UpdateLibCarouselInfo(); }
        var p = LibCar.Items[i];
        p.Focusable = true;
        return p;
    }

    /// <summary>Left / Right on a carousel cover; Up / Down leave it the normal way. Down from the View button: the selected title.</summary>
    private bool LibCarouselMove(FrameworkElement f, NavCommand cmd)
    {
        if (cmd == NavCommand.Down && ReferenceEquals(f, TvLibViewButton) && _tvLibrary.Count > 0) { FocusTvGame(_vm.Selected, "cover"); return true; }
        if (cmd is not (NavCommand.Left or NavCommand.Right) || !TvLibCarouselCanvas.IsAncestorOf(f)) return false;
        SelectLibCarousel(LibCar.Index + (cmd == NavCommand.Right ? 1 : -1), cmd.ToString());
        return true;
    }

    private void SelectLibCarousel(int index, string how)
    {
        int n = LibCar.Items.Count;
        if (n == 0) return;
        index = Math.Clamp(index, 0, n - 1);
        bool moved = index != LibCar.Index;
        LibCar.Index = index;
        if (moved) LibCar.Place(animate: true);
        var p = LibCar.Items[index];
        p.Focusable = true;
        PadNavigator.SetFocus(p);
        OnTvFocus(p);
        if (p.DataContext is EntryViewModel vm) { _tvFocus = (vm.Id, "cover"); if (!ReferenceEquals(_vm.Selected, vm)) _vm.Selected = vm; }
        UpdateLibCarouselInfo();
        if (moved)
        {
            Cue(UiCue.Navigate, "library carousel");
            Log.Info($"TV Library carousel: cover {index + 1} of {n} ({how}; {TvMotion})");
            LibCar.SettleLater(() => { LibCar.Place(animate: false); if (DebugHooks) Log.Info("Library carousel settled: " + LibCar.Describe()); });
        }
        QueueTvHints();
    }

    private void UpdateLibCarouselInfo()
    {
        var vm = LibCar.Items.ElementAtOrDefault(LibCar.Index)?.DataContext as EntryViewModel;
        // v1.32 the same figures as Details: total play time (Steam's own total for Steam editions; v1.31 showed VN Library's count,
        // so a short latest session read like the total) and last played on its own line. The position counts the list on screen
        // (the collection when one is open) and is left out when there is one title (the header already says so).
        int n = LibCar.Items.Count;
        TvLibCarCaption.Show(vm, n > 1 ? $"{LibCar.Index + 1} / {n}" : null);
    }

    /// <summary>View: Grid ⇄ Carousel. The selected title stays selected (and in view) in the other view; focus stays on the button.</summary>
    private void TvLibView_Click(object sender, RoutedEventArgs e)
    {
        var sel = (PadNavigator.FocusOf(this) as FrameworkElement)?.DataContext as EntryViewModel ?? _vm.Selected;
        S.Settings.TvLibraryView = LibCarousel ? "Grid" : "Carousel";
        S.SaveSettings();
        UpdateLibViewButton();
        if (LibCarousel) { RebuildLibCarousel(); if (sel is not null) LibCarouselFocusTarget(sel); }
        UpdateTvEmptyStates();
        if (!LibCarousel && sel is not null && TvPart(TvLibraryList, sel, "cover") is { } g) TvReveal(g);
        Cue(UiCue.Confirm, "library view");
        Log.Info($"TV Library view → {S.Settings.TvLibraryView} (selected '{sel?.Title}')");
        QueueTvHints();
    }

    private void UpdateLibViewButton()
    {
        TvLibViewText.Text = LibCarousel ? "View: Carousel" : "View: Grid";
        TvLibViewIcon.Text = LibCarousel ? "" : "";
        AutomationProperties.SetName(TvLibViewButton, LibCarousel ? "Library view: Carousel. Press for Grid" : "Library view: Grid. Press for Carousel");
    }

    // ---------- Discover rail: the carousel's emphasis on the selected poster ----------

    /// <summary>The selected suggestion full size, its neighbours smaller and softer (as in the carousel); Off: at once.</summary>
    private void EmphasizeTvDiscover()
    {
        int ms = Motion.StripGlide(TvMotion);
        var dur = TimeSpan.FromMilliseconds(ms);
        for (int i = 0; i < TvDiscoverStrip.Children.Count; i++)
        {
            if (TvDiscoverPoster(i) is not FrameworkElement b) continue;
            int d = Math.Abs(i - _dFocus);
            // v1.33 the poster stays fully opaque; neighbours are darkened by a black layer over the cover itself (v1.31 faded the
            // whole poster to 0.86 / 0.72, so the backdrop — even its text — showed through the covers).
            double scale = d == 0 ? 1 : 0.86, dim = d == 0 ? 0 : d == 1 ? 0.18 : 0.32;
            if (b.RenderTransform is not ScaleTransform st) { b.RenderTransformOrigin = new Point(0.5, 1); b.RenderTransform = st = new ScaleTransform(1, 1); }
            b.BeginAnimation(OpacityProperty, null); b.Opacity = 1;
            var shade = (b as Button)?.Content is Grid face ? face.Children.OfType<Border>().FirstOrDefault(x => x.Tag is "dim") : null;
            if (ms == 0)
            {
                st.BeginAnimation(ScaleTransform.ScaleXProperty, null); st.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                st.ScaleX = st.ScaleY = scale;
                if (shade is not null) { shade.BeginAnimation(OpacityProperty, null); shade.Opacity = dim; }
                continue;
            }
            var sa = new DoubleAnimation(scale, dur) { EasingFunction = MotionEase };
            st.BeginAnimation(ScaleTransform.ScaleXProperty, sa);
            st.BeginAnimation(ScaleTransform.ScaleYProperty, sa);
            shade?.BeginAnimation(OpacityProperty, new DoubleAnimation(dim, dur) { EasingFunction = MotionEase });
        }
    }
}
