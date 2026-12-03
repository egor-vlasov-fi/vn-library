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
    private Controls.CoverCarousel LibCar => _libCarouselField ??= new(() => TvMotion, MotionEase, Dispatcher) { Geometry = Rail, KeepBefore = 4, KeepAfter = 9 };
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
    }

    /// <summary>The selected cover a little left of the centre (the next ones show more of the list).</summary>
    private void CentreLibCarousel()
    {
        double w = TvLibCarouselClip.ActualWidth;
        if (w <= 0) return;
        LibCar.Geometry = Rail with { Left = Math.Max(Rail.Left, Math.Round((w - Rail.Width) / 2 - Rail.SmallPitch / 2)) };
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
            var b = new Button { Style = (Style)FindResource("TvRailCover"), Tag = "cover", DataContext = vm, Width = Rail.Width, Height = Rail.Height, Content = img };
            AutomationProperties.SetName(b, vm.Title);
            b.Click += LibCarousel_Click;
            LibCar.Prepare(b);
            Canvas.SetTop(b, Rail.Top);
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
        if (LibCar.Items.ElementAtOrDefault(LibCar.Index)?.DataContext is not EntryViewModel vm) { TvLibCarTitle.Text = TvLibCarMeta.Text = ""; return; }
        TvLibCarTitle.Text = vm.Title;
        var bits = new List<string>();
        if (vm.ShelfMeta is { Length: > 0 } meta) bits.Add(meta);
        if (PlayTimeText.Short(vm.Model.PlayTimeSeconds, vm.Model.LastPlayedUtc, DateTime.UtcNow) is { Length: > 0 } pt) bits.Add(pt);
        bits.Add($"{LibCar.Index + 1} / {LibCar.Items.Count}");
        TvLibCarMeta.Text = string.Join("  ·  ", bits);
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
            double scale = d == 0 ? 1 : 0.86, opacity = d == 0 ? 1 : d == 1 ? 0.86 : 0.72;
            if (b.RenderTransform is not ScaleTransform st) { b.RenderTransformOrigin = new Point(0.5, 1); b.RenderTransform = st = new ScaleTransform(1, 1); }
            if (ms == 0)
            {
                st.BeginAnimation(ScaleTransform.ScaleXProperty, null); st.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                st.ScaleX = st.ScaleY = scale; b.BeginAnimation(OpacityProperty, null); b.Opacity = opacity;
                continue;
            }
            var sa = new DoubleAnimation(scale, dur) { EasingFunction = MotionEase };
            st.BeginAnimation(ScaleTransform.ScaleXProperty, sa);
            st.BeginAnimation(ScaleTransform.ScaleYProperty, sa);
            b.BeginAnimation(OpacityProperty, new DoubleAnimation(opacity, dur) { EasingFunction = MotionEase });
        }
    }
}
