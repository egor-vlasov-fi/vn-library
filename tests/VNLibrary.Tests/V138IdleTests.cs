using VNLibrary.Core.Models;
using Xunit;

namespace VNLibrary.Tests;

/// <summary>v1.38 TV idle screen: when it comes up, what wakes it, and when the display is kept awake.</summary>
public class V138IdleTests
{
    private static readonly IdleContext Tv = new(Enabled: true, Fullscreen: true, Foreground: true, GameRunning: false);

    [Fact]
    public void Comes_up_after_the_delay_without_input_and_not_before()
    {
        var s = new IdleScreen(0);
        Assert.Equal(IdleChange.None, s.Tick(1, Tv, 1));
        Assert.Equal(IdleChange.None, s.Tick(59, Tv, 1));
        Assert.Equal(IdleChange.Show, s.Tick(61, Tv, 1));
        Assert.True(s.Showing);
    }

    [Fact]
    public void Any_input_restarts_the_count_and_controller_input_counts_like_any_other()
    {
        var s = new IdleScreen(0);
        s.Tick(1, Tv, 1);
        Assert.False(s.Input(50)); // a controller press while awake: passed on, timer reset
        Assert.Equal(IdleChange.None, s.Tick(100, Tv, 1));
        Assert.Equal(IdleChange.Show, s.Tick(111, Tv, 1));
    }

    [Fact]
    public void The_first_input_only_wakes_and_is_swallowed_the_next_one_is_passed_on()
    {
        var s = new IdleScreen(0);
        s.Tick(1, Tv, 1); s.Tick(61, Tv, 1);
        Assert.True(s.Input(70));  // wakes; must not reach the launcher
        Assert.False(s.Showing);
        Assert.False(s.Input(71)); // normal input again
        Assert.Equal(IdleChange.None, s.Tick(72, Tv, 1));
    }

    [Fact]
    public void The_clock_moves_about_every_fifteen_seconds()
    {
        var s = new IdleScreen(0);
        s.Tick(1, Tv, 1); s.Tick(61, Tv, 1);
        Assert.Equal(IdleChange.None, s.Tick(70, Tv, 1));
        Assert.Equal(IdleChange.Move, s.Tick(76, Tv, 1));
        Assert.Equal(IdleChange.None, s.Tick(80, Tv, 1));
        Assert.Equal(IdleChange.Move, s.Tick(91, Tv, 1));
        Assert.Equal(2, s.Moves);
    }

    [Theory]
    [InlineData(false, true, true, false)]  // switched off
    [InlineData(true, false, true, false)]  // Desktop Mode
    [InlineData(true, true, false, false)]  // another app in front
    [InlineData(true, true, true, true)]    // a game is running
    public void Never_comes_up_and_never_keeps_the_display_awake_outside_the_fullscreen_launcher_in_front(bool enabled, bool tv, bool fg, bool game)
    {
        var s = new IdleScreen(0);
        var ctx = new IdleContext(enabled, tv, fg, game);
        for (int t = 1; t < 600; t += 5) Assert.Equal(IdleChange.None, s.Tick(t, ctx, 1));
        Assert.False(s.Showing);
        Assert.False(s.KeepDisplayAwake);
    }

    [Fact]
    public void The_display_is_kept_awake_in_the_launcher_and_under_the_idle_screen_and_released_for_a_game()
    {
        var s = new IdleScreen(0);
        s.Tick(1, Tv, 1);
        Assert.True(s.KeepDisplayAwake);
        s.Tick(61, Tv, 1);
        Assert.True(s.Showing && s.KeepDisplayAwake);
        // a game starts: the idle screen goes (nothing swallowed) and the request is dropped
        Assert.Equal(IdleChange.Hide, s.Tick(62, Tv with { GameRunning = true }, 1));
        Assert.False(s.KeepDisplayAwake);
        // back in the launcher: the count starts afresh
        Assert.Equal(IdleChange.None, s.Tick(4000, Tv, 1));
        Assert.True(s.KeepDisplayAwake);
        Assert.Equal(IdleChange.None, s.Tick(4050, Tv, 1));
        Assert.Equal(IdleChange.Show, s.Tick(4061, Tv, 1));
    }

    [Fact]
    public void Each_move_goes_to_a_different_place_and_stays_inside_the_safe_area()
    {
        for (int seed = 0; seed < 40; seed++)
            for (int move = 0; move < 60; move++)
            {
                var (x, y) = IdleScreen.Place(move, seed, 1920, 1080, 620, 260, 96);
                Assert.InRange(x, 96, 1920 - 620 - 96);
                Assert.InRange(y, 96, 1080 - 260 - 96);
                if (move > 0) Assert.NotEqual(IdleScreen.Cell(move - 1, seed), IdleScreen.Cell(move, seed));
            }
        // over a while every part of the screen is visited
        Assert.Equal(9, Enumerable.Range(0, 200).Select(m => IdleScreen.Cell(m, 3)).Distinct().Count());
    }

    [Fact]
    public void Delays_one_and_two_minutes_are_presets_and_a_custom_value_is_kept_within_limits()
    {
        Assert.True(IdleScreen.IsPreset(1) && IdleScreen.IsPreset(2) && !IdleScreen.IsPreset(5));
        Assert.Equal(1, IdleScreen.DefaultMinutes);
        Assert.Equal(7.5, IdleScreen.ClampMinutes(7.5));
        Assert.Equal(IdleScreen.MaxMinutes, IdleScreen.ClampMinutes(9999));
        Assert.Equal(IdleScreen.DefaultMinutes, IdleScreen.ClampMinutes(double.NaN));
        Assert.Equal("1 minute", IdleScreen.Label(1));
        Assert.Equal("10 minutes", IdleScreen.Label(10));
    }
}
