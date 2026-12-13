using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.ViewModels;

namespace VNLibrary;

/// <summary>
/// v1.58.1 the ordinary Wallpaper view has no hints bar, and the bar is where the latest status lived ("Refreshing…", "Couldn't
/// launch …"). The status now shows as a compact pill at the right end of the filter row while the bar is hidden: an
/// information message for 6 s, an error until the next status replaces it. Minimal shows errors only (top right).
/// </summary>
public partial class MainWindow
{
    private Border? _wallStatus;
    private TextBlock? _wallStatusText;
    private DispatcherTimer? _wallStatusTimer;
    private DateTime _wallStatusAt;
    private const double WallStatusInfoSeconds = 6;

    private void EnsureWallStatus()
    {
        if (_wallStatus is not null) return;
        _wallStatusText = new TextBlock { FontSize = 19, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Foreground = new SolidColorBrush(Color.FromRgb(0xF2, 0xE8, 0xE2)) };
        _wallStatusText.SetBinding(TextBlock.TextProperty, new Binding(nameof(MainViewModel.Status)) { Source = _vm });
        _wallStatus = new Border
        {
            Name = "WallStatus", IsHitTestVisible = false, Visibility = Visibility.Collapsed, Height = 50, MaxWidth = 760, CornerRadius = new CornerRadius(14),
            Padding = new Thickness(20, 0, 22, 0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
            Background = new SolidColorBrush(Color.FromArgb(0xD8, 0x15, 0x0F, 0x11)), BorderThickness = new Thickness(1),
            Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { new TextBlock { Style = (Style)FindResource("Icon"), Name = "WallStatusIcon", FontSize = 18, Margin = new Thickness(0, 1, 12, 0), VerticalAlignment = VerticalAlignment.Center }, _wallStatusText } },
        };
        AutomationProperties.SetName(_wallStatus, "Wallpaper status");
        Grid.SetColumnSpan(_wallStatus, 2);
        Panel.SetZIndex(_wallStatus, 120);
        TvPages.Children.Add(_wallStatus);
        _vm.PropertyChanged += WallStatusChanged;
        TvFilterBar.SizeChanged += (_, _) => PlaceWallStatus();
    }

    private void WallStatusChanged(object? s, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(MainViewModel.Status) or nameof(MainViewModel.StatusIsError))) return;
        _wallStatusAt = DateTime.UtcNow;
        Dispatcher.BeginInvoke(() => SyncWallStatus("status changed"), DispatcherPriority.Background);
    }

    /// <summary>Called on every hints pass and when the status changes.</summary>
    private void SyncWallStatus(string why = "hints")
    {
        bool footerGone = _tv && TvFooter.Visibility != Visibility.Visible && !TvDetailsOpen && !GsDetailsOpen && !TvSettingsOpen && !ProfileOpen && !TvSheetOpen;
        bool wallpaper = footerGone && _wallFooterCompact && !MinOn;
        bool minimal = footerGone && MinChrome;
        if (!wallpaper && !minimal && _wallStatus is null) return;
        EnsureWallStatus();
        string text = _vm.Status ?? "";
        bool err = _vm.StatusIsError;
        bool fresh = err || (DateTime.UtcNow - _wallStatusAt).TotalSeconds < WallStatusInfoSeconds;
        bool show = text.Length > 0 && fresh && (wallpaper || (minimal && err)) && _wallStatusAt != default;
        var icon = (TextBlock)((StackPanel)_wallStatus!.Child).Children[0];
        icon.Text = err ? "" : "";
        var accent = err ? (Brush)FindResource("DangerBrush") : new SolidColorBrush(Color.FromRgb(0xF2, 0xA4, 0x88));
        icon.Foreground = accent;
        _wallStatus.BorderBrush = err ? accent : new SolidColorBrush(Color.FromArgb(0x1F, 0xF2, 0xA4, 0x88));
        _wallStatusText!.Foreground = err ? new SolidColorBrush(Color.FromRgb(0xFF, 0xC9, 0xC2)) : new SolidColorBrush(Color.FromRgb(0xF2, 0xE8, 0xE2));
        AutomationProperties.SetHelpText(_wallStatus, text);
        bool was = _wallStatus.Visibility == Visibility.Visible;
        if (show != was)
        {
            _wallStatus.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            Log.Info($"TV status pill: {(show ? $"shown ({(err ? "error" : "info")}, {(minimal ? "Minimal" : "Wallpaper view")}): {text}" : $"hidden ({why})")}");
        }
        else if (show && why == "status changed") Log.Info($"TV status pill: now ({(err ? "error" : "info")}): {text}");
        if (show) PlaceWallStatus();
        if (show && !err)
        {
            _wallStatusTimer ??= new DispatcherTimer(DispatcherPriority.Background, Dispatcher);
            _wallStatusTimer.Stop();
            _wallStatusTimer.Interval = TimeSpan.FromSeconds(Math.Max(0.2, WallStatusInfoSeconds - (DateTime.UtcNow - _wallStatusAt).TotalSeconds));
            _wallStatusTimer.Tick -= WallStatusTick; _wallStatusTimer.Tick += WallStatusTick;
            _wallStatusTimer.Start();
        }
    }

    private void WallStatusTick(object? s, EventArgs e) { _wallStatusTimer!.Stop(); SyncWallStatus("info shown 6 s"); }

    /// <summary>In line with the filter row, right-aligned; below it when the row reaches the right edge (a large UI size wraps it).</summary>
    private void PlaceWallStatus()
    {
        if (_wallStatus is null) return;
        double top = 10; // centred on the 70-high filter row (its controls are 58)
        if (TvFilterBar.IsVisible && TvFilterBar.Children.Count > 0)
        {
            double right = 0;
            foreach (UIElement c in TvFilterBar.Children)
                if (c is FrameworkElement fe && fe.IsVisible)
                    try { right = Math.Max(right, fe.TranslatePoint(new Point(fe.ActualWidth, 0), TvPages).X); } catch (InvalidOperationException) { }
            _wallStatus.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double w = Math.Min(_wallStatus.MaxWidth, _wallStatus.DesiredSize.Width);
            if (right + 24 + w > TvPages.ActualWidth) top = TvFilterBar.ActualHeight + 10;
        }
        var m = new Thickness(0, top, 0, 0);
        if (_wallStatus.Margin != m) _wallStatus.Margin = m;
    }

    // ---------- verification ----------

    /// <summary>v1.58.1 verification (chromewatch:ms): every rendered frame for ms milliseconds, which parts of the regular Library are
    /// on screen while Minimal is the page underneath and no full-screen page covers it (Details open and not closing, Game Details).
    /// Any such frame is a flash of the regular Library. Logs each change and a summary.</summary>
    private void DebugChromeWatch(int ms)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        int frames = 0, flash = 0, coveredFrames = 0;
        string last = "?";
        var seen = new HashSet<string>();
        static bool Shown(FrameworkElement? e) => e is { IsVisible: true } && e.Opacity > 0.01;
        EventHandler? h = null;
        h = (_, _) =>
        {
            frames++;
            bool covered = (TvDetailsOpen && !_tvDetailsClosing) || GsDetailsOpen || TvSettingsOpen || ProfileOpen || SeriesOpen;
            var on = new List<string>();
            if (Shown(TvTabLibrary)) on.Add("tabs");
            if (Shown(TvFilterBar)) on.Add("filters");
            if (Shown(TvFooter)) on.Add("footer");
            if (_wallClip is { } wc && Shown(wc) && !_minTitles) on.Add("posters");
            if (_wallCapLane is { } cl && Shown(cl) && MinOn) on.Add("caption");
            string state = $"{(covered ? "covered" : _tvDetailsClosing ? "closing" : "open")}: {(on.Count == 0 ? "none" : string.Join(",", on))}";
            if (covered) coveredFrames++;
            else if (MinOn && on.Count > 0) { flash++; foreach (var x in on) seen.Add(x); }
            if (state != last) { Log.Info($"Debug chromewatch +{sw.ElapsedMilliseconds} ms frame {frames}: {state}{(MinOn ? "" : " (not Minimal)")}"); last = state; }
            if (sw.ElapsedMilliseconds >= ms)
            {
                CompositionTarget.Rendering -= h;
                Log.Info($"Debug chromewatch done: {frames} frames, {coveredFrames} covered, {flash} with Library chrome over Minimal{(seen.Count > 0 ? $" ({string.Join(",", seen)})" : "")}");
            }
        };
        CompositionTarget.Rendering += h;
        Log.Info($"Debug chromewatch: watching {ms} ms");
    }
}
