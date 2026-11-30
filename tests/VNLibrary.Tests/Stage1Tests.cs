using System.Diagnostics;
using VNLibrary.Core.Input;
using VNLibrary.Core.Launch;
using VNLibrary.Core.Models;
using VNLibrary.Core.Storage;

namespace VNLibrary.Tests;

public class StarterProfileV2Tests
{
    private static GamepadSnapshot Sticks(float lx, float ly, float rx, float ry) => new(true, 0, lx, ly, rx, ry, 0, 0);

    [Fact]
    public void Starter_profile_maps_menu_to_esc_tap_and_enables_both_sticks()
    {
        var p = ControllerProfile.CreateStarter();
        Assert.Equal(3, p.Version);
        Assert.True(p.LeftStickMouse);
        Assert.True(p.RightStickMouse);
        var menu = Assert.Single(p.Bindings, b => b.Button == PadButton.Start);
        Assert.Equal(BindingAction.KeyTap, menu.Action);
        Assert.Equal(ControllerProfile.VK_ESCAPE, menu.VirtualKey);
        // v1 starter bindings are unchanged
        Assert.Contains(p.Bindings, b => b.Button == PadButton.South && b.Action == BindingAction.MouseLeft);
        Assert.Contains(p.Bindings, b => b.Button == PadButton.East && b.Action == BindingAction.KeyTap && b.VirtualKey == ControllerProfile.VK_ESCAPE);
        Assert.Contains(p.Bindings, b => b.Button == PadButton.DpadUp && b.Action == BindingAction.KeyHold && b.VirtualKey == ControllerProfile.VK_UP);

        var sink = new FakeSink();
        var e = new RemapEngine(sink, p);
        e.Update(new GamepadSnapshot(true, 0, 0, 0, 0, 0, 0, 0), true, 0.004);
        e.Update(new GamepadSnapshot(true, GamepadSnapshot.Bit(PadButton.Start), 0, 0, 0, 0, 0, 0), true, 0.004);
        Assert.Equal(["key 1B down"], sink.Events); // held briefly so frame-polling engines see it
        e.Update(new GamepadSnapshot(true, 0, 0, 0, 0, 0, 0, 0), true, RemapEngine.TapHoldSeconds);
        Assert.Equal(["key 1B down", "key 1B up"], sink.Events);
        Assert.True(sink.NothingHeld);
    }

    [Fact]
    public void V1_profile_file_upgrades_without_changing_behavior()
    {
        using var t = new TempDir();
        var store = new LibraryStore(new AppPaths(t.Path));
        var id = Guid.NewGuid();
        // Exactly what v1 wrote (customized: speed 2000, North = Enter).
        File.WriteAllText(store.ProfilePath(id), """
            { "version": 1, "bindings": [
                { "button": "South", "action": "MouseLeft", "virtualKey": 0 },
                { "button": "North", "action": "KeyTap", "virtualKey": 13 } ],
              "rightStickMouse": true, "stickDeadZone": 0.2, "stickSpeed": 2000, "triggerThreshold": 0.5 }
            """);
        var p = store.LoadProfile(id);
        Assert.Equal(1, p.Version);
        Assert.False(p.LeftStickMouse);          // the left stick did nothing in v1
        Assert.True(p.RightStickMouse);
        Assert.Equal(2000, p.StickSpeed);
        Assert.Equal(0.2, p.StickDeadZone);
        Assert.Equal(2, p.Bindings.Count);       // Menu = Esc is not injected into a customized profile
        Assert.DoesNotContain(p.Bindings, b => b.Button == PadButton.Start);

        // Re-saving keeps it intact; only Reset to starter profile brings in the v2 defaults.
        store.SaveProfile(id, p);
        var again = store.LoadProfile(id);
        Assert.False(again.LeftStickMouse);
        Assert.Equal(2, again.Bindings.Count);
    }

    [Fact]
    public void Left_stick_moves_cursor_when_enabled()
    {
        var sink = new FakeSink();
        var e = new RemapEngine(sink, ControllerProfile.CreateStarter());
        e.Update(Sticks(0, 0, 0, 0), true, 0.01);
        for (int i = 0; i < 100; i++) e.Update(Sticks(0, 1f, 0, 0), true, 0.01);
        Assert.InRange(sink.MovedY, 1350, 1401);
        Assert.Equal(0, sink.MovedX);
    }

    [Fact]
    public void Both_sticks_use_the_stronger_input_and_never_add_up()
    {
        var sink = new FakeSink();
        var e = new RemapEngine(sink, ControllerProfile.CreateStarter());
        e.Update(Sticks(0, 0, 0, 0), true, 0.01);
        // Both fully right for 1 s: still ~1400 px, not ~2800.
        for (int i = 0; i < 100; i++) e.Update(Sticks(1f, 0, 1f, 0), true, 0.01);
        Assert.InRange(sink.MovedX, 1350, 1401);

        // Left half-way right, right stick fully down: the right stick wins entirely.
        var (vx, vy) = RemapEngine.CombinedStickVelocity(Sticks(0.5f, 0, 0, 1f), true, true, 0.18, 1000);
        Assert.Equal(0, vx, 3);
        Assert.Equal(1000, vy, 0);
        // And the other way round.
        (vx, vy) = RemapEngine.CombinedStickVelocity(Sticks(-1f, 0, 0, 0.4f), true, true, 0.18, 1000);
        Assert.Equal(-1000, vx, 0);
        Assert.Equal(0, vy, 3);
    }

    [Fact]
    public void Each_stick_can_be_turned_off()
    {
        var p = ControllerProfile.CreateStarter();
        p.LeftStickMouse = false;
        Assert.Equal((0d, 0d), RemapEngine.CombinedStickVelocity(Sticks(1f, 0, 0, 0), p.LeftStickMouse, p.RightStickMouse, 0.18, 1000));
        p.LeftStickMouse = true; p.RightStickMouse = false;
        Assert.Equal((0d, 0d), RemapEngine.CombinedStickVelocity(Sticks(0, 0, 1f, 0), p.LeftStickMouse, p.RightStickMouse, 0.18, 1000));

        var sink = new FakeSink();
        p.LeftStickMouse = false; p.RightStickMouse = false;
        var e = new RemapEngine(sink, p);
        e.Update(Sticks(0, 0, 0, 0), true, 0.01);
        for (int i = 0; i < 50; i++) e.Update(Sticks(1f, 1f, 1f, 1f), true, 0.01);
        Assert.Equal(0, sink.MovedX + sink.MovedY);
    }

    [Fact]
    public void Clone_keeps_left_stick_setting()
    {
        var p = ControllerProfile.CreateStarter();
        p.LeftStickMouse = false;
        Assert.False(p.Clone().LeftStickMouse);
    }
}

public class ButtonLabelTests
{
    [Theory]
    [InlineData(PadButton.South, "A")]
    [InlineData(PadButton.East, "B")]
    [InlineData(PadButton.West, "X")]
    [InlineData(PadButton.North, "Y")]
    [InlineData(PadButton.Start, "Menu")]
    [InlineData(PadButton.Back, "View")]
    public void Xbox_labels(PadButton b, string label) => Assert.Equal(label, PadNames.Label(b, PadLayout.Xbox));

    [Fact]
    public void Unknown_controllers_get_positional_labels()
    {
        Assert.StartsWith("South", PadNames.Label(PadButton.South, PadLayout.Generic));
        Assert.StartsWith("East", PadNames.Label(PadButton.East));
        Assert.StartsWith("Start", PadNames.Label(PadButton.Start));
        Assert.Equal("D-pad up", PadNames.Label(PadButton.DpadUp, PadLayout.Xbox));
    }

    [Theory]
    [InlineData(3, 0, PadLayout.Xbox)]        // SDL_GAMEPAD_TYPE_XBOXONE (Series X|S reports this)
    [InlineData(2, 0, PadLayout.Xbox)]
    [InlineData(6, 0, PadLayout.PlayStation)]
    [InlineData(7, 0, PadLayout.Nintendo)]
    [InlineData(1, 1, PadLayout.Xbox)]        // STANDARD with an "A" label on the south button
    [InlineData(1, 5, PadLayout.PlayStation)]
    [InlineData(0, 0, PadLayout.Generic)]
    public void Layout_from_sdl_type_and_labels(int type, int southLabel, PadLayout expected) =>
        Assert.Equal(expected, PadNames.LayoutFor(type, southLabel));

    [Fact]
    public void Stored_ids_do_not_depend_on_labels()
    {
        using var t = new TempDir();
        var store = new LibraryStore(new AppPaths(t.Path));
        var id = Guid.NewGuid();
        store.SaveProfile(id, ControllerProfile.CreateStarter());
        var json = File.ReadAllText(store.ProfilePath(id));
        Assert.Contains("\"Start\"", json);
        Assert.Contains("\"South\"", json);
        Assert.DoesNotContain("\"Menu\"", json);
    }
}

public class SteamModeModelTests
{
    [Fact]
    public void V1_steam_entries_default_to_steam_input()
    {
        using var t = new TempDir();
        var paths = new AppPaths(t.Path);
        // Verbatim shape of a v1 library.json Steam entry.
        File.WriteAllText(paths.LibraryFile, """
            { "version": 1, "entries": [ {
              "id": "8c43853a-29ab-46aa-9cec-561d21908e0f", "title": "Wonderful Everyday Down the Rabbit-Hole", "edition": "Steam",
              "description": "", "source": "Steam", "steamAppId": 658620,
              "steamInstallDir": "C:\\Steam\\steamapps\\common\\Wonderful Everyday Down the Rabbit-Hole",
              "remapperEnabled": false, "addedUtc": "2026-11-29T17:26:06.1592935Z", "effectiveWorkingDirectory": "" } ] }
            """);
        var e = Assert.Single(new LibraryStore(paths).Load());
        Assert.Equal(SteamControllerMode.SteamInput, e.SteamControllerMode);
        Assert.False(e.SteamInputDisabledConfirmed);
        Assert.False(e.UsesRemapper);
    }

    [Fact]
    public void Controller_mode_is_saved_per_edition()
    {
        using var t = new TempDir();
        var store = new LibraryStore(new AppPaths(t.Path));
        var a = new LibraryEntry { Title = "X", Source = EntrySource.Steam, SteamAppId = 1, SteamControllerMode = SteamControllerMode.VnLibrary, SteamInputDisabledConfirmed = true };
        var b = new LibraryEntry { Title = "X", Source = EntrySource.Steam, SteamAppId = 2 };
        store.Save([a, b]);
        var loaded = store.Load();
        Assert.True(loaded.Single(x => x.Id == a.Id).UsesRemapper);
        Assert.True(loaded.Single(x => x.Id == a.Id).SteamInputDisabledConfirmed);
        Assert.False(loaded.Single(x => x.Id == b.Id).UsesRemapper);
    }

    [Fact]
    public void Guide_toggles_overlay_pause_and_focus_loss_clears_it()
    {
        var g = new GuidePause();
        Assert.False(g.Update(false, true));
        Assert.True(g.Update(true, true));   // press: overlay may be open
        Assert.True(g.Update(true, true));   // still held: no toggle
        Assert.True(g.Update(false, true));
        Assert.False(g.Update(true, true));  // press again: resume
        Assert.True(g.Update(false, true) is false);
        Assert.True(g.Update(true, true));
        Assert.False(g.Update(false, false)); // Alt+Tab away clears it
        Assert.False(g.Update(false, true));
    }
}

public class SteamScopeTrackerTests
{
    private static string Ping => Path.Combine(Environment.SystemDirectory, "PING.EXE");

    private static Process StartPing(string exe) =>
        Process.Start(new ProcessStartInfo(exe, "-n 60 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true })!;

    [Fact]
    public void Scope_rule_requires_install_folder_launch_time_and_excludes_steam()
    {
        using var t = new TempDir();
        var dir = t.Sub("steamapps", "common", "Game");
        var launched = DateTime.UtcNow;
        long after = launched.AddSeconds(2).ToFileTimeUtc(), before = launched.AddMinutes(-5).ToFileTimeUtc();
        using var tr = GameProcessTracker.ForInstallFolder(dir, null, launched);
        Assert.True(tr.InFolderScope("game.exe", () => Path.Combine(dir, "game.exe"), after));
        Assert.True(tr.InFolderScope("engine.exe", () => Path.Combine(dir, "bin", "engine.exe"), after));
        Assert.False(tr.InFolderScope("game.exe", () => Path.Combine(dir, "game.exe"), before));          // already running before launch
        Assert.False(tr.InFolderScope("game.exe", () => Path.Combine(dir + "2", "game.exe"), after));      // sibling folder with same prefix
        Assert.False(tr.InFolderScope("firefox.exe", () => @"C:\Program Files\Mozilla Firefox\firefox.exe", after));
        Assert.False(tr.InFolderScope("steam.exe", () => Path.Combine(dir, "steam.exe"), after));          // Steam names never count
        Assert.False(tr.InFolderScope("gameoverlayui64.exe", () => Path.Combine(dir, "gameoverlayui64.exe"), after));
        Assert.False(tr.InFolderScope("game.exe", () => null, after));                                      // unreadable path
    }

    [Fact]
    public void Exact_override_tracks_only_that_executable()
    {
        using var t = new TempDir();
        var dir = t.Sub("Game");
        var exe = Path.Combine(dir, "bin", "real.exe");
        var launched = DateTime.UtcNow;
        long after = launched.AddSeconds(2).ToFileTimeUtc();
        using var tr = GameProcessTracker.ForInstallFolder(dir, exe, launched);
        Assert.True(tr.InFolderScope("real.exe", () => exe, after));
        Assert.False(tr.InFolderScope("launcher.exe", () => Path.Combine(dir, "launcher.exe"), after));
        Assert.False(tr.InFolderScope("real.exe", () => Path.Combine(dir, "real.exe"), after));
    }

    [Fact]
    public void Tracks_real_processes_from_the_install_folder_only()
    {
        using var t = new TempDir();
        var dir = t.Sub("steamapps", "common", "Fake Game");
        var gameExe = Path.Combine(dir, "fakegame.exe");
        File.Copy(Ping, gameExe);
        var oldGame = StartPing(gameExe);        // running before launch: out of scope
        Thread.Sleep(1500);
        var launched = DateTime.UtcNow;
        var game = StartPing(gameExe);
        var unrelated = StartPing(Ping);         // started at the same time, but from System32
        try
        {
            using var tr = GameProcessTracker.ForInstallFolder(dir, null, launched);
            SpinWait.SpinUntil(() => tr.TrackedPids.Contains((uint)game.Id), 3000);
            Assert.Contains((uint)game.Id, tr.TrackedPids);
            Assert.DoesNotContain((uint)unrelated.Id, tr.TrackedPids);
            Assert.DoesNotContain((uint)oldGame.Id, tr.TrackedPids);
            Assert.False(tr.HasGameWindow);      // ping has no window: the remapper stays idle
            Assert.False(tr.IsForeground());
        }
        finally { foreach (var p in new[] { oldGame, game, unrelated }) try { p.Kill(); } catch { } }
    }

    [Fact]
    public void Exit_waits_for_steam_and_then_reports()
    {
        using var t = new TempDir();
        var dir = t.Sub("Game");
        var gameExe = Path.Combine(dir, "fakegame.exe");
        File.Copy(Ping, gameExe);
        bool steamRunning = true;
        var launched = DateTime.UtcNow;
        using var tr = GameProcessTracker.ForInstallFolder(dir, null, launched, () => Volatile.Read(ref steamRunning), TimeSpan.FromSeconds(1));
        var exited = new ManualResetEventSlim();
        tr.Exited += exited.Set;
        var game = StartPing(gameExe);
        SpinWait.SpinUntil(() => tr.TrackedPids.Count > 0, 3000);
        game.Kill();
        // Steam still reports the AppID (e.g. a launcher hand-off): the session stays.
        Assert.False(exited.Wait(2500));
        Volatile.Write(ref steamRunning, false);
        Assert.True(exited.Wait(4000));
    }

    [Fact]
    public void Gives_up_when_the_game_never_appears()
    {
        using var t = new TempDir();
        using var tr = GameProcessTracker.ForInstallFolder(t.Sub("Game"), null, DateTime.UtcNow, () => false, giveUpAfter: TimeSpan.FromSeconds(1.5));
        var exited = new ManualResetEventSlim();
        tr.Exited += exited.Set;
        Assert.True(exited.Wait(5000));
    }

    [Fact]
    public void Steam_session_without_a_game_window_never_injects()
    {
        using var t = new TempDir();
        var dir = t.Sub("Game");
        var gameExe = Path.Combine(dir, "fakegame.exe");
        File.Copy(Ping, gameExe);
        var src = new ScriptedSource();
        var svc = new GamepadService(() => src);
        var sink = new FakeSink();
        var entry = new LibraryEntry { Title = "T", Source = EntrySource.Steam, SteamAppId = 1, SteamInstallDir = dir, SteamControllerMode = SteamControllerMode.VnLibrary };
        var launched = DateTime.UtcNow;
        var game = StartPing(gameExe);
        try
        {
            using var session = GameSession.AttachSteam(entry, ControllerProfile.CreateStarter(), launched, () => true, sink, svc);
            SpinWait.SpinUntil(() => session.Tracker.TrackedPids.Count > 0, 3000);
            Interlocked.Exchange(ref src.ButtonsBits, (long)(GamepadSnapshot.Bit(PadButton.South) | GamepadSnapshot.Bit(PadButton.Guide)));
            Thread.Sleep(300);
            Assert.True(session.IsSteam);
            Assert.False(session.GameWindowFound);
            Assert.Empty(sink.Events);
            session.StopRemapper();
            Assert.False(svc.Status.Running);
        }
        finally { try { game.Kill(); } catch { } }
    }
}
