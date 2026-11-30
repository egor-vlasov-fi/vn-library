using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VNLibrary.Core;

namespace VNLibrary.Services;

/// <summary>
/// v1.19 verification capture (VNLIBRARY_DEBUG_WINDOW only): renders VN Library's own windows offscreen to PNG with
/// RenderTargetBitmap, so test runs need neither the screen nor the foreground (it also works on a separate, invisible
/// desktop). The main window goes to the given path; open popups (menus, submenus) to path-popup1.png, -popup2.png...
/// DWM effects (acrylic, the window's clear transparency) are not part of WPF's picture, so those areas come out dark.
/// </summary>
public static class DebugCapture
{
    public static void Capture(Window main, string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var mainSrc = PresentationSource.FromVisual(main) as HwndSource;
            Save(main, path, opaque: true);
            int n = 0;
            foreach (var src in PresentationSource.CurrentSources.OfType<HwndSource>())
            {
                if (ReferenceEquals(src, mainSrc) || src.RootVisual is not FrameworkElement root || !root.IsVisible || root.ActualWidth < 4) continue;
                if (src.RootVisual is Window w && !OwnedBy(w, main)) continue;
                Save(root, Path.Combine(Path.GetDirectoryName(path)!, $"{Path.GetFileNameWithoutExtension(path)}-popup{++n}.png"), opaque: src.RootVisual is Window);
            }
            Log.Info($"Debug capture: {path} (+{n} popup/dialog picture(s))");
        }
        catch (Exception ex) { Log.Warn($"Debug capture to {path} failed: {ex.Message}"); }
    }

    private static bool OwnedBy(Window w, Window main)
    {
        for (var o = w.Owner; o is not null; o = o.Owner) if (ReferenceEquals(o, main)) return true;
        return false;
    }

    private static void Save(FrameworkElement el, string path, bool opaque)
    {
        var dpi = VisualTreeHelper.GetDpi(el);
        int w = (int)Math.Ceiling(el.ActualWidth * dpi.DpiScaleX), h = (int)Math.Ceiling(el.ActualHeight * dpi.DpiScaleY);
        if (w <= 0 || h <= 0) return;
        var rtb = new RenderTargetBitmap(w, h, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            if (opaque) dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x0E, 0x10, 0x14)), null, new Rect(0, 0, el.ActualWidth, el.ActualHeight));
            dc.DrawRectangle(new VisualBrush(el) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(0, 0, el.ActualWidth, el.ActualHeight));
        }
        rtb.Render(dv);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        using var fs = File.Create(path);
        enc.Save(fs);
    }
}
