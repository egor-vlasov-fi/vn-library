namespace VNLibrary.Core.Models;

/// <summary>Which colours the app uses (Settings → Appearance).</summary>
public enum AppThemeMode
{
    /// <summary>The fixed warm sunset theme (v1.4 palette).</summary>
    Warm = 0,
    /// <summary>A restrained palette derived from the selected novel's backdrop or cover (v1.6).</summary>
    FollowArtwork = 1,
}

/// <summary>
/// A theme expressed as hues relative to the warm reference theme. The app's colours are recoloured from their warm
/// originals by <see cref="ThemeColors.Map"/>, which keeps each colour's relative luminance, so every text/background pair
/// keeps the contrast it has in the warm theme. Semantic colours (warnings, destructive actions, Steam blue) are never mapped.
/// </summary>
/// <param name="SurfaceLift">v1.8: how much the darkest surfaces are lifted (1 = warm theme). Bright, pastel art gives softer, lighter
/// surfaces and dark art deeper ones, so editions whose art shares a hue (CLANNAD's pink, Tsui no Sora's crimson) still look different.</param>
public sealed record ThemePalette(double AccentHue, double AccentSaturation, double BaseHue, double BaseSaturationScale, string Name, double SurfaceLift = 1)
{
    /// <summary>Identity: the warm theme exactly as designed.</summary>
    public static readonly ThemePalette Warm = new(ThemeColors.WarmAccentHue, ThemeColors.WarmAccentSaturation, ThemeColors.WarmBaseHue, 1, "warm");
    /// <summary>No artwork: quiet near-grey surfaces and a soft silver accent.</summary>
    public static readonly ThemePalette Neutral = new(215, 0.16, 220, 0.12, "neutral");

    public bool IsWarm => ReferenceEquals(this, Warm) || this == Warm;

    /// <summary>Close enough to reuse without an animation (avoids flicker between editions with near-identical art).</summary>
    public bool NearlyEquals(ThemePalette o) =>
        ThemeColors.HueDistance(AccentHue, o.AccentHue) < 2 && Math.Abs(AccentSaturation - o.AccentSaturation) < 0.02 &&
        ThemeColors.HueDistance(BaseHue, o.BaseHue) < 2 && Math.Abs(BaseSaturationScale - o.BaseSaturationScale) < 0.02 &&
        Math.Abs(SurfaceLift - o.SurfaceLift) < 0.02;
}

public readonly record struct Argb(byte A, byte R, byte G, byte B)
{
    public static Argb Parse(string hex)
    {
        var h = hex.TrimStart('#');
        uint v = Convert.ToUInt32(h, 16);
        return h.Length == 6 ? new(255, (byte)(v >> 16), (byte)(v >> 8), (byte)v) : new((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v);
    }
    public override string ToString() => $"#{A:X2}{R:X2}{G:X2}{B:X2}";
}

public static class ThemeColors
{
    /// <summary>Hue/saturation of the warm accent #F2A488 and hue of the warm base #150F11.</summary>
    public const double WarmAccentHue = 15.6, WarmAccentSaturation = 0.81, WarmBaseHue = 340;
    /// <summary>Accent saturation is kept restrained, whatever the art.</summary>
    public const double MaxAccentSaturation = 0.66, MinAccentSaturation = 0.32;
    /// <summary>Surface lift range (v1.8); see <see cref="ThemePalette.SurfaceLift"/>.</summary>
    public const double MinSurfaceLift = 0.85, MaxSurfaceLift = 1.6;
    /// <summary>
    /// v1.8: colours darker than this luminance are "surfaces". At such low lightness a hue barely shows, so surfaces take a
    /// stronger share of the base hue (up to <see cref="SurfaceTintBoost"/> extra) and the palette's lift. Text is far brighter
    /// and is mapped as before.
    /// </summary>
    public const double SurfaceLuminance = 0.06, SurfaceTintBoost = 1.7, MaxSurfaceSaturation = 0.55;

    // ---------- Colour maths ----------

    public static (double H, double S, double L) ToHsl(byte r, byte g, byte b)
    {
        double R = r / 255.0, G = g / 255.0, B = b / 255.0;
        double max = Math.Max(R, Math.Max(G, B)), min = Math.Min(R, Math.Min(G, B)), d = max - min;
        double l = (max + min) / 2, h = 0, s = 0;
        if (d > 1e-9)
        {
            s = d / (1 - Math.Abs(2 * l - 1));
            if (max == R) h = 60 * (((G - B) / d) % 6);
            else if (max == G) h = 60 * ((B - R) / d + 2);
            else h = 60 * ((R - G) / d + 4);
            if (h < 0) h += 360;
        }
        return (h, Math.Clamp(s, 0, 1), l);
    }

    public static (byte R, byte G, byte B) FromHsl(double h, double s, double l)
    {
        h = ((h % 360) + 360) % 360;
        double c = (1 - Math.Abs(2 * l - 1)) * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = l - c / 2;
        var (r, g, b) = h switch
        {
            < 60 => (c, x, 0.0), < 120 => (x, c, 0.0), < 180 => (0.0, c, x),
            < 240 => (0.0, x, c), < 300 => (x, 0.0, c), _ => (c, 0.0, x),
        };
        static byte B8(double v) => (byte)Math.Clamp(Math.Round(v * 255), 0, 255);
        return (B8(r + m), B8(g + m), B8(b + m));
    }

    /// <summary>WCAG relative luminance (0..1).</summary>
    public static double Luminance(byte r, byte g, byte b)
    {
        static double Lin(byte c) { double v = c / 255.0; return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4); }
        return 0.2126 * Lin(r) + 0.7152 * Lin(g) + 0.0722 * Lin(b);
    }

    public static double Contrast(Argb a, Argb b)
    {
        double la = Luminance(a.R, a.G, a.B), lb = Luminance(b.R, b.G, b.B);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    public static double HueDistance(double a, double b) { double d = Math.Abs(a - b) % 360; return d > 180 ? 360 - d : d; }

    /// <summary>The HSL lightness at which hue/saturation reach the target luminance (luminance rises with lightness).</summary>
    public static double LightnessFor(double h, double s, double targetLuminance)
    {
        double lo = 0, hi = 1;
        for (int i = 0; i < 22; i++)
        {
            double mid = (lo + hi) / 2;
            var (r, g, b) = FromHsl(h, s, mid);
            if (Luminance(r, g, b) < targetLuminance) lo = mid; else hi = mid;
        }
        return (lo + hi) / 2;
    }

    // ---------- Recolouring ----------

    /// <summary>True for colours of the warm accent family (peach, its hover/pressed shades and the dark text on it).</summary>
    public static bool IsAccentFamily(double h, double s) => s >= 0.4 && HueDistance(h, WarmAccentHue) <= 35;

    /// <summary>
    /// Recolour one warm-theme colour for <paramref name="p"/>. Accent-family colours take the accent hue (keeping their
    /// offset from the warm accent), everything else takes the base hue with its saturation scaled. Alpha and relative
    /// luminance are kept, so contrast ratios match the warm theme.
    /// </summary>
    public static Argb Map(Argb c, ThemePalette p)
    {
        if (p.IsWarm) return c;
        var (h, s, _) = ToHsl(c.R, c.G, c.B);
        double y = Luminance(c.R, c.G, c.B);
        double nh, ns;
        if (IsAccentFamily(h, s))
        {
            nh = p.AccentHue + (h - WarmAccentHue);
            ns = Math.Clamp(s * p.AccentSaturation / WarmAccentSaturation, 0, 1);
        }
        else
        {
            nh = p.BaseHue;
            // Surfaces: the darker, the more of the base hue they carry (fades out by SurfaceLuminance), and the palette's lift.
            double surface = Math.Clamp(1 - y / SurfaceLuminance, 0, 1);
            ns = Math.Clamp(s * p.BaseSaturationScale * (1 + SurfaceTintBoost * surface), 0, 0.45 + (MaxSurfaceSaturation - 0.45) * surface);
            y *= 1 + (p.SurfaceLift - 1) * surface;
        }
        double nl = LightnessFor(nh, ns, y);
        var (r, g, b) = FromHsl(nh, ns, nl);
        return new Argb(c.A, r, g, b);
    }

    // ---------- Extraction ----------

    /// <summary>
    /// A restrained palette from artwork pixels (BGRA, typically a 48-64 px thumbnail). The accent is the most prominent
    /// colourful hue (saturation-weighted hue histogram, mid tones only); the base is the overall colour cast. Grey or
    /// near-monochrome art gives <see cref="ThemePalette.Neutral"/>.
    /// </summary>
    public static ThemePalette Extract(byte[] bgra, int width, int height)
    {
        if (width < 1 || height < 1 || bgra.Length < width * height * 4) return ThemePalette.Neutral;
        const int Bins = 36;
        var hist = new double[Bins];
        double sumW = 0, castX = 0, castY = 0, castW = 0, chromaSum = 0, lightSum = 0;
        int n = width * height;
        for (int i = 0; i < n; i++)
        {
            byte b = bgra[i * 4], g = bgra[i * 4 + 1], r = bgra[i * 4 + 2], a = bgra[i * 4 + 3];
            if (a < 128) continue;
            var (h, s, l) = ToHsl(r, g, b);
            double chroma = s * (1 - Math.Abs(2 * l - 1)); // 0..1, low for near-black/near-white
            chromaSum += chroma;
            lightSum += l;
            double rad = h * Math.PI / 180;
            castX += Math.Cos(rad) * chroma; castY += Math.Sin(rad) * chroma; castW += chroma;
            if (chroma < 0.12 || l < 0.18 || l > 0.9) continue;
            double w = chroma * chroma;
            hist[(int)(h / (360.0 / Bins)) % Bins] += w;
            sumW += w;
        }
        double meanChroma = chromaSum / n;
        if (sumW < n * 0.004 || meanChroma < 0.035) return ThemePalette.Neutral;

        // Smooth over neighbours, take the peak, then the weighted circular mean inside it.
        int best = 0; double bestV = -1;
        for (int i = 0; i < Bins; i++)
        {
            double v = hist[(i + Bins - 1) % Bins] * 0.5 + hist[i] + hist[(i + 1) % Bins] * 0.5;
            if (v > bestV) { bestV = v; best = i; }
        }
        double ax = 0, ay = 0;
        for (int k = -1; k <= 1; k++)
        {
            int i = (best + k + Bins) % Bins;
            double rad = (i + 0.5) * (360.0 / Bins) * Math.PI / 180;
            ax += Math.Cos(rad) * hist[i]; ay += Math.Sin(rad) * hist[i];
        }
        double accentHue = (Math.Atan2(ay, ax) * 180 / Math.PI + 360) % 360;
        double accentSat = Math.Clamp(0.30 + meanChroma * 1.6, MinAccentSaturation, MaxAccentSaturation);
        double baseHue = castW > 1e-6 ? (Math.Atan2(castY, castX) * 180 / Math.PI + 360) % 360 : accentHue;
        // A strong colour cast tints the surfaces a little more; never more than the warm theme's own warmth (x1.1).
        double baseScale = Math.Clamp(0.35 + meanChroma * 3.0, 0.35, 1.1);
        // v1.8: bright art lifts the surfaces (softer, lighter), dark art keeps them deep. CLANNAD's pastel banner (mean
        // lightness 0.9) lands near the top, Tsui no Sora's dark crimson cover (0.39) near 1.
        double lift = Math.Clamp(0.6 + lightSum / n * 1.1, MinSurfaceLift, MaxSurfaceLift);
        return new ThemePalette(Math.Round(accentHue, 1), Math.Round(accentSat, 3), Math.Round(baseHue, 1), Math.Round(baseScale, 3), "artwork", Math.Round(lift, 3));
    }
}

/// <summary>
/// Where the main subject of a wide banner probably is (v1.7), for banners whose focus point was never moved. Columns are
/// scored by edge detail (flat sky and blank white score little) plus skin-like light warm tones (faces); the smoothed
/// peak wins. Returns 0..1 of the width, or null when the picture is too flat to tell.
/// </summary>
public static class ArtSubject
{
    public static double? EstimateX(byte[] bgra, int width, int height)
    {
        if (width < 8 || height < 4 || bgra.Length < width * height * 4) return null;
        var lum = new double[width * height];
        var weight = new double[width * height];
        for (int i = 0; i < width * height; i++)
        {
            double b = bgra[i * 4] / 255.0, g = bgra[i * 4 + 1] / 255.0, r = bgra[i * 4 + 2] / 255.0;
            lum[i] = 0.299 * r + 0.587 * g + 0.114 * b;
            bool sky = b > r + 0.1 && b > g;                      // blue sky / water
            bool blank = r > 0.93 && g > 0.93 && b > 0.93;        // white background
            bool skin = r > g && g > b && r - b > 0.08 && r - b < 0.45 && lum[i] > 0.45 && lum[i] < 0.97;
            weight[i] = (sky ? 0.25 : blank ? 0.1 : 1.0) + (skin ? 1.5 : 0);
        }
        var col = new double[width];
        for (int y = 0; y < height - 1; y++)
            for (int x = 0; x < width - 1; x++)
            {
                int i = y * width + x;
                double grad = Math.Abs(lum[i + 1] - lum[i]) + Math.Abs(lum[i + width] - lum[i]);
                col[x] += grad * weight[i] + (weight[i] > 2 ? 0.02 : 0);
            }
        double total = col.Sum();
        if (total < width * 0.05) return null;
        double sigma = width / 14.0;
        int reach = (int)(sigma * 2.5);
        int best = 0; double bestV = -1;
        for (int x = 0; x < width; x++)
        {
            double v = 0;
            for (int k = -reach; k <= reach; k++)
            {
                int j = x + k;
                if (j >= 0 && j < width) v += col[j] * Math.Exp(-(k * k) / (2 * sigma * sigma));
            }
            if (v > bestV) { bestV = v; best = x; }
        }
        return Math.Round((best + 0.5) / width, 3);
    }
}
