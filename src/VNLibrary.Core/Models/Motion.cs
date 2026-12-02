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

    /// <summary>Duration for a transition designed at <paramref name="subtleMs"/> for Subtle.</summary>
    public static int Duration(MotionLevel level, int subtleMs) => level switch
    {
        MotionLevel.Off => 0,
        MotionLevel.Full => (int)Math.Round(subtleMs * 1.35),
        _ => Math.Max(0, subtleMs),
    };

    /// <summary>A position shift (pixels) designed for Subtle.</summary>
    public static double Offset(MotionLevel level, double subtle) => level switch
    {
        MotionLevel.Off => 0,
        MotionLevel.Full => subtle * 1.8,
        _ => subtle,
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
