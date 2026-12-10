import os
R = r'C:\Claude Projects\VN\src\VNLibrary'
def patch(name, pairs):
    p = os.path.join(R, name)
    s = open(p, encoding='utf-8').read()
    for old, new in pairs:
        assert old in s, (name, old[:70])
        s = s.replace(old, new, 1)
    open(p, 'w', encoding='utf-8').write(s)

patch('MainWindow.Stick.cs', [
    ('''        if (msg != WM_APP_DEBUG_STICK) return IntPtr.Zero;''',
     '''        if (msg == WM_APP_DEBUG_LSTICK)
        {
            // v1.30 verification: the left stick held at x (thousandths, signed) for lParam ms, through the real repeat logic.
            handled = true;
            float x = (int)(long)wParam / 1000f;
            int lms = Math.Clamp((int)(long)lParam, 16, 10_000);
            Dispatcher.BeginInvoke(() => _pad.SimulateLeftStick(x, lms), DispatcherPriority.Input);
            return IntPtr.Zero;
        }
        if (msg != WM_APP_DEBUG_STICK) return IntPtr.Zero;'''),
    ('private const int WM_APP_DEBUG_STICK = 0x8000 + 0x57;', 'private const int WM_APP_DEBUG_STICK = 0x8000 + 0x57, WM_APP_DEBUG_LSTICK = 0x8000 + 0x5A;'),
])
patch(r'Services\PadNavigator.cs', [
    ('''    // ---------- v1.21 right-stick scrolling ----------''',
     '''    /// <summary>v1.30 verification hook: the left stick held horizontally at <paramref name="x"/> for <paramref name="ms"/>, then released;
    /// fed through the same <see cref="PadNavInput"/> as a real controller (press threshold, hold delay, repeat rate).</summary>
    public void SimulateLeftStick(float x, int ms)
    {
        var input = new PadNavInput();
        var buf = new List<NavCommand>();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        double last = 0;
        int sent = 0;
        Log.Info($"Left stick (debug): held at {x:0.00} for {ms} ms");
        input.Update(GamepadSnapshot.Disconnected with { Connected = true }, 0.016, buf); // rest first (arms the input)
        buf.Clear();
        var t = new DispatcherTimer(DispatcherPriority.Input, _main.Dispatcher) { Interval = TimeSpan.FromMilliseconds(16) };
        t.Tick += (_, _) =>
        {
            double now = clock.Elapsed.TotalSeconds;
            bool held = now * 1000 < ms;
            var snap = new GamepadSnapshot(true, 0, held ? x : 0, 0, 0, 0, 0, 0);
            buf.Clear();
            input.Update(snap, now - last, buf);
            last = now;
            foreach (var c in buf) { sent++; Handle(c, "pad"); }
            if (!held) { t.Stop(); Log.Info($"Left stick (debug): released after {ms} ms, {sent} command(s)"); }
        };
        t.Start();
    }

    // ---------- v1.21 right-stick scrolling ----------'''),
])
print('ok')
