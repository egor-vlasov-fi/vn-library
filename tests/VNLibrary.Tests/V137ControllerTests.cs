using System.Diagnostics;
using System.Text.Json;
using VNLibrary.Core.Input;
using VNLibrary.Core.Launch;
using VNLibrary.Core.Models;
using VNLibrary.Core.Storage;

namespace VNLibrary.Tests;

/// <summary>
/// v1.37: the launcher's own mapping for a local game, end to end through <see cref="GameSession"/> (real GamepadService
/// thread, real process tracker) with a scripted pad and a recording sink: no input reaches Windows and nothing takes the
/// foreground. The game is FakeGame --nowindow (a process with no window); "game in front" is the test's foreground probe.
/// The profile is the one configured for the owner's local edition (copied verbatim, not the starter defaults).
/// </summary>
[Collection("gamepad")]
public class V137ControllerTests
{
    private const string ConfiguredProfile = """
        { "version": 2, "rightStickMouse": true, "leftStickMouse": true, "stickDeadZone": 0.18, "stickSpeed": 1400, "triggerThreshold": 0.5,
          "bindings": [
            { "button": "South", "action": "MouseLeft", "virtualKey": 0 }, { "button": "East", "action": "MouseRight", "virtualKey": 0 },
            { "button": "DpadUp", "action": "KeyHold", "virtualKey": 38 }, { "button": "DpadDown", "action": "KeyHold", "virtualKey": 40 },
            { "button": "DpadLeft", "action": "KeyHold", "virtualKey": 37 }, { "button": "DpadRight", "action": "KeyHold", "virtualKey": 39 },
            { "button": "LeftShoulder", "action": "WheelUp", "virtualKey": 0 }, { "button": "RightShoulder", "action": "WheelDown", "virtualKey": 0 },
            { "button": "Start", "action": "KeyTap", "virtualKey": 27 }, { "button": "Misc1", "action": "TakeScreenshot", "virtualKey": 0 },
            { "button": "Back", "action": "TakeScreenshot", "virtualKey": 0 } ] }
        """;

    private static ControllerProfile Profile() => JsonSerializer.Deserialize<ControllerProfile>(ConfiguredProfile, JsonFile.Options)!.Normalize();

    private static readonly string FakeGame = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, @"..\..\..\..\..\..\tools\VNLibrary.FakeGame\bin\Debug\net10.0-windows\win-x64\FakeGame.exe"));

    private sealed class Pad : IGamepadSource
    {
        private readonly object _g = new();
        private ulong _b; private float _lx, _ly, _rx, _ry;
        public volatile bool Connected = true;
        public string? DeviceName => "Scripted pad";
        public string BackendName => "scripted";
#pragma warning disable CS0067
        public event Action<PadButton>? ButtonPressed;
#pragma warning restore CS0067
        public void Set(ulong buttons = 0, float lx = 0, float ly = 0, float rx = 0, float ry = 0) { lock (_g) { _b = buttons; _lx = lx; _ly = ly; _rx = rx; _ry = ry; } }
        public GamepadSnapshot Poll() { lock (_g) return Connected ? new GamepadSnapshot(true, _b, _lx, _ly, _rx, _ry, 0, 0) : GamepadSnapshot.Disconnected; }
        public void Dispose() { }
    }

    /// <summary>Thread-safe recording sink (the session's input thread writes, the test reads).</summary>
    private sealed class Sink : IInputSink
    {
        private readonly object _g = new();
        private readonly List<string> _ev = new();
        private readonly HashSet<string> _down = new();
        public int Dx, Dy;
        public int LastError => 0;
        private void Rec(string what, bool? down) { lock (_g) { _ev.Add(down is null ? what : $"{what} {(down.Value ? "down" : "up")}"); if (down == true) _down.Add(what); else if (down == false) _down.Remove(what); } }
        public void Key(ushort vk, bool down) => Rec($"key {vk:X2}", down);
        public void Mouse(MouseButton b, bool down) => Rec($"mouse {b}", down);
        public void Wheel(int d) => Rec($"wheel {d}", null);
        public void MoveCursor(int dx, int dy) { lock (_g) { Dx += dx; Dy += dy; } }
        public List<string> Events { get { lock (_g) return _ev.ToList(); } }
        public bool NothingHeld { get { lock (_g) return _down.Count == 0; } }
        public bool IsDown(string what) { lock (_g) return _down.Contains(what); }
        public int Count { get { lock (_g) return _ev.Count; } }
        public (int, int) Moved { get { lock (_g) return (Dx, Dy); } }
    }

    private static ulong B(params PadButton[] b) => b.Aggregate(0UL, (m, x) => m | GamepadSnapshot.Bit(x));
    private static bool Until(Func<bool> c, int ms = 2000) => SpinWait.SpinUntil(c, ms);

    private static (GameSession S, Pad P, Sink K, GamepadService Svc, Func<bool> Fg, Action<bool> SetFg) Start(double seconds, ControllerProfile? profile = null)
    {
        Assert.True(File.Exists(FakeGame), $"FakeGame not built: {FakeGame}");
        var pad = new Pad(); var sink = new Sink(); var svc = new GamepadService(() => pad);
        var entry = new LibraryEntry { Title = "Dummy", Source = EntrySource.Local, ExePath = FakeGame, Arguments = $"--nowindow {seconds}", RemapperEnabled = true };
        var s = GameSession.Start(entry, profile ?? Profile(), sink, svc);
        bool fg = false;
        s.ForegroundProbe = () => Volatile.Read(ref fg);
        return (s, pad, sink, svc, () => Volatile.Read(ref fg), v => Volatile.Write(ref fg, v));
    }

    [Fact]
    public void Configured_bindings_act_only_while_the_game_is_in_front()
    {
        var (s, pad, sink, svc, _, setFg) = Start(30);
        using var _s = s;
        int shots = 0; s.ScreenshotRequested += _ => Interlocked.Increment(ref shots);
        Assert.True(Until(() => svc.Status.Running && s.ControllerConnected));

        // Not in front: nothing at all (no input into whatever app has the foreground)
        pad.Set(B(PadButton.South, PadButton.DpadDown, PadButton.Start), lx: 1, rx: 1);
        Thread.Sleep(250);
        Assert.Equal(0, sink.Count);
        Assert.Equal((0, 0), sink.Moved);
        Assert.False(s.MappingActive);
        pad.Set();
        Thread.Sleep(60);

        setFg(true);
        Assert.True(Until(() => s.MappingActive));
        // A = left button held while held
        pad.Set(B(PadButton.South)); Assert.True(Until(() => sink.IsDown("mouse Left")));
        pad.Set(); Assert.True(Until(() => !sink.IsDown("mouse Left")));
        // B = right click
        pad.Set(B(PadButton.East)); Assert.True(Until(() => sink.IsDown("mouse Right")));
        pad.Set(); Assert.True(Until(() => !sink.IsDown("mouse Right")));
        // Menu = Esc tap: down now, up ~80 ms later even while Menu stays held, never repeated while held
        var sw = Stopwatch.StartNew();
        pad.Set(B(PadButton.Start)); Assert.True(Until(() => sink.Events.Contains("key 1B down")));
        Assert.True(Until(() => sink.Events.Contains("key 1B up")));
        Assert.True(sw.ElapsedMilliseconds >= 70, $"Esc held {sw.ElapsedMilliseconds} ms");
        Thread.Sleep(200);
        Assert.Single(sink.Events, e => e == "key 1B down");
        pad.Set(); Thread.Sleep(40);
        // left and right stick both move the pointer
        var (x0, _) = sink.Moved; pad.Set(lx: 1); Thread.Sleep(150); pad.Set();
        var (x1, _) = sink.Moved; Assert.True(x1 - x0 > 50, $"left stick moved {x1 - x0}px");
        pad.Set(ry: 1); Thread.Sleep(150); pad.Set();
        var (_, y2) = sink.Moved; Assert.True(Math.Abs(y2) > 50, $"right stick moved {y2}px");
        // LB / RB wheel
        pad.Set(B(PadButton.LeftShoulder)); Assert.True(Until(() => sink.Events.Contains("wheel 120"))); pad.Set(); Thread.Sleep(30);
        pad.Set(B(PadButton.RightShoulder)); Assert.True(Until(() => sink.Events.Contains("wheel -120"))); pad.Set(); Thread.Sleep(30);
        // View = the app's screenshot, never a key
        int before = sink.Count;
        pad.Set(B(PadButton.Back)); Assert.True(Until(() => Volatile.Read(ref shots) == 1)); pad.Set(); Thread.Sleep(40);
        Assert.Equal(before, sink.Count);

        // Focus lost while D-pad Down and A are held: both released; nothing while away; held buttons need a fresh press back in front
        pad.Set(B(PadButton.DpadDown, PadButton.South)); Assert.True(Until(() => sink.IsDown("key 28") && sink.IsDown("mouse Left")));
        setFg(false); Assert.True(Until(() => sink.NothingHeld));
        int away = sink.Count;
        pad.Set(B(PadButton.DpadDown, PadButton.South, PadButton.Start)); Thread.Sleep(200);
        Assert.Equal(away, sink.Count);
        setFg(true); Assert.True(Until(() => s.MappingActive)); Thread.Sleep(100);
        Assert.True(sink.NothingHeld);
        Assert.DoesNotContain("key 1B down", sink.Events.Skip(away));
        pad.Set(); Thread.Sleep(40); pad.Set(B(PadButton.DpadDown)); Assert.True(Until(() => sink.IsDown("key 28")));

        // Disconnect while held → released; reconnect with the button still held → nothing until released and pressed again
        pad.Connected = false; Assert.True(Until(() => sink.NothingHeld));
        Assert.True(Until(() => !s.ControllerConnected));
        pad.Connected = true; Assert.True(Until(() => s.ControllerConnected)); Thread.Sleep(100);
        Assert.True(sink.NothingHeld);
        pad.Set(); Thread.Sleep(40); pad.Set(B(PadButton.DpadDown)); Assert.True(Until(() => sink.IsDown("key 28")));
        pad.Set();
    }

    [Fact]
    public void Game_exit_while_inputs_are_held_releases_them_and_stops_the_pad()
    {
        var (s, pad, sink, svc, _, setFg) = Start(2.5);
        using var _s = s;
        bool ended = false; s.Ended += _ => Volatile.Write(ref ended, true);
        setFg(true);
        Assert.True(Until(() => s.MappingActive, 3000));
        pad.Set(B(PadButton.DpadUp, PadButton.South), rx: 1);
        Assert.True(Until(() => sink.IsDown("key 26") && sink.IsDown("mouse Left")));
        // the dummy game exits by itself (abrupt: no window, no goodbye) while both are held
        Assert.True(Until(() => Volatile.Read(ref ended), 8000), "exit noticed");
        Assert.True(Until(() => sink.NothingHeld));
        Assert.True(Until(() => !svc.Status.Running), "pad released after exit");
        Assert.False(s.RemapperEnabled);
        int after = sink.Count; var moved = sink.Moved;
        Thread.Sleep(200);
        Assert.Equal(after, sink.Count);
        Assert.Equal(moved, sink.Moved);
    }

    [Fact]
    public void Launcher_closing_mid_hold_releases_everything_and_later_ticks_send_nothing()
    {
        // App exit / sign-out / crash all end in AppServices.Shutdown → SetSession(null) → GameSession.Dispose.
        var (s, pad, sink, svc, _, setFg) = Start(30);
        try
        {
            setFg(true);
            Assert.True(Until(() => s.MappingActive));
            pad.Set(B(PadButton.DpadLeft, PadButton.East));
            Assert.True(Until(() => sink.IsDown("key 25") && sink.IsDown("mouse Right")));
            s.Dispose();
            Assert.True(sink.NothingHeld);
            Assert.False(svc.Status.Running);
            int n = sink.Count;
            pad.Set(B(PadButton.South, PadButton.Start)); Thread.Sleep(150);
            Assert.Equal(n, sink.Count);
            s.Dispose(); // twice is harmless
        }
        finally { foreach (var pid in s.Tracker.TrackedPids.ToList()) try { Process.GetProcessById((int)pid).Kill(); } catch { } }
    }

    [Fact]
    public void Failed_launch_never_opens_the_pad_or_sends_input()
    {
        var pad = new Pad(); var sink = new Sink(); int created = 0;
        var svc = new GamepadService(() => { created++; return pad; });
        var entry = new LibraryEntry { Title = "Missing", Source = EntrySource.Local, ExePath = @"C:\nowhere\missing-game.exe", RemapperEnabled = true };
        Assert.Throws<LaunchException>(() => GameSession.Start(entry, Profile(), sink, svc));
        Thread.Sleep(100);
        Assert.Equal(0, created);
        Assert.False(svc.Status.Running);
        Assert.Equal(0, sink.Count);
    }

    [Fact]
    public void Steam_edition_on_Steam_Input_gets_no_launcher_mapping()
    {
        // MainWindow.PlaySteam: SteamControllerMode.SteamInput (every Steam edition in the owner's library) → AttachSteam(entry, null, …)
        var entry = new LibraryEntry { Title = "Steam game", Source = EntrySource.Steam, SteamAppId = 412830, SteamInstallDir = @"C:\nowhere\steamapps\common\X" };
        Assert.Equal(SteamControllerMode.SteamInput, entry.SteamControllerMode);
        Assert.False(entry.UsesRemapper);
        using var s = GameSession.AttachSteam(entry, null, DateTime.UtcNow, () => false, giveUpAfter: TimeSpan.FromSeconds(1));
        Assert.False(s.RemapperEnabled);
        Assert.False(s.MappingActive);
        Assert.Equal(0, s.LastInjectionError);
    }
}
