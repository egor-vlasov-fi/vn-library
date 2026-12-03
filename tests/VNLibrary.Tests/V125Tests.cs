using VNLibrary.Core.Input;

namespace VNLibrary.Tests;

/// <summary>v1.25 scroll-into-view rules for TV side panels (owner photo: Want to read's last action cut by the panel edge).</summary>
public sealed class V125RevealTests
{
    private const double Pad = 30;

    [Fact]
    public void Whole_control_with_room_does_not_move()
        => Assert.Equal(40, ScrollLogic.RevealOffset(40, 600, 400, top: 200, bottom: 260, Pad));

    [Fact]
    public void Last_action_below_the_view_scrolls_down_to_show_it_whole_with_ring_room()
    {
        // Panel 760 tall, content 1000: the last button sits at 900…958 (like "Manage saved title" at 1080p).
        double off = ScrollLogic.RevealOffset(0, 760, 240, top: 900, bottom: 958, Pad);
        Assert.Equal(228, off);
        Assert.True(958 + Pad <= off + 760, "bottom of ring visible");
        Assert.True(900 - Pad >= off, "top of ring visible");
    }

    [Fact]
    public void Control_above_the_view_scrolls_up_just_enough()
        => Assert.Equal(170, ScrollLogic.RevealOffset(300, 600, 1000, top: 200, bottom: 260, Pad));

    [Fact]
    public void Control_taller_than_the_view_shows_its_top()
        => Assert.Equal(70, ScrollLogic.RevealOffset(0, 300, 1000, top: 100, bottom: 700, Pad));

    [Fact]
    public void Never_beyond_the_ends()
    {
        Assert.Equal(0, ScrollLogic.RevealOffset(50, 600, 1000, top: 10, bottom: 60, Pad));
        Assert.Equal(120, ScrollLogic.RevealOffset(0, 600, 120, top: 900, bottom: 960, Pad));
    }

    [Fact]
    public void Prefer_top_keeps_the_title_when_the_first_action_fits()
    {
        Assert.Equal(0, ScrollLogic.RevealOffset(200, 760, 400, top: 600, bottom: 658, Pad, preferTop: true));
        // Doesn't fit from the top: normal rule (already whole at 200, so it stays; from 0 it scrolls just enough).
        Assert.Equal(200, ScrollLogic.RevealOffset(200, 760, 400, top: 800, bottom: 858, Pad, preferTop: true));
        Assert.Equal(128, ScrollLogic.RevealOffset(0, 760, 400, top: 800, bottom: 858, Pad, preferTop: true));
    }

    [Fact]
    public void Empty_viewport_is_harmless()
        => Assert.Equal(0, ScrollLogic.RevealOffset(-5, 0, 0, 10, 20, Pad));
}

/// <summary>v1.25 TV motion preference.</summary>
public sealed class V125MotionTests
{
    [Theory]
    [InlineData(null, VNLibrary.Core.Models.MotionLevel.Subtle)]
    [InlineData("", VNLibrary.Core.Models.MotionLevel.Subtle)]
    [InlineData("Off", VNLibrary.Core.Models.MotionLevel.Off)]
    [InlineData("Full", VNLibrary.Core.Models.MotionLevel.Full)]
    [InlineData("garbage", VNLibrary.Core.Models.MotionLevel.Subtle)]
    public void Parse_defaults_to_subtle(string? value, VNLibrary.Core.Models.MotionLevel expected)
        => Assert.Equal(expected, VNLibrary.Core.Models.Motion.Parse(value));

    [Fact]
    public void Windows_reduced_motion_wins()
    {
        Assert.Equal(VNLibrary.Core.Models.MotionLevel.Off, VNLibrary.Core.Models.Motion.Effective(VNLibrary.Core.Models.MotionLevel.Full, systemAnimations: false));
        Assert.Equal(VNLibrary.Core.Models.MotionLevel.Full, VNLibrary.Core.Models.Motion.Effective(VNLibrary.Core.Models.MotionLevel.Full, systemAnimations: true));
    }

    [Fact]
    public void Off_has_no_duration_or_shift_and_full_is_a_little_more()
    {
        Assert.Equal(0, VNLibrary.Core.Models.Motion.Duration(VNLibrary.Core.Models.MotionLevel.Off, 200));
        Assert.Equal(0, VNLibrary.Core.Models.Motion.Offset(VNLibrary.Core.Models.MotionLevel.Off, 10));
        Assert.Equal(1, VNLibrary.Core.Models.Motion.EntranceScale(VNLibrary.Core.Models.MotionLevel.Off));
        Assert.Equal(160, VNLibrary.Core.Models.Motion.Duration(VNLibrary.Core.Models.MotionLevel.Subtle, 200)); // v1.27: Subtle is shorter
        int full = VNLibrary.Core.Models.Motion.Duration(VNLibrary.Core.Models.MotionLevel.Full, 200);
        Assert.InRange(full, 300, 400); // v1.27: Full is clearly longer
        Assert.True(VNLibrary.Core.Models.Motion.EntranceScale(VNLibrary.Core.Models.MotionLevel.Full) < VNLibrary.Core.Models.Motion.EntranceScale(VNLibrary.Core.Models.MotionLevel.Subtle));
    }

    [Fact]
    public void Row_reveal_shares_a_delay_per_row_and_caps_it()
    {
        var subtle = VNLibrary.Core.Models.MotionLevel.Subtle;
        Assert.Equal(0, VNLibrary.Core.Models.Motion.RowDelay(subtle, 0));
        Assert.True(VNLibrary.Core.Models.Motion.RowDelay(subtle, 1) > 0);
        Assert.Equal(VNLibrary.Core.Models.Motion.RowDelay(subtle, VNLibrary.Core.Models.Motion.MaxStaggeredRows), VNLibrary.Core.Models.Motion.RowDelay(subtle, 40));
        Assert.Equal(0, VNLibrary.Core.Models.Motion.RowDelay(VNLibrary.Core.Models.MotionLevel.Off, 3));
    }

    [Fact]
    public void Motion_setting_survives_in_the_sidecar_list()
        => Assert.Contains("tvMotion", VNLibrary.Core.Storage.PreviewSidecar.SettingsFields);
}

/// <summary>v1.25 collection tiles.</summary>
public sealed class V125CollectionTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(3, 3)]
    [InlineData(4, 4)]
    [InlineData(40, 4)]
    public void Mosaic_uses_at_most_four_cells(int covers, int cells)
        => Assert.Equal(cells, VNLibrary.Core.Models.CollectionMosaic.Cells(covers).Count);

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Mosaic_fills_the_tile_without_overlap(int covers)
    {
        var grid = new int[2, 2];
        foreach (var (c, r, cs, rs) in VNLibrary.Core.Models.CollectionMosaic.Cells(covers))
            for (int x = c; x < c + cs; x++) for (int y = r; y < r + rs; y++) grid[x, y]++;
        foreach (var v in grid) Assert.Equal(1, v);
    }

    [Theory]
    [InlineData(0, "Empty")]
    [InlineData(1, "1 game")]
    [InlineData(7, "7 games")]
    public void Count_text(int n, string text) => Assert.Equal(text, VNLibrary.Core.Models.CollectionMosaic.CountText(n));
}
