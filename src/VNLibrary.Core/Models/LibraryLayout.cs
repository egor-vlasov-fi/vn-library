namespace VNLibrary.Core.Models;

/// <summary>Result of <see cref="LibraryLayout.Compute"/>.</summary>
public readonly record struct LibraryLayoutResult(double BannerHeight, bool Stacked, double LibraryWidth, double DetailsWidth, int Columns, double TileWidth, int Tiles)
{
    /// <summary>v1.11: width of the centred content column (covers + gap + details, or the stacked column).</summary>
    public double ContentWidth => Stacked ? LibraryWidth : LibraryWidth + LibraryLayout.ColumnGap + DetailsWidth;
}

/// <summary>
/// v1.9 Library page: one full-width banner, then the covers (left) and the selected novel's details (right) in a single
/// vertical scroll area. Nothing is shrunk to fit above the fold; the page scrolls instead.
/// <list type="bullet">
/// <item>The banner has the standard banner shape (<see cref="BannerAspect"/>, Steam's 1920×620), so such art shows whole
/// with its saved framing, between <see cref="MinBanner"/> and <see cref="MaxBannerFraction"/> of the visible height. The
/// height never depends on the selected novel, so switching novels doesn't move the covers under the pointer.</item>
/// <item>The covers get as many columns as fit while the details keep at least <see cref="MinDetails"/>, but no more
/// columns than there are tiles, so the details sit right beside the last cover. Below <see cref="MinSideBySide"/>
/// covers the details stack under the covers instead.</item>
/// <item>The gallery shows two previews; in a narrow column (or stacked) one larger preview when two would be too small.</item>
/// </list>
/// </summary>
public static class LibraryLayout
{
    public const double BannerAspect = 1920.0 / 620;
    public const double MinBanner = 260;
    public const double MaxBanner = 640;
    public const double MaxBannerFraction = 0.62;
    public const double MinDetails = 520;
    /// <summary>
    /// v1.11: the covers and Screenshots / About share one centred column at most this wide, so on a 4K screen the details
    /// sit right beside a small library instead of at the far edge. The banner above stays full width.
    /// </summary>
    public const double MaxContentWidth = 1880;
    public const double MaxDetails = 760;
    public const double ColumnGap = 40;
    /// <summary>Horizontal space a cover takes besides its width (its right margin).</summary>
    public const double TileSpacing = 28;
    /// <summary>Room around the covers for the selection glow, ring and hover tilt (left + right).</summary>
    public const double ShelfPadding = 24;
    public const int MinSideBySide = 2;
    public const double TileGap = 12;
    public const double MinTwoTileWidth = 200;
    public const double MaxTileWidth = 400;
    public const double TileAspect = 1.6;

    public static double BannerHeight(double width, double viewportHeight)
    {
        double max = Math.Max(MinBanner, Math.Min(MaxBanner, viewportHeight * MaxBannerFraction));
        return Math.Round(Math.Clamp(width / BannerAspect, MinBanner, max));
    }

    /// <param name="width">Width of the area below the banner (inside the page margins).</param>
    /// <param name="tileCount">Covers plus the Add tile currently on the shelf.</param>
    public static LibraryLayoutResult Compute(double width, double viewportHeight, double bannerWidth, double posterWidth, int tileCount)
    {
        double banner = BannerHeight(bannerWidth, viewportHeight);
        if (!(width > 0)) return new(banner, true, 0, 0, 1, MinTwoTileWidth, 1);
        width = Math.Min(width, MaxContentWidth);
        double tile = posterWidth + TileSpacing;
        int fit = (int)Math.Floor((width - MinDetails - ColumnGap - ShelfPadding) / tile);
        int cols = Math.Min(fit, Math.Max(MinSideBySide, tileCount));
        if (fit < MinSideBySide)
        {
            // Stacked: covers use the full width, the details follow below.
            int all = Math.Max(1, (int)Math.Floor((width - ShelfPadding) / tile));
            // (width is already capped at MaxContentWidth)
            var (tw, tn) = Gallery(width);
            return new(banner, true, width, width, all, tw, tn);
        }
        double details = Math.Min(MaxDetails, width - cols * tile - ShelfPadding - ColumnGap);
        // Few covers: the library column is exactly as wide as its covers and the details follow right after (the column is
        // centred, nothing is pushed to the far edge). A full row absorbs the leftover width (less than one cover).
        double library = cols < fit ? cols * tile + ShelfPadding : width - details - ColumnGap;
        var (w, n) = Gallery(details);
        return new(banner, false, library, details, cols, w, n);
    }

    /// <summary>Two previews side by side (capped so a stacked, very wide column doesn't make them huge), else one.</summary>
    public static (double TileWidth, int Tiles) Gallery(double columnWidth)
    {
        double two = (columnWidth - TileGap) / 2;
        if (two >= MinTwoTileWidth) return (Math.Floor(Math.Min(two, MaxTileWidth)), 2);
        return (Math.Floor(Math.Min(columnWidth, MaxTileWidth)), 1);
    }
}
