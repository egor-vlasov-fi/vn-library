namespace VNLibrary.Core.Input;

/// <summary>
/// v1.21 right-stick scrolling: the right stick scrolls long content (Details, the full synopsis, Settings) independently of
/// button focus, while the D-pad and left stick keep moving focus. Pure maths, so the feel is unit-tested.
/// <list type="bullet">
/// <item>A dead zone (<see cref="DeadZone"/>) ignores a resting or drifting stick.</item>
/// <item>Speed grows with the push (a gentle curve, so a light push reads line by line and a full push skims).</item>
/// <item>No inertia: the moment the stick is back inside the dead zone the speed is zero, so scrolling stops at once.</item>
/// </list>
/// </summary>
public static class StickScroll
{
    public const float DeadZone = 0.22f;
    /// <summary>Speed at a full push, in device-independent pixels per second of the content being scrolled.</summary>
    public const double MaxSpeed = 1500;
    /// <summary>Speed just outside the dead zone (so a light push visibly moves).</summary>
    public const double MinSpeed = 90;
    public const double Curve = 1.7;

    /// <summary>
    /// Scroll speed for a stick deflection (SDL convention: Y is positive downward, so pushing down scrolls the content down).
    /// Zero inside the dead zone. Horizontal deflection doesn't scroll, and a mostly sideways push is ignored.
    /// </summary>
    public static double Velocity(float x, float y)
    {
        float ay = Math.Abs(y);
        if (ay < DeadZone || Math.Abs(x) > ay * 1.5f) return 0;
        double t = Math.Clamp((ay - DeadZone) / (1 - DeadZone), 0, 1);
        double v = MinSpeed + (MaxSpeed - MinSpeed) * Math.Pow(t, Curve);
        return y < 0 ? -v : v;
    }

    /// <summary>Distance for one frame (dt clamped, so a stalled frame never jumps a page).</summary>
    public static double Step(double velocity, double dt) => velocity * Math.Clamp(dt, 0, 0.05);
}
