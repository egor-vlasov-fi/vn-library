using System.Runtime.CompilerServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VNLibrary.Core;
using VNLibrary.Core.Models;

namespace VNLibrary;

/// <summary>
/// v1.61.2 Discover › Refine › "Which game should they be like?": under Muted the preview card on the right takes a subdued tint from
/// the focused VN's own cover (CLANNAD warm, FLOWERS a soft green) instead of the same near-black panel for every title; the page keeps
/// its blue backdrop. The tint is dark (lightness ≈ 15 %) and only gently saturated so the white title, synopsis and screenshots stay
/// legible; a cover without colour (or none) gets the neutral Muted surface. Worked out on the spot for the title being shown
/// (cached per cover), so moving quickly through the list can never leave another title's colour behind.
/// </summary>
public partial class MainWindow
{
    private static readonly ConditionalWeakTable<ImageSource, object> RefTintCache = new();
    private static readonly Color RefNeutral = Color.FromArgb(0xEE, 0x1B, 0x23, 0x35);

    /// <summary>The card's surface for this cover (null cover: neutral). Default and OLED Black keep their own panel.</summary>
    private void TintRefPreview(ImageSource? cover, string title)
    {
        if (_rpRoot is null) return;
        if (!MutedOn) { _rpRoot.Background = RefDefault; return; }
        Color top, bottom;
        if (cover is not null && RefTint(cover) is { } t)
        {
            var a = ArtPalette.FromHsl(t.Hue, Math.Min(0.42, t.Sat * 0.55 + 0.12), 0.17);
            var b = ArtPalette.FromHsl(t.Hue, Math.Min(0.30, t.Sat * 0.35 + 0.08), 0.11);
            top = Color.FromArgb(0xF0, a.R, a.G, a.B); bottom = Color.FromArgb(0xF0, b.R, b.G, b.B);
            if (DebugHooks) Log.Info($"Refine preview: '{title}' tint hue {t.Hue:0}°, sat {t.Sat:0.00} → #{a.R:X2}{a.G:X2}{a.B:X2}");
        }
        else
        {
            top = Dusk(RefNeutral); bottom = Dusk(Color.FromArgb(0xEE, 0x14, 0x1A, 0x28));
            if (DebugHooks) Log.Info($"Refine preview: '{title}' neutral surface ({(cover is null ? "no artwork" : "no colour in the artwork")})");
        }
        var g = new LinearGradientBrush(top, bottom, 90);
        g.Freeze();
        _rpRoot.Background = g;
        _rpRoot.BorderBrush = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF));
    }

    private static readonly Brush RefDefault = Frozen(new SolidColorBrush(Color.FromArgb(0xB3, 0x15, 0x0F, 0x11)));

    private static (double Hue, double Sat)? RefTint(ImageSource cover)
    {
        if (RefTintCache.TryGetValue(cover, out var hit)) return hit as (double, double)?;
        (double, double)? r = null;
        try
        {
            if (cover is BitmapSource bs && bs.PixelWidth > 0)
            {
                double k = 40.0 / Math.Max(bs.PixelWidth, bs.PixelHeight);
                BitmapSource small = k < 1 ? new TransformedBitmap(bs, new ScaleTransform(k, k)) : bs;
                var bgra = new FormatConvertedBitmap(small, PixelFormats.Bgra32, null, 0);
                int w = bgra.PixelWidth, h = bgra.PixelHeight;
                var px = new byte[w * h * 4];
                bgra.CopyPixels(px, w * 4, 0);
                r = ArtPalette.Accent(px, w, h);
            }
        }
        catch (Exception ex) { Log.Warn($"Refine preview tint: {ex.Message}"); }
        RefTintCache.AddOrUpdate(cover, r!);
        return r;
    }
}
