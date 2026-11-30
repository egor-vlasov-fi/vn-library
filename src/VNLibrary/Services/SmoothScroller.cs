using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using VNLibrary.Core;
using VNLibrary.Core.Models;

namespace VNLibrary.Services;

/// <summary>
/// v1.15 smooth vertical scrolling for the Library page. Mouse-wheel ticks and controller reveals ease toward a target
/// (<see cref="SmoothScrollMath"/>, about 150 ms) instead of jumping. Further ticks move the target at once; reversing starts
/// from where the page is. Anything else that moves the page (dragging the scroll bar, a direct jump, UI Automation) ends the
/// motion and is followed as is. With Windows animations turned off (reduced motion), every scroll is direct.
/// </summary>
public sealed class SmoothScroller
{
    private readonly ScrollViewer _sv;
    private double _target = double.NaN;
    private double _lastSet = double.NaN;
    private TimeSpan _lastFrame;
    private bool _running;
    // Diagnostics for one motion: where it started, how long it ran, and whether it ever went past its target.
    private double _motionFrom, _overshoot;
    private int _frames, _retargets;
    private readonly System.Diagnostics.Stopwatch _motionClock = new();

    public SmoothScroller(ScrollViewer sv)
    {
        _sv = sv;
        sv.PreviewMouseWheel += OnWheel;
        sv.ScrollChanged += OnScrollChanged;
        sv.Unloaded += (_, _) => Stop();
    }

    /// <summary>Windows' "Animation effects" setting; off = reduced motion.</summary>
    public static bool MotionEnabled => SystemParameters.ClientAreaAnimation;

    /// <summary>Where the page is heading (the current offset when not moving).</summary>
    public double Target => _running && double.IsFinite(_target) ? _target : _sv.VerticalOffset;
    public bool IsAnimating => _running;

    /// <summary>Pixels per wheel notch: the system's lines-per-notch setting at 16 px a line (WPF's own step), at least 48.</summary>
    private static double PixelsPerNotch => Math.Max(3, SystemParameters.WheelScrollLines > 0 ? SystemParameters.WheelScrollLines : 3) * 16;

    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Handled || _sv.ScrollableHeight <= 0) return;
        // A scrollable control under the cursor inside the page (none today) keeps its own wheel.
        if (e.OriginalSource is DependencyObject d && InnerScrollable(d)) return;
        e.Handled = true;
        Wheel(e.Delta);
    }

    /// <summary>One wheel movement (120 = one notch up). Also used by the verification hook.</summary>
    public void Wheel(int delta)
    {
        if (_sv.ScrollableHeight <= 0) return;
        ScrollTo(SmoothScrollMath.WheelTarget(Target, _sv.VerticalOffset, delta, PixelsPerNotch, _sv.ScrollableHeight));
    }

    private bool InnerScrollable(DependencyObject d)
    {
        for (var p = d; p is not null && !ReferenceEquals(p, _sv); p = p is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(p) : LogicalTreeHelper.GetParent(p))
            if (p is ScrollViewer inner && inner.ScrollableHeight > 0) return true;
        return false;
    }

    /// <summary>Ease to an offset (clamped to the page). Direct when motion is reduced.</summary>
    public void ScrollTo(double offset)
    {
        double t = Math.Clamp(offset, 0, Math.Max(0, _sv.ScrollableHeight));
        if (!MotionEnabled) { Stop(); Set(t); return; }
        if (_running && Math.Abs(t - _target) > 0.5) _retargets++;
        _target = t;
        if (Math.Abs(t - _sv.VerticalOffset) <= SmoothScrollMath.SettleDistance) { Stop(); Set(t); return; }
        if (_running) return;
        _running = true;
        _motionFrom = _sv.VerticalOffset; _overshoot = 0; _frames = 0; _retargets = 0; _motionClock.Restart();
        _lastFrame = TimeSpan.Zero;
        CompositionTarget.Rendering += OnRendering;
    }

    /// <summary>Jump without easing (restoring a saved position); ends any motion.</summary>
    public void JumpTo(double offset) { Stop(); Set(offset); }

    public void Stop()
    {
        if (!_running) return;
        _running = false;
        _target = double.NaN;
        CompositionTarget.Rendering -= OnRendering;
    }

    private void Set(double offset)
    {
        _lastSet = offset;
        _sv.ScrollToVerticalOffset(offset);
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        var now = e is RenderingEventArgs r ? r.RenderingTime : TimeSpan.Zero;
        double dt = _lastFrame == TimeSpan.Zero ? 16 : (now - _lastFrame).TotalMilliseconds;
        if (dt <= 0) return; // same frame
        _lastFrame = now;
        double target = Math.Clamp(_target, 0, Math.Max(0, _sv.ScrollableHeight)); // the page may have become shorter
        double cur = _sv.VerticalOffset;
        double next = SmoothScrollMath.Step(cur, target, dt);
        if (Math.Sign(target - cur) != 0 && Math.Sign(target - next) == -Math.Sign(target - cur)) _overshoot = Math.Max(_overshoot, Math.Abs(next - target));
        _frames++;
        Set(next);
        if (next == target)
        {
            Log.Info($"Smooth scroll: {_motionFrom:0} → {target:0} in {_motionClock.ElapsedMilliseconds} ms ({_frames} frames, {_retargets} retargets, overshoot {_overshoot:0.0} px)");
            Stop();
        }
    }

    private void OnScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (!_running || e.VerticalChange == 0) return;
        // Our own frame lands within a pixel of what we set; anything else (thumb drag, a direct jump) takes over.
        if (!double.IsNaN(_lastSet) && Math.Abs(_sv.VerticalOffset - _lastSet) > 1.0 && Math.Abs(_sv.VerticalOffset - _sv.ScrollableHeight) > 1.0)
        {
            Log.Info($"Smooth scroll: page moved to {_sv.VerticalOffset:0} by something else; following it");
            Stop();
        }
    }
}
