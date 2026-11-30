namespace VNLibrary.Core.Models;

/// <summary>Result of <see cref="LibraryLayout.Compute"/>. Widths are in content units (before <see cref="Scale"/>).</summary>
public readonly record struct LibraryLayoutResult(double BannerHeight, bool Stacked, double LibraryWidth, double DetailsWidth, int Columns, double TileWidth, int Tiles,
    double Scale = 1, double CoverWidth = AppSettings.DefaultPosterWidth, double Gap = LibraryLayout.MinGap)
{
    /// <summary>Width of the centred content area (covers + gap + details, or the stacked column), in content units.</summary>
    public double ContentWidth => Stacked ? LibraryWidth : LibraryWidth + Gap + DetailsWidth;
    /// <summary>The same width on screen (device-independent pixels).</summary>
    public double ScreenWidth => ContentWidth * Scale;
}

/// <summary>
/// v1.13 Library page: one full-width banner, then a shared, centred content area with the cover grid (left) and the
/// selected novel's details (right) in a single vertical scroll area.
/// <list type="bullet">
/// <item>The banner has the standard banner shape (<see cref="BannerAspect"/>, Steam's 1920×620) between
/// <see cref="MinBanner"/> and <see cref="MaxBannerFraction"/> of the visible height; it never depends on the selection.</item>
/// <item>The whole content area is scaled by <see cref="ScaleFor"/> on large screens (1 up to 1920 px wide, at most
/// <see cref="MaxScale"/>), so captions, previews and body text grow with the screen instead of leaving a small block in
/// the middle of a 4K window.</item>
/// <item>The details take about <see cref="DetailsShare"/> of the content width (<see cref="MinDetails"/>..<see cref="MaxDetails"/>).
/// The covers fill the rest: the cover-size setting is the minimum width, and a row with few covers grows them up to
/// <see cref="MaxCoverGrowth"/>× instead of leaving empty columns. More covers add columns, then wrap.</item>
/// <item>When fewer than <see cref="MinSideBySide"/> covers fit beside the details, the details stack below the grid.</item>
/// </list>
/// </summary>
public static class LibraryLayout
{
    public const double BannerAspect = 1920.0 / 620;
    public const double MinBanner = 260;
    public const double MaxBanner = 640;
    public const double MaxBannerFraction = 0.62;

    /// <summary>Window width (DIP) up to which the content is drawn at 1:1.</summary>
    public const double ReferenceWidth = 1920;
    public const double MaxScale = 1.35;
    /// <summary>Side margins: this share of the width, within <see cref="MinSide"/>..<see cref="MaxSide"/> content units.</summary>
    public const double SideShare = 0.045, MinSide = 32, MaxSide = 160;
    /// <summary>The content area never gets wider than this (content units).</summary>
    public const double MaxContentWidth = 2400;
    public const double GapShare = 0.028, MinGap = 40, MaxGap = 64;
    public const double DetailsShare = 0.42, MinDetails = 520, MaxDetails = 1000;
    /// <summary>Stacked details stay readable rather than spanning a wide window.</summary>
    public const double MaxStackedDetails = 960;
    public const double MaxCoverGrowth = 2.0, MaxStackedCoverGrowth = 1.3;
    /// <summary>Horizontal space a cover takes besides its width (its right margin).</summary>
    public const double TileSpacing = 28;
    /// <summary>Room around the covers for the selection glow, ring and hover tilt (left + right).</summary>
    public const double ShelfPadding = 24;
    public const int MinSideBySide = 2;
    public const double TileGap = 12;
    public const double MinTwoTileWidth = 200;
    public const double MaxTileWidth = 520;
    public const double TileAspect = 1.6;

    public static double BannerHeight(double width, double viewportHeight)
    {
        double max = Math.Max(MinBanner, Math.Min(MaxBanner, viewportHeight * MaxBannerFraction));
        return Math.Round(Math.Clamp(width / BannerAspect, MinBanner, max));
    }

    /// <summary>Scale of the Library content for a window this wide (DIP).</summary>
    public static double ScaleFor(double windowWidth) =>
        double.IsFinite(windowWidth) && windowWidth > 0 ? Math.Round(Math.Clamp(windowWidth / ReferenceWidth, 1, MaxScale), 3) : 1;

    /// <param name="windowWidth">Width of the page (DIP); the banner spans it, the content area is centred in it.</param>
    /// <param name="posterWidth">The cover-size setting: the smallest cover width (content units).</param>
    /// <param name="coverCount">Covers currently on the shelf.</param>
    public static LibraryLayoutResult Compute(double windowWidth, double viewportHeight, double posterWidth, int coverCount)
    {
        double banner = BannerHeight(windowWidth, viewportHeight);
        if (!(windowWidth > 0)) return new(banner, true, 0, 0, 1, MinTwoTileWidth, 1);
        double k = ScaleFor(windowWidth);
        double w = windowWidth / k;
        double side = Math.Round(Math.Clamp(w * SideShare, MinSide, MaxSide));
        double content = Math.Floor(Math.Max(0, Math.Min(w - 2 * side, MaxContentWidth)));
        double gap = Math.Round(Math.Clamp(content * GapShare, MinGap, MaxGap));
        int count = Math.Max(1, coverCount);
        double baseTile = posterWidth + TileSpacing;

        double details = Math.Clamp(Math.Round(content * DetailsShare), MinDetails, MaxDetails);
        int fit = Fit(content - gap - details);
        if (fit < MinSideBySide)
        {
            // Give the covers more room before stacking: the details at their minimum.
            details = MinDetails;
            fit = Fit(content - gap - details);
        }
        if (fit < MinSideBySide)
        {
            // Stacked: the grid uses the full width, the details follow below it.
            int all = Math.Max(1, Fit(content));
            int sc = Math.Min(all, count);
            double sCover = Cover(content, sc, MaxStackedCoverGrowth);
            double sDetails = Math.Min(content, MaxStackedDetails);
            var (tw, tn) = Gallery(sDetails);
            return new(banner, true, content, sDetails, sc, tw, tn, k, sCover, 0);
        }
        int cols = Math.Min(fit, count);
        double cover = Cover(content - gap - details, cols, MaxCoverGrowth);
        double library = cols * (cover + TileSpacing) + ShelfPadding;
        // Few covers: what the grid doesn't use goes to the details (up to their maximum), the rest to the side margins.
        details = Math.Min(MaxDetails, content - gap - library);
        var (gw, gn) = Gallery(details);
        return new(banner, false, library, details, cols, gw, gn, k, cover, gap);

        int Fit(double avail) => (int)Math.Floor((avail - ShelfPadding) / baseTile);
        double Cover(double avail, int n, double growth) =>
            Math.Floor(Math.Clamp((avail - ShelfPadding) / Math.Max(1, n) - TileSpacing, posterWidth, posterWidth * growth));
    }

    /// <summary>Two previews side by side (capped so a very wide column doesn't make them huge), else one.</summary>
    public static (double TileWidth, int Tiles) Gallery(double columnWidth)
    {
        double two = (columnWidth - TileGap) / 2;
        if (two >= MinTwoTileWidth) return (Math.Floor(Math.Min(two, MaxTileWidth)), 2);
        return (Math.Floor(Math.Min(columnWidth, MaxTileWidth)), 1);
    }
}
