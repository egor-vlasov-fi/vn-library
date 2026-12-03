using System.Diagnostics;
using VNLibrary.Core.Input;
using VNLibrary.Core.Launch;
using VNLibrary.Core.Models;

namespace VNLibrary.Tests;

public sealed class ScriptedSource : IGamepadSource
{
    public volatile bool Connected = true;
    public long ButtonsBits;
    public int Polls;
    public bool Disposed;
    public string? DeviceName => Connected ? "Scripted pad" : null;
    public string BackendName => "scripted";
#pragma warning disable CS0067
    public event Action<PadButton>? ButtonPressed;
#pragma warning restore CS0067
    public GamepadSnapshot Poll()
    {
        Interlocked.Increment(ref Polls);
        return Connected ? new GamepadSnapshot(true, (ulong)Interlocked.Read(ref ButtonsBits), 0, 0, 0, 0, 0, 0) : GamepadSnapshot.Disconnected;
    }
    public void Dispose() => Disposed = true;
}

public class SessionTests
{
    [Fact]
    public void Gamepad_service_runs_only_while_leased()
    {
        var src = new ScriptedSource();
        int created = 0;
        var svc = new GamepadService(() => { created++; return src; });
        int ticks = 0;
        var lease = svc.Acquire((in GamepadSnapshot s, double dt) => Interlocked.Increment(ref ticks));
        SpinWait.SpinUntil(() => Volatile.Read(ref ticks) > 20, 3000);
        Assert.True(ticks > 20);
        Assert.True(svc.Status.Connected);
        lease.Dispose();
        Assert.True(src.Disposed);
        Assert.False(svc.Status.Running);
        Assert.Equal(1, created);
    }

    /// <summary>
    /// Regression: a session ending (lease released on a worker thread) while the Controller dialog opens (lease
    /// acquired on the UI thread) used to start a second input thread that called SDL_Init while the first was still
    /// in SDL_Quit, corrupting the native heap. Backends must never overlap.
    /// </summary>
    [Fact]
    public void Release_and_acquire_racing_never_overlaps_backends()
    {
        int live = 0, maxLive = 0, created = 0;
        var svc = new GamepadService(() =>
        {
            int n = Interlocked.Increment(ref live);
            InterlockedMax(ref maxLive, n);
            Interlocked.Increment(ref created);
            return new SlowDisposeSource(() => Interlocked.Decrement(ref live));
        });
        for (int i = 0; i < 25; i++)
        {
            var a = svc.Acquire((in GamepadSnapshot s, double dt) => { });
            Thread.Sleep(15);
            var t = new Thread(() => a.Dispose());   // like GameSession.OnExited on a pool thread
            t.Start();
            Thread.Sleep(2);
            var b = svc.Acquire();                   // like the Controller dialog opening at that moment
            t.Join();
            Thread.Sleep(10);
            b.Dispose();
        }
        Assert.Equal(1, maxLive);
        Assert.True(created >= 25);
        Assert.False(svc.Status.Running);
    }

    private static void InterlockedMax(ref int target, int value)
    {
        int cur;
        while ((cur = Volatile.Read(ref target)) < value && Interlocked.CompareExchange(ref target, value, cur) != cur) { }
    }

    private sealed class SlowDisposeSource(Action onDisposed) : IGamepadSource
    {
        public string? DeviceName => "slow";
        public string BackendName => "slow";
#pragma warning disable CS0067
        public event Action<PadButton>? ButtonPressed;
#pragma warning restore CS0067
        public GamepadSnapshot Poll() => new(true, 0, 0, 0, 0, 0, 0, 0);
        public void Dispose() { Thread.Sleep(40); onDisposed(); } // SDL_Quit takes a moment
    }

    [Fact]
    public void Tracker_follows_child_processes_and_reports_exit()
    {
        // cmd.exe (root) starts ping.exe (child) — like a launcher stub handing off to the game.
        var p = Process.Start(new ProcessStartInfo("cmd.exe", "/c ping -n 30 127.0.0.1 >nul") { UseShellExecute = false, CreateNoWindow = true })!;
        using var tracker = new GameProcessTracker(p.Id, null);
        var exited = new ManualResetEventSlim();
        tracker.Exited += exited.Set;
        SpinWait.SpinUntil(() => tracker.TrackedPids.Count >= 2, 5000);
        Assert.True(tracker.TrackedPids.Count >= 2, tracker.Describe());

        // Kill only the root: the child keeps the session alive.
        // cmd also spawns conhost.exe; the long-lived child we care about is ping.exe.
        SpinWait.SpinUntil(() => tracker.TrackedPids.Any(IsPing), 5000);
        var child = tracker.TrackedPids.First(IsPing);
        static bool IsPing(uint pid) { try { return Process.GetProcessById((int)pid).ProcessName.Equals("PING", StringComparison.OrdinalIgnoreCase); } catch { return false; } }
        p.Kill();
        Thread.Sleep(2500);
        Assert.False(tracker.HasExited);
        Process.GetProcessById((int)child).Kill();
        Assert.True(exited.Wait(5000));
    }

    [Fact]
    public void Override_executable_is_tracked_even_outside_the_process_tree()
    {
        var root = Process.Start(new ProcessStartInfo("cmd.exe", "/c exit") { UseShellExecute = false, CreateNoWindow = true })!;
        var other = Process.Start(new ProcessStartInfo("ping.exe", "-n 30 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true })!;
        try
        {
            using var tracker = new GameProcessTracker(root.Id, "PING.EXE", TimeSpan.FromSeconds(2));
            SpinWait.SpinUntil(() => tracker.TrackedPids.Contains((uint)other.Id), 3000);
            Assert.Contains((uint)other.Id, tracker.TrackedPids);
        }
        finally { other.Kill(); }
    }

    [Fact]
    public void Session_with_scripted_pad_releases_on_disconnect_and_stop()
    {
        var src = new ScriptedSource();
        var svc = new GamepadService(() => src);
        var sink = new FakeSink();
        var entry = new LibraryEntry { Title = "Test", Source = EntrySource.Local };
        var proc = Process.Start(new ProcessStartInfo("ping.exe", "-n 30 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true })!;
        int pid = proc.Id;
        try
        {
            using var session = GameSession.Attach(entry, proc, false, ControllerProfile.CreateStarter(), sink, svc);
            // ping has no window, so it's never in the foreground: no output may be produced.
            Interlocked.Exchange(ref src.ButtonsBits, (long)GamepadSnapshot.Bit(PadButton.DpadDown));
            Thread.Sleep(200);
            Assert.Empty(sink.Events);
            Assert.False(session.GameInForeground);
            Assert.True(session.ControllerConnected);
            session.StopRemapper();
            Assert.True(sink.NothingHeld);
            Assert.False(svc.Status.Running);
        }
        finally { try { Process.GetProcessById(pid).Kill(); } catch { } }
    }
}
