using VNLibrary.Core.Vndb;

namespace VNLibrary.Core.Models;

/// <summary>Where the featured artwork came from.</summary>
public enum HeroArtKind { None, Background, Banner, Screenshot, Cover }

/// <summary>How the artwork is composed: across the whole area, or at its native shape with a colour gradient around it.</summary>
public enum HeroDisplay { Gradient, Wide, Portrait }

public readonly record struct ImageSize(int Width, int Height)
{
    public double Aspect => Height > 0 ? (double)Width / Height : 0;
}

/// <summary>The artwork picked for the selected novel's main area.</summary>
public sealed record HeroArtChoice(HeroArtKind Kind, HeroDisplay Display, string? Path, string? ScreenshotUrl, ImageSize Size, ArtFraming? Framing)
{
    public static readonly HeroArtChoice None = new(HeroArtKind.None, HeroDisplay.Gradient, null, null, default, null);
    public double? Aspect => Display == HeroDisplay.Wide && Size.Aspect > 0 ? Size.Aspect : null;
}

/// <summary>
/// Picks the featured artwork (v1.4): the user's custom background, then a wide banner, then an eligible landscape VNDB
/// screenshot, then the cover at its native shape, then a neutral gradient. "Wide" means panoramic enough to span the area
/// without heavy cropping and large enough not to look soft when stretched across the window.
/// </summary>
public static class HeroArt
{
    public const int MinWideWidth = 1200;
    /// <summary>At least 16:10. 4:3 screenshots crop too much in a panoramic frame, so they stay in the gallery.</summary>
    public const double MinWideAspect = 1.55;
    /// <summary>Custom backgrounds wider than this are spread across the area; narrower ones are shown like a cover.</summary>
    public const double WideDisplayAspect = 1.3;

    public static bool IsWide(ImageSize s) => s.Width >= MinWideWidth && s.Aspect >= MinWideAspect;

    /// <summary>Smallest banner shown when the user chose it explicitly (anything smaller is an icon, not artwork).</summary>
    public const int MinExplicitWidth = 320, MinExplicitHeight = 160;

    /// <summary>
    /// v1.10: a banner the user chose (or set from a screenshot) is shown whatever its size or shape, 4:3 included, with
    /// its saved framing; automatic banners (Steam artwork) still have to be <see cref="IsWide"/>.
    /// </summary>
    public static bool BannerEligible(ImageSize s, bool explicitChoice) =>
        explicitChoice ? s.Width >= MinExplicitWidth && s.Height >= MinExplicitHeight : IsWide(s);

    public static HeroArtChoice Pick(
        string? background, ImageSize? backgroundSize, ArtFraming? backgroundFraming,
        string? banner, ImageSize? bannerSize, ArtFraming? bannerFraming,
        IEnumerable<VndbImage>? screenshots,
        string? cover, ImageSize? coverSize, bool bannerExplicit = false)
    {
        if (background is not null && backgroundSize is { Width: > 0, Height: > 0 } bg)
            // v1.51 a background the user chose is always a full-window wallpaper (cropped to fill, proportions kept). Before, anything
            // under 1.3:1 (a 4500×3500 Wallhaven original is 1.29) became "Portrait" and was never drawn as the scene or Details wallpaper.
            return new(HeroArtKind.Background, HeroDisplay.Wide, background, null, bg, backgroundFraming);
        if (banner is not null && bannerSize is { } bs && BannerEligible(bs, bannerExplicit))
            return new(HeroArtKind.Banner, HeroDisplay.Wide, banner, null, bs, bannerFraming);
        if (screenshots is not null && ScreenshotPicker.HeroCandidate(screenshots) is { } shot)
            return new(HeroArtKind.Screenshot, HeroDisplay.Wide, null, shot.Url, new ImageSize(shot.Width, shot.Height), null);
        if (cover is not null && coverSize is { Width: > 0, Height: > 0 } cs)
            return new(HeroArtKind.Cover, HeroDisplay.Portrait, cover, null, cs, null);
        return HeroArtChoice.None;
    }
}

/// <summary>Plain-language names for what the featured area shows (Edit → Artwork).</summary>
public static class HeroArtText
{
    public static string Source(HeroArtKind kind, bool bannerExplicit, EntrySource source) => kind switch
    {
        HeroArtKind.Background => "Custom background",
        HeroArtKind.Banner => bannerExplicit ? "Custom banner" : source == EntrySource.Steam ? "Steam artwork" : "Banner",
        HeroArtKind.Screenshot => "VNDB screenshot (automatic)",
        HeroArtKind.Cover => "Cover fallback",
        _ => "Gradient (no artwork)",
    };

    /// <summary>Why a saved banner isn't the one shown, or null when it is shown (or there is none).</summary>
    public static string? BannerSkipped(ImageSize? banner, bool bannerExplicit, HeroArtKind shown)
    {
        if (banner is not { } s || shown == HeroArtKind.Banner || shown == HeroArtKind.Background) return null;
        if (s.Width <= 0) return "The saved banner couldn't be read.";
        if (bannerExplicit)
            return $"The saved banner is {s.Width}×{s.Height}, below the {HeroArt.MinExplicitWidth}×{HeroArt.MinExplicitHeight} minimum.";
        return $"The automatic banner is {s.Width}×{s.Height}; automatic artwork needs at least {HeroArt.MinWideWidth} px width and a 16:10 shape. Choose it yourself to show it anyway.";
    }
}

/// <summary>Result of <see cref="MainLayout.Compute"/>.</summary>
public readonly record struct MainLayoutResult(double HeroHeight, double PosterWidth, bool HeroCropped, bool BannerFits = true);

/// <summary>
/// Splits the window between the featured artwork and the shelf. The artwork area takes the artwork's own proportions
/// (so a 1920×620 banner shows whole, without letterbox bands) while the shelf keeps room for one row of posters.
/// When space runs out, the artwork area shrinks first (cropped around its focus point), then the posters, never below
/// the minimums, so Play and the shelf stay usable at the minimum window size.
/// </summary>
public static class MainLayout
{
    /// <summary>Artwork area shape for portrait covers and the plain gradient.</summary>
    public const double DefaultAspect = 3.0;
    public const double MinHero = 220;
    public const double MaxHeroFraction = 0.66;
    /// <summary>Shelf height besides the poster itself: section head (52), room for glow and tilt (26), two title lines and
    /// the edition line (70), and the scroll bar (8).</summary>
    public const double ShelfChrome = 158;
    public const double PosterAspect = 1.5;

    public static double ShelfHeight(double posterWidth) => ShelfChrome + posterWidth * PosterAspect;

    /// <summary>
    /// Like <see cref="Compute(double, double, double?, double, double)"/>, with the optional Continue Playing banner. The banner
    /// is left out (BannerFits = false) when the window is too short to show it together with the artwork minimum and the
    /// smallest posters; its setting is unchanged and it returns when there is room again.
    /// </summary>
    public static MainLayoutResult ComputeWithBanner(double width, double availableHeight, double? artAspect, double desiredPosterWidth, double bannerHeight,
        double minPosterWidth = AppSettings.MinPosterWidth)
    {
        bool fits = bannerHeight <= 0 || availableHeight - bannerHeight - ShelfHeight(minPosterWidth) >= MinHero;
        var r = Compute(width, availableHeight - (fits ? Math.Max(0, bannerHeight) : 0), artAspect, desiredPosterWidth, minPosterWidth);
        return r with { BannerFits = fits };
    }

    public static MainLayoutResult Compute(double width, double availableHeight, double? artAspect, double desiredPosterWidth,
        double minPosterWidth = AppSettings.MinPosterWidth)
    {
        if (!(width > 0) || !(availableHeight > 0)) return new(MinHero, desiredPosterWidth, false);
        double aspect = artAspect is double a && double.IsFinite(a) && a > 0.2 ? a : DefaultAspect;
        double ideal = width / aspect;
        double poster = desiredPosterWidth;
        // Posters give way only when the artwork area would fall below its minimum.
        if (availableHeight - ShelfHeight(poster) < MinHero)
            poster = Math.Clamp((availableHeight - MinHero - ShelfChrome) / PosterAspect, minPosterWidth, desiredPosterWidth);
        double max = Math.Max(MinHero, Math.Min(availableHeight * MaxHeroFraction, availableHeight - ShelfHeight(poster)));
        double hero = Math.Round(Math.Clamp(ideal, MinHero, max));
        return new(hero, Math.Round(poster), Math.Abs(hero - ideal) > 1);
    }
}

/// <summary>Colours sampled from artwork, for the gradient around a portrait cover.</summary>
public static class ArtPalette
{
    public readonly record struct Rgb(byte R, byte G, byte B);

    /// <summary>
    /// Average colours of the left edge, right edge and whole image (BGRA pixels), darkened toward the app background
    /// so text stays readable. <paramref name="darken"/> is the share of the original colour kept (0..1).
    /// </summary>
    public static (Rgb Left, Rgb Right, Rgb Mean) Sample(byte[] bgra, int width, int height, double darken = 0.45)
    {
        if (width < 1 || height < 1 || bgra.Length < width * height * 4) return (default, default, default);
        int edge = Math.Max(1, width / 5);
        return (Avg(bgra, width, height, 0, edge, darken), Avg(bgra, width, height, width - edge, width, darken), Avg(bgra, width, height, 0, width, darken));
    }

    /// <summary>
    /// v1.61.2 a picture's own colour for a quiet card behind text: the mean of its pixels weighted by saturation (so a pink sky or a
    /// green garden wins over grey and white), returned as hue / saturation (0..1). Null for a picture with almost no colour.
    /// </summary>
    public static (double Hue, double Sat)? Accent(byte[] bgra, int width, int height)
    {
        if (width < 1 || height < 1 || bgra.Length < width * height * 4) return null;
        double r = 0, g = 0, b = 0, wsum = 0;
        for (int i = 0; i < width * height; i++)
        {
            double B = bgra[i * 4] / 255.0, G = bgra[i * 4 + 1] / 255.0, R = bgra[i * 4 + 2] / 255.0;
            double mx = Math.Max(R, Math.Max(G, B)), mn = Math.Min(R, Math.Min(G, B));
            double sat = mx <= 0 ? 0 : (mx - mn) / mx;
            double wgt = sat * sat * (0.25 + mx); // vivid, not too dark
            r += R * wgt; g += G * wgt; b += B * wgt; wsum += wgt;
        }
        if (wsum < width * height * 0.004) return null; // greyscale art: the neutral surface
        r /= wsum; g /= wsum; b /= wsum;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        if (d < 1e-6) return null;
        double h = max == r ? ((g - b) / d % 6) : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        h = (h * 60 + 360) % 360;
        return (h, Math.Clamp(d / Math.Max(1e-6, 1 - Math.Abs(max + min - 1)), 0, 1));
    }

    /// <summary>v1.61.2 hue / saturation / lightness (0..1) to RGB.</summary>
    public static Rgb FromHsl(double h, double s, double l)
    {
        double c = (1 - Math.Abs(2 * l - 1)) * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = l - c / 2;
        (double r, double g, double b) = h < 60 ? (c, x, 0.0) : h < 120 ? (x, c, 0.0) : h < 180 ? (0.0, c, x) : h < 240 ? (0.0, x, c) : h < 300 ? (x, 0.0, c) : (c, 0.0, x);
        static byte B(double v) => (byte)Math.Clamp(Math.Round(v * 255), 0, 255);
        return new Rgb(B(r + m), B(g + m), B(b + m));
    }

    private static Rgb Avg(byte[] px, int w, int h, int x0, int x1, double keep)
    {
        long r = 0, g = 0, b = 0, n = 0;
        for (int y = 0; y < h; y++)
            for (int x = x0; x < x1; x++)
            {
                int i = (y * w + x) * 4;
                b += px[i]; g += px[i + 1]; r += px[i + 2]; n++;
            }
        if (n == 0) return default;
        // Blend toward a warm near-black (#140E10) so bright art still gives a dark, legible surround.
        static byte Mix(double c, double baseC, double k) => (byte)Math.Clamp(Math.Round(c * k + baseC * (1 - k)), 0, 255);
        return new Rgb(Mix(r / (double)n, 0x14, keep), Mix(g / (double)n, 0x0E, keep), Mix(b / (double)n, 0x10, keep));
    }
}
