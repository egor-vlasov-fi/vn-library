namespace VNLibrary.Core.Models;

/// <summary>How an image fills its frame.</summary>
public enum ArtFit
{
    /// <summary>Cover the whole frame, cropping the overflow (aspect ratio kept).</summary>
    Fill = 0,
    /// <summary>Show the entire image inside the frame (aspect ratio kept); the rest is letterboxed.</summary>
    Fit = 1,
}

/// <summary>
/// Per-edition framing of a banner or background. <see cref="FocusX"/>/<see cref="FocusY"/> are the point of the image
/// (0..1 of its width/height) kept at the centre of the frame when it is cropped. The point is clamped so the frame is
/// never left partly empty, which keeps the framing stable when the window, and with it the frame's aspect ratio,
/// changes. Immutable, so entries can share it safely after <see cref="LibraryEntry.Clone"/>.
/// </summary>
public sealed record ArtFraming(double FocusX = 0.5, double FocusY = 0.5, ArtFit Fit = ArtFit.Fill)
{
    public static readonly ArtFraming Default = new();

    [System.Text.Json.Serialization.JsonIgnore] public bool IsCentered => Math.Abs(FocusX - 0.5) < 1e-4 && Math.Abs(FocusY - 0.5) < 1e-4;
    [System.Text.Json.Serialization.JsonIgnore] public bool IsDefault => IsCentered && Fit == ArtFit.Fill;

    /// <summary>Same fit, focus back at the centre.</summary>
    public ArtFraming Centered() => this with { FocusX = 0.5, FocusY = 0.5 };

    /// <summary>Finite values in range (hand-edited or corrupt JSON can't break rendering).</summary>
    public ArtFraming Normalize() => new(Clean(FocusX), Clean(FocusY), Enum.IsDefined(Fit) ? Fit : ArtFit.Fill);

    private static double Clean(double v) => double.IsFinite(v) ? Math.Clamp(v, 0, 1) : 0.5;
}

public readonly record struct FrameRect(double X, double Y, double Width, double Height);

/// <summary>Pure geometry for <see cref="ArtFraming"/>, shared by the library, the detail banner and the crop preview.</summary>
public static class ArtFramingMath
{
    /// <summary>Aspect ratio (width / height) of the detail-panel banner. The crop preview uses the same ratio.</summary>
    public const double BannerAspect = 440.0 / 214.0;

    /// <summary>Where the image is drawn inside a frame of the given size (may extend past the frame when filling).</summary>
    public static FrameRect Layout(double imageW, double imageH, double frameW, double frameH, ArtFraming? framing)
    {
        if (imageW <= 0 || imageH <= 0 || frameW <= 0 || frameH <= 0) return new FrameRect(0, 0, 0, 0);
        var f = (framing ?? ArtFraming.Default).Normalize();
        double s = f.Fit == ArtFit.Fit ? Math.Min(frameW / imageW, frameH / imageH) : Math.Max(frameW / imageW, frameH / imageH);
        double w = imageW * s, h = imageH * s;
        if (f.Fit == ArtFit.Fit) return new FrameRect((frameW - w) / 2, (frameH - h) / 2, w, h);
        return new FrameRect(Offset(frameW, w, f.FocusX), Offset(frameH, h, f.FocusY), w, h);
    }

    /// <summary>Largest extra zoom <see cref="LayoutAt"/> uses to move the focus point toward its target.</summary>
    public const double MaxFocusZoom = 1.12;

    /// <summary>
    /// Fill placement with the focus point moved toward <paramref name="targetX"/> (v1.6: the open middle between the hero's
    /// text columns) instead of the frame centre. Zooms in only as much as needed, at most <see cref="MaxFocusZoom"/>, so the
    /// image still covers the whole frame; the vertical focus works as in <see cref="Layout"/>.
    /// </summary>
    public static FrameRect LayoutAt(double imageW, double imageH, double frameW, double frameH, ArtFraming? framing, double targetX)
    {
        if (imageW <= 0 || imageH <= 0 || frameW <= 0 || frameH <= 0) return new FrameRect(0, 0, 0, 0);
        var f = (framing ?? ArtFraming.Default).Normalize();
        double s0 = Math.Max(frameW / imageW, frameH / imageH);
        double fx = f.FocusX;
        double need = Math.Max(fx > 0.001 ? targetX / fx : frameW, fx < 0.999 ? (frameW - targetX) / (1 - fx) : frameW);
        double s = Math.Clamp(need / imageW, s0, s0 * MaxFocusZoom);
        double w = imageW * s, h = imageH * s;
        double x = Math.Clamp(targetX - fx * w, frameW - w, 0);
        return new FrameRect(x, Offset(frameH, h, f.FocusY), w, h);
    }

    /// <summary>Put the focus point at the frame centre, clamped so the image always covers the frame.</summary>
    private static double Offset(double frame, double drawn, double focus)
    {
        if (drawn <= frame) return (frame - drawn) / 2;
        return Math.Clamp(frame / 2 - focus * drawn, frame - drawn, 0);
    }

    /// <summary>The focus range that actually changes the picture in this frame (outside it the clamp takes over).</summary>
    public static (double Min, double Max) FocusRange(double frame, double drawn) =>
        drawn <= frame ? (0.5, 0.5) : (frame / (2 * drawn), 1 - frame / (2 * drawn));

    /// <summary>
    /// Drag the image by (dx, dy) frame units. Returns framing whose focus stays within the range visible in this frame,
    /// so dragging past an edge doesn't build up invisible offset.
    /// </summary>
    public static ArtFraming Pan(ArtFraming framing, double imageW, double imageH, double frameW, double frameH, double dx, double dy)
    {
        var f = framing.Normalize();
        if (f.Fit == ArtFit.Fit) return f;
        var r = Layout(imageW, imageH, frameW, frameH, f);
        if (r.Width <= 0 || r.Height <= 0) return f;
        // Start from the focus actually shown (the stored one may be clamped in this frame).
        double cx = (frameW / 2 - r.X) / r.Width, cy = (frameH / 2 - r.Y) / r.Height;
        var (x0, x1) = FocusRange(frameW, r.Width);
        var (y0, y1) = FocusRange(frameH, r.Height);
        return f with { FocusX = Math.Clamp(cx - dx / r.Width, x0, x1), FocusY = Math.Clamp(cy - dy / r.Height, y0, y1) };
    }

    /// <summary>True when filling this frame crops the image (so dragging can reframe it).</summary>
    public static bool CanPan(double imageW, double imageH, double frameW, double frameH, ArtFraming? framing)
    {
        if ((framing?.Fit ?? ArtFit.Fill) == ArtFit.Fit) return false;
        var r = Layout(imageW, imageH, frameW, frameH, framing);
        return r.Width > frameW + 0.5 || r.Height > frameH + 0.5;
    }
}
