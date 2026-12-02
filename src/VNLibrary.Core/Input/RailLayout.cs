namespace VNLibrary.Core.Input;

/// <summary>
/// v1.29 geometry of the TV Continue rail (layout units): the selected cover sits at <see cref="Left"/> at full size; covers before
/// it continue to the left (the previous one peeks in), covers after it follow on the right, all smaller by <see cref="Small"/>.
/// </summary>
public readonly record struct RailLayout(double Width, double Height, double Small, double Gap, double Left, double Top)
{
    public double SmallPitch => Width * Small + Gap;

    /// <summary>Left edge, scale and opacity of cover <paramref name="i"/> when <paramref name="selected"/> is selected.</summary>
    public (double X, double Scale, double Opacity) Place(int i, int selected)
    {
        if (i == selected) return (Left, 1, 1);
        if (i < selected) return (Left - (selected - i) * SmallPitch, Small, i == selected - 1 ? 0.5 : 0.3);
        int k = i - selected; // 1 = the next cover
        return (Left + Width + Gap + (k - 1) * SmallPitch, Small, k == 1 ? 0.86 : k == 2 ? 0.72 : 0.6);
    }
}
