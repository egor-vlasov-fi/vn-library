namespace VNLibrary.Core.Models;

/// <summary>v1.20 TV pointer: when a mouse message means the user really moved the mouse (not a layout change or a nudge).</summary>
public static class PointerPolicy
{
    /// <summary>Pixels the pointer must travel from where it was parked to count as deliberate movement.</summary>
    public const int RealMoveDistance = 6;

    public static bool IsRealMove(int fromX, int fromY, int toX, int toY) =>
        Math.Abs(toX - fromX) + Math.Abs(toY - fromY) > RealMoveDistance;
}

/// <summary>
/// v1.20 About preview: how many lines of the synopsis to show in the room the layout actually has (Desktop details column
/// and the TV Details panel), so the text no longer stops after a fixed few lines above empty space.
/// </summary>
public static class AboutFit
{
    /// <param name="room">Height available for the text (DIPs, at the current text size).</param>
    /// <param name="lineHeight">The text's line height (already scaled by Text size).</param>
    /// <param name="totalLines">Lines the whole synopsis needs at this width.</param>
    /// <param name="minLines">Never fewer than this (a short window still shows a real excerpt).</param>
    /// <returns>Lines to show, and whether text is still hidden (Read more is then shown).</returns>
    public static (int Lines, bool Hidden) Lines(double room, double lineHeight, int totalLines, int minLines = 3, int maxLines = 40)
    {
        if (totalLines <= 0 || lineHeight <= 0) return (0, false);
        int fit = double.IsFinite(room) ? (int)Math.Floor((room + 0.5) / lineHeight) : maxLines;
        fit = Math.Clamp(fit, minLines, maxLines);
        // Hiding a single last line behind Read more is worse than showing it: then show everything.
        if (totalLines <= fit + 1 && totalLines <= maxLines) return (totalLines, false);
        return (fit, true);
    }
}

/// <summary>v1.20 TV Details screenshots: which source tab opens first (the Desktop gallery uses the same rule).</summary>
/// <summary>v1.54 Art: the title's My Artwork, the third gallery tab beside the official screenshots and your own.</summary>
public enum ShotSource { Vndb, Mine, Art }

public static class ShotSourcePick
{
    /// <summary>VNDB first when it has screenshots; your own when only those exist (or you chose them for this game).</summary>
    public static ShotSource Default(int vndbCount, int mineCount, ShotSource? userChoice, int artCount = 0)
    {
        if (userChoice == ShotSource.Art) { if (artCount > 0) return ShotSource.Art; userChoice = null; } // v1.54 My Artwork while it has pictures
        if (userChoice is { } c && (c == ShotSource.Vndb ? vndbCount : mineCount) > 0) return c;
        if (vndbCount == 0 && mineCount > 0) return ShotSource.Mine;
        if (mineCount == 0 && vndbCount > 0) return ShotSource.Vndb;
        return userChoice ?? ShotSource.Vndb; // both empty: the chosen tab explains it
    }
}
