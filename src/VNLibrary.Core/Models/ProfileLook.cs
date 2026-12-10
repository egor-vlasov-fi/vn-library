namespace VNLibrary.Core.Models;

/// <summary>
/// v1.44 My Profile's colours, taken from its background picture (the Favorite VN's artwork or a picture the user chose): a light
/// accent for the focus glow and highlights, a tinted surface for the translucent panels, an ambient light colour and how strongly
/// the soft overlays darken the picture. The overlay strength is solved, not guessed: over the brightest tenth of the picture the
/// panels (and the text-side scrim) are just dark enough for the muted text colour to keep a 4.5:1 contrast, so bright, dark and
/// saturated pictures all stay readable while dark pictures keep an airy, light overlay. Computed once per picture (cached with
/// the processed background), never while navigating.
/// </summary>
public sealed record ProfileLook(Argb Accent, Argb OnAccent, Argb Surface, double SurfaceAlpha, double ScrimAlpha, Argb Glow, Argb Text, Argb Muted, string Name)
{
    /// <summary>Contrast the muted text keeps over the panels and scrims (WCAG AA for normal text).</summary>
    public const double MinContrast = 4.5;

    /// <summary>No picture: an airy blue-grey (the backdrop is the built-in gradient).</summary>
    public static readonly ProfileLook Neutral = new(Argb.Parse("#FFA9C4E8"), Argb.Parse("#FF0E1522"), Argb.Parse("#FF162133"), 0.62, 0.5,
        Argb.Parse("#FF7FA6D9"), Argb.Parse("#FFF3F6FB"), Argb.Parse("#FFD3DCE8"), "neutral");

    /// <summary>The look for a picture's pixels (BGRA; a 48–96 px thumbnail is plenty).</summary>
    public static ProfileLook From(byte[] bgra, int width, int height)
    {
        if (width < 1 || height < 1 || bgra.Length < width * height * 4) return Neutral;
        var pal = ThemeColors.Extract(bgra, width, height);
        bool neutral = pal.Name == "neutral";
        double accentHue = neutral ? 214 : pal.AccentHue, baseHue = neutral ? 218 : pal.BaseHue;
        double accentSat = neutral ? 0.45 : Math.Clamp(pal.AccentSaturation, 0.32, 0.72);
        var accent = Rgb(ThemeColors.FromHsl(accentHue, accentSat, 0.76));
        var glow = Rgb(ThemeColors.FromHsl(accentHue, accentSat * 0.9, 0.62));
        double surfSat = neutral ? 0.3 : Math.Clamp(0.22 * pal.BaseSaturationScale + 0.12, 0.1, 0.38);
        var surface = Rgb(ThemeColors.FromHsl(baseHue, surfSat, 0.11));
        var text = Rgb(ThemeColors.FromHsl(baseHue, 0.2, 0.965));
        var muted = Rgb(ThemeColors.FromHsl(baseHue, 0.16, 0.86));
        var onAccent = Rgb(ThemeColors.FromHsl(accentHue, 0.35, 0.09));
        // the brightest tenth of the picture, and of its left half (where the name sits directly on the art)
        var bright = Percentile(bgra, width, height, 0, width, 0.9);
        var brightLeft = Percentile(bgra, width, height, 0, Math.Max(1, width / 2), 0.9);
        double panel = Math.Clamp(AlphaFor(bright, surface, muted), 0.42, 0.9);
        double scrim = Math.Clamp(AlphaFor(brightLeft, surface, muted), 0.3, 0.9);
        return new ProfileLook(accent, onAccent, surface, Math.Round(panel, 3), Math.Round(scrim, 3), glow, text, muted, neutral ? "neutral" : "artwork");
    }

    /// <summary>The smallest overlay alpha (surface over <paramref name="under"/>) at which <paramref name="text"/> reaches
    /// <see cref="MinContrast"/>.</summary>
    public static double AlphaFor(Argb under, Argb surface, Argb text)
    {
        for (int i = 0; i <= 100; i++)
        {
            double a = i / 100.0;
            if (Contrast(text, Blend(under, surface, a)) >= MinContrast) return a;
        }
        return 1;
    }

    /// <summary><paramref name="top"/> drawn at <paramref name="alpha"/> over <paramref name="under"/> (sRGB, as WPF composites).</summary>
    public static Argb Blend(Argb under, Argb top, double alpha)
    {
        static byte M(byte u, byte t, double a) => (byte)Math.Clamp(Math.Round(u * (1 - a) + t * a), 0, 255);
        return new Argb(255, M(under.R, top.R, alpha), M(under.G, top.G, alpha), M(under.B, top.B, alpha));
    }

    public static double Luminance(Argb c)
    {
        static double L(byte v) { double s = v / 255.0; return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
        return 0.2126 * L(c.R) + 0.7152 * L(c.G) + 0.0722 * L(c.B);
    }

    public static double Contrast(Argb a, Argb b)
    {
        double la = Luminance(a), lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    /// <summary>The pixel at the given luminance percentile among the columns [x0, x1).</summary>
    public static Argb Percentile(byte[] bgra, int width, int height, int x0, int x1, double p)
    {
        var px = new List<(double L, Argb C)>();
        for (int y = 0; y < height; y++)
            for (int x = x0; x < x1; x++)
            {
                int i = (y * width + x) * 4;
                var c = new Argb(255, bgra[i + 2], bgra[i + 1], bgra[i]);
                px.Add((Luminance(c), c));
            }
        if (px.Count == 0) return new Argb(255, 0, 0, 0);
        px.Sort((a, b) => a.L.CompareTo(b.L));
        return px[Math.Clamp((int)Math.Round(p * (px.Count - 1)), 0, px.Count - 1)].C;
    }

    private static Argb Rgb((byte R, byte G, byte B) c) => new(255, c.R, c.G, c.B);

    /// <summary>Saved beside the processed background (so the next start shows it with its colours at once).</summary>
    public string Serialize() => string.Join(";", Accent, OnAccent, Surface, SurfaceAlpha.ToString(System.Globalization.CultureInfo.InvariantCulture),
        ScrimAlpha.ToString(System.Globalization.CultureInfo.InvariantCulture), Glow, Text, Muted, Name);

    public static ProfileLook? Parse(string? s)
    {
        var p = s?.Trim().Split(';');
        if (p is not { Length: 9 }) return null;
        try
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            return new ProfileLook(Argb.Parse(p[0]), Argb.Parse(p[1]), Argb.Parse(p[2]), double.Parse(p[3], inv), double.Parse(p[4], inv), Argb.Parse(p[5]), Argb.Parse(p[6]), Argb.Parse(p[7]), p[8]);
        }
        catch (Exception ex) when (ex is FormatException or OverflowException) { return null; }
    }
}
