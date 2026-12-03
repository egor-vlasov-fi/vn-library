using VNLibrary.Core.Input;
using VNLibrary.Core.Models;

namespace VNLibrary.Tests;

public sealed class FakeSink : IInputSink
{
    public List<string> Events { get; } = new();
    public HashSet<ushort> KeysDown { get; } = new();
    public HashSet<MouseButton> MouseDown { get; } = new();
    public int MovedX, MovedY;
    public int LastError => 0;

    public void Key(ushort vk, bool down)
    {
        Events.Add($"key {vk:X2} {(down ? "down" : "up")}");
        if (down) KeysDown.Add(vk); else KeysDown.Remove(vk);
    }
    public void Mouse(MouseButton b, bool down)
    {
        Events.Add($"mouse {b} {(down ? "down" : "up")}");
        if (down) MouseDown.Add(b); else MouseDown.Remove(b);
    }
    public void Wheel(int delta) => Events.Add($"wheel {delta}");
    public void MoveCursor(int dx, int dy) { MovedX += dx; MovedY += dy; }
    public bool NothingHeld => KeysDown.Count == 0 && MouseDown.Count == 0;
}

public class RemapEngineTests
{
    private const double Dt = 0.004;
    private static GamepadSnapshot Pad(params PadButton[] buttons) =>
        new(true, buttons.Aggregate(0UL, (m, b) => m | GamepadSnapshot.Bit(b)), 0, 0, 0, 0, 0, 0);

    private static (RemapEngine, FakeSink) Make(ControllerProfile? p = null)
    {
        var sink = new FakeSink();
        return (new RemapEngine(sink, p ?? ControllerProfile.CreateStarter()), sink);
    }

    [Fact]
    public void Starter_profile_south_clicks_east_escapes_dpad_arrows()
    {
        var (e, s) = Make();
        e.Update(Pad(), true, Dt);
        e.Update(Pad(PadButton.South), true, Dt);
        Assert.Contains(MouseButton.Left, s.MouseDown);
        e.Update(Pad(), true, Dt);
        Assert.Empty(s.MouseDown);

        e.Update(Pad(PadButton.Start), true, Dt); // Menu = Esc tap (B is a right click since v1.7)
        Assert.Equal(["key 1B down"], s.Events.Skip(2).ToList());
        e.Update(Pad(), true, RemapEngine.TapHoldSeconds);
        Assert.Equal(["key 1B down", "key 1B up"], s.Events.Skip(2).ToList());

        e.Update(Pad(PadButton.DpadDown), true, Dt);
        Assert.Contains(ControllerProfile.VK_DOWN, s.KeysDown);
        e.Update(Pad(), true, Dt);
        Assert.True(s.NothingHeld);
    }

    [Fact]
    public void Focus_loss_releases_held_inputs_and_requires_fresh_press()
    {
        var (e, s) = Make();
        e.Update(Pad(), true, Dt);
        e.Update(Pad(PadButton.DpadDown, PadButton.South), true, Dt);
        Assert.Contains(ControllerProfile.VK_DOWN, s.KeysDown);
        Assert.Contains(MouseButton.Left, s.MouseDown);

        // Alt+Tab away while still holding
        e.Update(Pad(PadButton.DpadDown, PadButton.South), false, Dt);
        Assert.True(s.NothingHeld);

        // Back in the game, still holding: nothing must be re-injected
        var count = s.Events.Count;
        e.Update(Pad(PadButton.DpadDown, PadButton.South), true, Dt);
        e.Update(Pad(PadButton.DpadDown, PadButton.South), true, Dt);
        Assert.Equal(count, s.Events.Count);
        Assert.True(s.NothingHeld);

        // Release and press again: works
        e.Update(Pad(), true, Dt);
        e.Update(Pad(PadButton.DpadDown), true, Dt);
        Assert.Contains(ControllerProfile.VK_DOWN, s.KeysDown);
    }

    [Fact]
    public void Disconnect_releases_everything_and_reconnect_requires_fresh_press()
    {
        var (e, s) = Make();
        e.Update(Pad(), true, Dt);
        e.Update(Pad(PadButton.DpadLeft), true, Dt);
        Assert.Contains(ControllerProfile.VK_LEFT, s.KeysDown);
        e.Update(GamepadSnapshot.Disconnected, true, Dt);
        Assert.True(s.NothingHeld);
        e.Update(Pad(PadButton.DpadLeft), true, Dt);
        Assert.True(s.NothingHeld);
    }

    [Fact]
    public void Buttons_held_when_session_starts_are_ignored_until_released()
    {
        var (e, s) = Make();
        e.Update(Pad(PadButton.South), true, Dt);
        Assert.Empty(s.Events);
        e.Update(Pad(), true, Dt);
        e.Update(Pad(PadButton.South), true, Dt);
        Assert.Contains(MouseButton.Left, s.MouseDown);
    }

    [Fact]
    public void Shutdown_releases_and_ignores_later_updates()
    {
        var (e, s) = Make();
        e.Update(Pad(), true, Dt);
        e.Update(Pad(PadButton.DpadUp), true, Dt);
        e.Shutdown();
        Assert.True(s.NothingHeld);
        e.Update(Pad(), true, Dt);
        e.Update(Pad(PadButton.DpadUp), true, Dt);
        Assert.True(s.NothingHeld);
    }

    [Fact]
    public void Profile_change_releases_held_keys()
    {
        var (e, s) = Make();
        e.Update(Pad(), true, Dt);
        e.Update(Pad(PadButton.DpadUp), true, Dt);
        e.SetProfile(ControllerProfile.CreateStarter());
        Assert.True(s.NothingHeld);
    }

    [Fact]
    public void Two_buttons_holding_the_same_key_release_only_when_both_are_up()
    {
        var p = new ControllerProfile
        {
            Bindings = { new(PadButton.DpadDown, BindingAction.KeyHold, 0x28), new(PadButton.West, BindingAction.KeyHold, 0x28) },
        };
        var (e, s) = Make(p);
        e.Update(Pad(), true, Dt);
        e.Update(Pad(PadButton.DpadDown), true, Dt);
        e.Update(Pad(PadButton.DpadDown, PadButton.West), true, Dt);
        e.Update(Pad(PadButton.West), true, Dt);
        Assert.Contains((ushort)0x28, s.KeysDown);
        e.Update(Pad(), true, Dt);
        Assert.True(s.NothingHeld);
        Assert.Equal(1, s.Events.Count(x => x == "key 28 down"));
    }

    [Fact]
    public void Triggers_act_as_buttons_with_threshold()
    {
        var p = new ControllerProfile { Bindings = { new(PadButton.RightTrigger, BindingAction.KeyHold, 0x11) } };
        var (e, s) = Make(p);
        e.Update(Pad(), true, Dt);
        e.Update(new GamepadSnapshot(true, 0, 0, 0, 0, 0, 0, 0.3f), true, Dt);
        Assert.Empty(s.KeysDown);
        e.Update(new GamepadSnapshot(true, 0, 0, 0, 0, 0, 0, 0.8f), true, Dt);
        Assert.Contains((ushort)0x11, s.KeysDown);
    }

    [Fact]
    public void Wheel_scrolls_once_then_repeats_while_held()
    {
        var (e, s) = Make();
        e.Update(Pad(), true, Dt);
        e.Update(Pad(PadButton.LeftShoulder), true, Dt);
        Assert.Single(s.Events, "wheel 120");
        for (int i = 0; i < 100; i++) e.Update(Pad(PadButton.LeftShoulder), true, 0.01); // 1 s held
        var n = s.Events.Count(x => x == "wheel 120");
        Assert.InRange(n, 6, 9); // 1 + (1.0 - 0.4) / 0.09
        e.Update(Pad(), true, Dt);
        e.Update(Pad(), true, 1);
        Assert.Equal(n, s.Events.Count(x => x == "wheel 120"));
    }

    [Fact]
    public void Right_stick_moves_cursor_outside_dead_zone_only()
    {
        var (e, s) = Make();
        e.Update(Pad(), true, Dt);
        for (int i = 0; i < 50; i++) e.Update(new GamepadSnapshot(true, 0, 0, 0, 0.1f, 0.1f, 0, 0), true, 0.01);
        Assert.Equal(0, s.MovedX);
        for (int i = 0; i < 100; i++) e.Update(new GamepadSnapshot(true, 0, 0, 0, 1f, 0, 0, 0), true, 0.01);
        Assert.InRange(s.MovedX, 1350, 1401); // ~1400 px/s at full deflection for 1 s
        Assert.Equal(0, s.MovedY);
        // Not foreground: no movement
        int before = s.MovedX;
        e.Update(new GamepadSnapshot(true, 0, 0, 0, 1f, 0, 0, 0), false, 0.5);
        Assert.Equal(before, s.MovedX);
    }

    [Theory]
    [InlineData(0.17, 0, 0.18, 0)]
    [InlineData(1.0, 0, 0.18, 1000)]
    [InlineData(0.59, 0, 0.18, 250)]
    public void Stick_velocity_curve(double x, double y, double dz, double expectedVx)
    {
        var (vx, _) = RemapEngine.StickVelocity(x, y, dz, 1000);
        Assert.Equal(expectedVx, vx, 0);
    }
}
