using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using VNLibrary.Core;

namespace VNLibrary.Controls;

/// <summary>
/// v1.52 left-button drag scrolling (mouse only) for a ScrollViewer, either axis (v1.53): begins after 8 px of movement mostly along the
/// axis, follows the pointer while held, and ends in a short flick that slows down within about half a second. A click without a drag
/// reaches the card; a release after a drag is swallowed, so it never opens one.
/// <para>v1.65 (was a closure in MainWindow.EnableMouseDragScroll):</para>
/// <list type="bullet">
/// <item>At either end the drag's anchor moves with the pointer, so dragging on past the end and then back responds at once. Before, the
/// offset was <c>start - travel</c> clamped: every pixel dragged past the end had to be dragged back before the list moved again.</item>
/// <item>The flick samples use a Stopwatch (TickCount64 moves in ~15 ms steps, so the release speed jumped between 0 and the cap) and the
/// coast steps once per display frame on <see cref="FrameClock"/> instead of a 15 ms DispatcherTimer that beat against the display.</item>
/// <item>The pointer code is reachable for verification (<see cref="SimDown"/> / <see cref="SimMove"/> / <see cref="SimUp"/>): posted
/// mouse input never reaches a visible window, so frame-time measurements replay drags through it.</item>
/// </list>
/// </summary>
public sealed class DragScroller
{
    private readonly ScrollViewer _sv;
    private readonly string _name;
    private readonly bool _vertical;
    private readonly Func<bool> _animate;
    private readonly Func<bool> _testHeld;
    private Point? _down;
    private double _anchorOffset, _anchorAlong;
    private bool _dragging;
    private readonly List<(double T, double X)> _samples = new();
    private FrameClock? _clock;
    private double _velocity;
    private static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();
    private static double NowMs => Clock.Elapsed.TotalMilliseconds;

    public DragScroller(ScrollViewer sv, string name, bool vertical, Func<bool> animate, Func<bool> testHeld)
    {
        _sv = sv; _name = name; _vertical = vertical; _animate = animate; _testHeld = testHeld;
        sv.PreviewMouseLeftButtonDown += (_, e) => { if (e.StylusDevice is null) Down(e.GetPosition(sv)); };
        sv.PreviewMouseMove += (_, e) =>
        {
            if (_down is null || e.LeftButton != MouseButtonState.Pressed && !_testHeld() || e.StylusDevice is not null) return;
            if (Move(e.GetPosition(sv), capture: true)) e.Handled = true;
        };
        sv.PreviewMouseLeftButtonUp += (_, e) => { if (Up(e.OriginalSource)) e.Handled = true; };
        // v1.66 LostMouseCapture is a routed event: the poster Button under the press loses ITS capture when the drag takes it (CaptureMouse
        // below), and that bubbled up here. 1.65 treated it as the viewer's own loss and cancelled the drag it had just started, after one
        // 9 px step; the viewer then kept a stale capture, so the next press went to it and worked (failed and working drags alternated in
        // the user's log). Only the viewer's own loss ends a drag now. handledEventsToo: the trace sees every capture change.
        sv.AddHandler(Mouse.LostMouseCaptureEvent, new MouseEventHandler((_, e) => LostCapture(e.OriginalSource)), true);
        sv.AddHandler(Mouse.GotMouseCaptureEvent, new MouseEventHandler((_, e) => T($"cap+{Describe(e.OriginalSource)}")), true);
        sv.AddHandler(Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, e) => T($"focus:{Describe(e.NewFocus)}")), true);
        sv.AddHandler(FrameworkElement.RequestBringIntoViewEvent, new RequestBringIntoViewEventHandler((_, e) => T($"biv:{Describe(e.TargetObject)}")), true);
        sv.ScrollChanged += (_, e) => { if (_vertical ? e.VerticalChange != 0 : e.HorizontalChange != 0) T($"s{Off:0}"); };
    }

    /// <summary>Verification only: the 1.65 rule (any capture loss under the viewer ends the drag), to confirm the cause by reverting.</summary>
    public static bool LegacyCaptureRule { get; set; }

    private void LostCapture(object? source)
    {
        bool own = ReferenceEquals(source, _sv);
        T($"cap-{Describe(source)}{(_dragging ? "!" : "")}");
        if (!_dragging || _testHeld()) return; // (posted test input has no real button down, so the system drops the capture)
        if (!LegacyCaptureRule && (!own || Mouse.Captured == _sv)) return; // a card's press capture moving to the viewer is the drag starting
        _dragging = false; _down = null;
        Log.Info($"{_name}: mouse drag cancelled at {Off:0} ({(own ? "the list lost the mouse capture" : $"capture moved from {Describe(source)}")})");
        TraceEnd("capture lost");
    }

    private static string Describe(object? o) => o switch
    {
        null => "none",
        FrameworkElement { Tag: string tag } fe when tag.Length > 0 => $"{fe.GetType().Name}[{tag}]",
        FrameworkElement { Name.Length: > 0 } fe => fe.Name,
        _ => o.GetType().Name,
    };

    public bool Dragging => _dragging;
    public bool Coasting => _clock?.Running == true;
    public bool Trace { get; set; }
    public static bool DebugLog { get; set; }

    private double Off => _vertical ? _sv.VerticalOffset : _sv.HorizontalOffset;
    private double Max => _vertical ? Math.Max(0, _sv.ExtentHeight - _sv.ViewportHeight) : Math.Max(0, _sv.ExtentWidth - _sv.ViewportWidth);
    private void To(double v) { if (_vertical) _sv.ScrollToVerticalOffset(v); else _sv.ScrollToHorizontalOffset(v); }
    private double Along(Point p) => _vertical ? p.Y : p.X;

    private void StopFlick() { _clock?.Stop(); _velocity = 0; }

    private void Down(Point p)
    {
        StopFlick();
        _down = p; _anchorOffset = Off; _anchorAlong = Along(p); _dragging = false; _samples.Clear();
        TraceBegin();
    }

    /// <returns>true while dragging (the move is the drag's, not the card's)</returns>
    private bool Move(Point p, bool capture)
    {
        if (_down is not { } d) return false;
        double along = _vertical ? p.Y - d.Y : p.X - d.X, across = _vertical ? p.X - d.X : p.Y - d.Y;
        if (!_dragging)
        {
            if (Math.Abs(along) < 8 || Math.Abs(along) < Math.Abs(across) || Max <= 0) { T($"p{along:0}"); return false; }
            var held = Mouse.Captured;
            _dragging = true;
            if (capture) _sv.CaptureMouse(); // the card under the pointer loses its press: no click at release
            T($"start@{Off:0} held:{Describe(held)}");
            Log.Info($"{_name}: mouse drag started at {Off:0} (of {Max:0}){(DebugLog ? $"; press held by {Describe(held)}" : "")}");
        }
        double t0 = NowMs, max = Max, a = Along(p);
        double want = _anchorOffset - (a - _anchorAlong);
        // v1.65 at an end the anchor follows the pointer: a reversal moves the list at once
        if (want < 0) { _anchorOffset = 0; _anchorAlong = a; want = 0; }
        else if (want > max) { _anchorOffset = max; _anchorAlong = a; want = max; }
        To(want);
        _samples.Add((t0, a));
        _samples.RemoveAll(s => t0 - s.T > 90);
        T($"m{want:0}{(want <= 0 || want >= max ? "|" : "")}"); // requested; "s" entries are what the viewer applied
        return true;
    }

    private bool Up(object? source)
    {
        bool was = _dragging, pressed = _down is not null;
        _down = null; _dragging = false;
        if (!was)
        {
            if (Mouse.Captured == _sv) _sv.ReleaseMouseCapture(); // v1.66 never keep the capture past the release (1.65 could, after a cancelled drag)
            if (pressed && DebugLog) Log.Info($"{_name}: press without a drag passed on to '{(source as FrameworkElement)?.DataContext?.GetType().Name ?? source?.GetType().Name}' (not handled)");
            TraceEnd("click");
            return false;
        }
        if (Mouse.Captured == _sv) _sv.ReleaseMouseCapture();
        double off = Off, max = Max;
        // the pointer's speed over the last 90 ms; none at an end (the list can't go further that way)
        if (_samples.Count >= 2 && _samples[^1].T > _samples[0].T)
            _velocity = Math.Clamp(-(_samples[^1].X - _samples[0].X) / (_samples[^1].T - _samples[0].T), -3.0, 3.0); // px per ms, capped
        if (_velocity < 0 && off <= 0 || _velocity > 0 && off >= max) _velocity = 0;
        Log.Info($"{_name}: mouse drag ended at {off:0}; flick {_velocity:0.00} px/ms");
        if (Math.Abs(_velocity) < 0.15 || !_animate()) { _velocity = 0; TraceEnd("released"); return true; }
        T($"up{_velocity:0.00}");
        _clock ??= new FrameClock(_sv.Dispatcher, Coast);
        _clock.Start();
        return true;
    }

    private void Coast(double dt)
    {
        dt = Math.Clamp(dt, 1, 50);
        double max = Max, next = Off + _velocity * dt;
        To(Math.Clamp(next, 0, max));
        T($"c{dt:0.0}@{Math.Clamp(next, 0, max):0}");
        _velocity *= Math.Pow(0.993, dt); // about half a second to settle
        if (Math.Abs(_velocity) < 0.03 || next <= 0 || next >= max) { StopFlick(); TraceEnd("coasted"); }
    }

    // ---------- verification ----------
    public void SimDown(Point p) => Down(p);
    public void SimMove(Point p) => Move(p, capture: false);
    public void SimUp() => Up(null);

    private readonly System.Text.StringBuilder _trace = new();
    private double _traceT0 = -1;
    private void T(string what) { if (Trace && _traceT0 >= 0 && _trace.Length < 8000) _trace.Append($"{NowMs - _traceT0:0.0}:{what} "); }
    private void TraceBegin() { if (!Trace) return; _trace.Clear(); _traceT0 = NowMs; T("down"); }
    private void TraceEnd(string why)
    {
        if (!Trace || _traceT0 < 0) return;
        Log.Info($"{_name} drag trace ({why}): {_trace}");
        _traceT0 = -1;
    }
}
