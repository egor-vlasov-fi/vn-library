using System.Text.Json;
using VNLibrary.Core.Models;
using VNLibrary.Core.Storage;

namespace VNLibrary.Tests;

/// <summary>v1.2: banner/background framing, poster grid, transparency settings.</summary>
public class FramingTests
{
    // SubaHibi's Steam library hero is 1920x620; the detail banner frame is 440x214.
    private const double HeroW = 1920, HeroH = 620, FrameW = 440, FrameH = 214;

    [Fact]
    public void Default_fill_is_centred_not_cropped_from_the_left()
    {
        var r = ArtFramingMath.Layout(HeroW, HeroH, FrameW, FrameH, null);
        Assert.Equal(FrameH, r.Height, 6);
        Assert.True(r.Width > FrameW);
        // Equal overflow on both sides (the v1.1 bug kept the left edge and cut the right).
        Assert.Equal(-(r.Width - FrameW) / 2, r.X, 6);
        Assert.Equal(0, r.Y, 6);
    }

    [Fact]
    public void Fit_shows_the_entire_very_wide_banner()
    {
        var r = ArtFramingMath.Layout(HeroW, HeroH, FrameW, FrameH, new ArtFraming(Fit: ArtFit.Fit));
        Assert.Equal(FrameW, r.Width, 6);
        Assert.Equal(FrameW * HeroH / HeroW, r.Height, 6); // aspect ratio kept
        Assert.Equal(0, r.X, 6);
        Assert.Equal((FrameH - r.Height) / 2, r.Y, 6);     // centred vertically
        Assert.False(ArtFramingMath.CanPan(HeroW, HeroH, FrameW, FrameH, new ArtFraming(Fit: ArtFit.Fit)));
    }

    [Fact]
    public void Focus_is_clamped_so_the_frame_is_never_partly_empty()
    {
        var left = ArtFramingMath.Layout(HeroW, HeroH, FrameW, FrameH, new ArtFraming(FocusX: 0));
        var right = ArtFramingMath.Layout(HeroW, HeroH, FrameW, FrameH, new ArtFraming(FocusX: 1));
        Assert.Equal(0, left.X, 6);
        Assert.Equal(FrameW - right.Width, right.X, 6);
    }

    [Fact]
    public void Dragging_pans_and_stops_at_the_image_edge()
    {
        var f = ArtFraming.Default;
        // Drag the picture 40px to the left: the view moves right, so the focus moves right.
        var moved = ArtFramingMath.Pan(f, HeroW, HeroH, FrameW, FrameH, -40, 0);
        Assert.True(moved.FocusX > 0.5);
        Assert.Equal(0.5, moved.FocusY, 6); // no vertical overflow in this frame
        // Dragging much further only reaches the edge, with no hidden overshoot to "undo" later.
        var far = ArtFramingMath.Pan(f, HeroW, HeroH, FrameW, FrameH, -5000, 0);
        var (_, max) = ArtFramingMath.FocusRange(FrameW, FrameH * HeroW / HeroH);
        Assert.Equal(max, far.FocusX, 6);
        var back = ArtFramingMath.Pan(far, HeroW, HeroH, FrameW, FrameH, 40, 0);
        Assert.True(back.FocusX < far.FocusX);
    }

    [Fact]
    public void Framing_keeps_the_same_point_centred_at_different_window_sizes()
    {
        // A 1920x1080 background reframed to the left third, shown in a 16:9 and a much wider window.
        var f = new ArtFraming(FocusX: 0.4);
        foreach (var (w, h) in new[] { (1280.0, 900.0), (1600.0, 900.0), (960.0, 1000.0) })
        {
            var r = ArtFramingMath.Layout(1920, 1080, w, h, f);
            if (r.Width <= w + 0.001) continue; // no horizontal crop at this size
            double centreOfImage = (w / 2 - r.X) / r.Width;
            Assert.Equal(0.4, centreOfImage, 6);
        }
    }

    [Fact]
    public void Normalize_repairs_bad_values()
    {
        var f = new ArtFraming(double.NaN, 7, (ArtFit)42).Normalize();
        Assert.Equal(0.5, f.FocusX);
        Assert.Equal(1, f.FocusY);
        Assert.Equal(ArtFit.Fill, f.Fit);
        var r = ArtFramingMath.Layout(HeroW, HeroH, FrameW, FrameH, new ArtFraming(double.PositiveInfinity, double.NaN));
        Assert.True(double.IsFinite(r.X) && double.IsFinite(r.Y));
    }

    [Fact]
    public void Framing_is_saved_per_edition_and_old_libraries_still_load()
    {
        using var t = new TempDir();
        var store = new LibraryStore(new AppPaths(t.Path));
        var a = new LibraryEntry { Title = "SubaHibi", Edition = "Steam", BannerFraming = new ArtFraming(0.66, 0.5, ArtFit.Fill), BackgroundFraming = new ArtFraming(0.3, 0.7) };
        var b = new LibraryEntry { Title = "SubaHibi", Edition = "Standalone", BannerFraming = new ArtFraming(Fit: ArtFit.Fit) };
        var c = new LibraryEntry { Title = "CLANNAD" };
        store.Save([a, b, c]);

        var json = File.ReadAllText(store.Paths.LibraryFile);
        Assert.DoesNotContain("isCentered", json, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("\"fit\": \"Fit\"", json);

        var loaded = store.Load();
        Assert.Equal(new ArtFraming(0.66, 0.5, ArtFit.Fill), loaded.Single(e => e.Id == a.Id).BannerFraming);
        Assert.Equal(new ArtFraming(0.3, 0.7), loaded.Single(e => e.Id == a.Id).BackgroundFraming);
        Assert.Equal(ArtFit.Fit, loaded.Single(e => e.Id == b.Id).BannerFraming!.Fit);
        Assert.Null(loaded.Single(e => e.Id == c.Id).BannerFraming);

        // A v1.1 entry (no framing fields) loads with default framing.
        const string v11 = """{ "version": 1, "entries": [ { "id": "8c43853a-29ab-46aa-9cec-561d21908e0f", "title": "Wonderful Everyday", "source": "Steam", "bannerFile": "art\\x\\banner.jpg" } ] }""";
        var doc = JsonSerializer.Deserialize<LibraryDocument>(v11, JsonFile.Options)!;
        Assert.Null(doc.Entries[0].BannerFraming);
        Assert.Null(doc.Entries[0].BackgroundFraming);
    }

    [Fact]
    public void Clone_does_not_share_framing_edits()
    {
        var e = new LibraryEntry { BannerFraming = new ArtFraming(0.2) };
        var c = e.Clone();
        c.BannerFraming = c.BannerFraming! with { Fit = ArtFit.Fit };
        Assert.Equal(ArtFit.Fill, e.BannerFraming!.Fit);
    }

    [Theory]
    [InlineData(null, false, 0)]
    [InlineData(null, true, 18)]   // 1.1 acrylic users keep their faint look until they move the slider
    [InlineData(0, true, 0)]
    [InlineData(45, false, 45)]
    [InlineData(500, false, 80)]
    [InlineData(-5, false, 0)]
    public void Transparency_setting_migrates_and_clamps(int? stored, bool acrylic, int expected)
    {
        var s = new AppSettings { WindowTransparency = stored, AcrylicEnabled = acrylic };
        Assert.Equal(expected, s.EffectiveTransparency);
    }

    [Fact]
    public void Settings_from_1_1_load_with_defaults_and_new_values_round_trip()
    {
        using var t = new TempDir();
        var paths = new AppPaths(t.Path);
        File.WriteAllText(paths.SettingsFile, """{ "tiltEnabled": true, "backgroundEnabled": true, "acrylicEnabled": false, "windowWidth": 1440 }""");
        var store = new LibraryStore(paths);
        var s = store.LoadSettings();
        Assert.Null(s.WindowTransparency);
        Assert.Equal(AppSettings.DefaultPosterWidth, s.EffectivePosterWidth);

        s.WindowTransparency = 35; s.PosterWidth = 210;
        store.SaveSettings(s);
        var r = store.LoadSettings();
        Assert.Equal(35, r.EffectiveTransparency);
        Assert.Equal(210, r.EffectivePosterWidth);
        Assert.Equal(AppSettings.MaxPosterWidth, new AppSettings { PosterWidth = 9999 }.EffectivePosterWidth);
        Assert.Equal(AppSettings.DefaultPosterWidth, new AppSettings { PosterWidth = double.NaN }.EffectivePosterWidth);
    }

    [Theory]
    [InlineData(160)]
    [InlineData(110)]
    [InlineData(240)]
    public void Poster_grid_stays_close_to_the_chosen_size(double target)
    {
        foreach (var width in new[] { 380.0, 560, 700, 900, 1200, 1700, 2600 })
        {
            var (cols, w) = PosterGrid.Compute(width, target, 20);
            Assert.True(cols >= 1);
            Assert.True(cols * w + (cols - 1) * 20 <= width + 0.01, $"overflows at {width}");
            Assert.InRange(w, target * 0.85 - 0.01, target * 1.3);
        }
    }

    [Fact]
    public void Bigger_posters_mean_fewer_columns()
    {
        var small = PosterGrid.Compute(1100, 110, 20).Columns;
        var mid = PosterGrid.Compute(1100, 160, 20).Columns;
        var large = PosterGrid.Compute(1100, 240, 20).Columns;
        Assert.True(small > mid && mid > large);
    }
}
