namespace VNLibrary.Core.Models;

/// <summary>Column layout of the poster grid.</summary>
public static class PosterGrid
{
    /// <summary>Columns and item width for a given row width.</summary>
    public static (int Columns, double ItemWidth) Compute(double width, double target, double spacing)
    {
        target = Math.Max(40, target);
        if (double.IsInfinity(width) || width <= 0) return (1, target);
        // Nearest column count to the target width; flex is at most about ±12% once there are four or more columns.
        int cols = Math.Max(1, (int)Math.Round((width + spacing) / (target + spacing)));
        double w = (width - spacing * (cols - 1)) / cols;
        // Never shrink far below the chosen size (narrow windows): drop a column instead.
        while (cols > 1 && w < target * 0.85) { cols--; w = (width - spacing * (cols - 1)) / cols; }
        // A single column in a narrow window shouldn't balloon either.
        if (cols == 1) w = Math.Min(w, target * 1.15);
        return (cols, Math.Max(1, w));
    }
}
