using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using VNLibrary.Controls;
using VNLibrary.Core;

namespace VNLibrary;

/// <summary>
/// v1.53 the scene while the selection moves fast. Before, every selection change started the wallpaper load at once: a 4K decode
/// (or a cache hit), a 300 ms cross-fade of two full-screen layers, and for a title with a wallpaper set a "change on open" advance
/// saved to disk, for every title passed while a direction was held. Now a selection that arrives less than
/// <see cref="ArtSettleMs"/> after the previous one waits until the selection rests that long; a single press still changes the
/// scene at once. Titles only passed over neither load their wallpaper nor count as visited by a rotation set.
/// </summary>
public partial class MainWindow
{
    private const int ArtSettleMs = 220;
    private long _lastSelectionTick;
    private DispatcherTimer? _artSettle;

    private void UpdateTvArtForSelection()
    {
        long now = Environment.TickCount64;
        bool rapid = now - _lastSelectionTick < 470; // the next move came while the last glide ran (the 400 ms hold delay included)
        _lastSelectionTick = now;
        if (!_tv) return;
        _artSettle ??= new DispatcherTimer(TimeSpan.FromMilliseconds(ArtSettleMs), DispatcherPriority.Background, (_, _) =>
        {
            _artSettle!.Stop();
            if (_tv) { Log.Info($"TV Mode: selection rested on '{_vm.Selected?.Title}' → scene"); UpdateTvArt(); }
        }, Dispatcher);
        if (!rapid || Services.PadNavigator.V152Queue) { _artSettle.Stop(); UpdateTvArt(); return; }
        ++_tvArtVersion; // a load still running for a title already passed is dropped
        _artSettle.Stop(); _artSettle.Start();
    }
}

/// <summary>
/// v1.53 measurement of the carousel's visible motion (debug runs with VNLIBRARY_DEBUG_PERF_MS): every frame, how far the selected
/// cover still is from its resting place, in cover widths, and after the last move how long until it rests (within 2 px).
/// Logged by the "carlag" debug hook.
/// </summary>
internal static class CarouselLag
{
    private static readonly bool On = Environment.GetEnvironmentVariable("VNLIBRARY_DEBUG_PERF_MS") is not null;
    private static CoverCarousel? _car;
    private static double _maxLag, _sumLag; private static int _frames, _moves, _rapid;
    private static long _lastMove, _settledAt;
    private static readonly List<double> SettleMs = [];
    private static bool _hooked;

    public static void Moved(CoverCarousel car, bool rapid)
    {
        if (!On) return;
        _car = car; _moves++; if (rapid) _rapid++;
        _lastMove = Stopwatch.GetTimestamp(); _settledAt = 0;
        if (!_hooked) { _hooked = true; CompositionTarget.Rendering += Frame; }
    }

    private static void Frame(object? s, EventArgs e)
    {
        if (_car is not { } car || car.Items.Count == 0 || _lastMove == 0) return;
        var p = car.Items[Math.Clamp(car.Index, 0, car.Items.Count - 1)];
        double target = car.Geometry.Place(car.Index, car.Index).X;
        double lag = Math.Abs(Canvas.GetLeft(p) - target) / Math.Max(1, car.Geometry.Width);
        _frames++; _sumLag += lag; _maxLag = Math.Max(_maxLag, lag);
        if (_settledAt == 0 && lag * car.Geometry.Width < 2)
        {
            _settledAt = Stopwatch.GetTimestamp();
            SettleMs.Add((_settledAt - _lastMove) * 1000.0 / Stopwatch.Frequency);
        }
    }

    public static void Report(string why)
    {
        var s = SettleMs.OrderBy(x => x).ToList();
        string settle = s.Count == 0 ? "–" : $"p50 {s[s.Count / 2]:0} max {s[^1]:0}";
        Log.Info($"Perf carousel ({why}): {_moves} moves ({_rapid} rapid); selected cover behind its place: mean {(_frames == 0 ? 0 : _sumLag / _frames):0.00}, max {_maxLag:0.00} cover widths; last move → at rest ms {settle}");
        _maxLag = _sumLag = 0; _frames = _moves = _rapid = 0; SettleMs.Clear();
    }
}
