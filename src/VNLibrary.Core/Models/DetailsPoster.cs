namespace VNLibrary.Core.Models;

/// <summary>
/// v1.49 the VN cover beside the title in TV Details, a little larger than before (2:3, the cover's own picture). Library / Continue
/// Details: 104×156 → 144×216 when the layout has room (Compact / Normal: 1000+ layout pixels tall), 128×192 at a large UI size; the
/// text column widens by the extra width, so the title keeps the room it had. Want to read's Single title poster: 150×225 → 162×243,
/// 124×186 → 136×204.
/// </summary>
public static class DetailsPoster
{
    public const double OldLibraryWidth = 104;

    public static bool Roomy(double layoutHeight) => layoutHeight >= 1000;

    public static (double Width, double Height) Library(double layoutHeight) => Roomy(layoutHeight) ? (144, 216) : (128, 192);

    public static (double Width, double Height) Want(double layoutHeight) => Roomy(layoutHeight) ? (162, 243) : (136, 204);

    /// <summary>How much wider the Library Details text column gets, so the title's width stays what it was with the old poster.</summary>
    public static double LibraryExtraWidth(double layoutHeight) => Library(layoutHeight).Width - OldLibraryWidth;
}
