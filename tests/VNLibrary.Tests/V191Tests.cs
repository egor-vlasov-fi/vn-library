using VNLibrary.Core;
using VNLibrary.Core.Models;

namespace VNLibrary.Tests;

/// <summary>v1.9.1: resize regression ("2.27E-13 cannot be greater than 0") and the error-dialog flood.</summary>
public class V191Tests
{
    private static readonly ArtFraming Fit = new(Fit: ArtFit.Fit);

    /// <summary>Frame sizes the banner really gets: width at 100/125/150/175 % scaling, height from LibraryLayout.</summary>
    private static IEnumerable<(double W, double H)> BannerFrames()
    {
        foreach (var dpi in new[] { 1.0, 1.25, 1.5, 1.75 })
            for (int px = 900; px <= 3840; px++)
            {
                double w = px / dpi;
                yield return (w, LibraryLayout.BannerHeight(w, 2000));
                yield return (w, w / LibraryLayout.BannerAspect); // unrounded: the exact-fit case
            }
    }

    [Fact]
    public void The_resize_sweep_hits_the_roundoff_boundary_that_crashed_v190()
    {
        // The v1.9.0 crash: frameH / 620 * 1920 came out an ulp short of frameW and Math.Clamp(x, frameW - w, 0) threw.
        int hazards = BannerFrames().Count(f => f.W - 1920 * (f.H / 620) is > 0 and < 1e-9);
        Assert.True(hazards > 0, "the sweep must include ulp-short widths");
    }

    [Fact]
    public void Banner_layout_never_throws_and_always_covers_the_frame_while_resizing()
    {
        foreach (var (w, h) in BannerFrames())
            foreach (var framing in new[] { Fit, ArtFraming.Default, new ArtFraming(0.2, 0.8), new ArtFraming(1, 0, ArtFit.Fit) })
                foreach (var target in new[] { 0.5, 0.6, 0.7 })
                {
                    var (r, pillar) = ArtFramingMath.BannerLayout(1920, 620, w, h, framing, 0.63, target);
                    if (pillar) continue;
                    Assert.True(r.X <= 1e-9 && r.X + r.Width >= w - 1e-6, $"{w}x{h} {framing}: x {r.X} w {r.Width}");
                    Assert.True(r.Height >= h - 1e-6 || Math.Abs(r.Y - (h - r.Height) / 2) < 1e-9, $"{w}x{h}: y {r.Y} h {r.Height}");
                }
    }

    [Fact]
    public void The_logged_crash_size_now_lays_out()
    {
        // From the log: window 1719 wide → banner 555 tall; the layer's width made 1920 * 555 / 620 an ulp short.
        double h = 555, w = 1920 * (h / 620) + 2.2737367544323206E-13;
        var (r, pillar) = ArtFramingMath.BannerLayout(1920, 620, w, h, Fit, null, 0.5);
        Assert.False(pillar);
        Assert.Equal(0, r.X, 9);
        Assert.True(r.Width >= w);
    }

    [Fact]
    public void A_sub_pixel_short_fit_scales_to_cover_instead_of_leaving_a_sliver()
    {
        // Rounded banner height leaves the Fit image up to half a pixel narrower than the frame.
        var (r, pillar) = ArtFramingMath.BannerLayout(1920, 620, 1713, 553, Fit, null, 0.6);
        Assert.False(pillar);
        Assert.Equal(0, r.X, 9);
        Assert.Equal(1713, r.Width, 6);
    }

    [Fact]
    public void Fill_and_focus_layouts_are_safe_at_exact_fits()
    {
        foreach (var (w, h) in BannerFrames().Take(4000))
        {
            var a = ArtFramingMath.Layout(1920, 620, w, h, new ArtFraming(0.9, 0.1));
            Assert.True(a.X <= 1e-9 && a.X + a.Width >= w - 1e-6);
            var b = ArtFramingMath.LayoutAt(1920, 620, w, h, new ArtFraming(0.9, 0.1), w * 0.6);
            Assert.True(b.X <= 1e-9 && b.X + b.Width >= w - 1e-6);
        }
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(-1)]
    [InlineData(0)]
    public void Genuinely_invalid_sizes_give_an_empty_layout(double bad)
    {
        Assert.Equal(new FrameRect(0, 0, 0, 0), ArtFramingMath.BannerLayout(1920, 620, bad, 500, Fit).Rect);
        Assert.Equal(new FrameRect(0, 0, 0, 0), ArtFramingMath.BannerLayout(1920, 620, 1500, bad, Fit).Rect);
        Assert.Equal(new FrameRect(0, 0, 0, 0), ArtFramingMath.Layout(bad, 620, 1500, 500, null));
        Assert.Equal(new FrameRect(0, 0, 0, 0), ArtFramingMath.LayoutAt(1920, 620, 1500, 500, null, bad is 0 or -1 ? double.NaN : bad));
        // NaN target fraction falls back to the centre instead of poisoning the rectangle.
        var (r, _) = ArtFramingMath.BannerLayout(1920, 620, 1500, 400, null, null, double.NaN);
        Assert.True(double.IsFinite(r.X));
    }

    [Fact]
    public void Cover_offset_normalises_roundoff_and_centres_a_real_gap()
    {
        Assert.Equal(0, ArtFramingMath.CoverOffset(5, 1718.71, 1718.71 - 2.27e-13));
        Assert.Equal(-3, ArtFramingMath.CoverOffset(-3, 100, 110));
        Assert.Equal(-10, ArtFramingMath.CoverOffset(-50, 100, 110));
        Assert.Equal(5, ArtFramingMath.CoverOffset(-50, 100, 90)); // smaller image: centred, no exception
        Assert.Equal(-5, ArtFramingMath.CoverOffset(double.NaN, 100, 110));
    }

    [Fact]
    public void Error_gate_shows_one_dialog_for_a_burst_of_identical_errors()
    {
        var g = new UiErrorGate();
        var t = new DateTime(2026, 11, 30, 13, 24, 19);
        Assert.True(g.ShouldShow("k", "m", t));
        // Re-entrant: the MessageBox pumps WM_SIZE and layout throws again while it is open.
        for (int i = 0; i < 33; i++) Assert.False(g.ShouldShow("k", "m", t.AddMilliseconds(i * 30)));
        Assert.Equal(33, g.Suppressed);
        g.DialogClosed(t.AddSeconds(2));
        Assert.False(g.ShouldShow("k", "m", t.AddSeconds(5)));                       // same error, quiet period
        Assert.True(g.ShouldShow("k", "m", t + UiErrorGate.QuietPeriod + TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void Error_gate_defers_the_dialog_until_the_resize_drag_ends()
    {
        var g = new UiErrorGate();
        var t = DateTime.UtcNow;
        g.EnterSizeMove();
        for (int i = 0; i < 20; i++) Assert.False(g.ShouldShow("k", "first", t));
        Assert.False(g.ShouldShow("k2", "second", t));
        Assert.Equal("first", g.ExitSizeMove(t.AddSeconds(1)));
        Assert.True(g.DialogOpen);
        g.DialogClosed(t.AddSeconds(2));
        // A clean drag afterwards shows nothing.
        g.EnterSizeMove();
        Assert.Null(g.ExitSizeMove(t.AddSeconds(3)));
        // A different error is still reported normally.
        Assert.True(g.ShouldShow("other", "x", t.AddSeconds(4)));
    }
}
