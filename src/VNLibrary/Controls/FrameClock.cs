using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace VNLibrary.Controls;

/// <summary>
/// v1.64 a per-display-frame tick for motion that the pointer can interrupt (the ring strip's coast and glide), without WPF's
/// animation mode. <c>CompositionTarget.Rendering</c> puts WPF in animation mode: each next frame then waits for an "input marker" queued at
/// Input priority, and WPF defers Input-priority work to a Win32 timer (10–16 ms granularity) whenever input is pending, so with a mouse
/// in use frames came 15–60 ms apart (measured on a visible 240 Hz window: the hitch at the start of a carousel flick). Here a background
/// thread waits for each desktop composition (<c>DwmFlush</c>) and posts one step at Render priority; the step moves the strip, which is an
/// ordinary invalidation rendered on the next frame. At most one step is ever waiting: a busy UI thread skips frames instead of queueing them.
/// </summary>
public sealed class FrameClock
{
    [DllImport("dwmapi.dll")] private static extern int DwmFlush();

    private readonly Dispatcher _dispatcher;
    private readonly Action<double> _tick;
    private readonly object _gate = new();
    private Thread? _thread;
    private bool _on;
    private int _pending;
    private readonly AutoResetEvent _wake = new(false);
    private static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();
    private double _last;

    /// <param name="tick">Called on the dispatcher's thread once per frame with the milliseconds since the previous tick.</param>
    public FrameClock(Dispatcher dispatcher, Action<double> tick) { _dispatcher = dispatcher; _tick = tick; }

    public bool Running { get { lock (_gate) return _on; } }

    public void Start()
    {
        lock (_gate)
        {
            if (_on) return;
            _on = true; _last = Clock.Elapsed.TotalMilliseconds;
            if (_thread is null)
            {
                _thread = new Thread(Loop) { IsBackground = true, Name = "VN Library frame clock", Priority = ThreadPriority.AboveNormal };
                _thread.Start();
            }
            else _wake.Set();
        }
    }

    public void Stop() { lock (_gate) _on = false; }

    private void Loop()
    {
        while (true)
        {
            bool on; lock (_gate) on = _on;
            if (!on) { _wake.WaitOne(); continue; }
            if (DwmFlush() != 0) Thread.Sleep(8); // no composition (rare): about 120 steps a second
            if (Interlocked.Exchange(ref _pending, 1) == 1) continue; // the previous step hasn't run yet: skip this frame
            _dispatcher.BeginInvoke(DispatcherPriority.Render, Step);
        }
    }

    private void Step()
    {
        Interlocked.Exchange(ref _pending, 0);
        if (!Running) return;
        double now = Clock.Elapsed.TotalMilliseconds, dt = now - _last;
        _last = now;
        _tick(dt);
    }
}
