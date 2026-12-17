using System.Text.Json;
using VNLibrary.Core.Models;
using Xunit;

namespace VNLibrary.Tests;

/// <summary>v1.71 Edit current wallpaper: Soft extend may zoom out (an exposed edge), Fill and Fit keep their 1× floor; the automatic
/// background's framing is stored with the key of its picture.</summary>
public class V171Tests
{
    [Fact]
    public void Extend_keeps_a_zoom_below_one_down_to_the_minimum()
    {
        Assert.Equal(0.6, new ArtFraming(0.5, 0.5, ArtFit.Extend, 0.6).Normalize().Zoom, 3);
        Assert.Equal(ArtFraming.MinExtendZoom, new ArtFraming(0.5, 0.5, ArtFit.Extend, 0.1).Normalize().Zoom, 3);
    }

    [Fact]
    public void Fill_and_fit_still_never_go_below_one()
    {
        Assert.Equal(1, new ArtFraming(0.5, 0.5, ArtFit.Fill, 0.6).Normalize().Zoom, 3);
        Assert.Equal(1, new ArtFraming(0.5, 0.5, ArtFit.Fit, 0.6).Normalize().Zoom, 3);
    }

    [Fact]
    public void Zooming_out_in_extend_exposes_the_frame_and_keeps_the_aspect()
    {
        var f = new ArtFraming(0.5, 0.5, ArtFit.Extend, 1);
        for (int i = 0; i < 6; i++) f = ProfileFraming.Zoom(f, 1 / ProfileFraming.ZoomStep, 4000, 3000, 3840, 2160);
        Assert.True(f.Zoom < 1);
        var r = ArtFramingMath.Layout(4000, 3000, 3840, 2160, f);
        Assert.True(r.Width < 3840 || r.Height < 2160); // part of the frame is uncovered (the soft extension fills it)
        Assert.Equal(4000.0 / 3000, r.Width / r.Height, 3);
    }

    [Fact]
    public void Zooming_out_in_fill_stops_at_covering()
    {
        var f = ProfileFraming.Zoom(ArtFraming.Default, 0.5, 4000, 3000, 3840, 2160);
        Assert.Equal(1, f.Zoom, 3);
    }

    [Fact]
    public void Auto_background_framing_round_trips_with_its_key()
    {
        var e = new LibraryEntry { Title = "T", AutoBackgroundFraming = new AutoArtFraming("https://t.vndb.org/sf/26/1.jpg", new ArtFraming(0.3, 0.4, ArtFit.Extend, 0.7)) };
        var json = JsonSerializer.Serialize(e);
        var back = JsonSerializer.Deserialize<LibraryEntry>(json)!;
        Assert.Equal("https://t.vndb.org/sf/26/1.jpg", back.AutoBackgroundFraming!.Key);
        Assert.Equal(ArtFit.Extend, back.AutoBackgroundFraming.Framing.Fit);
        Assert.Equal(0.7, back.AutoBackgroundFraming.Framing.Zoom, 3);
    }
}
