using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VNLibrary.Core.Models;

namespace VNLibrary.Controls;

/// <summary>What one hero layer shows.</summary>
public sealed record HeroVisual(HeroDisplay Display, BitmapSource? Image, ArtFraming? Framing, Color Left, Color Mid, Color Right, string Key, double? AutoSubjectX = null)
{
    /// <summary>The warm-dark composition used when an edition has no artwork (recoloured by the theme; neutral grey when following artwork).</summary>
    public static HeroVisual Neutral { get; } = new(HeroDisplay.Gradient, null, null,
        Color.FromRgb(0x2A, 0x1D, 0x21), Color.FromRgb(0x1D, 0x15, 0x18), Color.FromRgb(0x24, 0x19, 0x1C), "neutral");
}

/// <summary>
/// Draws the featured artwork without distorting it.
/// <list type="bullet">
/// <item>Wide art fills the area. Its focus point is placed at <see cref="ContentCenterX"/> (the open middle between the
/// title column and the details column) rather than the geometric centre, zooming in by at most 12 % to make room, so
/// the wider details column doesn't cover the main subject.</item>
/// <item>Portrait covers (v1.6) are drawn once, sharp and whole at their own proportions, with rounded corners and a soft
/// shadow, over a clean gradient made from their colours. No blurred, enlarged copy of the cover is used anywhere.</item>
/// <item>Wide art set to Fit that is shorter than the area is drawn whole with its top and bottom feathered.</item>
/// </list>
/// Rendering only; no hit-testing.
/// </summary>
public sealed class HeroLayer : FrameworkElement
{
    private HeroVisual _visual = HeroVisual.Neutral;
    private double _centerX = double.NaN;
    private double _bottomInset = 64;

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

    /// <summary>Horizontal centre of the open area between the text columns (NaN = the middle of the layer).</summary>
    public double ContentCenterX
    {
        get => _centerX;
        set { if (!Same(_centerX, value)) { _centerX = value; InvalidateVisual(); } }
    }

    /// <summary>Space kept free under a portrait cover (the Artwork button sits there).</summary>
    public double PortraitBottomInset
    {
        get => _bottomInset;
        set { if (!Same(_bottomInset, value)) { _bottomInset = value; InvalidateVisual(); } }
    }

    private static bool Same(double a, double b) => (double.IsNaN(a) && double.IsNaN(b)) || Math.Abs(a - b) < 0.5;

    protected override Size MeasureOverride(Size availableSize) => new(0, 0);

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        var v = _visual;
        var full = new Rect(0, 0, w, h);
        double cx = double.IsNaN(_centerX) ? w / 2 : Math.Clamp(_centerX, 0, w);
        dc.PushClip(new RectangleGeometry(full));

        // Ambient gradient from the art's colours (or the neutral palette).
        var ambient = new LinearGradientBrush(new GradientStopCollection
        {
            new(v.Left, 0), new(v.Mid, 0.5), new(v.Right, 1),
        }, new Point(0, 0), new Point(1, 0));
        dc.DrawRectangle(ambient, null, full);
        if (v.Display == HeroDisplay.Portrait)
        {
            // A clean light pool behind the cover, from its own colour, plus a gentle vertical falloff. No image copy.
            var lit = Lighten(v.Mid);
            var glow = new RadialGradientBrush(Color.FromArgb(92, lit.R, lit.G, lit.B), Color.FromArgb(0, lit.R, lit.G, lit.B))
            { Center = new Point(cx / w, 0.45), GradientOrigin = new Point(cx / w, 0.45), RadiusX = 0.30, RadiusY = 0.85 };
            dc.DrawRectangle(glow, null, full);
            var fall = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(70, 0, 0, 0), new Point(0.5, 0.35), new Point(0.5, 1));
            dc.DrawRectangle(fall, null, full);
        }
        else if (v.Display != HeroDisplay.Gradient)
        {
            var lit = Lighten(v.Mid);
            var glow = new RadialGradientBrush(Color.FromArgb(70, lit.R, lit.G, lit.B), Colors.Transparent)
            { Center = new Point(0.5, 0.42), GradientOrigin = new Point(0.5, 0.42), RadiusX = 0.42, RadiusY = 0.9 };
            dc.DrawRectangle(glow, null, full);
        }
        else
        {
            // Plain gradient: a faint lift from the top, in the gradient's own hue (a radial glow would band).
            var lit = Lighten(v.Mid);
            var lift = new LinearGradientBrush(Color.FromArgb(40, lit.R, lit.G, lit.B), Color.FromArgb(0, lit.R, lit.G, lit.B), new Point(0.5, 0), new Point(0.5, 1));
            dc.DrawRectangle(lift, null, full);
        }

        try { DrawArt(dc, v, w, h, cx); }
        catch (Exception ex) when (ex is ArgumentException or ArithmeticException or InvalidOperationException)
        {
            // Never let artwork placement break a layout pass (it runs inside Arrange on every WM_SIZE); the ambient
            // gradient above stays as the fallback. Logged once per minute so a resize can't flood the log.
            if (DateTime.UtcNow - _lastRenderError > TimeSpan.FromMinutes(1))
            {
                _lastRenderError = DateTime.UtcNow;
                VNLibrary.Core.Log.Error($"Hero artwork render failed at {w:0.###}x{h:0.###} (gradient shown instead)", ex);
            }
        }
        dc.Pop();
    }

    private static DateTime _lastRenderError = DateTime.MinValue;

    /// <summary>Frame aspect beyond the art's aspect × this ratio shows the art whole (Fit) rather than cropping it.</summary>
    public const double WideFrameFitRatio = 1.2;

    private void DrawArt(DrawingContext dc, HeroVisual v, double w, double h, double cx)
    {
        if (v.Image is { PixelWidth: > 0, PixelHeight: > 0 } img)
        {
            double iw = img.PixelWidth, ih = img.PixelHeight;
            if (v.Display == HeroDisplay.Portrait) DrawPortrait(dc, img, iw, ih, w, h, cx);
            else
            {
                // v1.7: the layer is the artwork column; the subject point goes to the open area beside the title.
                // v1.11: in a frame much wider than the art (full-screen 4K), keep the art's own proportions: full height, whole
                // width, feathered sides, instead of zooming in and cropping the subject.
                var (rect, pillar) = WidePlacement(v, w, h, cx);
                if (!pillar) dc.DrawImage(img, rect);
                else
                {
                    dc.PushOpacityMask(PillarMask);
                    dc.DrawImage(img, rect);
                    dc.Pop();
                }
            }
        }
    }

    /// <summary>Side feathering of artwork shown whole in a wider frame (relative to the drawn image).</summary>
    public static readonly Brush PillarMask = FrozenMask();
    private static Brush FrozenMask()
    {
        var m = new LinearGradientBrush(new GradientStopCollection { new(Colors.Transparent, 0), new(Colors.Black, 0.12), new(Colors.Black, 0.88), new(Colors.Transparent, 1) }, new Point(0, 0), new Point(1, 0));
        m.Freeze();
        return m;
    }

    /// <summary>
    /// Where wide artwork is drawn in a <paramref name="w"/>×<paramref name="h"/> banner (may extend past it when cropping);
    /// <c>Pillar</c> = shown whole with feathered sides. Shared with <see cref="ArtBackdrop"/>, so the Library backdrop
    /// continues the banner exactly.
    /// </summary>
    public static (Rect Rect, bool Pillar) WidePlacement(HeroVisual v, double w, double h, double cx)
    {
        if (v.Image is not { PixelWidth: > 0, PixelHeight: > 0 } img || w <= 0 || h <= 0) return (Rect.Empty, false);
        double iw = img.PixelWidth, ih = img.PixelHeight;
        // v1.7: the layer is the artwork column; the subject point goes to the open area beside the title.
        // v1.11: in a frame much wider than the art (full-screen 4K), keep the art's own proportions.
        var framing = v.Framing;
        if (w / h > iw / ih * WideFrameFitRatio) framing = (framing ?? ArtFraming.Default) with { Fit = ArtFit.Fit };
        var (r, pillar) = ArtFramingMath.BannerLayout(iw, ih, w, h, framing, v.AutoSubjectX, cx / w);
        return (new Rect(r.X, r.Y, r.Width, r.Height), pillar);
    }

    /// <summary>Fill placement with the focus point at <paramref name="targetX"/>; see <see cref="ArtFramingMath.LayoutAt"/>.</summary>
    public static Rect WideRect(double iw, double ih, double w, double h, ArtFraming framing, double targetX)
    {
        var r = ArtFramingMath.LayoutAt(iw, ih, w, h, framing, targetX);
        return new Rect(r.X, r.Y, r.Width, r.Height);
    }

    /// <summary>The cover, whole and sharp, centred in the open middle; rounded corners, a soft shadow and a hairline edge.</summary>
    private void DrawPortrait(DrawingContext dc, BitmapSource img, double iw, double ih, double w, double h, double cx)
    {
        double top = Math.Min(28, h * 0.08), bottom = Math.Min(_bottomInset, h * 0.22);
        double maxH = Math.Max(40, h - top - bottom);
        double halfFree = Math.Min(cx, w - cx);
        double maxW = Math.Max(40, Math.Min(halfFree * 2 - 24, w * 0.4));
        double s = Math.Min(maxH / ih, maxW / iw);
        double dw = Math.Round(iw * s), dh = Math.Round(ih * s);
        var rect = new Rect(Math.Round(cx - dw / 2), Math.Round(top + (maxH - dh) / 2), dw, dh);
        const double r = 10;
        // Soft shadow: a few expanding, fading rounded rectangles (DrawingContext has no blur).
        for (int i = 6; i >= 1; i--)
        {
            var sh = rect; sh.Inflate(i * 3, i * 3); sh.Offset(0, 8);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb((byte)(16 - i * 2 + 4), 0, 0, 0)), null, sh, r + i * 3, r + i * 3);
        }
        dc.PushClip(new RectangleGeometry(rect, r, r));
        dc.DrawImage(img, rect);
        dc.Pop();
        dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(46, 255, 255, 255)), 1), rect, r, r);
    }

    private static Color Lighten(Color c) => Color.FromRgb((byte)Math.Min(255, c.R * 1.8 + 24), (byte)Math.Min(255, c.G * 1.6 + 14), (byte)Math.Min(255, c.B * 1.6 + 14));
}
