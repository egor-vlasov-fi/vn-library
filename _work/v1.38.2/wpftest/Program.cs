// v1.38.2 minimal WPF frame test: a borderless window covering one monitor (never activated), a full-screen gradient and a
// moving block; "mode" full = the whole window's opacity pulses (full-screen dirty every frame, like the Details slide).
// Logs UI-thread Rendering ticks per 500 ms. usage: wpftest x y w h seconds mode log
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
public static class Prog
{
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint h, nint a, int x, int y, int w, int hh, uint f);
    [STAThread] public static void Main(string[] a)
    {
        int x = int.Parse(a[0]), y = int.Parse(a[1]), w = int.Parse(a[2]), h = int.Parse(a[3]), secs = int.Parse(a[4]); string mode = a[5], log = a[6];
        var app = new Application();
        var grid = new Grid { Background = new LinearGradientBrush(Colors.DarkSlateBlue, Colors.Black, 30) };
        var block = new Rectangle { Width = 300, Height = 300, Fill = Brushes.Orange, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        var tt = new TranslateTransform(); block.RenderTransform = tt; grid.Children.Add(block);
        var win = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowActivated = false, Content = grid, Left = 0, Top = 0, Width = 400, Height = 300, Title = "wpftest" };
        win.SourceInitialized += (_, _) => SetWindowPos(new WindowInteropHelper(win).Handle, 0, x, y, w, h, 0x0010 | 0x0004);
        var lines = new List<string>(); var sw = System.Diagnostics.Stopwatch.StartNew(); int ticks = 0; double last = 0, worst = 0, bucket = 0; TimeSpan stamp = default;
        CompositionTarget.Rendering += (_, e) =>
        {
            if (e is RenderingEventArgs r) { if (r.RenderingTime == stamp) return; stamp = r.RenderingTime; }
            double now = sw.Elapsed.TotalMilliseconds; worst = Math.Max(worst, now - last); last = now; ticks++;
            if (now - bucket >= 500) { lines.Add($"{now:0} ms: {ticks * 2} ticks/s, worst gap {worst:0} ms"); ticks = 0; worst = 0; bucket = now; }
            if (now > secs * 1000) { System.IO.File.WriteAllLines(log, lines); app.Shutdown(); }
        };
        win.Loaded += (_, _) =>
        {
            tt.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, 1500, TimeSpan.FromSeconds(1.5)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
            if (mode == "full") grid.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, 0.6, TimeSpan.FromSeconds(0.7)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
        };
        app.Run(win);
    }
}

