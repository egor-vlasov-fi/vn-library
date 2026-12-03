using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VNLibrary.Core;

namespace VNLibrary.Services;

public sealed record CaptureResult(bool Ok, string? Path, int Width, int Height, string Method, string Message);

/// <summary>
/// Captures only a game window's client area (no title bar, borders, other windows or desktop) at its native resolution.
/// First asks the window to render itself (PrintWindow with full DWM content, which also works when other windows
/// cover it); if that comes back empty — as with some exclusive-fullscreen or GPU-only games — and the game is in front,
/// the same client rectangle is copied from the screen. If both are empty, the mode is reported as unsupported.
/// </summary>
public static class GameCapture
{
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public int biSize, biWidth, biHeight; public short biPlanes, biBitCount; public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
    }

    [DllImport("user32.dll")] private static extern bool GetClientRect(nint h, out RECT r);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(nint h, ref POINT p);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint h, out RECT r);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint h);
    [DllImport("user32.dll")] private static extern bool IsWindow(nint h);
    [DllImport("user32.dll")] private static extern bool PrintWindow(nint h, nint hdc, uint flags);
    [DllImport("user32.dll")] private static extern nint GetDC(nint h);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint h, nint dc);
    [DllImport("user32.dll")] private static extern nint SetThreadDpiAwarenessContext(nint ctx);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(nint dst, int x, int y, int w, int h, nint src, int sx, int sy, uint rop);
    [DllImport("gdi32.dll")] private static extern bool GdiFlush();
    [DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint dc, ref BITMAPINFOHEADER bmi, uint usage, out nint bits, nint section, uint offset);

    private const uint PW_RENDERFULLCONTENT = 2, SRCCOPY = 0x00CC0020, CAPTUREBLT = 0x40000000;
    private static readonly nint PerMonitorV2 = -4;

    /// <summary>Capture the client area and save it as a PNG at <paramref name="path"/>.</summary>
    /// <param name="inForeground">The game is in front, so a screen copy of its client area shows only the game.</param>
    public static CaptureResult CaptureToPng(nint hwnd, string path, bool inForeground)
    {
        var old = SetThreadDpiAwarenessContext(PerMonitorV2); // physical pixels, whatever the monitor scaling
        try
        {
            if (hwnd == 0 || !IsWindow(hwnd)) return Fail("The game window could not be found.");
            if (IsIconic(hwnd)) return Fail("The game window is minimized.");
            if (!GetClientRect(hwnd, out var cr) || cr.R <= 0 || cr.B <= 0) return Fail("The game window has no visible area.");
            int w = cr.R, h = cr.B;
            var origin = new POINT();
            ClientToScreen(hwnd, ref origin);
            GetWindowRect(hwnd, out var wr);

            var px = RenderWindow(hwnd, wr, origin.X - wr.L, origin.Y - wr.T, w, h);
            if (px is not null && IsBlank(px))
            {
                Thread.Sleep(60); // some windows hand DWM their first frame late: one retry
                px = RenderWindow(hwnd, wr, origin.X - wr.L, origin.Y - wr.T, w, h);
            }
            string method = "window render";
            if (px is null || IsBlank(px))
            {
                Log.Info($"Window render {(px is null ? "unavailable" : "blank")} for {hwnd:X}: window {wr.L},{wr.T}-{wr.R},{wr.B}, client {origin.X},{origin.Y} {w}x{h}, in front: {inForeground}");
                if (!inForeground) return Fail("The game didn't render a picture for capture. Bring it to the front and try again.");
                px = CopyScreen(origin.X, origin.Y, w, h);
                method = "screen copy";
                if (px is null || IsBlank(px))
                    return Fail("This game's display mode can't be captured (the picture came out black). Exclusive fullscreen or protected content is the usual cause: try windowed or borderless mode, or Steam's screenshot key.");
            }
            for (int i = 3; i < px.Length; i += 4) px[i] = 255; // opaque
            Save(px, w, h, path);
            Log.Info($"Captured {w}x{h} client area of window {hwnd:X} by {method} -> {path}");
            return new CaptureResult(true, path, w, h, method, $"Screenshot saved · {w}×{h}");
        }
        catch (Exception ex)
        {
            Log.Warn($"Capture failed: {ex.Message}");
            return Fail($"Couldn't save the screenshot: {ex.Message}");
        }
        finally { if (old != 0) SetThreadDpiAwarenessContext(old); }
    }

    private static CaptureResult Fail(string msg) { Log.Warn($"Capture not taken: {msg}"); return new(false, null, 0, 0, "", msg); }

    /// <summary>BGRA pixels of the window (rendered by itself), cropped to the client rectangle.</summary>
    private static byte[]? RenderWindow(nint hwnd, RECT wr, int cx, int cy, int w, int h)
    {
        int ww = wr.R - wr.L, wh = wr.B - wr.T;
        if (ww <= 0 || wh <= 0 || cx < 0 || cy < 0 || cx + w > ww || cy + h > wh) return null;
        var full = WithDib(ww, wh, dc => PrintWindow(hwnd, dc, PW_RENDERFULLCONTENT));
        if (full is null) return null;
        var crop = new byte[w * h * 4];
        for (int y = 0; y < h; y++) Buffer.BlockCopy(full, ((cy + y) * ww + cx) * 4, crop, y * w * 4, w * 4);
        return crop;
    }

    private static byte[]? CopyScreen(int x, int y, int w, int h)
    {
        var screen = GetDC(0);
        try { return WithDib(w, h, dc => BitBlt(dc, 0, 0, w, h, screen, x, y, SRCCOPY | CAPTUREBLT)); }
        finally { ReleaseDC(0, screen); }
    }

    /// <summary>Run a GDI draw into a top-down 32-bit DIB and return its pixels.</summary>
    private static byte[]? WithDib(int w, int h, Func<nint, bool> draw)
    {
        var bmi = new BITMAPINFOHEADER { biSize = Marshal.SizeOf<BITMAPINFOHEADER>(), biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
        var mem = CreateCompatibleDC(0);
        var dib = CreateDIBSection(mem, ref bmi, 0, out var bits, 0, 0);
        if (dib == 0) { DeleteDC(mem); return null; }
        var old = SelectObject(mem, dib);
        try
        {
            if (!draw(mem)) return null;
            GdiFlush(); // GDI batches drawing: finish it before reading the DIB's bits
            var px = new byte[w * h * 4];
            Marshal.Copy(bits, px, 0, px.Length);
            return px;
        }
        finally { SelectObject(mem, old); DeleteObject(dib); DeleteDC(mem); }
    }

    /// <summary>Nothing but black (or nothing at all): what failed GPU/fullscreen captures return.</summary>
    public static bool IsBlank(byte[] bgra)
    {
        for (int i = 0; i < bgra.Length; i += 4)
            if (bgra[i] != 0 || bgra[i + 1] != 0 || bgra[i + 2] != 0) return false;
        return true;
    }

    private static void Save(byte[] bgra, int w, int h, string path)
    {
        var src = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, bgra, w * 4);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(src));
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        var tmp = path + ".part";
        using (var fs = File.Create(tmp)) enc.Save(fs);
        File.Move(tmp, path, overwrite: false);
    }
}
