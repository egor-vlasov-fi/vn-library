using VNLibrary.Core.Models;

namespace VNLibrary.Tests;

public class V18Tests
{
    private static byte[] Solid(int w, int h, byte r, byte g, byte b)
    {
        var px = new byte[w * h * 4];
        for (int i = 0; i < w * h; i++) { px[i * 4] = b; px[i * 4 + 1] = g; px[i * 4 + 2] = r; px[i * 4 + 3] = 255; }
        return px;
    }

    /// <summary>Euclidean RGB distance: how different two colours look on screen (roughly).</summary>
    private static double Distance(Argb a, Argb b) => Math.Sqrt(Math.Pow(a.R - b.R, 2) + Math.Pow(a.G - b.G, 2) + Math.Pow(a.B - b.B, 2));

    [Fact]
    public void Bright_art_lifts_surfaces_and_dark_art_keeps_them_deep()
    {
        var pastel = ThemeColors.Extract(Solid(32, 32, 245, 190, 200), 32, 32); // CLANNAD-like light pink
        var crimson = ThemeColors.Extract(Solid(32, 32, 120, 20, 30), 32, 32);  // Tsui-like dark red
        Assert.True(pastel.SurfaceLift > crimson.SurfaceLift + 0.3, $"{pastel.SurfaceLift} vs {crimson.SurfaceLift}");
        Assert.InRange(pastel.SurfaceLift, ThemeColors.MinSurfaceLift, ThemeColors.MaxSurfaceLift);
        Assert.InRange(crimson.SurfaceLift, ThemeColors.MinSurfaceLift, ThemeColors.MaxSurfaceLift);
    }

    [Fact]
    public void Same_hue_art_still_gives_visibly_different_surfaces()
    {
        var pastel = ThemeColors.Extract(Solid(32, 32, 245, 190, 200), 32, 32);
        var crimson = ThemeColors.Extract(Solid(32, 32, 120, 20, 30), 32, 32);
        var panel = Argb.Parse("#221A1D");
        Assert.True(Distance(ThemeColors.Map(panel, pastel), ThemeColors.Map(panel, crimson)) >= 6);
    }

    [Fact]
    public void Dark_surfaces_carry_the_artwork_hue()
    {
        var blue = ThemeColors.Extract(Solid(32, 32, 40, 90, 200), 32, 32);
        var bg = ThemeColors.Map(Argb.Parse("#150F11"), blue);
        Assert.True(bg.B > bg.R + 8, $"surface {bg} should read as blue");
        // Warm stays exactly as designed.
        Assert.Equal(Argb.Parse("#150F11"), ThemeColors.Map(Argb.Parse("#150F11"), ThemePalette.Warm));
    }

    [Theory]
    [InlineData(245, 190, 200)]
    [InlineData(120, 20, 30)]
    [InlineData(40, 90, 200)]
    public void Lifted_surfaces_keep_text_readable(byte r, byte g, byte b)
    {
        var p = ThemeColors.Extract(Solid(32, 32, r, g, b), 32, 32);
        foreach (var bg in new[] { "#150F11", "#1C1417", "#221A1D", "#261C1F" })
        {
            var mappedBg = ThemeColors.Map(Argb.Parse(bg), p);
            Assert.True(ThemeColors.Contrast(ThemeColors.Map(Argb.Parse("#F4ECE7"), p), mappedBg) >= 7);
            Assert.True(ThemeColors.Contrast(ThemeColors.Map(Argb.Parse("#AC9C96"), p), mappedBg) >= 4.5);
        }
    }
}
