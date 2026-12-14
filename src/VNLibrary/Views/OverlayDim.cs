using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using VNLibrary.Core;

namespace VNLibrary.Views;

/// <summary>
/// v1.60.2 the in-game overlay's dim layer: a plain Win32 window painted black and composed by Windows at a constant alpha
/// (WS_EX_LAYERED + LWA_ALPHA), placed exactly over the game's client area.
/// <para>Why not WPF: v1.60.1 drew the dim inside a full-screen WPF window that relied on DWM per-pixel alpha ("blur behind" with an
/// empty region). On the composited screen that window came out opaque (#141414 over a bright game: the game was gone), so the
/// opacity value never mattered. A constant-alpha layered window has no per-pixel path to lose: the game stays visible at
/// (1 − alpha) on every Windows build, with transparency effects on or off.</para>
/// It never activates (WS_EX_NOACTIVATE, MA_NOACTIVATE), is not in Alt+Tab or the taskbar (WS_EX_TOOLWINDOW), and is always-on-top
/// only while it exists. The Friends panel is a separate window owned by this one, so it always stays above the dim and moves on its
/// own; the dim never moves with it.
/// </summary>
public sealed class OverlayDim : IDisposable
{
    private const string ClassName = "VNLibraryOverlayDim";
    private static WndProc? _proc; // kept alive for the class's lifetime
    private static ushort _atom;
    private static readonly Dictionary<nint, OverlayDim> Live = new();

    private nint _h;
    private byte _alpha;
    private DispatcherTimer? _fade;

    /// <summary>A left click on the dimmed game.</summary>
    public event Action? Clicked;
    public nint Handle => _h;
    public byte Alpha => _alpha;

    public OverlayDim(FriendsOverlay.Win32Rect area)
    {
        EnsureClass();
        const uint WS_POPUP = 0x80000000;
        const uint exStyle = 0x00080000 /* LAYERED */ | 0x00000080 /* TOOLWINDOW */ | 0x00000008 /* TOPMOST */ | 0x08000000 /* NOACTIVATE */;
        _h = CreateWindowExW(exStyle, ClassName, "VN Library overlay dim", WS_POPUP, area.Left, area.Top, Math.Max(1, area.Right - area.Left), Math.Max(1, area.Bottom - area.Top), 0, 0, GetModuleHandleW(null), 0);
        if (_h == 0) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "the overlay's dim layer couldn't be created");
        Live[_h] = this;
        SetLayeredWindowAttributes(_h, 0, 0, 2 /* LWA_ALPHA */); // fully clear until it fades in: no black flash
    }

    /// <summary>Shown without activation, always-on-top, over the area.</summary>
    public void Show(FriendsOverlay.Win32Rect area)
    {
        if (_h == 0) return;
        ShowWindow(_h, 4 /* SW_SHOWNOACTIVATE */);
        Place(area);
    }

    /// <summary>Exactly the area (the game's client rect on its display), to the last pixel.</summary>
    public void Place(FriendsOverlay.Win32Rect area)
    {
        if (_h == 0) return;
        SetWindowPos(_h, -1 /* HWND_TOPMOST */, area.Left, area.Top, area.Right - area.Left, area.Bottom - area.Top, 0x0010 /* NOACTIVATE */);
    }

    /// <summary>Fades the alpha to <paramref name="to"/> (0–255) over <paramref name="ms"/>; the game stays visible throughout.</summary>
    public void FadeTo(byte to, int ms, Action? done = null)
    {
        _fade?.Stop();
        if (_h == 0) { done?.Invoke(); return; }
        byte from = _alpha;
        var sw = Stopwatch.StartNew();
        _fade = new DispatcherTimer(TimeSpan.FromMilliseconds(8), DispatcherPriority.Render, (s, _) =>
        {
            double t = ms <= 0 ? 1 : Math.Min(1, sw.Elapsed.TotalMilliseconds / ms);
            double e = to > from ? 1 - Math.Pow(1 - t, 3) : t * t; // ease out in, ease in out
            SetAlpha((byte)Math.Round(from + (to - from) * e));
            if (t >= 1) { ((DispatcherTimer)s!).Stop(); done?.Invoke(); }
        }, Dispatcher.CurrentDispatcher);
        _fade.Start();
    }

    public void SetAlpha(byte a)
    {
        _alpha = a;
        if (_h != 0) SetLayeredWindowAttributes(_h, 0, a, 2 /* LWA_ALPHA */);
    }

    public void Dispose()
    {
        _fade?.Stop();
        if (_h == 0) return;
        Live.Remove(_h);
        DestroyWindow(_h);
        _h = 0;
    }

    private static void EnsureClass()
    {
        if (_atom != 0) return;
        _proc = Proc;
        var wc = new WNDCLASSEXW
        {
            cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(), lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_proc), hInstance = GetModuleHandleW(null),
            hCursor = LoadCursorW(0, 32512 /* IDC_ARROW */), hbrBackground = GetStockObject(4 /* BLACK_BRUSH */), lpszClassName = ClassName,
        };
        _atom = RegisterClassExW(ref wc);
        if (_atom == 0) Log.Warn($"Overlay: the dim layer's window class wasn't registered (error {Marshal.GetLastWin32Error()})");
    }

    private static nint Proc(nint h, uint msg, nint wp, nint lp)
    {
        switch (msg)
        {
            case 0x0021: return 3; // WM_MOUSEACTIVATE → MA_NOACTIVATE: a click never activates the dim (the panel keeps the keyboard)
            case 0x0201: // WM_LBUTTONDOWN
                if (Live.TryGetValue(h, out var d)) d.Clicked?.Invoke();
                return 0;
        }
        return DefWindowProcW(h, msg, wp, lp);
    }

    private delegate nint WndProc(nint h, uint msg, nint wp, nint lp);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEXW
    {
        public uint cbSize, style; public nint lpfnWndProc; public int cbClsExtra, cbWndExtra; public nint hInstance, hIcon, hCursor, hbrBackground;
        public string? lpszMenuName; public string lpszClassName; public nint hIconSm;
    }
    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)] private static extern ushort RegisterClassExW(ref WNDCLASSEXW wc);
    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern nint CreateWindowExW(uint ex, string cls, string name, uint style, int x, int y, int w, int h, nint parent, nint menu, nint inst, nint param);
    [DllImport("user32.dll")] private static extern nint DefWindowProcW(nint h, uint msg, nint wp, nint lp);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint h);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint h, int cmd);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint h, nint after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(nint h, uint key, byte alpha, uint flags);
    [DllImport("user32.dll")] private static extern nint LoadCursorW(nint inst, nint id);
    [DllImport("gdi32.dll")] private static extern nint GetStockObject(int i);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandleW(string? name);
}
