using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;
using VNLibrary.Core;

namespace VNLibrary.Services;

public enum BackdropMode
{
    /// <summary>Opaque window (transparency 0%, or the effect is unavailable).</summary>
    Solid,
    /// <summary>The desktop and windows behind show through translucent app surfaces.</summary>
    Clear,
    /// <summary>As <see cref="Clear"/>, but what shows through is blurred (Windows 11 acrylic).</summary>
    Acrylic,
}

/// <summary>
/// Window transparency. DWM composes the window with WPF's per-pixel alpha (blur-behind with an empty region for a clear
/// view, or the frame extended under a Windows 11 acrylic backdrop for a blurred one); app surfaces then use translucent
/// brushes while text, controls and covers stay opaque. Falls back to the solid window when Windows transparency effects
/// are off or DWM refuses.
/// </summary>
public static class Backdrop
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MARGINS { public int Left, Right, Top, Bottom; }

    [DllImport("dwmapi.dll")] private static extern int DwmExtendFrameIntoClientArea(nint hwnd, ref MARGINS m);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmIsCompositionEnabled(out bool enabled);
    [DllImport("dwmapi.dll")] private static extern int DwmEnableBlurBehindWindow(nint hwnd, ref DWM_BLURBEHIND bb);
    [DllImport("gdi32.dll")] private static extern nint CreateRectRgn(int l, int t, int r, int b);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint obj);

    [StructLayout(LayoutKind.Sequential)]
    private struct DWM_BLURBEHIND { public int dwFlags; public int fEnable; public nint hRgnBlur; public int fTransitionOnMaximized; }
    private const int DWM_BB_ENABLE = 1, DWM_BB_BLURREGION = 2;

    /// <summary>
    /// Per-pixel alpha without blur: "blur behind" restricted to an empty region makes DWM honour the client area's
    /// alpha while blurring nothing. (An extended frame without a system backdrop is composed over black.)
    /// </summary>
    private static bool SetPerPixelAlpha(nint hwnd, bool on)
    {
        var rgn = on ? CreateRectRgn(0, 0, -1, -1) : 0;
        try
        {
            var bb = new DWM_BLURBEHIND { dwFlags = DWM_BB_ENABLE | (on ? DWM_BB_BLURREGION : 0), fEnable = on ? 1 : 0, hRgnBlur = rgn };
            return DwmEnableBlurBehindWindow(hwnd, ref bb) == 0;
        }
        finally { if (rgn != 0) DeleteObject(rgn); }
    }

    /// <summary>v1.60.1 the in-game overlay: per-pixel alpha for a plain (non-layered) window, composed by DWM on the GPU.</summary>
    public static bool EnableClearAlpha(nint hwnd) => SetPerPixelAlpha(hwnd, true);

    private const int DWMWA_CAPTION_COLOR = 35, DWMWA_SYSTEMBACKDROP_TYPE = 38;
    private const int DWMSBT_NONE = 1, DWMSBT_TRANSIENTWINDOW = 3;
    private const int CaptionDark = 0x00_14_10_0E; // #0E1014
    private const int CaptionDefault = unchecked((int)0xFFFFFFFF); // DWMWA_COLOR_DEFAULT

    /// <summary>Acrylic blur needs Windows 11 22H2 (build 22621) or later.</summary>
    public static bool BlurSupported => Environment.OSVersion.Version.Build >= 22621;

    public static bool TransparencyEffectsOn
    {
        get
        {
            try { return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 1) is not int v || v != 0; }
            catch { return true; }
        }
    }

    private static bool CompositionOn
    {
        get { try { return DwmIsCompositionEnabled(out var on) == 0 && on; } catch { return false; } }
    }

    /// <summary>Why window transparency can't be used right now, or null if it can.</summary>
    public static string? Unavailable =>
        !TransparencyEffectsOn ? "Windows transparency effects are off (Settings → Personalization → Colors), so the window stays solid."
        : !CompositionOn ? "Desktop composition is unavailable, so the window stays solid."
        : null;

    /// <summary>Set the window's backdrop. Returns the mode actually in effect.</summary>
    public static BackdropMode Apply(Window w, bool transparent, bool blur)
    {
        var hwnd = new WindowInteropHelper(w).Handle;
        if (hwnd == 0) return BackdropMode.Solid;
        var src = HwndSource.FromHwnd(hwnd);
        var mode = BackdropMode.Solid;
        if (transparent && Unavailable is null)
        {
            var m = new MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
            bool acrylic = blur && BlurSupported;
            int type = acrylic ? DWMSBT_TRANSIENTWINDOW : DWMSBT_NONE;
            bool ok;
            if (acrylic)
            {
                SetPerPixelAlpha(hwnd, false);
                ok = DwmExtendFrameIntoClientArea(hwnd, ref m) == 0
                     && DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref type, sizeof(int)) == 0;
            }
            else
            {
                var none = new MARGINS();
                DwmExtendFrameIntoClientArea(hwnd, ref none);
                if (BlurSupported) DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref type, sizeof(int));
                ok = SetPerPixelAlpha(hwnd, true);
            }
            if (ok)
            {
                // Acrylic: the title bar shares the backdrop. Clear: keep the dark caption so the frame doesn't flash light.
                int caption = acrylic ? CaptionDefault : CaptionDark;
                DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref caption, sizeof(int));
                if (src?.CompositionTarget is { } ct) ct.BackgroundColor = Colors.Transparent;
                w.Background = Brushes.Transparent;
                mode = acrylic ? BackdropMode.Acrylic : BackdropMode.Clear;
            }
            else Log.Warn("Window transparency was refused by DWM; using the solid background.");
        }
        if (mode == BackdropMode.Solid)
        {
            var m = new MARGINS();
            int type = DWMSBT_NONE, caption = CaptionDark;
            SetPerPixelAlpha(hwnd, false);
            DwmExtendFrameIntoClientArea(hwnd, ref m);
            if (BlurSupported) DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref type, sizeof(int));
            DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref caption, sizeof(int));
            var bg = (SolidColorBrush)Application.Current.FindResource("BgBrush");
            if (src?.CompositionTarget is { } ct) ct.BackgroundColor = bg.Color;
            w.Background = bg;
        }
        return mode;
    }
}
