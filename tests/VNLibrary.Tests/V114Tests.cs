using System.Diagnostics;
using VNLibrary.Core.Input;
using VNLibrary.Core.Launch;
using VNLibrary.Core.Models;

namespace VNLibrary.Tests;

/// <summary>v1.14: controller navigation input, spatial focus, exit classification and the return-to-launcher rules.</summary>
public class V114Tests
{
    private static GamepadSnapshot Pad(params PadButton[] down)
    {
        ulong m = 0;
        foreach (var b in down) m |= GamepadSnapshot.Bit(b);
        return new GamepadSnapshot(true, m, 0, 0, 0, 0, 0, 0);
    }

    private static GamepadSnapshot Stick(float x, float y) => new(true, 0, x, y, 0, 0, 0, 0);

    private static List<NavCommand> Run(PadNavInput nav, GamepadSnapshot s, double dt = 0.004)
    {
        var o = new List<NavCommand>();
        nav.Update(s, dt, o);
        return o;
    }

    private static PadNavInput Armed()
    {
        var nav = new PadNavInput();
        Run(nav, Pad());
        Assert.True(nav.Armed);
        return nav;
    }

    [Fact]
    public void Buttons_act_once_per_press()
    {
        var nav = Armed();
        Assert.Equal([NavCommand.Accept], Run(nav, Pad(PadButton.South)));
        Assert.Empty(Run(nav, Pad(PadButton.South)));
        Assert.Empty(Run(nav, Pad()));
        Assert.Equal([NavCommand.Back], Run(nav, Pad(PadButton.East)));
        Run(nav, Pad());
        Assert.Equal([NavCommand.Menu], Run(nav, Pad(PadButton.West)));
        Run(nav, Pad());
        Assert.Equal([NavCommand.PrevTab], Run(nav, Pad(PadButton.LeftShoulder)));
        Run(nav, Pad());
        Assert.Equal([NavCommand.NextTab], Run(nav, Pad(PadButton.RightShoulder)));
    }

    [Fact]
    public void Held_buttons_at_start_or_after_disarm_are_ignored_until_released()
    {
        var nav = new PadNavInput();
        // The A that launched the game (or one pressed in the game) is still held when VN Library takes input.
        Assert.Empty(Run(nav, Pad(PadButton.South)));
        Assert.Empty(Run(nav, Pad(PadButton.South, PadButton.DpadDown)));
        Assert.False(nav.Armed);
        Assert.Empty(Run(nav, Pad()));
        Assert.True(nav.Armed);
        Assert.Equal([NavCommand.Accept], Run(nav, Pad(PadButton.South)));

        nav.Disarm();
        Assert.Empty(Run(nav, Pad(PadButton.South)));
        Assert.Empty(Run(nav, Stick(0, 0.9f)));
        Run(nav, Pad());
        Assert.Equal([NavCommand.Down], Run(nav, Stick(0, 0.9f)));
    }

    [Fact]
    public void Disconnect_disarms()
    {
        var nav = Armed();
        Run(nav, GamepadSnapshot.Disconnected);
        Assert.False(nav.Armed);
        Assert.Empty(Run(nav, Pad(PadButton.South)));
    }

    [Fact]
    public void Holding_a_direction_repeats_after_a_delay_at_a_steady_rate()
    {
        var nav = Armed();
        Assert.Equal([NavCommand.Right], Run(nav, Pad(PadButton.DpadRight)));
        int repeats = 0;
        double t = 0;
        // Hold for one second at 250 Hz.
        for (int i = 0; i < 250; i++)
        {
            t += 0.004;
            var o = Run(nav, Pad(PadButton.DpadRight), 0.004);
            if (o.Count > 0)
            {
                Assert.True(t >= PadNavInput.RepeatDelay - 0.005, $"repeat at {t:0.000}s before the delay");
                repeats += o.Count;
            }
        }
        // (1.0 - 0.40) / 0.12 ≈ 5 repeats: usable, never a burst.
        Assert.InRange(repeats, 4, 6);
        Assert.Empty(Run(nav, Pad()));
        Assert.Equal([NavCommand.Right], Run(nav, Pad(PadButton.DpadRight))); // a new press acts at once
    }

    [Fact]
    public void A_long_stall_repeats_only_once()
    {
        var nav = Armed();
        Run(nav, Pad(PadButton.DpadDown));
        Assert.Single(Run(nav, Pad(PadButton.DpadDown), 2.0));
        Assert.Empty(Run(nav, Pad(PadButton.DpadDown), 0.01));
    }

    [Theory]
    [InlineData(0.2f, 0.1f)]
    [InlineData(-0.3f, 0.25f)]
    [InlineData(0.5f, 0f)]
    public void A_resting_or_drifting_stick_never_moves(float x, float y)
    {
        var nav = Armed();
        for (int i = 0; i < 500; i++) Assert.Empty(Run(nav, Stick(x, y)));
    }

    [Fact]
    public void Stick_uses_the_dominant_axis_with_hysteresis()
    {
        var nav = Armed();
        Assert.Equal([NavCommand.Up], Run(nav, Stick(0.3f, -0.8f))); // SDL: negative Y is up
        // Easing off to 0.4 (above the release threshold) keeps holding Up: no new press.
        Assert.Empty(Run(nav, Stick(0.1f, -0.4f)));
        // Below the release threshold the direction ends; pushing again is a new press.
        Assert.Empty(Run(nav, Stick(0f, -0.2f)));
        Assert.Equal([NavCommand.Up], Run(nav, Stick(0f, -0.7f)));
        Run(nav, Stick(0, 0));
        Assert.Equal([NavCommand.Left], Run(nav, Stick(-0.9f, 0.3f)));
    }

    [Fact]
    public void Dpad_wins_over_the_stick()
    {
        var nav = Armed();
        var s = new GamepadSnapshot(true, GamepadSnapshot.Bit(PadButton.DpadLeft), 0.9f, 0, 0, 0, 0, 0);
        Assert.Equal([NavCommand.Left], Run(nav, s));
    }

    // ---------- Spatial focus ----------

    /// <summary>A 3-column grid of 200×300 covers with 28 px gaps, two rows.</summary>
    private static List<NavRect> Grid()
    {
        var l = new List<NavRect>();
        for (int r = 0; r < 2; r++)
            for (int c = 0; c < 3; c++)
                l.Add(new NavRect(100 + c * 228, 500 + r * 360, 200, 300));
        return l;
    }

    [Fact]
    public void Grid_moves_stay_in_rows_and_columns()
    {
        var g = Grid();
        Assert.Equal(1, SpatialNav.Pick(g[0], NavCommand.Right, g));
        Assert.Equal(3, SpatialNav.Pick(g[0], NavCommand.Down, g));
        Assert.Equal(5, SpatialNav.Pick(g[2], NavCommand.Down, g));
        Assert.Equal(1, SpatialNav.Pick(g[4], NavCommand.Up, g));
        Assert.Equal(3, SpatialNav.Pick(g[4], NavCommand.Left, g));
        Assert.Equal(-1, SpatialNav.Pick(g[0], NavCommand.Left, g));
        Assert.Equal(-1, SpatialNav.Pick(g[3], NavCommand.Down, g));
    }

    [Fact]
    public void Leaving_the_grid_finds_the_nearest_lined_up_control()
    {
        var c = Grid();
        var play = new NavRect(140, 300, 160, 50);        // banner Play, above the first column
        var details = new NavRect(900, 520, 400, 40);      // details column, beside the first row
        var topBar = new NavRect(1000, 10, 300, 34);       // search box, far up and right
        c.AddRange([play, details, topBar]);
        Assert.Equal(6, SpatialNav.Pick(c[0], NavCommand.Up, c));
        Assert.Equal(7, SpatialNav.Pick(c[2], NavCommand.Right, c));
        Assert.Equal(0, SpatialNav.Pick(play, NavCommand.Down, c));
        Assert.Equal(8, SpatialNav.Pick(details, NavCommand.Up, c));
    }

    [Fact]
    public void Right_from_the_last_top_bar_button_does_not_drop_into_the_page()
    {
        var settings = new NavRect(1150, 8, 120, 38);
        var artwork = new NavRect(1300, 220, 110, 34);   // below and to the right
        var cover = new NavRect(100, 500, 200, 300);
        var screenshot = new NavRect(600, 560, 260, 160); // beside the cover, lower but overlapping its row
        Assert.Equal(-1, SpatialNav.Pick(settings, NavCommand.Right, [artwork]));
        Assert.Equal(0, SpatialNav.Pick(cover, NavCommand.Right, [screenshot]));
        Assert.Equal(0, SpatialNav.Pick(settings, NavCommand.Down, [artwork])); // Down still reaches it
    }

    [Fact]
    public void Containing_rectangles_are_not_a_direction()
    {
        var from = new NavRect(100, 100, 50, 50);
        var container = new NavRect(0, 0, 1000, 1000);
        Assert.Equal(-1, SpatialNav.Pick(from, NavCommand.Right, [container]));
        Assert.Equal(-1, SpatialNav.Pick(from, NavCommand.Down, [container]));
    }

    // ---------- Exit tracking ----------

    [Theory]
    [InlineData(false, true, 3, GameExitKind.Confirmed)]     // window seen: a real exit, however short
    [InlineData(false, false, 600, GameExitKind.Confirmed)]  // ran for ten minutes
    [InlineData(false, false, 2, GameExitKind.Unconfirmed)]  // vanished at once: crash or untracked hand-off
    [InlineData(true, false, 180, GameExitKind.NeverStarted)]
    public void Exit_classification(bool neverAppeared, bool window, double seconds, GameExitKind expected) =>
        Assert.Equal(expected, GameExit.Classify(neverAppeared, window, TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void Children_of_an_exited_launcher_are_followed_but_not_children_of_a_reused_pid()
    {
        long parentCreated = new DateTime(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc).ToFileTimeUtc();
        long goneAt = parentCreated + TimeSpan.FromSeconds(2).Ticks;
        // Started by the launcher just before it quit.
        Assert.True(GameProcessTracker.IsChildOf(parentCreated + TimeSpan.FromSeconds(1).Ticks, parentCreated, goneAt));
        // Alive parent: any later child.
        Assert.True(GameProcessTracker.IsChildOf(parentCreated + TimeSpan.FromMinutes(5).Ticks, parentCreated, 0));
        // Older than the parent: the parent pid was reused.
        Assert.False(GameProcessTracker.IsChildOf(parentCreated - 1, parentCreated, 0));
        // Created long after the launcher was gone: belongs to whatever reused its pid.
        Assert.False(GameProcessTracker.IsChildOf(goneAt + TimeSpan.FromSeconds(30).Ticks, parentCreated, goneAt));
    }

    [Fact]
    public void Tracker_follows_a_launcher_that_hands_off_and_exits()
    {
        // cmd starts a long-lived child (ping) and exits at once: the session must keep running.
        var psi = new ProcessStartInfo("cmd.exe", "/c start \"\" /b ping -n 8 127.0.0.1 >nul") { UseShellExecute = false, CreateNoWindow = true };
        using var p = Process.Start(psi)!;
        using var t = new GameProcessTracker(p.Id, null);
        p.WaitForExit(5000);
        Thread.Sleep(2500);
        Assert.False(t.HasExited, "the hand-off child should keep the session alive");
        Assert.Contains(t.TrackedPids, pid => pid != (uint)p.Id);
        foreach (var pid in t.TrackedPids) { try { Process.GetProcessById((int)pid).Kill(); } catch { } }
        var deadline = DateTime.UtcNow.AddSeconds(6);
        while (!t.HasExited && DateTime.UtcNow < deadline) Thread.Sleep(100);
        Assert.True(t.HasExited);
        Assert.Equal(GameExitKind.Unconfirmed, t.ExitKind); // no window and only a few seconds: not taken as a game exit
    }

    // ---------- Return to launcher ----------

    [Fact]
    public void A_window_that_appears_because_the_game_closed_does_not_block_the_return()
    {
        var w = new ReturnWatch();
        for (int i = 0; i < 40; i++) w.Tick(ForegroundOwner.Game, gameAlive: true, 0.25);
        for (int i = 0; i < 20; i++) w.Tick(ForegroundOwner.Other, gameAlive: false, 0.25); // browser surfaced at exit
        Assert.False(w.UserBusyElsewhere);
        Assert.Equal(ReturnAction.Activate, ReturnPolicy.Decide(true, GameExitKind.Confirmed, w.UserBusyElsewhere, ForegroundOwner.Other));
    }

    [Fact]
    public void Switching_to_another_app_while_the_game_runs_keeps_VN_Library_behind()
    {
        var w = new ReturnWatch();
        w.Tick(ForegroundOwner.Game, true, 0.25);
        for (int i = 0; i < 4; i++) w.Tick(ForegroundOwner.Other, true, 0.25);
        Assert.False(w.UserBusyElsewhere); // a second isn't "using" it yet
        for (int i = 0; i < 8; i++) w.Tick(ForegroundOwner.Other, true, 0.25);
        Assert.True(w.UserBusyElsewhere);
        Assert.Equal(ReturnAction.StayBehind, ReturnPolicy.Decide(true, GameExitKind.Confirmed, w.UserBusyElsewhere, ForegroundOwner.Other));
        // Back in the game: the user is playing again.
        w.Tick(ForegroundOwner.Game, true, 0.25);
        Assert.False(w.UserBusyElsewhere);
    }

    [Fact]
    public void Return_policy_respects_the_setting_and_unconfirmed_exits()
    {
        Assert.Equal(ReturnAction.None, ReturnPolicy.Decide(false, GameExitKind.Confirmed, false, ForegroundOwner.Shell));
        Assert.Equal(ReturnAction.None, ReturnPolicy.Decide(true, GameExitKind.Unconfirmed, false, ForegroundOwner.Shell));
        Assert.Equal(ReturnAction.None, ReturnPolicy.Decide(true, GameExitKind.NeverStarted, false, ForegroundOwner.None));
        Assert.Equal(ReturnAction.Activate, ReturnPolicy.Decide(true, GameExitKind.Confirmed, false, ForegroundOwner.Shell));
        Assert.Equal(ReturnAction.Activate, ReturnPolicy.Decide(true, GameExitKind.Confirmed, true, ForegroundOwner.Steam));
        Assert.Equal(ReturnAction.None, ReturnPolicy.Decide(true, GameExitKind.Confirmed, false, ForegroundOwner.Launcher));
    }

    [Fact]
    public void Typing_in_another_app_after_the_game_closed_keeps_VN_Library_behind()
    {
        // The other app surfaced when the game closed, but the user then clicked or typed in it.
        Assert.Equal(ReturnAction.StayBehind, ReturnPolicy.Decide(true, GameExitKind.Confirmed, false, ForegroundOwner.Other, inputAfterGameGone: true));
        // Quitting with the controller leaves no keyboard/mouse input: VN Library returns.
        Assert.Equal(ReturnAction.Activate, ReturnPolicy.Decide(true, GameExitKind.Confirmed, false, ForegroundOwner.Other, inputAfterGameGone: false));
        // On the desktop or nothing in front, input doesn't block the return.
        Assert.Equal(ReturnAction.Activate, ReturnPolicy.Decide(true, GameExitKind.Confirmed, false, ForegroundOwner.Shell, inputAfterGameGone: true));
        Assert.True(ReturnPolicy.TickAfter(5000, 4000));
        Assert.False(ReturnPolicy.TickAfter(4000, 5000));
        Assert.True(ReturnPolicy.TickAfter(10, 0xFFFF_FF00)); // across wrap-around
    }

    [Fact]
    public void Launcher_used_during_the_game_is_remembered()
    {
        var w = new ReturnWatch();
        w.Tick(ForegroundOwner.Game, true, 0.25);
        Assert.False(w.LauncherUsedDuringGame);
        w.Tick(ForegroundOwner.Launcher, true, 0.25);
        Assert.True(w.LauncherUsedDuringGame);
    }

    [Fact]
    public void New_settings_default_on_and_round_trip()
    {
        var s = new AppSettings();
        Assert.True(s.ControllerNavigation);
        Assert.True(s.ReturnToLauncherOnExit);
        var json = System.Text.Json.JsonSerializer.Serialize(new AppSettings { ReturnToLauncherOnExit = false });
        var back = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(json)!;
        Assert.False(back.ReturnToLauncherOnExit);
        // Settings saved by v1.13 (no new keys) get the defaults.
        Assert.True(System.Text.Json.JsonSerializer.Deserialize<AppSettings>("{\"tiltEnabled\":true}")!.ReturnToLauncherOnExit);
    }
}
