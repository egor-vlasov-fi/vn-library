namespace VNLibrary.Core.Models;

/// <summary>
/// v1.24: some scanned or exported covers carry a 1–2 px light border on one or more edges (the VNDB cover of Tsui no Sora
/// Remake has a near-white line on its top, right and bottom edges). On a dark rounded poster it reads as a thin light seam.
/// This decides how many outer lines of one edge to leave out when the picture is shown; the file itself is never changed.
/// </summary>
public static class EdgeTrim
{
    /// <summary>
    /// <paramref name="lum"/>: mean luminance (0–255) of the edge's lines from the outside in (index 0 = outermost; at least 5).
    /// Returns 0–2: the number of outer lines that are clearly lighter than the picture just inside them.
    /// </summary>
    public static int Lines(IReadOnlyList<double> lum)
    {
        if (lum.Count < 5) return 0;
        double inside = lum[4];
        int n = 0;
        for (int k = 0; k < 2; k++)
        {
            if (lum[k] >= 90 && lum[k] - inside >= 40) n = k + 1;
            else break;
        }
        return n;
    }
}
