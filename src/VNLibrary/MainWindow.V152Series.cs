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
        _seriesScroll.GotKeyboardFocus += (_, _) => Dispatcher.BeginInvoke(UpdateSeriesOverflow, DispatcherPriority.Loaded); // v1.53 focus moves without a scroll too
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
        // v1.53 a marker never sits on the focused card (at 4K the right one covered the ring's corner): while the focused card
        // reaches under it, it steps aside; the count shows again once focus moves on
        bool coverR = false, coverL = false;
        if (over && Services.PadNavigator.FocusOf(this) is Button fb && SeriesButtons().Contains(fb) && fb.IsLoaded)
        {
            double fx0 = fb.TranslatePoint(new Point(0, 0), _seriesRows).X + _seriesRows.Margin.Left - at, fx1 = fx0 + fb.ActualWidth;
            double mw = Math.Max(_seriesMoreRight!.ActualWidth, 150) + 40;
            coverR = fx1 > view - mw; coverL = fx0 < mw;
        }
        _seriesMoreRight!.Visibility = right > 0 && !coverR ? Visibility.Visible : Visibility.Collapsed;
        _seriesMoreLeft!.Visibility = left > 0 && !coverL ? Visibility.Visible : Visibility.Collapsed;
        _seriesMoreRightText!.Text = $"{right} more";
        _seriesMoreLeftText!.Text = $"{left} more";
        AutomationProperties.SetItemStatus(_seriesMoreRight, $"{right} more");
    }

    /// <summary>v1.65 every drag-scrolled viewer by name (verification: dragsim / dragtrace replay drags through its pointer code).</summary>
    private readonly Dictionary<string, Controls.DragScroller> _dragScrollers = new();

    /// <summary>v1.52 left-button drag scrolling (mouse only); v1.65 <see cref="Controls.DragScroller"/>.</summary>
    private void EnableMouseDragScroll(ScrollViewer sv, string name, bool vertical = false)
    {
        Controls.DragScroller.DebugLog = DebugHooks;
        _dragScrollers[name] = new Controls.DragScroller(sv, name, vertical, () => Animate, () => DebugHooks && DebugMouseHeld);
    }

    private bool _dragScrollHooked;

    /// <summary>v1.53 mouse drag-scrolling on every scrollable poster surface (once; the pages keep their viewers).</summary>
    private void EnableDragScrollEverywhere()
    {
        if (_dragScrollHooked) return;
        _dragScrollHooked = true;
        EnableMouseDragScroll(TvLibraryScroll, "Library grid", vertical: true);
        EnableMouseDragScroll(TvWantScroll, "Want to read", vertical: true);
        EnableMouseDragScroll(TvCollectionsScroll, "My Collections", vertical: true);
        EnableMouseDragScroll(TvDiscoverScroll, "Discover results", vertical: true);
        EnableMouseDragScroll(TvContinueScroll, "Continue", vertical: true);
    }
}
