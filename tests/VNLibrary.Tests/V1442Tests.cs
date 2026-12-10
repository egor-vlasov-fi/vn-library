using VNLibrary.Core.Models;
using VNLibrary.Core.Storage;

namespace VNLibrary.Tests;

/// <summary>v1.44.2: My Profile's picture framing (background and avatar).</summary>
public class V1442Tests
{
    [Fact]
    public void Default_framing_is_how_pictures_always_looked()
    {
        Assert.True(ProfileFraming.Parse(null).IsDefault);
        Assert.True(ProfileFraming.Parse("").IsDefault);
        Assert.True(ProfileFraming.Parse("garbage").IsDefault);
        // Fill at 1× centred = the old UniformToFill, centred
        var r = ProfileFraming.Place(ArtFraming.Default, 1600, 900, 1920, 1080);
        Assert.Equal(1920, r.Width, 3); Assert.Equal(0, r.X, 3); Assert.Equal(0, r.Y, 3);
    }

    [Theory]
    [InlineData("fill;1.4;0.62;0.4")]
    [InlineData("fit;1;0.5;0.5")]
    [InlineData("fill;3;0;1")]
    public void Framing_round_trips(string s) => Assert.Equal(s, ProfileFraming.Serialize(ProfileFraming.Parse(s)));

    [Fact]
    public void Parse_clamps_hand_edited_values_and_ignores_culture()
    {
        var f = ProfileFraming.Parse("fill;99;-3;7");
        Assert.Equal(ArtFraming.MaxZoom, f.Zoom); Assert.Equal(0, f.FocusX); Assert.Equal(1, f.FocusY);
        var prev = Thread.CurrentThread.CurrentCulture;
        try { Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("ru-RU"); Assert.Equal("fill;1.5;0.25;0.5", ProfileFraming.Serialize(new ArtFraming(0.25, 0.5, ArtFit.Fill, 1.5))); }
        finally { Thread.CurrentThread.CurrentCulture = prev; }
    }

    [Fact]
    public void Fill_always_covers_the_frame_while_moving_and_zooming()
    {
        var f = ArtFraming.Default;
        for (int i = 0; i < 40; i++)
        {
            f = ProfileFraming.Pan(f, 1280, 720, 1920, 1080, 0.07, -0.05);
            if (i % 5 == 0) f = ProfileFraming.Zoom(f, ProfileFraming.ZoomStep, 1280, 720, 1920, 1080);
            var r = ProfileFraming.Place(f, 1280, 720, 1920, 1080);
            Assert.True(r.X <= 1e-6 && r.Y <= 1e-6 && r.X + r.Width >= 1920 - 1e-6 && r.Y + r.Height >= 1080 - 1e-6, $"uncovered at step {i}: {r}");
            Assert.Equal(r.Width / 1280, r.Height / 720, 6); // never stretched
        }
        Assert.Equal(Math.Min(ArtFraming.MaxZoom, Math.Pow(ProfileFraming.ZoomStep, 8)), f.Zoom, 6); // 8 steps, capped at the maximum
    }

    [Fact]
    public void A_push_the_other_way_acts_at_once_after_hitting_an_edge()
    {
        var f = ProfileFraming.Zoom(ArtFraming.Default, 2, 1280, 720, 1920, 1080);
        for (int i = 0; i < 50; i++) f = ProfileFraming.Pan(f, 1280, 720, 1920, 1080, 0.2, 0); // far past the right edge
        double atEdge = f.FocusX;
        var back = ProfileFraming.Pan(f, 1280, 720, 1920, 1080, -0.05, 0);
        Assert.True(back.FocusX < atEdge - 0.01);
    }

    [Fact]
    public void Moving_right_shows_more_of_the_right_side()
    {
        var f = ProfileFraming.Zoom(ArtFraming.Default, 2, 1280, 720, 1920, 1080);
        var v0 = ProfileFraming.Visible(f, 1280, 720, 1920, 1080);
        var v1 = ProfileFraming.Visible(ProfileFraming.Pan(f, 1280, 720, 1920, 1080, 0.1, 0), 1280, 720, 1920, 1080);
        Assert.True(v1.X > v0.X);
        Assert.Equal(0.5, v0.Width, 3); // 2× shows half the picture
    }

    [Fact]
    public void Fit_shows_the_whole_picture_and_cannot_move()
    {
        var fit = ProfileFraming.ToggleFit(ArtFraming.Default, 600, 900, 1920, 1080);
        Assert.Equal(ArtFit.Fit, fit.Fit);
        var r = ProfileFraming.Place(fit, 600, 900, 1920, 1080);
        Assert.Equal(1080, r.Height, 3); Assert.Equal((1920 - r.Width) / 2, r.X, 3);
        Assert.Equal(fit, ProfileFraming.Pan(fit, 600, 900, 1920, 1080, 0.3, 0.3));
        Assert.Equal(new FrameRect(0, 0, 1, 1), ProfileFraming.Visible(fit, 600, 900, 1920, 1080));
        // RB in Fit goes to Fill (zooming a whole picture means covering first)
        Assert.Equal(ArtFit.Fill, ProfileFraming.Zoom(fit, ProfileFraming.ZoomStep, 600, 900, 1920, 1080).Fit);
    }

    [Fact]
    public void Avatar_fit_keeps_the_whole_rectangle_inside_the_circle()
    {
        var fit = new ArtFraming(Fit: ArtFit.Fit);
        var r = ProfileFraming.PlaceInCircle(fit, 1280, 720, 230);
        double cx = 115, cy = 115;
        foreach (var (x, y) in new[] { (r.X, r.Y), (r.X + r.Width, r.Y), (r.X, r.Y + r.Height), (r.X + r.Width, r.Y + r.Height) })
            Assert.True(Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)) <= 115 + 1e-6);
        Assert.Equal(1280.0 / 720, r.Width / r.Height, 6);
        // Fill covers the circle's square
        var fill = ProfileFraming.PlaceInCircle(ArtFraming.Default, 1280, 720, 230);
        Assert.Equal(230, fill.Height, 3);
    }

    [Fact]
    public void Crop_takes_the_visible_part_of_a_thumbnail()
    {
        // 4×2 thumbnail: left half black, right half white
        var px = new byte[4 * 2 * 4];
        for (int y = 0; y < 2; y++) for (int x = 2; x < 4; x++) { int i = (y * 4 + x) * 4; px[i] = px[i + 1] = px[i + 2] = 255; px[i + 3] = 255; }
        var (right, w, h) = ProfileFraming.Crop(px, 4, 2, new FrameRect(0.5, 0, 0.5, 1));
        Assert.Equal(2, w); Assert.Equal(2, h);
        Assert.All(right.Where((_, i) => i % 4 != 3), b => Assert.Equal(255, b));
        var soft = ProfileFraming.SoftFill(px, 4, 2);
        Assert.True(soft.R is > 40 and < 70); // average grey (127), darkened
    }

    [Fact]
    public void New_settings_stay_out_of_the_stable_build()
    {
        foreach (var k in new[] { "profileBackgroundFraming", "profileAvatarSource", "profileAvatarFraming" })
            Assert.Contains(k, PreviewSidecar.SettingsFields);
    }
}
