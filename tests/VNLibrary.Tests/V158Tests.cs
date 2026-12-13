using System.Text.Json;
using System.Text.Json.Nodes;
using VNLibrary.Core.Models;
using VNLibrary.Core.Vndb;
using Xunit;

namespace VNLibrary.Tests;

/// <summary>v1.58 regression coverage: SteamGridDB hero sizes, Crop in the framing, and the TV backdrop's screenshot fallback.</summary>
public class V158Tests
{
    private static JsonNode Heroes(params (int W, int H)[] sizes) => JsonNode.Parse(JsonSerializer.Serialize(new
    {
        success = true,
        data = sizes.Select((s, i) => new { id = i + 1, width = s.W, height = s.H, nsfw = false, humor = false, url = $"https://cdn2.steamgriddb.com/hero/{i}.png", thumb = $"https://cdn2.steamgriddb.com/hero_thumb/{i}.jpg" }),
    }))!;

    [Fact]
    public void Silent_Hill_2_heroes_wide_3840_is_in_1440p_and_4K_while_1920_stays_any_size()
    {
        var json = Heroes((3840, 1240), (1920, 620));
        var p1440 = BackgroundSearchRules.ParseSgdbHeroes(json, BgSize.P1440, 1);
        var p2160 = BackgroundSearchRules.ParseSgdbHeroes(json, BgSize.P2160, 1);
        var any = BackgroundSearchRules.ParseSgdbHeroes(json, BgSize.Any, 1);
        Assert.Equal([(3840, 1240)], p1440.Hits.Select(h => (h.Width, h.Height)));
        Assert.Equal([(3840, 1240)], p2160.Hits.Select(h => (h.Width, h.Height)));
        Assert.Equal(1, p2160.SizeFiltered);
        Assert.Equal(2, any.Hits.Count); // real dimensions carried on every hit
        Assert.All(any.Hits, h => Assert.True(h.Width > 0 && h.Height > 0));
    }

    [Fact]
    public void Regular_wallpapers_keep_both_dimensions()
    {
        Assert.True(BackgroundSearchRules.FitsHero(2560, 1080, BgSize.P1440)); // 2.37:1 counts as wide → width only
        Assert.True(BackgroundSearchRules.IsWideAsset(2560, 1080));
        Assert.False(BackgroundSearchRules.FitsHero(3840, 2000, BgSize.P2160)); // 1.92:1 regular: 2000 < 2160
        Assert.False(BackgroundSearchRules.FitsHero(2560, 1300, BgSize.P1440)); // ~2:1 is a regular wallpaper: 1300 < 1440
        Assert.True(BackgroundSearchRules.FitsHero(2560, 1440, BgSize.P1440));
        Assert.False(BackgroundSearchRules.Fits(3840, 1240, BgSize.P1440)); // the other sources' rule is unchanged
        Assert.True(BackgroundSearchRules.FitsHero(2559 + 1, 800, BgSize.P1440));
        Assert.False(BackgroundSearchRules.FitsHero(2400, 800, BgSize.P1440));
    }

    [Fact]
    public void Crop_is_part_of_the_framing_and_survives_save_and_normalize()
    {
        var f = new ArtFraming(0.3, 0.6, ArtFit.Fill, 1.5).WithCrop(0.1, 0, 0.05, 0.2);
        Assert.True(f.HasCrop);
        Assert.False(f.IsDefault);
        var json = JsonSerializer.Serialize(f, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var back = JsonSerializer.Deserialize<ArtFraming>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal(f, back);
        Assert.Equal(f, back.Normalize());
        Assert.Equal(0.1, back.CropLeft, 4);
        // other framing changes keep the crop (records copy init properties)
        Assert.Equal(0.2, (f with { Zoom = 2 }).CropBottom, 4);
        // reset crop, and the pre-1.58 files (no crop) still read as before
        Assert.False(f.WithCrop(0, 0, 0, 0).HasCrop);
        var old = JsonSerializer.Deserialize<ArtFraming>("""{"focusX":0.5,"focusY":0.5,"fit":0,"zoom":1}""", new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.True(old.IsDefault);
    }

    [Fact]
    public void Crop_limits_keep_at_least_a_fifth_of_each_axis()
    {
        var f = ArtFraming.Default.WithCrop(0.7, 0.9, 0.7, -1);
        Assert.True(f.CropLeft + f.CropRight <= ArtFraming.MaxCropAxis + 1e-9);
        Assert.True(f.CropTop <= ArtFraming.MaxCropAxis + 1e-9);
        Assert.Equal(0, f.CropBottom);
        var (x, y, w, h) = ArtFraming.Default.WithCrop(0.25, 0.1, 0.25, 0.1).CropPixels(1000, 500);
        Assert.Equal((250, 50, 500, 400), (x, y, w, h));
        Assert.Equal((0, 0, 1000, 500), ArtFraming.Default.CropPixels(1000, 500));
    }

    [Fact]
    public void Muramasa_small_screenshots_are_a_backdrop_fallback_but_not_a_wide_candidate()
    {
        // Soukou Akki Muramasa (v2016): every VNDB screenshot is 1024×576, under the 1200 px wide minimum
        var shots = new[]
        {
            new VndbImage("https://t.vndb.org/sf/88/127288.jpg", 1024, 576, 0, 0),
            new VndbImage("https://t.vndb.org/sf/97/127297.jpg", 1024, 576, 2, 0.07),
            new VndbImage("https://t.vndb.org/sf/x/portrait.jpg", 600, 900, 0, 0),
            new VndbImage("https://t.vndb.org/sf/x/tiny.jpg", 320, 200, 0, 0),
        };
        Assert.Empty(ScreenshotPicker.HeroCandidates(shots));
        var fb = ScreenshotPicker.FallbackCandidates(shots).ToList();
        Assert.Equal("https://t.vndb.org/sf/88/127288.jpg", fb[0].Url); // the safest first
        Assert.DoesNotContain(fb, s => s.Height > s.Width); // never a portrait picture stretched across the screen
        Assert.DoesNotContain(fb, s => s.Width < ScreenshotPicker.FallbackMinWidth);
        // a work that has a wide screenshot keeps using it (the fallback list never repeats a wide candidate)
        var wide = shots.Append(new VndbImage("https://t.vndb.org/sf/w/1.jpg", 1920, 1080, 0, 0)).ToArray();
        Assert.Single(ScreenshotPicker.HeroCandidates(wide));
        Assert.DoesNotContain(ScreenshotPicker.FallbackCandidates(wide), s => s.Width == 1920);
    }
}
