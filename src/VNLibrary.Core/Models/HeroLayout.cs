namespace VNLibrary.Core.Models;

/// <summary>
/// v1.35 how the TV Discover preview shows a screenshot (physical pixels). A picture that would have to be enlarged more than
/// <see cref="MaxEnlargement"/>× to fill the screen (Virtue's Last Reward: 960×544 on a 3840×2160 screen is 4×) is shown at most
/// that much larger, its aspect ratio kept, instead of filling the screen; anything sharper fills the screen as before.
/// </summary>
public static class HeroLayout
{
    public const double MaxEnlargement = 2.5;

    /// <summary>The enlargement filling the screen needs (cover-fit).</summary>
    public static double FillScale(int pw, int ph, double screenW, double screenH) =>
        pw <= 0 || ph <= 0 ? 0 : Math.Max(screenW / pw, screenH / ph);

    /// <summary>Filling the screen would enlarge it more than <see cref="MaxEnlargement"/>×.</summary>
    public static bool Limited(int pw, int ph, double screenW, double screenH) =>
        pw > 0 && ph > 0 && FillScale(pw, ph, screenW, screenH) > MaxEnlargement;

    /// <summary>The limited size: at most <see cref="MaxEnlargement"/>× and never larger than the screen, aspect ratio kept.</summary>
    public static (double Width, double Height) LimitedSize(int pw, int ph, double screenW, double screenH)
    {
        if (pw <= 0 || ph <= 0) return (0, 0);
        double s = Math.Min(MaxEnlargement, Math.Min(screenW / pw, screenH / ph));
        return (Math.Round(pw * s), Math.Round(ph * s));
    }
}
