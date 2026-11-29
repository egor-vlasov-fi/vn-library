using VNLibrary.Core.Models;

namespace VNLibrary.Core.Input;

/// <summary>
/// Turns gamepad snapshots into keyboard/mouse output for one game session.
/// Guarantees:
/// <list type="bullet">
/// <item>Output only while <c>active</c> (connected + game window in the foreground).</item>
/// <item>Every injected held key/button is released on focus loss, disconnect, profile change or stop.</item>
/// <item>After any interruption, buttons still held must be released and pressed again before they act.</item>
/// </list>
/// Thread-safe: <see cref="Update"/> runs on the input thread, <see cref="ReleaseAll"/> may be called from anywhere.
/// </summary>
public sealed class RemapEngine
{
    private const double WheelRepeatDelay = 0.40, WheelRepeatInterval = 0.09;

    private readonly IInputSink _sink;
    private readonly object _gate = new();
    private ControllerProfile _profile;
    private Dictionary<PadButton, ButtonBinding> _map = new();

    private readonly Dictionary<(int Kind, int Code), int> _held = new(); // Kind 0 = key, 1 = mouse
    private ulong _prevEffective;
    private ulong _suppressed;
    private bool _wasActive;
    private bool _shutdown;
    private double _accX, _accY;
    private readonly Dictionary<PadButton, double> _wheelTimers = new();

    public RemapEngine(IInputSink sink, ControllerProfile profile)
    {
        _sink = sink;
        _profile = profile;
        RebuildMap();
    }

    public bool IsActive { get { lock (_gate) return _wasActive; } }

    /// <summary>
    /// Raised (on the input thread) when a button bound to <see cref="BindingAction.TakeScreenshot"/> is pressed while the
    /// game is in front. Press edges only, so holding the button gives one request.
    /// </summary>
    public event Action? ScreenshotRequested;
    public int HeldCount { get { lock (_gate) return _held.Count; } }

    /// <summary>Swap in an edited profile. Held outputs are released and a fresh press is required.</summary>
    public void SetProfile(ControllerProfile profile)
    {
        lock (_gate)
        {
            ReleaseAllLocked();
            _profile = profile.Clone().Normalize();
            RebuildMap();
        }
    }

    private void RebuildMap()
    {
        _map = new();
        foreach (var b in _profile.Bindings)
            if (b.Action != BindingAction.None) _map[b.Button] = b; // last binding for a button wins
    }

    public void Update(in GamepadSnapshot snap, bool foreground, double dt)
    {
        lock (_gate)
        {
            if (_shutdown) return;
            ulong buttons = snap.Connected ? snap.ButtonsWithTriggers(_profile.TriggerThreshold) : 0;
            bool active = snap.Connected && foreground;

            if (!active)
            {
                if (_wasActive || _held.Count > 0) ReleaseAllLocked();
                _wasActive = false;
                return;
            }

            if (!_wasActive)
            {
                // Resuming (session start, focus regained, reconnect): ignore anything already held.
                _suppressed = buttons;
                _prevEffective = 0;
                _accX = _accY = 0;
                _wasActive = true;
            }

            _suppressed &= buttons; // a suppressed button becomes usable once released
            ulong effective = buttons & ~_suppressed;
            ulong pressed = effective & ~_prevEffective;
            ulong released = _prevEffective & ~effective;
            _prevEffective = effective;

            if (released != 0) ForEachBit(released, b => OnRelease(b));
            if (pressed != 0) ForEachBit(pressed, b => OnPress(b));
            TickWheelRepeat(dt);
            if (_profile.LeftStickMouse || _profile.RightStickMouse) MoveStick(snap, dt);
        }
    }

    /// <summary>Permanently stop: release everything and ignore any later (in-flight) updates.</summary>
    public void Shutdown()
    {
        lock (_gate)
        {
            _shutdown = true;
            ReleaseAllLocked();
            _wasActive = false;
        }
    }

    /// <summary>Release every injected held input. Safe to call repeatedly and from any thread.</summary>
    public void ReleaseAll()
    {
        lock (_gate)
        {
            ReleaseAllLocked();
            _wasActive = false;
        }
    }

    private void ReleaseAllLocked()
    {
        foreach (var ((kind, code), _) in _held.ToList())
        {
            if (kind == 0) _sink.Key((ushort)code, false);
            else _sink.Mouse((MouseButton)code, false);
        }
        _held.Clear();
        _wheelTimers.Clear();
        _prevEffective = 0;
        _accX = _accY = 0;
    }

    private void OnPress(PadButton b)
    {
        if (!_map.TryGetValue(b, out var bind)) return;
        switch (bind.Action)
        {
            case BindingAction.KeyTap when bind.VirtualKey != 0:
                // If the same key is currently held by another button, don't release it under that button.
                if (!_held.ContainsKey((0, bind.VirtualKey))) { _sink.Key(bind.VirtualKey, true); _sink.Key(bind.VirtualKey, false); }
                break;
            case BindingAction.KeyHold when bind.VirtualKey != 0:
                Hold((0, bind.VirtualKey));
                break;
            case BindingAction.MouseLeft: Hold((1, (int)MouseButton.Left)); break;
            case BindingAction.MouseRight: Hold((1, (int)MouseButton.Right)); break;
            case BindingAction.MouseMiddle: Hold((1, (int)MouseButton.Middle)); break;
            case BindingAction.WheelUp: _sink.Wheel(120); _wheelTimers[b] = -WheelRepeatDelay; break;
            case BindingAction.WheelDown: _sink.Wheel(-120); _wheelTimers[b] = -WheelRepeatDelay; break;
            case BindingAction.TakeScreenshot: ScreenshotRequested?.Invoke(); break;
        }
    }

    private void OnRelease(PadButton b)
    {
        _wheelTimers.Remove(b);
        if (!_map.TryGetValue(b, out var bind)) return;
        switch (bind.Action)
        {
            case BindingAction.KeyHold when bind.VirtualKey != 0: Unhold((0, bind.VirtualKey)); break;
            case BindingAction.MouseLeft: Unhold((1, (int)MouseButton.Left)); break;
            case BindingAction.MouseRight: Unhold((1, (int)MouseButton.Right)); break;
            case BindingAction.MouseMiddle: Unhold((1, (int)MouseButton.Middle)); break;
        }
    }

    private void Hold((int Kind, int Code) id)
    {
        _held.TryGetValue(id, out var n);
        _held[id] = n + 1;
        if (n == 0) Emit(id, true);
    }

    private void Unhold((int Kind, int Code) id)
    {
        if (!_held.TryGetValue(id, out var n)) return;
        if (n <= 1) { _held.Remove(id); Emit(id, false); }
        else _held[id] = n - 1;
    }

    private void Emit((int Kind, int Code) id, bool down)
    {
        if (id.Kind == 0) _sink.Key((ushort)id.Code, down);
        else _sink.Mouse((MouseButton)id.Code, down);
    }

    private void TickWheelRepeat(double dt)
    {
        if (_wheelTimers.Count == 0) return;
        foreach (var b in _wheelTimers.Keys.ToList())
        {
            var t = _wheelTimers[b] + dt;
            while (t >= WheelRepeatInterval)
            {
                t -= WheelRepeatInterval;
                if (_map.TryGetValue(b, out var bind))
                    _sink.Wheel(bind.Action == BindingAction.WheelUp ? 120 : -120);
            }
            _wheelTimers[b] = t;
        }
    }

    /// <summary>Radial dead zone + quadratic response curve, returned as pixels/second.</summary>
    public static (double Vx, double Vy) StickVelocity(double x, double y, double deadZone, double speed)
    {
        double mag = Math.Sqrt(x * x + y * y);
        if (mag <= deadZone || mag < 1e-6) return (0, 0);
        double norm = Math.Min(1.0, (Math.Min(mag, 1.0) - deadZone) / (1.0 - deadZone));
        double scale = norm * norm * speed / mag;
        return (x * scale, y * scale);
    }

    /// <summary>
    /// Cursor velocity from whichever enabled stick is pushed harder. Both sticks never add up, so moving
    /// both at once is never faster than moving one.
    /// </summary>
    public static (double Vx, double Vy) CombinedStickVelocity(in GamepadSnapshot s, bool left, bool right, double deadZone, double speed)
    {
        var l = left ? StickVelocity(s.LeftX, s.LeftY, deadZone, speed) : (0, 0);
        var r = right ? StickVelocity(s.RightX, s.RightY, deadZone, speed) : (0, 0);
        return l.Vx * l.Vx + l.Vy * l.Vy > r.Vx * r.Vx + r.Vy * r.Vy ? l : r;
    }

    private void MoveStick(in GamepadSnapshot snap, double dt)
    {
        var (vx, vy) = CombinedStickVelocity(snap, _profile.LeftStickMouse, _profile.RightStickMouse, _profile.StickDeadZone, _profile.StickSpeed);
        if (vx == 0 && vy == 0) { _accX = _accY = 0; return; }
        _accX += vx * dt;
        _accY += vy * dt;
        int ix = (int)Math.Truncate(_accX), iy = (int)Math.Truncate(_accY);
        if (ix == 0 && iy == 0) return;
        _accX -= ix; _accY -= iy;
        _sink.MoveCursor(ix, iy);
    }

    private static void ForEachBit(ulong mask, Action<PadButton> f)
    {
        while (mask != 0)
        {
            int i = System.Numerics.BitOperations.TrailingZeroCount(mask);
            mask &= mask - 1;
            f((PadButton)i);
        }
    }
}
