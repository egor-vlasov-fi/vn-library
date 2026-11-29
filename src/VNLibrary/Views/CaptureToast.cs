using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace VNLibrary.Views;

/// <summary>
/// Brief confirmation over the game after a capture: never takes focus, ignores the mouse, fades out after a moment.
/// Placed at the bottom-right of the game window (physical pixel rectangle).
/// </summary>
public sealed class CaptureToast : Window
{
    [DllImport("user32.dll")] private static extern int GetWindowLongW(nint h, int i);
    [DllImport("user32.dll")] private static extern int SetWindowLongW(nint h, int i, int v);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint h, nint after, int x, int y, int cx, int cy, uint flags);
    private const int GWL_EXSTYLE = -20, WS_EX_NOACTIVATE = 0x08000000, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_TOPMOST = 0x8;

    private static CaptureToast? _current;
    private readonly (int L, int T, int R, int B) _target;

    private CaptureToast(string text, bool ok, (int L, int T, int R, int B) target)
    {
        _target = target;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Focusable = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = -10000; Top = -10000;
        var accent = ok ? (Brush)Application.Current.FindResource("AccentBrush") : (Brush)Application.Current.FindResource("DangerBrush");
        Content = new Border
        {
            CornerRadius = new CornerRadius(10),
            Background = new SolidColorBrush(Color.FromArgb(0xEE, 0x1D, 0x15, 0x18)),
            BorderBrush = accent,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(14, 9, 16, 10),
            MaxWidth = 460,
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children =
                {
                    new TextBlock { Text = ok ? "" : "", FontFamily = (FontFamily)Application.Current.FindResource("IconFont"), FontSize = 15, Foreground = accent, Margin = new Thickness(0, 1, 10, 0), VerticalAlignment = VerticalAlignment.Top },
                    new TextBlock { Text = text, Foreground = (Brush)Application.Current.FindResource("TextBrush"), FontSize = 13.5, TextWrapping = TextWrapping.Wrap, MaxWidth = 400 },
                },
            },
        };
        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            SetWindowLongW(h, GWL_EXSTYLE, GetWindowLongW(h, GWL_EXSTYLE) | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_TOPMOST);
        };
        ContentRendered += (_, _) => Place();
    }

    /// <summary>Place in physical pixels at the target's bottom-right corner (works across monitors with any scaling).</summary>
    private void Place()
    {
        var h = new WindowInteropHelper(this).Handle;
        var dpi = VisualTreeHelper.GetDpi(this);
        int w = (int)Math.Ceiling(ActualWidth * dpi.DpiScaleX), hh = (int)Math.Ceiling(ActualHeight * dpi.DpiScaleY);
        int x = _target.R - w - 24, y = _target.B - hh - 24;
        SetWindowPos(h, -1 /* HWND_TOPMOST */, Math.Max(_target.L, x), Math.Max(_target.T, y), 0, 0, 0x0001 | 0x0010 | 0x0040); // NOSIZE|NOACTIVATE|SHOWWINDOW
    }

    public static void Show(string text, bool ok, (int L, int T, int R, int B) target)
    {
        _current?.Close();
        var t = new CaptureToast(text, ok, target);
        _current = t;
        t.Show();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ok ? 1800 : 4500) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(250));
            fade.Completed += (_, _) => { t.Close(); if (ReferenceEquals(_current, t)) _current = null; };
            t.BeginAnimation(OpacityProperty, fade);
        };
        timer.Start();
    }
}
