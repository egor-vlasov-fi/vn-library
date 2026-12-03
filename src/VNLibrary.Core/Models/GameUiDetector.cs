namespace VNLibrary.Core.Models;

/// <summary>What <see cref="GameUiDetector.Analyze"/> found at the bottom of a screenshot.</summary>
/// <param name="HasUi">An obvious game UI band (a text box edge or a row of menu buttons such as SAVE / LOAD / CONFIG).</param>
/// <param name="UiTop">Where that band starts, as a fraction of the height (1 when there is none).</param>
/// <param name="Score">Detail in the bottom band compared with the rest of the picture (diagnostics).</param>
public readonly record struct GameUiReport(bool HasUi, double UiTop, double Score);

/// <summary>
/// v1.21: a cheap check for game UI along the bottom of a visual novel screenshot. Screenshots used as an automatic backdrop
/// should be clean; one with the game's own menu bar puts SAVE / LOAD / CONFIG right behind the launcher's footer. Two signals,
/// measured on a small greyscale copy:
/// <list type="bullet">
/// <item>a long, sharp horizontal edge in the bottom third (the top of a text box or a button bar), and</item>
/// <item>a bottom strip much busier with small high-contrast detail (button outlines, menu text) than the picture above it.</item>
/// </list>
/// It errs on the side of "clean": only an obvious band counts. Never used on artwork the user chose.
/// </summary>
public static class GameUiDetector
{
    /// <summary>Analyse BGRA pixels (any size; a ~320 px wide copy is plenty).</summary>
    public static GameUiReport Analyze(byte[] bgra, int width, int height)
    {
        if (width < 32 || height < 32 || bgra.Length < width * height * 4) return new(false, 1, 0);
        var lum = Luminance(bgra, width, height);

        // 1) Busy-ness per row: share of strong horizontal steps (outlines and glyph strokes).
        var busy = RowDetail(lum, width, height);
        // A menu bar is a thin strip along the very bottom that is much busier than the picture just above it (which is
        // usually floor, a text box's fill or a character's clothes). Compared with the band right above rather than the whole
        // picture, so busy scenery (a fence, foliage) higher up doesn't hide it.
        int stripTop = (int)(height * 0.93);
        double strip = Avg(busy, stripTop, height);
        double above = Median(busy, (int)(height * 0.78), (int)(height * 0.92));
        double score = strip / Math.Max(0.006, above);

        // 2) A long sharp horizontal edge in the bottom third: most of the row changes brightness against the row above.
        int edgeRow = -1;
        for (int y = (int)(height * 0.62); y < height - 2; y++)
        {
            int n = 0, row = y * width, prev = (y - 1) * width;
            for (int x = 0; x < width; x++) if (Math.Abs(lum[row + x] - lum[prev + x]) > 22) n++;
            if (n > width * 0.62) { edgeRow = y; break; }
        }

        bool bar = score > 3 && strip > 0.045;
        bool edge = edgeRow >= 0;
        double top = bar ? Math.Min(stripTop, edgeRow >= 0 ? edgeRow : stripTop) / (double)height : edge ? edgeRow / (double)height : 1;
        return new(bar || edge, Math.Round(top, 3), Math.Round(score, 2));
    }

    /// <summary>
    /// A framing for an automatic backdrop that has UI at the bottom and no clean alternative: anchor the crop at the top so
    /// the bottom (the UI) is what falls outside the screen when the picture is cropped to fill it.
    /// </summary>
    public static ArtFraming CropAway(GameUiReport r) => new(0.5, r.HasUi ? 0 : 0.5, ArtFit.Fill);

    /// <summary>Per row: the share of strong horizontal brightness steps (outlines, glyph strokes).</summary>
    public static double[] RowDetail(double[] lum, int width, int height)
    {
        var busy = new double[height];
        for (int y = 0; y < height; y++)
        {
            int n = 0, row = y * width;
            for (int x = 1; x < width; x++) if (Math.Abs(lum[row + x] - lum[row + x - 1]) > 38) n++;
            busy[y] = n / (double)(width - 1);
        }
        return busy;
    }

    public static double[] Luminance(byte[] bgra, int width, int height)
    {
        var lum = new double[width * height];
        for (int i = 0, p = 0; i < lum.Length; i++, p += 4) lum[i] = 0.114 * bgra[p] + 0.587 * bgra[p + 1] + 0.299 * bgra[p + 2];
        return lum;
    }

    private static double Median(double[] a, int from, int to)
    {
        from = Math.Clamp(from, 0, a.Length); to = Math.Clamp(to, from, a.Length);
        if (to <= from) return 0;
        var part = a[from..to].Order().ToArray();
        return part[part.Length / 2];
    }

    private static double Avg(double[] a, int from, int to)
    {
        from = Math.Clamp(from, 0, a.Length); to = Math.Clamp(to, from, a.Length);
        if (to <= from) return 0;
        double s = 0;
        for (int i = from; i < to; i++) s += a[i];
        return s / (to - from);
    }
}
