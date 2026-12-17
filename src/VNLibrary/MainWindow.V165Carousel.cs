using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using VNLibrary.Core;

namespace VNLibrary;

/// <summary>
/// v1.65 Library › View › Carousel ("Large cover"): a left-button drag across the covers moves the carousel with the pointer. While the
/// button is held the covers sit between their resting places (<see cref="Controls.CoverCarousel.PlaceAt"/>, applied once per frame at
/// Render priority, as the v1.64 strip drag); on release a slow drag settles on the nearest cover and a flick carries on by its speed,
/// both through the normal selection (<see cref="SelectLibCarousel"/>: caption, background, focus, the glide from where the covers are).
/// The view's rules stay: no wraparound (the ends hold), and a press without a drag is a normal click (a small cover is selected, the
/// selected one opens its menu). A release after a drag never clicks the cover under the pointer.
/// </summary>
public partial class MainWindow
{
    private Point? _lcDown;
    private double _lcAnchorPos, _lcAnchorX, _lcPos;
    private bool _lcDragging, _lcApplyQueued;
    private readonly List<(double T, double X)> _lcSamples = new();
    private static readonly System.Diagnostics.Stopwatch LcClock = System.Diagnostics.Stopwatch.StartNew();

    private void HookLibCarouselDrag()
    {
        var clip = TvLibCarouselClip;
        clip.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (e.StylusDevice is not null || LibCar.Items.Count < 2) return;
            _lcDown = e.GetPosition(clip); _lcDragging = false; _lcSamples.Clear();
            _lcAnchorPos = _lcPos = LibCar.Index; _lcAnchorX = _lcDown.Value.X;
        };
        clip.PreviewMouseMove += (_, e) =>
        {
            if (_lcDown is not { } d || e.StylusDevice is not null || e.LeftButton != MouseButtonState.Pressed && !(DebugHooks && DebugMouseHeld)) return;
            var p = e.GetPosition(clip);
            if (!_lcDragging)
            {
                double dx = p.X - d.X, dy = p.Y - d.Y;
                if (Math.Abs(dx) < 8 || Math.Abs(dx) < Math.Abs(dy)) return;
                _lcDragging = true;
                clip.CaptureMouse(); // the cover under the pointer loses its press: no click at release
                Log.Info($"TV Library carousel: mouse drag started on cover {_libCarouselStart + LibCar.Index + 1}");
            }
            int n = LibCar.Items.Count;
            double want = _lcAnchorPos - (p.X - _lcAnchorX) / LibCar.DragPitch;
            // at an end the anchor follows the pointer (no wraparound; dragging back responds at once)
            if (want < 0) { _lcAnchorPos = 0; _lcAnchorX = p.X; want = 0; }
            else if (want > n - 1) { _lcAnchorPos = n - 1; _lcAnchorX = p.X; want = n - 1; }
            _lcPos = want;
            double now = LcClock.Elapsed.TotalMilliseconds;
            _lcSamples.Add((now, p.X)); _lcSamples.RemoveAll(s => now - s.T > 90);
            if (!_lcApplyQueued) { _lcApplyQueued = true; Dispatcher.BeginInvoke(DispatcherPriority.Render, () => { _lcApplyQueued = false; if (_lcDragging) LibCar.PlaceAt(_lcPos); }); }
            e.Handled = true;
        };
        clip.PreviewMouseLeftButtonUp += (_, e) =>
        {
            bool was = _lcDragging;
            _lcDown = null; _lcDragging = false;
            if (!was) return; // a click: the cover's own Click
            e.Handled = true;
            if (Mouse.Captured == clip) clip.ReleaseMouseCapture();
            EndLibCarouselDrag(false);
        };
        clip.LostMouseCapture += (_, _) =>
        {
            if (!_lcDragging || DebugHooks && DebugMouseHeld) return; // (posted test input: the system drops the capture)
            _lcDown = null; _lcDragging = false;
            EndLibCarouselDrag(true);
        };
    }

    /// <summary>The selection a drag lands on: the nearest cover, or for a flick further by its speed (at least one cover on).</summary>
    private void EndLibCarouselDrag(bool lost)
    {
        int n = LibCar.Items.Count;
        double v = 0; // pointer px per ms; negative = to the left = later covers
        if (!lost && _lcSamples.Count >= 2 && _lcSamples[^1].T > _lcSamples[0].T)
            v = Math.Clamp((_lcSamples[^1].X - _lcSamples[0].X) / (_lcSamples[^1].T - _lcSamples[0].T), -4, 4);
        double pos = _lcPos;
        int target;
        if (Math.Abs(v) < 0.35) target = (int)Math.Round(pos);
        else
        {
            double projected = pos - v * 220 / LibCar.DragPitch;
            target = v < 0 ? Math.Max((int)Math.Floor(pos) + 1, (int)Math.Round(projected)) : Math.Min((int)Math.Ceiling(pos) - 1, (int)Math.Round(projected));
        }
        target = Math.Clamp(target, 0, n - 1);
        Log.Info($"TV Library carousel: mouse drag ended at {pos:0.00} ({(lost ? "capture lost" : $"{v:0.00} px/ms")}) → cover {_libCarouselStart + target + 1}{(Math.Abs(v) >= 0.35 ? " (flick)" : "")}");
        SelectLibCarousel(_libCarouselStart + target, "drag", fromDrag: true);
    }
}
