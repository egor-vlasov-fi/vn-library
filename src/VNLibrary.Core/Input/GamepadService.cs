using System.Diagnostics;
using VNLibrary.Core.Models;
using VNLibrary.Core.Native;

namespace VNLibrary.Core.Input;

public sealed record GamepadStatus(
    bool Running,
    bool Connected,
    string? DeviceName,
    string Backend,
    PadButton? LastButton,
    DateTime? LastButtonTime,
    GamepadSnapshot Snapshot,
    string? Error,
    PadLayout Layout = PadLayout.Generic);

/// <summary>
/// Owns the single input thread and the gamepad backend. The backend only runs while someone holds a lease
/// (the Controller panel or a local game session), so nothing touches the controller during Steam sessions.
/// </summary>
public sealed class GamepadService
{
    public delegate void TickHandler(in GamepadSnapshot snapshot, double dt);

    public static GamepadService Shared { get; } = new(() => new SdlGamepadSource());

    private readonly Func<IGamepadSource> _factory;
    private readonly object _gate = new();
    private readonly List<Lease> _leases = new();
    /// <summary>One input thread. Each has its own stop flag, so a new thread can never revive an old one.</summary>
    private sealed class Worker
    {
        public volatile bool Stop;
        public Thread? Thread;
    }

    private Worker? _worker;
    /// <summary>The previous worker while it shuts SDL down; a new worker waits for it (SDL must not init while quitting).</summary>
    private Worker? _exiting;
    private volatile TickHandler[] _handlers = [];
    private volatile GamepadStatus _status = new(false, false, null, "SDL3", null, null, default, null);

    public int PollHz { get; init; } = 250;

    public GamepadService(Func<IGamepadSource> factory) => _factory = factory;

    public GamepadStatus Status => _status;

    public IDisposable Acquire(TickHandler? handler = null)
    {
        lock (_gate)
        {
            var lease = new Lease(this, handler);
            _leases.Add(lease);
            _handlers = _leases.Where(l => l.Handler is not null).Select(l => l.Handler!).ToArray();
            if (_worker is null)
            {
                // The old thread never takes _gate while stopping, so waiting here can't deadlock.
                if (_exiting?.Thread is { IsAlive: true } old && old != Thread.CurrentThread && !old.Join(5000))
                    Log.Warn("Previous input thread is still shutting down after 5 s; starting a new one anyway");
                _exiting = null;
                var w = new Worker();
                w.Thread = new Thread(() => Run(w)) { IsBackground = true, Name = "VNLibrary input", Priority = ThreadPriority.AboveNormal };
                _worker = w;
                w.Thread.Start();
            }
            return lease;
        }
    }

    private void ReleaseLease(Lease lease)
    {
        Thread? toJoin = null;
        lock (_gate)
        {
            if (!_leases.Remove(lease)) return;
            _handlers = _leases.Where(l => l.Handler is not null).Select(l => l.Handler!).ToArray();
            if (_leases.Count == 0 && _worker is not null)
            {
                _worker.Stop = true;
                toJoin = _worker.Thread;
                _exiting = _worker;
                _worker = null;
            }
        }
        if (toJoin is not null && toJoin != Thread.CurrentThread) toJoin.Join(2000);
    }

    private void Run(Worker self)
    {
        IGamepadSource? source = null;
        nint timer = 0;
        try
        {
            try { source = _factory(); }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or InvalidOperationException or BadImageFormatException)
            {
                Log.Error("Gamepad backend failed to start", ex);
                _status = _status with { Running = false, Connected = false, Error = ex is DllNotFoundException ? "SDL3.dll is missing next to VNLibrary.exe." : ex.Message };
                // Still tick handlers with "disconnected" so sessions stay safe and idle.
            }

            if (source is not null)
                source.ButtonPressed += b => _status = _status with { LastButton = b, LastButtonTime = DateTime.Now };

            timer = Win32.CreateWaitableTimerExW(0, null, Win32.CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, Win32.TIMER_ALL_ACCESS);
            long periodTicks = -(10_000_000L / Math.Max(10, PollHz)); // relative, 100 ns units
            var sw = Stopwatch.StartNew();
            double last = 0;
            ulong prevButtons = 0;

            while (!self.Stop)
            {
                GamepadSnapshot snap;
                try { snap = source?.Poll() ?? GamepadSnapshot.Disconnected; }
                catch (Exception ex) { Log.Error("Gamepad poll failed", ex); snap = GamepadSnapshot.Disconnected; }

                double now = sw.Elapsed.TotalSeconds;
                double dt = Math.Clamp(now - last, 0, 0.1);
                last = now;

                // Triggers aren't SDL buttons; report them as "last button" too.
                ulong withTriggers = snap.ButtonsWithTriggers(0.5);
                ulong newTriggers = withTriggers & ~prevButtons & (GamepadSnapshot.Bit(PadButton.LeftTrigger) | GamepadSnapshot.Bit(PadButton.RightTrigger));
                prevButtons = withTriggers;
                var st = _status with
                {
                    Running = source is not null,
                    Connected = snap.Connected,
                    DeviceName = snap.Connected ? source?.DeviceName : null,
                    Layout = snap.Connected && source is not null ? source.Layout : PadLayout.Generic,
                    Backend = source?.BackendName ?? _status.Backend,
                    Snapshot = snap,
                };
                if (newTriggers != 0)
                    st = st with { LastButton = (newTriggers & GamepadSnapshot.Bit(PadButton.LeftTrigger)) != 0 ? PadButton.LeftTrigger : PadButton.RightTrigger, LastButtonTime = DateTime.Now };
                _status = st;

                foreach (var h in _handlers)
                {
                    try { h(snap, dt); } catch (Exception ex) { Log.Error("Input handler failed", ex); }
                }

                if (timer != 0 && Win32.SetWaitableTimer(timer, ref periodTicks, 0, 0, 0, false))
                    Win32.WaitForSingleObject(timer, 100);
                else
                    Thread.Sleep(1);
            }

            // Final "disconnected" tick so every handler releases held output.
            foreach (var h in _handlers) { try { h(GamepadSnapshot.Disconnected, 0); } catch { } }
        }
        finally
        {
            try { source?.Dispose(); } catch (Exception ex) { Log.Error("Gamepad backend shutdown failed", ex); }
            if (timer != 0) Win32.CloseHandle(timer);
            _status = _status with { Running = false, Connected = false, DeviceName = null, Snapshot = default, Layout = PadLayout.Generic };
        }
    }

    private sealed class Lease(GamepadService owner, TickHandler? handler) : IDisposable
    {
        public TickHandler? Handler { get; } = handler;
        private int _disposed;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0) owner.ReleaseLease(this);
        }
    }
}
