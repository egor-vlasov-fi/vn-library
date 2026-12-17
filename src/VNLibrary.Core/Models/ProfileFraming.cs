using System.Globalization;

namespace VNLibrary.Core.Models;

/// <summary>
/// v1.44.2 framing of My Profile's background and avatar. The same <see cref="ArtFraming"/> the banners use: Fill covers the frame
/// (never stretched) and can be enlarged up to <see cref="ArtFraming.MaxZoom"/> and moved; Fit shows the whole picture. The focus
/// is the picture point (0..1) at the frame's centre, kept where the picture still covers the frame, so a push the other way acts
/// at once. The avatar frame is a circle: Fill covers its square; Fit keeps the whole picture inside the circle (its diagonal is
/// the diameter). Saved as a short invariant string ("fill;1.4;0.62;0.4"); null or unreadable = the default (Fill, centred, 1×),
/// which is how pictures chosen before v1.44.2 have always looked.
/// </summary>
public static class ProfileFraming
{
    /// <summary>The smallest zoom step and the nudge (a share of the frame) per D-pad press or arrow key.</summary>
    public const double ZoomStep = 1.12, Nudge = 0.025;

    public static string Serialize(ArtFraming f)
    {
        var n = f.Normalize();
        return string.Create(CultureInfo.InvariantCulture, $"{(n.Fit == ArtFit.Fit ? "fit" : "fill")};{n.Zoom:0.###};{n.FocusX:0.####};{n.FocusY:0.####}");
    }

    public static ArtFraming Parse(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return ArtFraming.Default;
        var p = s.Split(';');
        if (p.Length != 4) return ArtFraming.Default;
        static double D(string v, double d) => double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ? x : d;
        var fit = p[0].Trim().Equals("fit", StringComparison.OrdinalIgnoreCase) ? ArtFit.Fit : ArtFit.Fill;
        return new ArtFraming(D(p[2], 0.5), D(p[3], 0.5), fit, D(p[1], 1)).Normalize();
    }

    /// <summary>Where the picture is drawn in a rectangular frame (the background).</summary>
    public static FrameRect Place(ArtFraming f, double iw, double ih, double fw, double fh) => ArtFramingMath.Layout(iw, ih, fw, fh, f);

    /// <summary>Where the picture is drawn in a circle of diameter <paramref name="d"/> (its bounding square at 0,0).</summary>
    public static FrameRect PlaceInCircle(ArtFraming f, double iw, double ih, double d)
    {
        if (iw <= 0 || ih <= 0 || d <= 0 || !double.IsFinite(iw + ih + d)) return new FrameRect(0, 0, 0, 0);
        if (f.Normalize().Fit == ArtFit.Fill) return ArtFramingMath.Layout(iw, ih, d, d, f);
        double s = d / Math.Sqrt(iw * iw + ih * ih);
        double w = iw * s, h = ih * s;
        return new FrameRect((d - w) / 2, (d - h) / 2, w, h);
    }

    /// <summary>The focus moved to where the picture really is (Fill: clamped so it covers; Fit: centred).</summary>
    public static ArtFraming Settle(ArtFraming f, double iw, double ih, double fw, double fh)
    {
        var n = f.Normalize();
        if (n.Fit == ArtFit.Fit) return n with { FocusX = 0.5, FocusY = 0.5 };
        var r = ArtFramingMath.Layout(iw, ih, fw, fh, n);
        if (r.Width <= 0 || r.Height <= 0) return n;
        double lo = n.Fit == ArtFit.Extend ? -1 : 0, hi = n.Fit == ArtFit.Extend ? 2 : 1; // v1.53 Extend: past the edges, within its limit
        return n with { FocusX = Math.Clamp((fw / 2 - r.X) / r.Width, lo, hi), FocusY = Math.Clamp((fh / 2 - r.Y) / r.Height, lo, hi) };
    }

    /// <summary>Moves the view by (<paramref name="dx"/>, <paramref name="dy"/>) shares of the frame: +x shows more of the picture's
    /// right side. Fit doesn't move (the whole picture is shown).</summary>
    public static ArtFraming Pan(ArtFraming f, double iw, double ih, double fw, double fh, double dx, double dy)
    {
        var n = Settle(f, iw, ih, fw, fh);
        if (n.Fit == ArtFit.Fit || !double.IsFinite(dx + dy)) return n;
        var r = ArtFramingMath.Layout(iw, ih, fw, fh, n);
        if (r.Width <= 0 || r.Height <= 0) return n;
        return Settle(n with { FocusX = n.FocusX + dx * fw / r.Width, FocusY = n.FocusY + dy * fh / r.Height }, iw, ih, fw, fh);
    }

    /// <summary>Enlarges (factor &gt; 1) or reduces the picture around the frame's centre, between 1× and the maximum. Fit becomes
    /// Fill when it is enlarged (Fit is the whole picture, so there is nothing to enlarge in it).</summary>
    public static ArtFraming Zoom(ArtFraming f, double factor, double iw, double ih, double fw, double fh)
    {
        var n = Settle(f, iw, ih, fw, fh);
        if (!double.IsFinite(factor) || factor <= 0) return n;
        if (n.Fit == ArtFit.Fit) return factor > 1 ? Settle(n with { Fit = ArtFit.Fill, Zoom = 1 }, iw, ih, fw, fh) : n;
        return Settle(n with { Zoom = Math.Clamp(n.Zoom * factor, n.Fit == ArtFit.Extend ? ArtFraming.MinExtendZoom : 1, ArtFraming.MaxZoom) }, iw, ih, fw, fh); // v1.71 Soft extend may zoom out
    }

    /// <summary>Fill ⇄ Fit; Fill comes back at 1×, centred on what was shown.</summary>
    /// <summary>v1.53 a chosen fit: Fit shows the whole picture; Fill comes back inside the picture's edges; Soft extension keeps the
    /// current view and lets it move past them.</summary>
    public static ArtFraming SetFit(ArtFraming f, ArtFit fit, double iw, double ih, double fw, double fh)
    {
        var n = f.Normalize();
        return fit switch
        {
            ArtFit.Fit => n with { Fit = ArtFit.Fit, FocusX = 0.5, FocusY = 0.5 },
            ArtFit.Extend => Settle(n with { Fit = ArtFit.Extend, Zoom = n.Fit == ArtFit.Fit ? 1 : n.Zoom }, iw, ih, fw, fh),
            _ => Settle(n with { Fit = ArtFit.Fill, Zoom = n.Fit == ArtFit.Fit ? 1 : n.Zoom, FocusX = Math.Clamp(n.FocusX, 0, 1), FocusY = Math.Clamp(n.FocusY, 0, 1) }, iw, ih, fw, fh),
        };
    }

    /// <summary>v1.53 Y / F: Fill → Fit whole image → Soft extension → Fill.</summary>
    public static ArtFit NextFit(ArtFit fit) => fit switch { ArtFit.Fill => ArtFit.Fit, ArtFit.Fit => ArtFit.Extend, _ => ArtFit.Fill };

    public static ArtFraming ToggleFit(ArtFraming f, double iw, double ih, double fw, double fh)
    {
        var n = f.Normalize();
        return n.Fit == ArtFit.Fill ? n with { Fit = ArtFit.Fit } : Settle(n with { Fit = ArtFit.Fill, Zoom = 1 }, iw, ih, fw, fh);
    }

    /// <summary>The part of the picture that shows, as shares of its width and height (Fit: all of it).</summary>
    public static FrameRect Visible(ArtFraming f, double iw, double ih, double fw, double fh)
    {
        var r = ArtFramingMath.Layout(iw, ih, fw, fh, f);
        if (r.Width <= 0 || r.Height <= 0) return new FrameRect(0, 0, 1, 1);
        double x0 = Math.Clamp(-r.X / r.Width, 0, 1), y0 = Math.Clamp(-r.Y / r.Height, 0, 1);
        double x1 = Math.Clamp((fw - r.X) / r.Width, 0, 1), y1 = Math.Clamp((fh - r.Y) / r.Height, 0, 1);
        return new FrameRect(x0, y0, Math.Max(0, x1 - x0), Math.Max(0, y1 - y0));
    }

    /// <summary>The pixels of a region (shares of the picture) of a BGRA thumbnail, for the colours of what shows.</summary>
    public static (byte[] Px, int W, int H) Crop(byte[] bgra, int w, int h, FrameRect region)
    {
        int x0 = Math.Clamp((int)Math.Floor(region.X * w), 0, Math.Max(0, w - 1)), y0 = Math.Clamp((int)Math.Floor(region.Y * h), 0, Math.Max(0, h - 1));
        int x1 = Math.Clamp((int)Math.Ceiling((region.X + region.Width) * w), x0 + 1, w), y1 = Math.Clamp((int)Math.Ceiling((region.Y + region.Height) * h), y0 + 1, h);
        int cw = x1 - x0, ch = y1 - y0;
        var o = new byte[cw * ch * 4];
        for (int y = 0; y < ch; y++) Buffer.BlockCopy(bgra, ((y0 + y) * w + x0) * 4, o, y * cw * 4, cw * 4);
        return (o, cw, ch);
    }

    /// <summary>A soft, dark colour from a picture (its average, darkened): what fills the room a Fit picture leaves.</summary>
    public static Argb SoftFill(byte[] bgra, int w, int h, double darken = 0.42)
    {
        long r = 0, g = 0, b = 0; int n = 0;
        for (int i = 0; i + 3 < bgra.Length && i < w * h * 4; i += 4) { b += bgra[i]; g += bgra[i + 1]; r += bgra[i + 2]; n++; }
        if (n == 0) return new Argb(255, 20, 24, 32);
        byte C(long v) => (byte)Math.Clamp(Math.Round(v / (double)n * darken), 0, 255);
        return new Argb(255, C(r), C(g), C(b));
    }
}
