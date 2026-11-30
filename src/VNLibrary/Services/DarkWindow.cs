using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace VNLibrary.Services;

/// <summary>Dark title bar matching the app background (Windows 10 20H1+ / Windows 11).</summary>
public static class DarkWindow
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int value, int size);

    public static void Apply(Window w)
    {
        w.Style ??= (Style)Application.Current.FindResource("WindowBase");
        ThemeService.Attach(w); // the window's own animatable copies of the themable brushes
        // Verification hook (see MainWindow.ApplyDebugPlacement): UI checks never take focus from the user's other windows.
        // v1.19: plus WS_EX_NOACTIVATE, activation tracing and handing the foreground back (ActivationGuard).
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("VNLIBRARY_DEBUG_WINDOW"))) w.ShowActivated = false;
        ActivationGuard.Attach(w);
        w.SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(w).Handle;
            int on = 1;
            DwmSetWindowAttribute(hwnd, 20, ref on, sizeof(int));        // DWMWA_USE_IMMERSIVE_DARK_MODE
            int caption = 0x00_14_10_0E;                                 // COLORREF 0x00BBGGRR = #0E1014
            DwmSetWindowAttribute(hwnd, 35, ref caption, sizeof(int));   // DWMWA_CAPTION_COLOR (Win11)
            int text = 0x00_F1_EB_E9;
            DwmSetWindowAttribute(hwnd, 36, ref text, sizeof(int));      // DWMWA_TEXT_COLOR
            ThemeService.ApplyCaption(w);                                // follows the novel's palette when that theme is on
        };
    }

    public static bool IsProcessElevated()
    {
        using var id = System.Security.Principal.WindowsIdentity.GetCurrent();
        return new System.Security.Principal.WindowsPrincipal(id).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
    }
}
