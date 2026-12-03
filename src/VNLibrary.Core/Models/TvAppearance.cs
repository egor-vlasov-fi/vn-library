using System.Globalization;

namespace VNLibrary.Core.Models;

/// <summary>
/// v1.26 TV Mode personalization: an accent colour for TV Mode, what fills the background, and the optional welcome screen.
/// Defaults keep TV Mode exactly as it was (theme accent, the selected game's artwork, no welcome screen).
/// </summary>
public static class TvAppearance
{
    public sealed record Accent(string Name, string Label, string? Hex);

    public const string ThemeAccent = "Theme";

    /// <summary>All are light enough that the dark text on accent buttons stays readable (see <see cref="ReadableOnAccent"/>).</summary>
    public static readonly IReadOnlyList<Accent> Accents =
    [
        new(ThemeAccent, "Follow the theme", null),
        new("Rose", "Rose", "#F2A488"),
        new("Sky", "Sky", "#8EC5FF"),
        new("Mint", "Mint", "#7FD8B5"),
        new("Gold", "Gold", "#F2CF6B"),
        new("Lilac", "Lilac", "#C3A6F5"),
    ];

    public static Accent AccentOf(string? name) => Accents.FirstOrDefault(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase)) ?? Accents[0];

    public const string BackgroundArtwork = "Artwork", BackgroundImage = "Image", BackgroundTheme = "Theme";

    public static string Background(string? v) => v switch
    {
        BackgroundImage => BackgroundImage,
        BackgroundTheme => BackgroundTheme,
        _ => BackgroundArtwork,
    };

    /// <summary>What actually fills the background: a fixed image that no longer exists falls back to the theme background.</summary>
    public static string EffectiveBackground(string? mode, string? image, Func<string, bool> exists) =>
        Background(mode) == BackgroundImage && (string.IsNullOrWhiteSpace(image) || !exists(image!)) ? BackgroundTheme : Background(mode);

    // ---- Welcome screen ----

    public const string StartLibrary = "Library", StartContinue = "Continue", StartCollections = "Collections", StartLast = "Last";
    public static readonly IReadOnlyList<(string Value, string Label)> StartPages =
        [(StartLast, "Where I left off"), (StartLibrary, "Library"), (StartContinue, "Continue"), (StartCollections, "My Collections")];

    public static string StartPage(string? v) => StartPages.Any(p => p.Value == v) ? v! : StartLast;

    // ---- Colour helpers (sRGB, WCAG relative luminance) ----

    public static (byte R, byte G, byte B) Parse(string hex)
    {
        var h = hex.TrimStart('#');
        if (h.Length == 8) h = h[2..];
        return (byte.Parse(h[..2], NumberStyles.HexNumber), byte.Parse(h[2..4], NumberStyles.HexNumber), byte.Parse(h[4..6], NumberStyles.HexNumber));
    }

    public static double Luminance((byte R, byte G, byte B) c)
    {
        static double L(byte v) { double s = v / 255.0; return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
        return 0.2126 * L(c.R) + 0.7152 * L(c.G) + 0.0722 * L(c.B);
    }

    public static double Contrast((byte R, byte G, byte B) a, (byte R, byte G, byte B) b)
    {
        double la = Luminance(a), lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    /// <summary>The text colour on an accent fill: dark ink when it reads at 4.5:1 or better, otherwise white.</summary>
    public static (byte R, byte G, byte B) ReadableOnAccent((byte R, byte G, byte B) accent)
    {
        (byte, byte, byte) ink = (0x1A, 0x14, 0x12), white = (0xFF, 0xFF, 0xFF);
        return Contrast(accent, ink) >= 4.5 ? ink : white;
    }

    /// <summary>Lighter (k &gt; 1, toward white) or darker (k &lt; 1) version for hover / pressed states.</summary>
    public static (byte R, byte G, byte B) Shade((byte R, byte G, byte B) c, double k)
    {
        static byte S(byte v, double k) => (byte)Math.Clamp(Math.Round(k >= 1 ? v + (255 - v) * (k - 1) : v * k), 0, 255);
        return (S(c.R, k), S(c.G, k), S(c.B, k));
    }
}
