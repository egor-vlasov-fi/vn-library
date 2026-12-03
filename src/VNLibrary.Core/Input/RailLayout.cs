namespace VNLibrary.Core.Input;

/// <summary>
/// v1.29 geometry of the TV Continue rail (layout units): the selected cover sits at <see cref="Left"/> at full size; covers before
/// it continue to the left (the previous one peeks in), covers after it follow on the right, all smaller by <see cref="Small"/>.
/// v1.32 <see cref="Centered"/>: <see cref="Left"/> is the centre line of the selected cover instead; neighbours sit symmetrically on
/// both sides, smaller (uniform scale about their own centre) and fading with distance. Covers stay upright: only a horizontal
/// position and one uniform scale per cover, never a rotation, skew or perspective.
/// </summary>
public readonly record struct RailLayout(double Width, double Height, double Small, double Gap, double Left, double Top)
{
    public double SmallPitch => Width * Small + Gap;
    /// <summary>v1.32 the selected cover is centred on <see cref="Left"/> (scale origin: each cover's centre).</summary>
    public bool Centered { get; init; }

    /// <summary>Left edge (of the unscaled cover), scale and opacity of cover <paramref name="i"/> when <paramref name="selected"/> is selected.</summary>
    public (double X, double Scale, double Opacity) Place(int i, int selected)
    {
        if (Centered)
        {
            int k = Math.Abs(i - selected);
            if (k == 0) return (Left - Width / 2, 1, 1);
            double ws = Width * Small;
            double centre = Left + Math.Sign(i - selected) * (Width / 2 + Gap + (k - 1) * (ws + Gap) + ws / 2);
            return (centre - Width / 2, Small, k == 1 ? 0.84 : k == 2 ? 0.62 : 0.42);
        }
        if (i == selected) return (Left, 1, 1);
        if (i < selected) return (Left - (selected - i) * SmallPitch, Small, i == selected - 1 ? 0.5 : 0.3);
        int n = i - selected; // 1 = the next cover
        return (Left + Width + Gap + (n - 1) * SmallPitch, Small, n == 1 ? 0.86 : n == 2 ? 0.72 : 0.6);
    }

    /// <summary>
    /// v1.32 the largest poster (2:3-ish, <paramref name="aspect"/> = width / height) that leaves <paramref name="reserve"/> units below
    /// it in <paramref name="available"/> height, kept between <paramref name="min"/> and <paramref name="max"/> tall.
    /// </summary>
    public static (double Width, double Height) Fit(double available, double reserve, double min = 360, double max = 620, double aspect = 0.7)
    {
        double h = Math.Clamp(Math.Floor(available - reserve), min, max);
        return (Math.Round(h * aspect), h);
    }
}
