using VNLibrary.Core.Launch;
using Xunit;

namespace VNLibrary.Tests;

/// <summary>v1.38 focus arbiter: when the launcher takes input while a launched game is around, and which window it puts right.</summary>
public class V138FocusTests
{
    private static FocusSample S(double now, ForegroundOwner owner, bool alive = true, bool shown = false, bool minimized = false,
        bool covers = false, bool topmost = false, bool hung = false, bool input = false) =>
        new(now, owner, alive, shown, minimized, covers, topmost, hung, input);

    /// <summary>A game that has shown its window and is being played at <paramref name="now"/>.</summary>
    private static FocusArbiter Playing(double now = 10)
    {
        var a = new FocusArbiter(0);
        a.Decide(S(now, ForegroundOwner.Game, shown: true));
        return a;
    }

    [Fact]
    public void Presses_are_held_while_the_game_is_starting_and_released_when_the_wait_runs_out()
    {
        var a = new FocusArbiter(0);
        Assert.Equal(LauncherInput.HoldStarting, a.Decide(S(0.5, ForegroundOwner.Launcher, alive: false)).Input); // Steam hasn't started a process yet
        Assert.Equal(LauncherInput.HoldStarting, a.Decide(S(3, ForegroundOwner.Launcher)).Input);
        Assert.Equal(LauncherInput.Accept, a.Decide(S(FocusArbiter.StartHold.TotalSeconds + 0.1, ForegroundOwner.Launcher)).Input);
    }

    [Fact]
    public void A_game_window_that_opens_while_the_launcher_is_still_in_front_gets_the_foreground_and_is_not_rearranged()
    {
        var a = new FocusArbiter(0);
        a.Decide(S(1, ForegroundOwner.Launcher));
        var d = a.Decide(S(2, ForegroundOwner.Launcher, shown: true, covers: true, topmost: true));
        Assert.Equal(FocusAction.HandForegroundToGame, d.Action);
        Assert.Equal(LauncherInput.HoldStarting, d.Input);
        // Only once; meanwhile presses stay held and the arriving window is left alone.
        d = a.Decide(S(2.25, ForegroundOwner.Launcher, shown: true, covers: true, topmost: true));
        Assert.Equal(FocusAction.None, d.Action);
        Assert.Equal(LauncherInput.HoldStarting, d.Input);
        // A game that never comes to the front: after the settle time the usual rules apply (here: covered).
        d = a.Decide(S(2 + FocusArbiter.StartSettle.TotalSeconds + 0.1, ForegroundOwner.Launcher, shown: true, covers: true, topmost: true));
        Assert.Equal(FocusAction.PutGameBehindLauncher, d.Action);
    }

    [Fact]
    public void Presses_are_held_between_the_game_window_closing_and_its_processes_going()
    {
        var a = Playing();
        var d = a.Decide(S(11, ForegroundOwner.Launcher)); // window gone, processes alive
        Assert.Equal(LauncherInput.HoldClosing, d.Input);
        Assert.Equal(FocusAction.None, d.Action);
        Assert.Equal(11, a.WindowGoneAt);
        Assert.Equal(LauncherInput.HoldClosing, a.Decide(S(15, ForegroundOwner.Launcher)).Input);
        Assert.Equal(LauncherInput.Accept, a.Decide(S(11 + FocusArbiter.CloseHold.TotalSeconds + 0.1, ForegroundOwner.Launcher)).Input); // a helper that never exits
    }

    [Fact]
    public void A_window_that_comes_back_ends_the_closing_hold()
    {
        var a = Playing();
        a.Decide(S(11, ForegroundOwner.Launcher));
        Assert.Equal(LauncherInput.Accept, a.Decide(S(12, ForegroundOwner.Launcher, shown: true)).Input); // e.g. a title change re-created it
        Assert.Null(a.WindowGoneAt);
    }

    [Fact]
    public void Switching_to_the_launcher_by_hand_while_the_game_shows_is_normal_use()
    {
        var a = Playing();
        var d = a.Decide(S(20, ForegroundOwner.Launcher, shown: true));
        Assert.Equal(LauncherInput.Accept, d.Input);
        Assert.Equal(FocusAction.None, d.Action);
        Assert.Equal(LauncherInput.Accept, a.Decide(S(21, ForegroundOwner.Launcher, minimized: true)).Input);
    }

    [Fact]
    public void A_game_window_drawn_over_the_active_launcher_is_put_behind_it_and_nothing_is_operated_blind()
    {
        var a = Playing();
        var d = a.Decide(S(20, ForegroundOwner.Launcher, shown: true, covers: true, topmost: true));
        Assert.Equal(LauncherInput.HoldCovered, d.Input);
        Assert.Equal(FocusAction.PutGameBehindLauncher, d.Action);
        // Moved: the next sample is clear and input is accepted.
        Assert.Equal(LauncherInput.Accept, a.Decide(S(20.25, ForegroundOwner.Launcher, shown: true)).Input);
    }

    [Fact]
    public void A_window_that_keeps_coming_back_on_top_stops_being_moved_but_input_stays_held()
    {
        var a = Playing();
        for (int i = 0; i < FocusArbiter.MaxReorders; i++)
            Assert.Equal(FocusAction.PutGameBehindLauncher, a.Decide(S(20 + i, ForegroundOwner.Launcher, shown: true, covers: true, topmost: true)).Action);
        // Can't be moved (not responding, elevated): the launcher is lifted above it once, and input stays held while covered.
        Assert.Equal(FocusAction.RaiseLauncherAboveGame, a.Decide(S(29, ForegroundOwner.Launcher, shown: true, covers: true, topmost: true)).Action);
        var d = a.Decide(S(30, ForegroundOwner.Launcher, shown: true, covers: true, topmost: true));
        Assert.Equal(FocusAction.None, d.Action);
        Assert.Equal(LauncherInput.HoldCovered, d.Input);
        // Playing the game again resets the count.
        a.Decide(S(31, ForegroundOwner.Game, shown: true, topmost: true));
        Assert.Equal(FocusAction.PutGameBehindLauncher, a.Decide(S(32, ForegroundOwner.Launcher, shown: true, covers: true, topmost: true)).Action);
    }

    [Fact]
    public void A_display_change_that_moves_the_foreground_to_the_launcher_hands_it_back_to_the_game()
    {
        var a = Playing(10);
        a.DisplayChanged(10.2);
        var d = a.Decide(S(10.4, ForegroundOwner.Launcher, shown: true, covers: true, topmost: true));
        Assert.Equal(LauncherInput.HoldHandBack, d.Input);
        Assert.Equal(FocusAction.HandForegroundToGame, d.Action);
        Assert.Equal(1, a.HandBacks);
    }

    [Fact]
    public void A_second_display_message_for_the_same_change_does_not_forget_that_the_game_was_being_played()
    {
        var a = Playing(10);
        a.DisplayChanged(10.2);
        a.Decide(S(10.4, ForegroundOwner.Launcher, shown: true)); // hand back 1
        a.DisplayChanged(12);                                      // Windows is still rearranging
        Assert.Equal(FocusAction.HandForegroundToGame, a.Decide(S(12.2, ForegroundOwner.Launcher, shown: true)).Action);
        // Twice is the limit: after that the launcher keeps the foreground and is used normally.
        var d = a.Decide(S(12.6, ForegroundOwner.Launcher, shown: true));
        Assert.Equal(FocusAction.None, d.Action);
        Assert.Equal(LauncherInput.Accept, d.Input);
    }

    [Fact]
    public void A_game_that_stopped_responding_after_a_display_change_is_put_behind_the_launcher_instead()
    {
        var a = Playing(10);
        a.DisplayChanged(10.2);
        var d = a.Decide(S(10.4, ForegroundOwner.Launcher, shown: true, covers: true, topmost: true, hung: true));
        Assert.Equal(FocusAction.PutGameBehindLauncher, d.Action);
        Assert.Equal(LauncherInput.HoldCovered, d.Input);
        Assert.Contains("responding", d.Why);
        Assert.Equal(0, a.HandBacks);
    }

    [Fact]
    public void Switching_to_the_launcher_by_keyboard_or_mouse_after_a_display_change_is_respected()
    {
        var a = Playing(10);
        a.DisplayChanged(10.2);
        var d = a.Decide(S(11, ForegroundOwner.Launcher, shown: true, input: true));
        Assert.Equal(FocusAction.None, d.Action);
        Assert.Equal(LauncherInput.Accept, d.Input);
    }

    [Fact]
    public void A_display_change_while_the_user_was_in_the_launcher_or_long_after_playing_changes_nothing()
    {
        var a = Playing(10);
        a.Decide(S(20, ForegroundOwner.Launcher, shown: true)); // the user had already switched to the launcher
        a.DisplayChanged(20.5);
        Assert.Equal(FocusAction.None, a.Decide(S(20.7, ForegroundOwner.Launcher, shown: true)).Action);

        var b = Playing(10);
        b.DisplayChanged(10.2);
        // The launcher only comes to the front long after things settled: the user's own doing.
        Assert.Equal(FocusAction.None, b.Decide(S(10.2 + FocusArbiter.DisplaySettle.TotalSeconds + 1, ForegroundOwner.Launcher, shown: true)).Action);
    }

    [Fact]
    public void An_always_on_top_game_window_is_put_behind_the_app_the_user_switched_to_after_a_moment()
    {
        var a = Playing();
        Assert.Equal(FocusAction.None, a.Decide(S(20, ForegroundOwner.Other, shown: true, topmost: true)).Action); // just switched
        var d = a.Decide(S(20.5, ForegroundOwner.Other, shown: true, topmost: true));
        Assert.Equal(FocusAction.PutGameBehindForeground, d.Action);
        // An ordinary (not always-on-top) game window is never touched, nor a minimized one.
        var b = Playing();
        b.Decide(S(20, ForegroundOwner.Other, shown: true));
        Assert.Equal(FocusAction.None, b.Decide(S(21, ForegroundOwner.Other, shown: true)).Action);
        Assert.Equal(FocusAction.None, b.Decide(S(22, ForegroundOwner.Other, minimized: true, topmost: true)).Action);
    }

    [Fact]
    public void The_task_switcher_desktop_and_the_game_itself_never_trigger_a_window_move()
    {
        var a = Playing();
        foreach (var owner in new[] { ForegroundOwner.Shell, ForegroundOwner.None, ForegroundOwner.Game })
            for (int i = 0; i < 8; i++)
                Assert.Equal(FocusAction.None, a.Decide(S(20 + i, owner, shown: true, topmost: true)).Action);
    }

    [Fact]
    public void Once_the_game_is_gone_the_launcher_resumes_at_once_without_waiting_for_the_session_end()
    {
        // v1.60.1 (real Steam sessions: RunningAppID stayed set 3-6 s after the processes were gone, and presses were dropped while
        // "Game closed" was already shown). Processes still exiting hold; processes gone resume once, then accept.
        var a = Playing();
        Assert.Equal(LauncherInput.HoldClosing, a.Decide(S(11, ForegroundOwner.Launcher)).Input);
        var d = a.Decide(S(11.5, ForegroundOwner.Launcher, alive: false));
        Assert.Equal(LauncherInput.Accept, d.Input);
        Assert.Equal(FocusAction.ResumeLauncher, d.Action);
        d = a.Decide(S(11.75, ForegroundOwner.Launcher, alive: false));
        Assert.Equal(LauncherInput.Accept, d.Input);
        Assert.Equal(FocusAction.None, d.Action);
    }

    [Fact]
    public void The_game_closing_behind_another_app_resumes_only_when_the_launcher_is_in_front()
    {
        var a = Playing();
        var d = a.Decide(S(11, ForegroundOwner.Other, alive: false));
        Assert.Equal(FocusAction.None, d.Action); // never takes the foreground from the app the user chose
        Assert.Equal(FocusAction.ResumeLauncher, a.Decide(S(14, ForegroundOwner.Launcher, alive: false)).Action);
    }

    [Fact]
    public void The_in_game_overlay_in_front_never_rearranges_the_game_or_holds_its_input()
    {
        var a = Playing();
        for (int i = 0; i < 6; i++)
        {
            var d = a.Decide(S(11 + i, ForegroundOwner.Overlay, shown: true, covers: true, topmost: true));
            Assert.Equal(LauncherInput.Accept, d.Input);
            Assert.Equal(FocusAction.None, d.Action);
        }
        var w = new ReturnWatch();
        for (int i = 0; i < 20; i++) w.Tick(ForegroundOwner.Overlay, gameAlive: true, 0.25);
        Assert.False(w.UserBusyElsewhere);
        Assert.False(w.LauncherUsedDuringGame);
    }

    [Fact]
    public void Return_watch_ignores_the_closing_gap()
    {
        // The app passes "playing" = alive and window not gone. Another app in front during the gap is not "busy elsewhere",
        // and the launcher in front during the gap is not "used during the game".
        var w = new ReturnWatch();
        for (int i = 0; i < 20; i++) w.Tick(ForegroundOwner.Other, gameAlive: false, 0.25);
        Assert.False(w.UserBusyElsewhere);
        w.Tick(ForegroundOwner.Launcher, gameAlive: false, 0.25);
        Assert.False(w.LauncherUsedDuringGame);
    }
}

/// <summary>v1.38 OLED Black colour mapping.</summary>
public class V138OledTests
{
    private static (byte R, byte G, byte B) Map(string hex)
    {
        var c = VNLibrary.Core.Models.TvAppearance.Parse(hex);
        var m = VNLibrary.Core.Models.TvAppearance.OledMap(0xFF, c.R, c.G, c.B);
        return (m.R, m.G, m.B);
    }

    [Fact]
    public void The_page_background_is_true_black_and_titles_are_pure_white()
    {
        Assert.Equal((0, 0, 0), Map("#0B0809"));
        Assert.Equal((0, 0, 0), Map("#100C0E"));
        Assert.Equal((255, 255, 255), Map("#F8F1EC"));
    }

    [Fact]
    public void Every_colour_becomes_neutral_and_raised_surfaces_stay_just_above_black()
    {
        foreach (var hex in new[] { "#1A1416", "#2A1D21", "#EADFD9", "#E2D6D0", "#F2A488", "#8EC5FF", "#3A2A2F" })
        {
            var (r, g, b) = Map(hex);
            Assert.True(r == g && g == b, hex);
        }
        Assert.InRange(Map("#1A1416").R, 1, 12);
        Assert.InRange(Map("#2A1D21").R, 8, 24);
        Assert.True(Map("#1A1416").R < Map("#2A1D21").R);
    }

    [Fact]
    public void Metadata_and_synopsis_text_is_a_readable_neutral_grey_on_black()
    {
        foreach (var hex in new[] { "#EADFD9", "#E2D6D0" })
        {
            var c = Map(hex);
            Assert.InRange(c.R, 160, 215); // grey, clearly below the white titles
            Assert.True(VNLibrary.Core.Models.TvAppearance.Contrast(c, (0, 0, 0)) >= 7, hex);
        }
    }

    [Fact]
    public void Alpha_is_kept_so_scrims_and_outlines_stay_what_they_were()
    {
        var m = VNLibrary.Core.Models.TvAppearance.OledMap(0x8C, 0x15, 0x0F, 0x11);
        Assert.Equal(0x8C, m.A);
        Assert.Equal(m.R, m.B);
    }
}
