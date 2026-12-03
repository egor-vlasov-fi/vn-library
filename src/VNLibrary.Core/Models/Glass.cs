namespace VNLibrary.Core.Models;

/// <summary>
/// v1.10 frosted glass: how strongly the blurred artwork behind the library and details is tinted so text stays readable.
/// The tint is the theme's dark base colour laid over the blurred picture; bright artwork (CLANNAD's white sky) gets a
/// stronger tint than dark artwork, so About keeps the same contrast on both.
/// </summary>
public static class GlassTint
{
    /// <summary>
    /// Target luminance (WCAG relative) for the brightest part of the tinted backdrop (its <paramref name="percentile"/>).
    /// 0.11 keeps the About text colour (#F0E6E0, L≈0.80) above 5:1 contrast.
    /// </summary>
    public const double MaxBackdropLuminance = 0.11;
    public const double MinOpacity = 0.52, MaxOpacity = 0.9;

    /// <summary>
    /// Smallest tint opacity (between <see cref="MinOpacity"/> and <see cref="MaxOpacity"/>) at which the given share of the
    /// pixels of the blurred picture (BGRA), blended with the tint colour as WPF does (in sRGB), is at most
    /// <paramref name="maxLuminance"/>.
    /// </summary>
    public static double RequiredOpacity(byte[] bgra, int width, int height, byte tintR, byte tintG, byte tintB,
        double maxLuminance = MaxBackdropLuminance, double percentile = 0.95)
    {
        if (width < 1 || height < 1 || bgra.Length < width * height * 4) return MinOpacity;
        // Sample at most ~4096 pixels: the picture is already blurred.
        int step = Math.Max(1, (int)Math.Sqrt(width * height / 4096.0));
        var px = new List<(byte R, byte G, byte B)>();
        for (int y = 0; y < height; y += step)
            for (int x = 0; x < width; x += step)
            {
                int i = (y * width + x) * 4;
                px.Add((bgra[i + 2], bgra[i + 1], bgra[i]));
            }
        double lo = MinOpacity, hi = MaxOpacity;
        if (Percentile(px, lo, tintR, tintG, tintB, percentile) <= maxLuminance) return lo;
        if (Percentile(px, hi, tintR, tintG, tintB, percentile) > maxLuminance) return hi;
        for (int k = 0; k < 18; k++)
        {
            double mid = (lo + hi) / 2;
            if (Percentile(px, mid, tintR, tintG, tintB, percentile) <= maxLuminance) hi = mid; else lo = mid;
        }
        return Math.Round(hi, 3);
    }

    /// <summary>Luminance of the given percentile of pixels after tinting with opacity <paramref name="a"/>.</summary>
    public static double Percentile(IReadOnlyList<(byte R, byte G, byte B)> px, double a, byte tr, byte tg, byte tb, double percentile)
    {
        if (px.Count == 0) return 0;
        var lum = new double[px.Count];
        for (int i = 0; i < px.Count; i++)
        {
            var (r, g, b) = px[i];
            lum[i] = Luminance(r * (1 - a) + tr * a, g * (1 - a) + tg * a, b * (1 - a) + tb * a);
        }
        Array.Sort(lum);
        int idx = (int)Math.Clamp(Math.Round(percentile * (lum.Length - 1)), 0, lum.Length - 1);
        return lum[idx];
    }

    /// <summary>WCAG relative luminance of an sRGB colour (0..255 channels).</summary>
    public static double Luminance(double r, double g, double b) => 0.2126 * Lin(r) + 0.7152 * Lin(g) + 0.0722 * Lin(b);

    private static double Lin(double c)
    {
        c = Math.Clamp(c / 255.0, 0, 1);
        return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    }

    /// <summary>WCAG contrast ratio between two luminances.</summary>
    public static double Contrast(double l1, double l2) => (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05);
}

/// <summary>Where the selected cover is relative to the visible part of the page (Back to selected, v1.10).</summary>
public enum ShelfReveal
{
    /// <summary>Enough of the cover is on screen; no button.</summary>
    Visible,
    /// <summary>Scrolled past: the cover is above the visible area.</summary>
    Above,
    /// <summary>The cover is below the visible area.</summary>
    Below,
    /// <summary>The selected edition isn't on the shelf (a filter or search hides it).</summary>
    Hidden,
}

public static class ShelfRevealMath
{
    /// <summary>Share of the cover's height that must be visible to count as in view.</summary>
    public const double MinVisibleFraction = 0.15;

    /// <param name="itemTop">Cover top in viewport coordinates (0 = top of the visible area).</param>
    /// <param name="itemHeight">Cover height.</param>
    /// <param name="viewportHeight">Height of the visible area.</param>
    public static ShelfReveal Classify(double itemTop, double itemHeight, double viewportHeight)
    {
        if (!(itemHeight > 0) || !(viewportHeight > 0) || !double.IsFinite(itemTop)) return ShelfReveal.Visible;
        double visible = Math.Min(itemTop + itemHeight, viewportHeight) - Math.Max(itemTop, 0);
        if (visible >= itemHeight * MinVisibleFraction) return ShelfReveal.Visible;
        return itemTop + itemHeight / 2 < viewportHeight / 2 ? ShelfReveal.Above : ShelfReveal.Below;
    }

    /// <summary>
    /// Page offset that brings the cover back into view with a small margin, moving as little as possible: a cover above is
    /// aligned near the top (below <paramref name="topInset"/>, e.g. under a sticky header), one below near the bottom.
    /// </summary>
    public static double TargetOffset(double currentOffset, double itemTop, double itemHeight, double viewportHeight, double margin = 24, double topInset = 0)
    {
        double bottomSpace = viewportHeight - itemHeight - margin;
        if (itemTop < topInset + margin || itemHeight + 2 * margin > viewportHeight)
            return Math.Max(0, currentOffset + itemTop - topInset - margin);
        if (itemTop > bottomSpace) return Math.Max(0, currentOffset + itemTop - bottomSpace);
        return currentOffset;
    }
}
