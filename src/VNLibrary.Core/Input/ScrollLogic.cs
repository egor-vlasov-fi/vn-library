namespace VNLibrary.Core.Input;

/// <summary>
/// v1.25 where a scrolling panel should stop so a focused control is shown whole, with room for its focus ring and glow.
/// Pure maths so the rules are unit-tested:
/// <list type="bullet">
/// <item>Already whole (with the room): the panel doesn't move.</item>
/// <item>Below the view: scroll down just enough; above: scroll up just enough.</item>
/// <item>A control taller than the view shows its top (its label) rather than its bottom.</item>
/// <item><c>preferTop</c>: the panel's start is shown if the control still fits that way (keeps the title in view).</item>
/// <item>Never outside 0 … scrollable height.</item>
/// </list>
/// </summary>
public static class ScrollLogic
{
    public static double RevealOffset(double offset, double viewport, double scrollable, double top, double bottom, double pad, bool preferTop = false)
    {
        if (!(viewport > 0) || !double.IsFinite(offset)) return Math.Max(0, offset);
        double max = Math.Max(0, scrollable);
        if (preferTop && bottom + pad <= viewport) return 0;
        double target = offset;
        if (bottom + pad > offset + viewport) target = bottom + pad - viewport; // below (or cut): down just enough
        if (top - pad < target) target = top - pad;                              // above, or too tall: its top wins
        return Math.Clamp(target, 0, max);
    }
}
