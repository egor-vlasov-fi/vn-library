namespace VNLibrary.Core.Games;

/// <summary>v1.48 how a picture goes into a poster tile.</summary>
public enum PosterFit
{
    /// <summary>A portrait cover close to the tile's shape: it fills the tile edge to edge (a sliver may be cropped, never stretched).</summary>
    Fill,
    /// <summary>Wide (or otherwise far from the tile's shape) art: all of it shows, its own edge colours extend into the free space.</summary>
    Contain,
    /// <summary>v1.52 a portrait cover whose sides would be cropped (a 3:4 catalog cover in a 2:3 tile): drawn whole across the tile's
    /// width, proportions kept, with short bands of its own edge colours above and below (GTA VI's outer faces stay in view).</summary>
    Fit,
}

/// <summary>v1.48 picture rules for Game Shelf: poster tiles and the Details backdrop.</summary>
public static class GameArtRules
{
    /// <summary>v1.52 the most of a catalog cover a tile may crop: a sliver (a 600×900 capsule, 0.7:1 box art). A 3:4 cover would lose 11%.</summary>
    public const double CatalogSliver = 0.04;
    /// <summary>The crop a picture the user chose may take (v1.48 rule, kept for custom posters).</summary>
    public const double CustomCrop = 0.16;

    /// <summary>
    /// Fill when the picture is portrait and cropping to the tile loses at most <paramref name="maxCrop"/> of either side. v1.52: a catalog
    /// cover (default <see cref="CatalogSliver"/>) that would lose more is Fit, drawn whole: GTA V's 1185×1580 cover in a 2:3 tile lost
    /// its "V" emblem and both outer faces. A picture the user chose passes <see cref="CustomCrop"/> (Cyberpunk 2077's 810×1080 fills).
    /// Wide art is Contain (Cyberpunk Arena's 16:9 art keeps all of itself).
    /// </summary>
    public static PosterFit Poster(double imageW, double imageH, double tileW, double tileH, double maxCrop = CatalogSliver)
    {
        if (imageW <= 0 || imageH <= 0 || tileW <= 0 || tileH <= 0) return PosterFit.Contain;
        double a = imageW / imageH, t = tileW / tileH;
        if (a >= 1) return PosterFit.Contain;
        double lost = CropLoss(imageW, imageH, tileW, tileH);
        if (lost <= maxCrop) return PosterFit.Fill;
        if (maxCrop < CustomCrop && a > t && lost <= 0.25) return PosterFit.Fit; // v1.52 a squarer portrait catalog cover: whole
        return lost <= CustomCrop ? PosterFit.Fill : PosterFit.Contain;
    }

    /// <summary>v1.52 the share of width (or height) cropped away when the picture fills the tile.</summary>
    public static double CropLoss(double imageW, double imageH, double tileW, double tileH)
    {
        if (imageW <= 0 || imageH <= 0 || tileW <= 0 || tileH <= 0) return 1;
        double a = imageW / imageH, t = tileW / tileH;
        return a > t ? 1 - t / a : 1 - a / t;
    }

    /// <summary>v1.52 a catalog cover worth replacing with the game's portrait variant (a Steam 600×900 capsule) before fitting it whole.</summary>
    public static bool WantsPortraitVariant(double imageW, double imageH, double tileW, double tileH) =>
        Poster(imageW, imageH, tileW, tileH) == PosterFit.Fit;

    /// <summary>v1.52 a downloaded portrait variant is used only when it really is about the tile's shape (Steam answers some apps with
    /// a placeholder or a header-shaped picture).</summary>
    public static bool IsPortraitVariant(double imageW, double imageH, double tileW, double tileH) =>
        imageW > 0 && imageH >= 600 && imageW < imageH && CropLoss(imageW, imageH, tileW, tileH) <= CatalogSliver;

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
