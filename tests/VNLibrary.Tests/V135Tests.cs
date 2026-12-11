using VNLibrary.Core.Input;
using VNLibrary.Core.Models;
using VNLibrary.Core.Storage;
using VNLibrary.Core.Vndb;

namespace VNLibrary.Tests;

/// <summary>v1.35: the left stick browses screenshots, low-resolution screenshots, the preview's enlargement limit, Want to read layout.</summary>
public class V135Tests
{
    private static GamepadSnapshot Stick(float x, float y = 0) => new(true, 0, x, y, 0, 0, 0, 0);
    private static GamepadSnapshot Dpad(PadButton b) => new(true, GamepadSnapshot.Bit(b), 0, 0, 0, 0, 0, 0);

    private static List<NavCommand> Run(PadNavInput nav, GamepadSnapshot s, double dt = 0.016)
    {
        var o = new List<NavCommand>();
        nav.Update(s, dt, o);
        return o;
    }

    private static PadNavInput Armed(bool mark)
    {
        var nav = new PadNavInput { MarkHorizontalStick = mark };
        Run(nav, Stick(0));
        return nav;
    }

    [Fact]
    public void Without_marking_the_stick_is_plain_left_and_right()
    {
        var nav = Armed(mark: false);
        Assert.Equal([NavCommand.Right], Run(nav, Stick(0.9f)));
    }

    [Fact]
    public void A_horizontal_tilt_is_marked_once_then_as_repeats_while_held()
    {
        var nav = Armed(mark: true);
        Assert.Equal([NavCommand.StickRight], Run(nav, Stick(0.9f)));
        Assert.Empty(Run(nav, Stick(0.9f), 0.1));
        Assert.Equal([NavCommand.StickRightRepeat], Run(nav, Stick(0.9f), PadNavInput.RepeatDelay));
        Run(nav, Stick(0)); // back to neutral
        Assert.Equal([NavCommand.StickLeft], Run(nav, Stick(-0.9f)));
    }

    [Fact]
    public void The_dpad_and_the_vertical_stick_are_never_marked()
    {
        var nav = Armed(mark: true);
        Assert.Equal([NavCommand.Right], Run(nav, Dpad(PadButton.DpadRight)));
        Run(nav, Stick(0));
        Assert.Equal([NavCommand.Down], Run(nav, Stick(0, 0.9f)));
    }

    [Fact]
    public void The_stick_uses_the_existing_dead_zone_and_must_return_to_neutral()
    {
        var nav = Armed(mark: true);
        Assert.Empty(Run(nav, Stick(PadNavInput.StickPress - 0.05f)));     // a drift inside the dead zone
        Assert.Equal([NavCommand.StickRight], Run(nav, Stick(0.8f)));
        Assert.Empty(Run(nav, Stick(PadNavInput.StickRelease + 0.05f)));  // eased back but not released: still the same tilt
        Assert.Empty(Run(nav, Stick(0.8f)));                              // pushed again without passing neutral: nothing new
        Run(nav, Stick(0.1f));
        Assert.Equal([NavCommand.StickRight], Run(nav, Stick(0.8f)));      // a new tilt after neutral
    }

    [Theory]
    [InlineData(NavCommand.StickRight, true, NavCommand.FrameNext)]
    [InlineData(NavCommand.StickLeft, true, NavCommand.FramePrev)]
    [InlineData(NavCommand.StickRight, false, NavCommand.Right)]
    [InlineData(NavCommand.StickLeftRepeat, false, NavCommand.Left)]
    [InlineData(NavCommand.Accept, true, NavCommand.Accept)]
    [InlineData(NavCommand.Right, true, NavCommand.Right)]
    public void Marks_resolve_to_a_frame_where_screenshots_are_browsed_and_to_a_direction_elsewhere(NavCommand c, bool frames, NavCommand want)
        => Assert.Equal(want, c.Resolve(frames));

    [Fact]
    public void A_held_stick_changes_only_one_frame()
    {
        Assert.Null(NavCommand.StickRightRepeat.Resolve(frames: true));
        Assert.Null(NavCommand.StickLeftRepeat.Resolve(frames: true));
    }

    [Fact]
    public void Low_resolution_screenshots_follow_the_full_size_ones()
    {
        // Virtue's Last Reward (v7809): 3DS (400×240) first on VNDB, then Windows (960×544)
        var ds1 = new VndbImage("https://t.vndb.org/sf/33/47033.jpg", 400, 240, 0, 0);
        var ds2 = new VndbImage("https://t.vndb.org/sf/35/47035.jpg", 400, 240, 0, 0);
        var pc1 = new VndbImage("https://t.vndb.org/sf/24/117024.jpg", 960, 544, 0, 0);
        var pc2 = new VndbImage("https://t.vndb.org/sf/25/117025.jpg", 960, 544, 0, 0);
        var g = ScreenshotPicker.Gallery([ds1, ds2, pc1, pc2]);
        Assert.Equal([pc1.Url, pc2.Url, ds1.Url, ds2.Url], g.Select(x => x.Url));
        // none is large enough to be a hero candidate (HeroArt.IsWide), so the preview and Details start at Gallery[0]: a PC one
        Assert.Null(ScreenshotPicker.HeroCandidate([ds1, ds2, pc1, pc2]));
    }

    [Fact]
    public void Similar_sizes_keep_vndb_order_and_safety_still_comes_first()
    {
        var a = new VndbImage("https://t.vndb.org/sf/1.jpg", 800, 600, 0, 0);
        var b = new VndbImage("https://t.vndb.org/sf/2.jpg", 1280, 720, 0, 0); // 800 is 62% of 1280: not low resolution
        var risky = new VndbImage("https://t.vndb.org/sf/3.jpg", 1280, 720, 0.6, 0);
        Assert.Equal([a.Url, b.Url, risky.Url], ScreenshotPicker.Gallery([risky, a, b]).Select(x => x.Url));
    }

    [Theory]
    [InlineData(960, 544, 3840, 2160, true)]   // 4× on a 4K screen
    [InlineData(960, 544, 1920, 1080, false)]  // 2× at 1080p fills
    [InlineData(1920, 1080, 3840, 2160, false)]
    [InlineData(400, 240, 1920, 1080, true)]
    public void The_preview_fills_the_screen_unless_that_enlarges_more_than_the_limit(int pw, int ph, double w, double h, bool limited)
        => Assert.Equal(limited, HeroLayout.Limited(pw, ph, w, h));

    [Fact]
    public void A_limited_preview_keeps_its_aspect_and_fits_the_screen()
    {
        Assert.Equal((2400d, 1360d), HeroLayout.LimitedSize(960, 544, 3840, 2160));
        var (w, h) = HeroLayout.LimitedSize(300, 800, 1920, 1080); // tall: the screen's height limits it
        Assert.True(h <= 1080 && Math.Abs(w / h - 300.0 / 800) < 0.01);
    }

    [Fact]
    public void Want_to_read_details_layout_defaults_to_the_title_rail_and_is_a_preview_only_setting()
    {
        Assert.Equal("Rail", new AppSettings().TvWantDetailsLayout);
        Assert.Contains("tvWantDetailsLayout", PreviewSidecar.SettingsFields);
        Assert.Equal("Legacy", new AppSettings().TvDetailsLayout); // independent of Continue / Library Details
    }
}
