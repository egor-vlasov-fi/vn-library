using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VNLibrary.Core.Models;

namespace VNLibrary.Controls;

/// <summary>
/// v1.12 continuation of one artwork below the banner (built off the UI thread by the window).
/// <see cref="Light"/> / <see cref="Strong"/>: the picture with its mirror image appended below (twice its height), blurred
/// a little / more; inside the mirror the subject's column is filled from the sky on either side, so the character is not
/// repeated. Null for a portrait cover (its colours continue as a gradient instead).
/// </summary>
public sealed record BackdropArt(string Key, BitmapSource? Light, BitmapSource? Strong, double Tint);

/// <summary>
/// v1.12 Library backdrop: one continuous picture under the Continue row, the covers and Screenshots / About, carrying the
/// banner's artwork down from the banner's bottom edge. It uses the banner's exact placement (<see cref="HeroLayer.WidePlacement"/>),
/// so the first row continues the banner pixel for pixel; going down it blurs a little more and darkens to
/// <see cref="BackdropArt.Tint"/> (measured on the artwork so text stays readable), then fades into the theme's base colour.
/// Static bitmaps and gradients only: nothing re-blurs while scrolling or resizing. Rendering only; no hit-testing.
/// </summary>
public sealed class ArtBackdrop : FrameworkElement
{
    private HeroVisual? _visual;
    private BackdropArt? _art;
    private double _heroHeight = 420, _centerX = double.NaN, _junction = 0.4;
    private Color _base = Color.FromRgb(0x15, 0x0F, 0x11);
    private Brush? _leftShade;

    /// <summary>
    /// Banner edge layer (inside the banner, above the artwork and below its shades): the banner's last stretch softens into
    /// the lightly blurred copy, so the mirror below meets a soft edge instead of reading as a reflection line.
    /// </summary>
    public bool Edge { get; set; }
    /// <summary>Distance below the banner at which the darkening reaches the artwork's tint.</summary>
    public const double DarkenRun = 260;

    public ArtBackdrop()
    {
        IsHitTestVisible = false;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
    }

    public void Show(HeroVisual visual, BackdropArt? art, double junction)
    {
        _visual = visual; _art = art; _junction = junction;
        InvalidateVisual();
    }

    public double HeroHeight { get => _heroHeight; set { if (Math.Abs(_heroHeight - value) > 0.25) { _heroHeight = value; InvalidateVisual(); } } }
    public double ContentCenterX { get => _centerX; set { if (!(Math.Abs(_centerX - value) < 0.5)) { _centerX = value; InvalidateVisual(); } } }
    public Color BaseColor { get => _base; set { if (_base != value) { _base = value; InvalidateVisual(); } } }
    /// <summary>The banner's title shade (same brush), faded out below the banner so its left edge has no step.</summary>
    public Brush? LeftShade { get => _leftShade; set { _leftShade = value; InvalidateVisual(); } }

    protected override Size MeasureOverride(Size availableSize) => new(0, 0);

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight, H = Edge ? ActualHeight : _heroHeight;
        if (_visual is not { } v || w <= 0 || h <= 0 || H <= 0) return;
        try { if (Edge) DrawEdge(dc, v, w, H); else Draw(dc, v, w, h, H); }
        catch (Exception ex) when (ex is ArgumentException or ArithmeticException or InvalidOperationException)
        {
            if (DateTime.UtcNow - _lastError > TimeSpan.FromMinutes(1))
            {
                _lastError = DateTime.UtcNow;
                VNLibrary.Core.Log.Error($"Library backdrop render failed at {w:0.###}x{h:0.###}", ex);
            }
        }
    }

    private static DateTime _lastError = DateTime.MinValue;

    private void DrawEdge(DrawingContext dc, HeroVisual v, double w, double H)
    {
        if (v.Display != HeroDisplay.Wide || _art is not { Light: { } light, Strong: { } strong }) return;
        double cx = double.IsNaN(_centerX) ? w / 2 : Math.Clamp(_centerX, 0, w);
        var (r, pillar) = HeroLayer.WidePlacement(v, w, H, cx);
        if (r.IsEmpty) return;
        double run = Math.Min(H * 0.24, 120);
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, H)));
        var ext = new Rect(r.X, r.Y, r.Width, r.Height * 2);
        if (pillar) dc.PushOpacityMask(Absolute(new Point(ext.X, 0), new Point(ext.Right, 0), (0, 0), (0.12, 1), (0.88, 1), (1, 0)));
        // Sharp, then lightly blurred, then as soft as the backdrop at the very edge (so the mirror below never meets a crisp line).
        dc.PushOpacityMask(Absolute(new Point(0, H - run), new Point(0, H), (0, 0), (0.55, 1), (1, 1)));
        dc.DrawImage(light, ext);
        dc.Pop();
        dc.PushOpacityMask(Absolute(new Point(0, H - run), new Point(0, H), (0, 0), (0.4, 0), (1, 1)));
        dc.DrawImage(strong, ext);
        dc.Pop();
        if (pillar) dc.Pop();
        dc.Pop();
    }

    private void Draw(DrawingContext dc, HeroVisual v, double w, double h, double H)
    {
        var full = new Rect(0, 0, w, h);
        dc.PushClip(new RectangleGeometry(full));
        double cx = double.IsNaN(_centerX) ? w / 2 : Math.Clamp(_centerX, 0, w);

        // 1. The banner's own colour field (visible beside artwork shown whole, and under a portrait cover).
        dc.DrawRectangle(new LinearGradientBrush(new GradientStopCollection { new(v.Left, 0), new(v.Mid, 0.5), new(v.Right, 1) }, new Point(0, 0), new Point(1, 0)), null, full);
        var lit = Lighten(v.Mid);
        double end; // where the artwork's continuation ends (backdrop coordinates)
        if (v.Display == HeroDisplay.Portrait)
        {
            // The banner's falloff under the cover ends at 70/255 black; continue from there. The cover itself is not repeated.
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(70, 0, 0, 0)), null, full);
            end = Math.Max(H * 1.2, 520);
        }
        else
        {
            // The banner's glow, in the banner's coordinates, so it continues across the edge.
            var glow = new RadialGradientBrush(Color.FromArgb(70, lit.R, lit.G, lit.B), Colors.Transparent)
            {
                MappingMode = BrushMappingMode.Absolute,
                Center = new Point(w * 0.5, H * 0.42 - H), GradientOrigin = new Point(w * 0.5, H * 0.42 - H), RadiusX = w * 0.42, RadiusY = H * 0.9,
            };
            dc.DrawRectangle(glow, null, full);
            end = Math.Max(H * 1.2, 520);
            var (r, pillar) = HeroLayer.WidePlacement(v, w, H, cx);
            if (_art is { Strong: { } strong } art && !r.IsEmpty)
            {
                // The extended picture: rows [0, r.Height) are the artwork as placed in the banner, then its mirror.
                var ext = new Rect(r.X, r.Y - H, r.Width, r.Height * 2);
                end = ext.Bottom;
                if (pillar) dc.PushOpacityMask(Absolute(new Point(ext.X, 0), new Point(ext.Right, 0), (0, 0), (0.12, 1), (0.88, 1), (1, 0)));
                // The mirror's last quarter fades into the colour field (no hard lower edge).
                dc.PushOpacityMask(Absolute(new Point(0, ext.Y), new Point(0, ext.Bottom), (0, 1), (0.78, 1), (1, 0)));
                // Already soft at the banner's edge (the edge layer blurs the banner's last stretch).
                dc.DrawImage(strong, ext);
                dc.Pop();
                if (pillar) dc.Pop();
            }
        }

        // 2. The banner's title shade, fading out below it.
        if (_leftShade is { } shade)
        {
            dc.PushOpacityMask(Absolute(new Point(0, 0), new Point(0, 220), (0, 1), (1, 0)));
            dc.DrawRectangle(shade, null, new Rect(0, 0, w, 220));
            dc.Pop();
        }

        // 3. Darken: from the banner's bottom value to the artwork's tint, then gently to almost the base colour.
        double tint = Math.Max(_junction, _art?.Tint ?? 0.62);
        double far = Math.Max(DarkenRun + 80, end);
        double Off(double y) => Math.Clamp(y / h, 0, 1);
        var stops = new GradientStopCollection
        {
            new(WithAlpha(_junction), 0),
            new(WithAlpha(tint), Off(DarkenRun)),
            new(WithAlpha(tint + (0.9 - tint) * 0.35), Off(Math.Max(DarkenRun + 40, end * 0.75))),
            new(WithAlpha(Math.Max(tint, 0.92)), Off(far)),
            new(WithAlpha(Math.Max(tint, 0.92)), 1),
        };
        dc.DrawRectangle(new LinearGradientBrush(stops, new Point(0, 0), new Point(0, 1)), null, full);
        dc.Pop();
    }

    private Color WithAlpha(double a) => Color.FromArgb((byte)Math.Round(Math.Clamp(a, 0, 1) * 255), _base.R, _base.G, _base.B);

    private static LinearGradientBrush Absolute(Point from, Point to, params (double Offset, double Alpha)[] stops)
    {
        var g = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = from, EndPoint = to };
        foreach (var (o, a) in stops) g.GradientStops.Add(new GradientStop(Color.FromArgb((byte)Math.Round(a * 255), 0, 0, 0), o));
        g.Freeze();
        return g;
    }

    private static Color Lighten(Color c) => Color.FromRgb((byte)Math.Min(255, c.R * 1.8 + 24), (byte)Math.Min(255, c.G * 1.6 + 14), (byte)Math.Min(255, c.B * 1.6 + 14));

    // ---------- Building the extended picture (any thread) ----------

    /// <summary>
    /// The artwork (BGRA, <paramref name="w"/>×<paramref name="h"/>) with its mirror image appended below. In the mirror, the
    /// column around <paramref name="subjectX"/> (0..1) gives way, within the first rows, to a darker blend of the sky on
    /// either side (smoothed along the column, so no streaks), so the clouds beside it continue and the character is not
    /// shown a second time. Right at the banner's edge the mirror is untouched, so the edge itself has no step.
    /// </summary>
    public static byte[] Extend(byte[] px, int w, int h, double subjectX)
    {
        var o = new byte[w * h * 2 * 4];
        Buffer.BlockCopy(px, 0, o, 0, px.Length);
        for (int y = 0; y < h; y++) Buffer.BlockCopy(px, (h - 1 - y) * w * 4, o, (h + y) * w * 4, w * 4);
        double c = Math.Clamp(subjectX, 0.1, 0.9) * w, half = w * 0.2, feather = w * 0.08;
        int xl = (int)Math.Round(c - half), xr = (int)Math.Round(c + half);
        int sample = Math.Max(3, w / 16);
        // Sky colour on each side, per mirror row, then smoothed down the column.
        var left = new double[h][]; var right = new double[h][];
        for (int y = 0; y < h; y++)
        {
            int row = (h + y) * w * 4;
            var l = Average(o, row, xl - sample, xl, w); var r = Average(o, row, xr, xr + sample, w);
            l ??= r; r ??= l;
            left[y] = l ?? [0, 0, 0]; right[y] = r ?? [0, 0, 0];
        }
        left = Smooth(left, Math.Max(2, h / 8)); right = Smooth(right, Math.Max(2, h / 8));
        double ramp = Math.Max(2, h * 0.14);
        const double Darker = 0.55;
        for (int y = 0; y < h; y++)
        {
            int row = (h + y) * w * 4;
            double v = Math.Clamp(y / ramp, 0, 1);
            v = v * v * (3 - 2 * v);
            for (int x = Math.Max(0, (int)(xl - feather)); x < Math.Min(w, (int)(xr + feather)); x++)
            {
                double t = xr > xl ? Math.Clamp((x - xl) / (double)(xr - xl), 0, 1) : 0.5;
                t = t * t * (3 - 2 * t);
                double inside = Math.Min(Math.Clamp((x - (xl - feather)) / feather, 0, 1), Math.Clamp((xr + feather - x) / feather, 0, 1));
                inside = inside * inside * (3 - 2 * inside) * v;
                int i = row + x * 4;
                for (int k = 0; k < 3; k++)
                {
                    double fill = (left[y][k] * (1 - t) + right[y][k] * t) * Darker;
                    o[i + k] = (byte)Math.Round(o[i + k] * (1 - inside) + fill * inside);
                }
            }
        }
        return o;
    }

    private static double[][] Smooth(double[][] rows, int radius)
    {
        var o = new double[rows.Length][];
        for (int y = 0; y < rows.Length; y++)
        {
            double b = 0, g = 0, r = 0; int n = 0;
            for (int k = Math.Max(0, y - radius); k <= Math.Min(rows.Length - 1, y + radius); k++) { b += rows[k][0]; g += rows[k][1]; r += rows[k][2]; n++; }
            o[y] = [b / n, g / n, r / n];
        }
        return o;
    }

    private static double[]? Average(byte[] o, int row, int from, int to, int w)
    {
        from = Math.Max(0, from); to = Math.Min(w, to);
        if (to <= from) return null;
        double b = 0, g = 0, r = 0;
        for (int x = from; x < to; x++) { int i = row + x * 4; b += o[i]; g += o[i + 1]; r += o[i + 2]; }
        int n = to - from;
        return [b / n, g / n, r / n];
    }
}
