using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace VNLibrary.Controls;

/// <summary>
/// v1.39 the DEMO ribbon: a small green sash with white "DEMO" across a poster's upper-left corner. It stays inside the poster
/// and clear of the rounded corner itself (the band starts below / right of it), and away from the top-right corner where the
/// favorite star and the pinned badge sit. Drawn directly (no layout children), so many carousel cards cost nothing extra.
/// Place it in the poster's face, top-left aligned; <see cref="Size"/> is the square it occupies.
/// </summary>
public sealed class DemoRibbon : FrameworkElement
{
    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(nameof(Size), typeof(double), typeof(DemoRibbon),
        new FrameworkPropertyMetadata(84.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Side of the square in the poster's corner (the sash runs diagonally across it).</summary>
    public double Size { get => (double)GetValue(SizeProperty); set => SetValue(SizeProperty, value); }

    public static readonly DependencyProperty FractionProperty = DependencyProperty.Register(nameof(Fraction), typeof(double), typeof(DemoRibbon),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender,
            (d, e) => { if (d is DemoRibbon r && (double)e.NewValue > 0) { r.HorizontalAlignment = HorizontalAlignment.Stretch; r.VerticalAlignment = VerticalAlignment.Stretch; } }));

    /// <summary>When set (0–1): the square is this share of the poster's arranged width (cards that resize or scale, e.g. a
    /// carousel), at most <see cref="Size"/>; the ribbon then fills its cell without taking any room in the layout.</summary>
    public double Fraction { get => (double)GetValue(FractionProperty); set => SetValue(FractionProperty, value); }


    private static readonly Brush Band = Freeze(new LinearGradientBrush(Color.FromRgb(0x2F, 0xB3, 0x5A), Color.FromRgb(0x1E, 0x8E, 0x45), 90));
    private static readonly Pen Edge = FreezePen(new Pen(new SolidColorBrush(Color.FromArgb(0x8C, 0xFF, 0xFF, 0xFF)), 1));
    private static readonly Brush Shadow = Freeze(new SolidColorBrush(Color.FromArgb(0x66, 0, 0, 0)));

    public DemoRibbon()
    {
        IsHitTestVisible = false;
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Top;
        System.Windows.Automation.AutomationProperties.SetName(this, "Demo");
        SnapsToDevicePixels = false;
    }

    protected override Size MeasureOverride(Size availableSize) => Fraction > 0 ? new Size(0, 0) : new Size(Size, Size);

    private double Side => Fraction > 0 && RenderSize.Width > 0 ? Math.Clamp(Fraction * RenderSize.Width, 40, Size) : Size;

    protected override void OnRender(DrawingContext dc)
    {
        double s = Side;
        // the band between two diagonals: from (0, a)-(a, 0) to (0, b)-(b, 0); a leaves the rounded corner (radius ≤ 0.2·s) clear
        double a = s * 0.30, b = s * 0.62;
        var clip = new RectangleGeometry(new Rect(0, 0, s, s));
        dc.PushClip(clip);
        dc.DrawGeometry(Shadow, null, Band4(a + 2, b + 2.5));
        dc.DrawGeometry(Band, null, Band4(a, b));
        dc.DrawLine(Edge, new Point(0, a + 0.5), new Point(a + 0.5, 0));
        dc.DrawLine(Edge, new Point(0, b - 0.5), new Point(b - 0.5, 0));
        double thick = (b - a) / Math.Sqrt(2);
        double em = Math.Max(7, thick * 0.62);
        var text = new FormattedText("DEMO", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal), em, Brushes.White,
            VisualTreeHelper.GetDpi(this).PixelsPerDip);
        double mid = (a + b) / 2; // the band's centre line runs from (0, mid) to (mid, 0); its centre point is (mid/2, mid/2)
        dc.PushTransform(new TranslateTransform(mid / 2, mid / 2));
        dc.PushTransform(new RotateTransform(-45));
        dc.DrawText(text, new Point(-text.Width / 2, -text.Height / 2 - em * 0.02));
        dc.Pop(); dc.Pop();
        dc.Pop();
    }

    private static Geometry Band4(double a, double b)
    {
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(new Point(0, a), true, true);
            c.LineTo(new Point(a, 0), false, false);
            c.LineTo(new Point(b, 0), false, false);
            c.LineTo(new Point(0, b), false, false);
        }
        g.Freeze();
        return g;
    }

    private static Brush Freeze(Brush b) { b.Freeze(); return b; }
    private static Pen FreezePen(Pen p) { p.Freeze(); return p; }
}
