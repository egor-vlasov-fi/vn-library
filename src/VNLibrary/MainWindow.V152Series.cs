using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using VNLibrary.Core;

namespace VNLibrary;

/// <summary>
/// v1.52 long Series strips (Grisaia no Kajitsu: the series, alternative versions and side stories on one horizontal strip). The
/// overflow is visible: a position track under the strip and "N more" markers with a chevron at the edge that has cards beyond it.
/// Focus moves still scroll the card and its caption whole into view, now with a peek of the next card when there is one. Mouse
/// users can drag the strip with the left button: it starts after a small movement, follows the pointer and ends in a short,
/// controlled flick; a click without a drag still opens the card, and releasing after a drag never does. Pen and touch are left
/// to the system; D-pad, stick and keyboard are unchanged. Details opened from a card come back to the same card and scroll.
/// </summary>
public partial class MainWindow
{
    private Grid? _seriesOverflow;
    private Border? _seriesTrack, _seriesThumb, _seriesMoreLeft, _seriesMoreRight;
    private TextBlock? _seriesMoreLeftText, _seriesMoreRightText;
    private double? _seriesReturnOffset;
    /// <summary>Test windows only: posted mouse messages don't change the system's button state, so a test says the button is held.</summary>
    internal static bool DebugMouseHeld;

    /// <summary>The track and the "more" markers, laid over the strip's row; updated whenever the strip scrolls or changes.</summary>
    private void EnsureSeriesOverflow(Grid card)
    {
        if (_seriesOverflow is not null || _seriesScroll is null) return;
        _seriesOverflow = new Grid { IsHitTestVisible = false, Margin = new Thickness(-40, 0, -40, 0) };
        Grid.SetRow(_seriesOverflow, 2);
        Border More(bool right, out TextBlock text)
        {
            text = new TextBlock { FontSize = 19, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.White };
            var chevron = new TextBlock { Text = right ? "" : "", FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 18, VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.White,
                Margin = right ? new Thickness(10, 1, 0, 0) : new Thickness(0, 1, 10, 0) };
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            if (right) { row.Children.Add(text); row.Children.Add(chevron); } else { row.Children.Add(chevron); row.Children.Add(text); }
            return new Border
            {
                HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(right ? 0 : 18, 0, right ? 18 : 0, 40),
                Padding = new Thickness(16, 8, 16, 9), CornerRadius = new CornerRadius(20), Background = new SolidColorBrush(Color.FromArgb(0xD0, 0x12, 0x0D, 0x10)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x50, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1), Child = row, Visibility = Visibility.Collapsed,
            };
        }
        _seriesMoreLeft = More(false, out _seriesMoreLeftText);
        _seriesMoreRight = More(true, out _seriesMoreRightText);
        AutomationProperties.SetName(_seriesMoreRight, "More series cards to the right"); _seriesMoreRight.Tag = "seriesmore"; _seriesMoreLeft.Tag = "seriesmoreleft";
        _seriesThumb = new Border { Height = 4, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left };
        _seriesThumb.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
        _seriesTrack = new Border { Height = 4, CornerRadius = new CornerRadius(2), VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(48, 0, 40, 2), Background = new SolidColorBrush(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF)),
            Child = _seriesThumb, Visibility = Visibility.Collapsed };
        _seriesOverflow.Children.Add(_seriesTrack);
        _seriesOverflow.Children.Add(_seriesMoreLeft);
        _seriesOverflow.Children.Add(_seriesMoreRight);
        card.Children.Add(_seriesOverflow);
        _seriesScroll.ScrollChanged += (_, _) => UpdateSeriesOverflow();
        EnableMouseDragScroll(_seriesScroll, "Series");
    }

    /// <summary>How many cards lie beyond each edge, and where the view is along the strip.</summary>
    private void UpdateSeriesOverflow()
    {
        if (_seriesScroll is not { } sv || _seriesTrack is null || _seriesRows is null) return;
        double extent = sv.ExtentWidth, view = sv.ViewportWidth, at = sv.HorizontalOffset;
        bool over = extent > view + 1;
        _seriesTrack.Visibility = over ? Visibility.Visible : Visibility.Collapsed;
        int left = 0, right = 0;
        if (over)
        {
            double tw = _seriesTrack.ActualWidth > 0 ? _seriesTrack.ActualWidth : view;
            _seriesThumb!.Width = Math.Max(24, tw * view / extent);
            _seriesThumb.Margin = new Thickness((tw - _seriesThumb.Width) * (at / Math.Max(1, extent - view)), 0, 0, 0);
            var m = _seriesRows.Margin;
            foreach (var b in SeriesButtons())
            {
                if (!b.IsLoaded) continue;
                double x0 = b.TranslatePoint(new Point(0, 0), _seriesRows).X + m.Left, x1 = x0 + b.ActualWidth;
                if (x1 - b.ActualWidth * 0.5 > at + view) right++;       // less than half of it shows: it counts as "more"
                else if (x0 + b.ActualWidth * 0.5 < at) left++;
            }
        }
        _seriesMoreRight!.Visibility = right > 0 ? Visibility.Visible : Visibility.Collapsed;
        _seriesMoreLeft!.Visibility = left > 0 ? Visibility.Visible : Visibility.Collapsed;
        _seriesMoreRightText!.Text = $"{right} more";
        _seriesMoreLeftText!.Text = $"{left} more";
        AutomationProperties.SetItemStatus(_seriesMoreRight, $"{right} more");
    }

    /// <summary>
    /// v1.52 left-button drag scrolling (mouse only) for a horizontal strip: begins after 8 px of mostly sideways movement, follows the
    /// pointer while held, and ends in a short flick that slows down within about half a second. A click without a drag reaches the card;
    /// a release after a drag is swallowed, so it never opens one.
    /// </summary>
    private void EnableMouseDragScroll(ScrollViewer sv, string name)
    {
        Point? down = null; double startOffset = 0; bool dragging = false;
        var samples = new List<(long T, double X)>();
        DispatcherTimer? flick = null; double velocity = 0; long lastTick = 0;
        void StopFlick() { flick?.Stop(); velocity = 0; }
        sv.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (e.StylusDevice is not null) return; // pen and touch: the system's own handling
            StopFlick();
            down = e.GetPosition(sv); startOffset = sv.HorizontalOffset; dragging = false; samples.Clear();
        };
        sv.PreviewMouseMove += (_, e) =>
        {
            if (down is not { } d || e.LeftButton != MouseButtonState.Pressed && !(DebugHooks && DebugMouseHeld) || e.StylusDevice is not null) return;
            var p = e.GetPosition(sv);
            double dx = p.X - d.X, dy = p.Y - d.Y;
            if (!dragging)
            {
                if (Math.Abs(dx) < 8 || Math.Abs(dx) < Math.Abs(dy)) return;
                dragging = true;
                sv.CaptureMouse(); // the card under the pointer loses its press: no click at release
                Log.Info($"{name}: mouse drag started at {sv.HorizontalOffset:0}");
            }
            sv.ScrollToHorizontalOffset(Math.Clamp(startOffset - dx, 0, Math.Max(0, sv.ExtentWidth - sv.ViewportWidth)));
            long now = Environment.TickCount64;
            samples.Add((now, p.X));
            samples.RemoveAll(s => now - s.T > 90);
            e.Handled = true;
        };
        sv.PreviewMouseLeftButtonUp += (_, e) =>
        {
            bool was = dragging;
            bool pressed = down is not null;
            down = null; dragging = false;
            if (!was) { if (pressed && DebugHooks) Log.Info($"{name}: press without a drag passed on to '{((e.OriginalSource as FrameworkElement)?.DataContext is Views.DiscoverRow r ? r.Result.Vn.Id : e.OriginalSource?.GetType().Name)}' (not handled)"); return; }
            e.Handled = true; // never a click after a drag
            sv.ReleaseMouseCapture();
            if (samples.Count >= 2 && samples[^1].T > samples[0].T)
                velocity = Math.Clamp(-(samples[^1].X - samples[0].X) / (samples[^1].T - samples[0].T), -3.0, 3.0); // px per ms, capped
            Log.Info($"{name}: mouse drag ended at {sv.HorizontalOffset:0}; flick {velocity:0.00} px/ms");
            if (Math.Abs(velocity) < 0.15 || !Animate) { velocity = 0; return; }
            flick ??= new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(15) };
            lastTick = Environment.TickCount64;
            flick.Tick -= OnFlick; flick.Tick += OnFlick;
            flick.Start();
        };
        sv.LostMouseCapture += (_, _) => { if (dragging && !(DebugHooks && DebugMouseHeld)) { dragging = false; down = null; } }; // (posted test input has no real button down, so the system drops the capture)
        void OnFlick(object? s, EventArgs e)
        {
            long now = Environment.TickCount64; double dt = Math.Max(1, now - lastTick); lastTick = now;
            double max = Math.Max(0, sv.ExtentWidth - sv.ViewportWidth), next = sv.HorizontalOffset + velocity * dt;
            sv.ScrollToHorizontalOffset(Math.Clamp(next, 0, max));
            velocity *= Math.Pow(0.993, dt); // about half a second to settle
            if (Math.Abs(velocity) < 0.03 || next <= 0 || next >= max) StopFlick();
        }
    }
}
