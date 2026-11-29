using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VNLibrary.Core.Models;

namespace VNLibrary.Controls;

/// <summary>What one hero layer shows.</summary>
public sealed record HeroVisual(HeroDisplay Display, BitmapSource? Image, ArtFraming? Framing, Color Left, Color Mid, Color Right, string Key)
{
    /// <summary>The neutral warm-dark composition used when an edition has no artwork.</summary>
    public static HeroVisual Neutral { get; } = new(HeroDisplay.Gradient, null, null,
        Color.FromRgb(0x2A, 0x1D, 0x21), Color.FromRgb(0x1D, 0x15, 0x18), Color.FromRgb(0x24, 0x19, 0x1C), "neutral");
}

/// <summary>
/// Draws the featured artwork without distorting it. Wide art fills the area around its focus point (the area is
/// already sized to the art's proportions, so normally nothing is cropped). Portrait covers, and wide art set to Fit
/// when the area is shorter than the art, are drawn whole at their native shape, centred, with feathered edges over a
/// gradient made from the art's own colours, so there are no blurred letterbox strips. Rendering only; no hit-testing.
/// </summary>
public sealed class HeroLayer : FrameworkElement
{
    private HeroVisual _visual = HeroVisual.Neutral;

    public HeroLayer()
    {
        IsHitTestVisible = false;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
    }

    public HeroVisual Visual
    {
        get => _visual;
        set { _visual = value; InvalidateVisual(); }
    }

    protected override Size MeasureOverride(Size availableSize) => new(0, 0);

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        var v = _visual;
        var full = new Rect(0, 0, w, h);
        dc.PushClip(new RectangleGeometry(full));

        // Ambient gradient from the art's colours (or the neutral palette), with a soft glow behind the middle.
        var ambient = new LinearGradientBrush(new GradientStopCollection
        {
            new(v.Left, 0), new(v.Mid, 0.5), new(v.Right, 1),
        }, new Point(0, 0), new Point(1, 0));
        dc.DrawRectangle(ambient, null, full);
        if (v.Display != HeroDisplay.Gradient)
        {
            // Behind artwork only: on the plain gradient a faint radial glow shows 8-bit banding.
            var glow = new RadialGradientBrush(Color.FromArgb(70, Lighten(v.Mid).R, Lighten(v.Mid).G, Lighten(v.Mid).B), Colors.Transparent)
            { Center = new Point(0.5, 0.42), GradientOrigin = new Point(0.5, 0.42), RadiusX = 0.42, RadiusY = 0.9 };
            dc.DrawRectangle(glow, null, full);
        }
        else
        {
            var lift = new LinearGradientBrush(Color.FromArgb(46, 0x6A, 0x42, 0x48), Colors.Transparent, new Point(0.5, 0), new Point(0.5, 1));
            dc.DrawRectangle(lift, null, full);
        }

        if (v.Image is { PixelWidth: > 0, PixelHeight: > 0 } img)
        {
            double iw = img.PixelWidth, ih = img.PixelHeight;
            bool fill = v.Display == HeroDisplay.Wide && (v.Framing?.Fit ?? ArtFit.Fill) == ArtFit.Fill;
            if (!fill && v.Display == HeroDisplay.Wide)
            {
                // Fit: identical to Fill when the area has the art's shape; otherwise drawn whole and feathered.
                double areaAspect = w / h, artAspect = iw / ih;
                fill = Math.Abs(areaAspect - artAspect) / artAspect < 0.02;
            }
            if (fill)
            {
                var r = ArtFramingMath.Layout(iw, ih, w, h, (v.Framing ?? ArtFraming.Default) with { Fit = ArtFit.Fill });
                dc.DrawImage(img, new Rect(r.X, r.Y, r.Width, r.Height));
            }
            else
            {
                double s = Math.Min(w / iw, h / ih);
                double dw = iw * s, dh = ih * s;
                var rect = new Rect((w - dw) / 2, (h - dh) / 2, dw, dh);
                bool pillar = dw < w - 1;
                // Feather the edges that meet the gradient (sides for portrait art, top/bottom for very wide art).
                var mask = pillar
                    ? new LinearGradientBrush(new GradientStopCollection { new(Colors.Transparent, 0), new(Colors.Black, 0.16), new(Colors.Black, 0.84), new(Colors.Transparent, 1) }, new Point(0, 0), new Point(1, 0))
                    : new LinearGradientBrush(new GradientStopCollection { new(Colors.Transparent, 0), new(Colors.Black, 0.12), new(Colors.Black, 0.88), new(Colors.Transparent, 1) }, new Point(0, 0), new Point(0, 1));
                dc.PushOpacityMask(mask);
                dc.DrawImage(img, rect);
                dc.Pop();
            }
        }
        dc.Pop();
    }

    private static Color Lighten(Color c) => Color.FromRgb((byte)Math.Min(255, c.R * 1.8 + 24), (byte)Math.Min(255, c.G * 1.6 + 14), (byte)Math.Min(255, c.B * 1.6 + 14));
}
