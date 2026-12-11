using System.Diagnostics;
using System.Windows.Media;
using VNLibrary.Core;
using VNLibrary.Core.Input;

namespace VNLibrary.Services;

/// <summary>
/// v1.53 controller latency, measured inside the app for every command posted by <see cref="PadNavigator"/>: the wait in the UI
/// thread's queue, the handler itself, and the time from the input event to the first frame WPF prepares after the handler
/// (CompositionTarget.Rendering: the frame that shows the new selection and starts the carousel's motion). After a release, moves
/// that still run are counted with how long after the release they ran (the "keeps moving" lag). Logged as one Perf line per run
/// (debug hook "padhold:"), and as a summary every 200 moves in normal use when VNLIBRARY_DEBUG_PERF_MS is set.
/// </summary>
internal static class PadLatency
{
    private static readonly double TickMs = 1000.0 / Stopwatch.Frequency;
    private static readonly object Gate = new();
    private static readonly List<double> Queue = [], Handler = [], Frame = [];
    private static int _moves, _dropWaiting, _dropDir, _afterRelease;
    private static double _maxAfterRelease;
    private static long _releasedAt;
    private static string _plan = "";
    private static bool _on = Environment.GetEnvironmentVariable("VNLIBRARY_DEBUG_PERF_MS") is not null;

    public static void Begin(string plan)
    {
        lock (Gate) { Queue.Clear(); Handler.Clear(); Frame.Clear(); _moves = _dropWaiting = _dropDir = _afterRelease = 0; _maxAfterRelease = 0; _releasedAt = 0; _plan = plan; _on = true; }
    }

    public static void Released() { lock (Gate) _releasedAt = Stopwatch.GetTimestamp(); }

    public static void Dropped(NavCommand cmd, string why)
    {
        if (!_on) return;
        lock (Gate) { if (why.StartsWith("direction")) _dropDir++; else _dropWaiting++; }
    }

    public static void Handled(NavCommand cmd, double queueMs, double handlerMs, long t0, bool move)
    {
        if (!_on || !move) return;
        long now = Stopwatch.GetTimestamp();
        lock (Gate)
        {
            _moves++;
            Queue.Add(queueMs); Handler.Add(handlerMs);
            if (_releasedAt != 0 && now > _releasedAt) { _afterRelease++; _maxAfterRelease = Math.Max(_maxAfterRelease, (now - _releasedAt) * TickMs); }
        }
        EventHandler? h = null;
        h = (_, _) =>
        {
            CompositionTarget.Rendering -= h;
            lock (Gate) Frame.Add((Stopwatch.GetTimestamp() - t0) * TickMs);
        };
        CompositionTarget.Rendering += h;
        if (_plan.Length == 0 && _moves % 200 == 0) Report("running");
    }

    private static string Stats(List<double> v)
    {
        if (v.Count == 0) return "–";
        var s = v.OrderBy(x => x).ToList();
        double P(double p) => s[Math.Clamp((int)Math.Ceiling(p * s.Count) - 1, 0, s.Count - 1)];
        return $"p50 {P(0.5):0.0} p95 {P(0.95):0.0} max {s[^1]:0.0}";
    }

    public static void Report(string why)
    {
        lock (Gate)
        {
            Log.Info($"Perf pad ({why}{(_plan.Length > 0 ? $", {_plan}" : "")}): {_moves} moves handled; queue ms {Stats(Queue)}; handler ms {Stats(Handler)}; " +
                     $"input→frame ms {Stats(Frame)}; dropped {_dropWaiting} waiting repeat(s), {_dropDir} after a reversal; " +
                     $"after release {_afterRelease} move(s){(_afterRelease > 0 ? $", last {_maxAfterRelease:0} ms after" : "")}");
            _plan = "";
        }
    }
}
