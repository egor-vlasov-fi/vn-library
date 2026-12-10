namespace VNLibrary.Core.Games;

/// <summary>v1.48 how a picture goes into a poster tile.</summary>
public enum PosterFit
{
    /// <summary>A portrait cover close to the tile's shape: it fills the tile edge to edge (a sliver may be cropped, never stretched).</summary>
    Fill,
    /// <summary>Wide (or otherwise far from the tile's shape) art: all of it shows, its own edge colours extend into the free space.</summary>
    Contain,
}

/// <summary>v1.48 picture rules for Game Shelf: poster tiles and the Details backdrop.</summary>
public static class GameArtRules
{
    /// <summary>
    /// Fill when the picture is portrait and cropping to the tile loses at most <paramref name="maxCrop"/> of either side (Cyberpunk 2077's
    /// 810×1080 cover in a 2:3 tile loses 11% of its width); otherwise Contain (Cyberpunk Arena's 16:9 art keeps all of itself).
    /// </summary>
    public static PosterFit Poster(double imageW, double imageH, double tileW, double tileH, double maxCrop = 0.16)
    {
        if (imageW <= 0 || imageH <= 0 || tileW <= 0 || tileH <= 0) return PosterFit.Contain;
        double a = imageW / imageH, t = tileW / tileH;
        if (a >= 1) return PosterFit.Contain;
        double lost = a > t ? 1 - t / a : 1 - a / t; // the share of width (or height) cropped away to fill
        return lost <= maxCrop ? PosterFit.Fill : PosterFit.Contain;
    }

    /// <summary>
    /// The Details backdrop's scale: a wide picture covers the page when that enlarges it moderately (at most <paramref name="maxEnlarge"/>
    /// of its own pixels); a small or odd-shaped one is drawn whole at a moderate size and the uncovered edges blend into its colours.
    /// </summary>
    public static bool BackdropCovers(double imageW, double imageH, double pageW, double pageH, double maxEnlarge = 1.6)
    {
        if (imageW <= 0 || imageH <= 0 || pageW <= 0 || pageH <= 0) return false;
        double a = imageW / imageH, p = pageW / pageH;
        if (a < 1.2) return false; // portrait or square: never blown up across the page
        double scale = Math.Max(pageW / imageW, pageH / imageH);
        double cropped = a > p ? 1 - p / a : 1 - a / p;
        return scale <= maxEnlarge && cropped <= 0.3;
    }
}
