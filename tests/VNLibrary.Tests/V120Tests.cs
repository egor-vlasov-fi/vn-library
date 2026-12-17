using VNLibrary.Core.Input;
using VNLibrary.Core.Models;

namespace VNLibrary.Tests;

/// <summary>v1.20 usability pass: Window command (Start), About fitting, screenshot source choice, pointer movement rule.</summary>
public class V120Tests
{
    private static GamepadSnapshot Pad(params PadButton[] down)
    {
        ulong m = 0;
        foreach (var b in down) m |= GamepadSnapshot.Bit(b);
        return new GamepadSnapshot(true, m, 0, 0, 0, 0, 0, 0);
    }

    private static List<NavCommand> Run(PadNavInput nav, GamepadSnapshot s)
    {
        var o = new List<NavCommand>();
        nav.Update(s, 0.004, o);
        return o;
    }

    [Fact]
    public void Start_button_opens_the_window_menu_once_per_press()
    {
        var nav = new PadNavInput();
        Run(nav, Pad());
        Assert.Equal([NavCommand.Window], Run(nav, Pad(PadButton.Start)));
        Assert.Empty(Run(nav, Pad(PadButton.Start)));
        Assert.Empty(Run(nav, Pad()));
    }

    [Fact]
    public void Existing_buttons_keep_their_commands()
    {
        var nav = new PadNavInput();
        Run(nav, Pad());
        Assert.Equal([NavCommand.Accept], Run(nav, Pad(PadButton.South))); Run(nav, Pad());
        Assert.Equal([NavCommand.Back], Run(nav, Pad(PadButton.East))); Run(nav, Pad());
        Assert.Equal([NavCommand.Menu], Run(nav, Pad(PadButton.West))); Run(nav, Pad());
        Assert.Equal([NavCommand.Details], Run(nav, Pad(PadButton.North))); Run(nav, Pad());
        // View has no action of its own (screenshot button in games); v1.61.2 a press is only "any press" (wakes Wallpaper Only)
        Assert.Equal([NavCommand.AnyPress], Run(nav, Pad(PadButton.Back)));
    }

    [Fact]
    public void View_held_alone_gives_ViewHold_once_and_chords_spoil_it() // v1.61.2 Wallpaper Only
    {
        var nav = new PadNavInput();
        Run(nav, Pad());
        var outp = new List<NavCommand>();
        nav.Update(Pad(PadButton.Back), 0.01, outp);
        for (int i = 0; i < 100; i++) nav.Update(Pad(PadButton.Back), 0.01, outp); // 1 s held
        Assert.Equal(1, outp.Count(c => c == NavCommand.ViewHold));
        outp.Clear(); nav.Update(Pad(), 0.01, outp); Assert.Empty(outp); // the release does nothing
        // View + Menu (the overlay's chord) never becomes a hold
        nav.Update(Pad(PadButton.Back), 0.01, outp);
        for (int i = 0; i < 100; i++) nav.Update(Pad(PadButton.Back, PadButton.Start), 0.01, outp);
        Assert.DoesNotContain(NavCommand.ViewHold, outp);
        // a short press: AnyPress, then ViewTap on its release (v1.61.3 Quick actions)
        Run(nav, Pad()); outp.Clear();
        nav.Update(Pad(PadButton.Back), 0.01, outp); nav.Update(Pad(PadButton.Back), 0.2, outp); nav.Update(Pad(), 0.01, outp);
        Assert.Equal([NavCommand.AnyPress, NavCommand.ViewTap], outp);
    }

    [Fact]
    public void View_tap_only_for_a_short_press_of_View_alone() // v1.61.3
    {
        var nav = new PadNavInput();
        Run(nav, Pad());
        var outp = new List<NavCommand>();
        // a hold (Wallpaper Only) is never also a tap
        nav.Update(Pad(PadButton.Back), 0.01, outp);
        for (int i = 0; i < 100; i++) nav.Update(Pad(PadButton.Back), 0.01, outp);
        nav.Update(Pad(), 0.01, outp);
        Assert.DoesNotContain(NavCommand.ViewTap, outp);
        // View + Menu (the overlay's chord) is never a tap
        outp.Clear();
        nav.Update(Pad(PadButton.Back), 0.01, outp); nav.Update(Pad(PadButton.Back, PadButton.Start), 0.01, outp); nav.Update(Pad(), 0.01, outp);
        Assert.DoesNotContain(NavCommand.ViewTap, outp);
        // View with a direction is never a tap
        outp.Clear();
        nav.Update(Pad(PadButton.Back), 0.01, outp); nav.Update(Pad(PadButton.Back, PadButton.DpadUp), 0.01, outp); nav.Update(Pad(), 0.01, outp);
        Assert.DoesNotContain(NavCommand.ViewTap, outp);
        // released while disarmed (e.g. the press that woke Wallpaper Only): no tap after re-arming
        outp.Clear();
        nav.Update(Pad(PadButton.Back), 0.01, outp); nav.Disarm(); nav.Update(Pad(), 0.01, outp); nav.Update(Pad(), 0.01, outp);
        Assert.DoesNotContain(NavCommand.ViewTap, outp);
    }

    [Fact]
    public void Window_command_keeps_its_numeric_value_for_the_debug_hook()
    {
        Assert.Equal(9, (int)NavCommand.Details);
        Assert.Equal(10, (int)NavCommand.Window);
        Assert.Equal(17, (int)NavCommand.ViewHold); // v1.61.3 the verification hooks post these numbers
        Assert.Equal(18, (int)NavCommand.AnyPress);
        Assert.Equal(19, (int)NavCommand.ViewTap);
    }

    [Fact]
    public void About_uses_the_room_it_has()
    {
        // 400 DIPs at 32 per line: 12 lines fit; a 30-line synopsis shows 12 and keeps Read more.
        Assert.Equal((12, true), AboutFit.Lines(400, 32, 30));
        // Everything fits: no Read more, all lines.
        Assert.Equal((9, false), AboutFit.Lines(400, 32, 9));
        // One line over: show it instead of hiding a single line behind Read more.
        Assert.Equal((13, false), AboutFit.Lines(400, 32, 13));
    }

    [Fact]
    public void About_keeps_a_minimum_and_handles_no_layout_yet()
    {
        Assert.Equal((4, true), AboutFit.Lines(20, 32, 30, minLines: 4));
        Assert.Equal((0, false), AboutFit.Lines(400, 32, 0));
        var (lines, hidden) = AboutFit.Lines(double.NaN, 27.5, 60, minLines: 5, maxLines: 40);
        Assert.Equal(40, lines);
        Assert.True(hidden);
    }

    [Fact]
    public void Larger_text_size_shows_fewer_lines_in_the_same_room()
    {
        var at100 = AboutFit.Lines(500, 27.5, 40, minLines: 5).Lines;
        var at135 = AboutFit.Lines(500, 27.5 * 1.35, 40, minLines: 5).Lines;
        Assert.True(at135 < at100);
    }

    [Theory]
    [InlineData(10, 0, null, ShotSource.Vndb)]
    [InlineData(0, 3, null, ShotSource.Mine)]
    [InlineData(10, 3, ShotSource.Mine, ShotSource.Mine)]
    [InlineData(10, 0, ShotSource.Mine, ShotSource.Vndb)] // chosen source empty for this game: show what it has
    [InlineData(0, 0, ShotSource.Mine, ShotSource.Mine)]  // both empty: keep the choice (its empty message shows)
    [InlineData(0, 0, null, ShotSource.Vndb)]
    public void Screenshot_source_default(int vndb, int mine, ShotSource? choice, ShotSource expected) =>
        Assert.Equal(expected, ShotSourcePick.Default(vndb, mine, choice));

    [Theory]
    [InlineData(100, 100, 100, 100, false)]
    [InlineData(100, 100, 103, 102, false)]
    [InlineData(100, 100, 110, 100, true)]
    [InlineData(100, 100, 96, 97, true)]
    public void Pointer_reappears_only_on_real_movement(int x0, int y0, int x1, int y1, bool real) =>
        Assert.Equal(real, PointerPolicy.IsRealMove(x0, y0, x1, y1));

    [Fact]
    public void Forms_move_down_row_by_row_from_the_left_edge_of_a_wide_control()
    {
        var slider = new NavRect(100, 0, 500, 22);
        var cands = new List<NavRect>
        {
            new(0, 60, 180, 24),    // 0 Warm sunset (left)
            new(220, 60, 190, 24),  // 1 Follow artwork (right)
            new(0, 120, 120, 24),   // 2 Frosted glass (short)
            new(0, 170, 260, 24),   // 3 Tilt covers (wider, further down)
        };
        Assert.Equal(0, SpatialNav.PickRowFirst(slider, NavCommand.Down, cands));
        // From the right-hand radio button, the next row down is Frosted glass, not the wider Tilt covers below it.
        Assert.Equal(2, SpatialNav.PickRowFirst(cands[1], NavCommand.Down, cands));
        Assert.Equal(3, SpatialNav.PickRowFirst(cands[2], NavCommand.Down, cands));
        Assert.Equal(2, SpatialNav.PickRowFirst(cands[3], NavCommand.Up, cands));
        Assert.Equal(-1, SpatialNav.PickRowFirst(cands[3], NavCommand.Down, cands));
    }
}
