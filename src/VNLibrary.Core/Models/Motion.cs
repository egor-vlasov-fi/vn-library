namespace VNLibrary.Core.Models;

/// <summary>v1.25 TV Mode motion preference (Settings → TV Mode → Motion).</summary>
public enum MotionLevel { Off, Subtle, Full }

/// <summary>
/// v1.25 one small set of transitions for TV Mode. Pure rules so the timings are unit-tested:
/// <list type="bullet">
/// <item>Windows "Animation effects" off (reduced motion) wins over the preference: everything is Off.</item>
/// <item>Subtle (default): short fades and small shifts. Full: a little longer and deeper (page and collection transitions).</item>
/// <item>Off: no animation at all; focus, hints and every action are the same.</item>
/// </list>
/// </summary>
public static class Motion
{
    public const string Default = "Subtle";

    public static MotionLevel Parse(string? value) => value switch
    {
        "Off" => MotionLevel.Off,
        "Full" => MotionLevel.Full,
        _ => MotionLevel.Subtle,
    };

    public static string Name(MotionLevel level) => level.ToString();

    /// <summary>What actually plays: the preference, unless Windows asks for reduced motion.</summary>
    public static MotionLevel Effective(MotionLevel chosen, bool systemAnimations) => systemAnimations ? chosen : MotionLevel.Off;

    /// <summary>
    /// Duration for a transition designed at <paramref name="designMs"/>. v1.27: Subtle is a little shorter than the design
    /// (quick, barely there), Full clearly longer (noticeable), Off is instant.
    /// </summary>
    public static int Duration(MotionLevel level, int designMs) => level switch
    {
        MotionLevel.Off => 0,
        MotionLevel.Full => (int)Math.Round(Math.Max(0, designMs) * FullTime),
        _ => (int)Math.Round(Math.Max(0, designMs) * SubtleTime),
    };

    public const double SubtleTime = 0.8, FullTime = 1.7;

    /// <summary>A position shift (pixels) designed for Subtle (v1.27: Full moves well over twice as far, so it reads from a couch).</summary>
    public static double Offset(MotionLevel level, double subtle) => level switch
    {
        MotionLevel.Off => 0,
        MotionLevel.Full => subtle * 2.6,
        _ => subtle,
    };

    /// <summary>
    /// v1.27 horizontal poster strips (Discover suggestions, Play Next): how long posters glide when the strip steps, shuffles
    /// or follows focus. Full is a slow, visible glide; Subtle a short one; Off jumps.
    /// </summary>
    public static int StripGlide(MotionLevel level) => level switch
    {
        MotionLevel.Off => 0,
        MotionLevel.Full => 460,
        _ => 170,
    };

    /// <summary>v1.27 how far (fraction of a poster pitch) new posters start beyond the strip's edge when a set arrives.</summary>
    public static double StripArrival(MotionLevel level) => level switch
    {
        MotionLevel.Off => 0,
        MotionLevel.Full => 1.0,
        _ => 0.35,
    };

    /// <summary>Starting scale for an entrance ("depth"): 1 = none.</summary>
    public static double EntranceScale(MotionLevel level) => level switch
    {
        MotionLevel.Off => 1,
        MotionLevel.Full => 0.96,
        _ => 0.985,
    };

    /// <summary>
    /// Row-by-row reveal (an opened collection): the delay before row <paramref name="row"/> appears. All posters in a row share
    /// it; only the first rows are staggered (rows further down start together), so a long collection never waits.
    /// </summary>
    public static int RowDelay(MotionLevel level, int row)
    {
        if (level == MotionLevel.Off || row <= 0) return 0;
        int step = level == MotionLevel.Full ? 70 : 45;
        return Math.Min(row, MaxStaggeredRows) * step;
    }

    public const int MaxStaggeredRows = 4;
}
