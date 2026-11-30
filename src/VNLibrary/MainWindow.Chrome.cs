using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace VNLibrary;

/// <summary>
/// The top bar doubles as the window caption (WindowChrome). Caption buttons are drawn in the bar; the maximize button
/// reports itself to Windows as HTMAXBUTTON, so Windows 11 shows Snap Layouts when hovering it.
/// </summary>
public partial class MainWindow
{
    private const int WM_NCHITTEST = 0x0084, WM_NCMOUSEMOVE = 0x00A0, WM_NCLBUTTONDOWN = 0x00A1, WM_NCLBUTTONUP = 0x00A2, WM_NCMOUSELEAVE = 0x02A2;
    private const int HTMAXBUTTON = 9;
    private bool _maxPressed;

    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    private const int SM_CXSIZEFRAME = 32, SM_CYSIZEFRAME = 33, SM_CXPADDEDBORDER = 92;

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int value, int size);
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33, DWMWCP_ROUND = 2;

    private void InitChrome()
    {
        if (PresentationSource.FromVisual(this) is HwndSource src) src.AddHook(ChromeHook);
        // v1.8: native Windows 11 rounded corners. A WindowChrome window with no glass frame doesn't get them by default; asking
        // DWM explicitly rounds all four corners and clips the whole window (top bar, backdrop, transparency) to that outline.
        // DWM itself squares them while the window is maximized or snapped. Older Windows ignores the attribute.
        int round = DWMWCP_ROUND;
        int hr = DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
        if (hr != 0) VNLibrary.Core.Log.Info($"Rounded window corners unavailable (DWM 0x{hr:X8})");
        StateChanged += (_, _) => UpdateChromeState();
        UpdateChromeState();
    }

    /// <summary>A maximized WindowChrome window extends past the screen by the resize frame; inset the content by that much.</summary>
    private void UpdateChromeState()
    {
        bool max = WindowState == WindowState.Maximized;
        MaxGlyph.Text = max ? "" : "";
        MaxButton.ToolTip = max ? "Restore down" : "Maximize";
        System.Windows.Automation.AutomationProperties.SetName(MaxButton, max ? "Restore" : "Maximize");
        if (max)
        {
            double scale = VisualTreeHelperDpi();
            double x = (GetSystemMetrics(SM_CXSIZEFRAME) + GetSystemMetrics(SM_CXPADDEDBORDER)) / scale;
            double y = (GetSystemMetrics(SM_CYSIZEFRAME) + GetSystemMetrics(SM_CXPADDEDBORDER)) / scale;
            RootGrid.Margin = new Thickness(x, y, x, y);
        }
        else RootGrid.Margin = new Thickness(0);
    }

    private double VisualTreeHelperDpi() => System.Windows.Media.VisualTreeHelper.GetDpi(this).DpiScaleX;

    private bool OverMaxButton(nint lParam)
    {
        if (!MaxButton.IsVisible) return false;
        int x = unchecked((short)(lParam & 0xFFFF)), y = unchecked((short)((lParam >> 16) & 0xFFFF));
        try
        {
            var p = MaxButton.PointFromScreen(new Point(x, y));
            return p.X >= 0 && p.Y >= 0 && p.X < MaxButton.ActualWidth && p.Y < MaxButton.ActualHeight;
        }
        catch (InvalidOperationException) { return false; }
    }

    private nint ChromeHook(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        switch (msg)
        {
            case WM_NCHITTEST when OverMaxButton(lParam):
                handled = true;
                MaxButton.Tag = "hover";
                return HTMAXBUTTON;
            case WM_NCMOUSEMOVE:
                if ((int)wParam != HTMAXBUTTON) MaxButton.Tag = null;
                break;
            case WM_NCMOUSELEAVE:
                MaxButton.Tag = null;
                _maxPressed = false;
                break;
            case WM_NCLBUTTONDOWN when (int)wParam == HTMAXBUTTON:
                _maxPressed = true;
                handled = true;
                break;
            case WM_NCLBUTTONUP when (int)wParam == HTMAXBUTTON:
                if (_maxPressed) ToggleMaximize();
                _maxPressed = false;
                handled = true;
                break;
        }
        return 0;
    }

    private void ToggleMaximize() => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void Min_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Max_Click(object sender, RoutedEventArgs e) => ToggleMaximize();
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
