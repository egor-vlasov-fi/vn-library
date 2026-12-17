using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using VNLibrary.Core;
using VNLibrary.Core.Models;

namespace VNLibrary;

/// <summary>
/// v1.53 one wallpaper dimming layer and local contrast.
/// Before: four layers dimmed the TV wallpaper (a left shade, a top shade, <c>TvArtDim</c> and a 250 px footer backing), and the
/// dim layer's strength was rewritten by whichever path drew last (artwork 55 %, a bright fixed image 77 %, Discover 78–88 %, the
/// footer backing 75 % or 100 % for screenshots with game UI). The same wallpaper could therefore look brighter or darker by title
/// and page, the footer backing left a visible edge, and the background preview (an undimmed picture) changed brightness when Show
/// with interface swapped it for the dimmed scene.
/// Now: TV Mode › Dim wallpapers decides one uniform layer over the whole background viewport (on: 55 %, off: none), used by every
/// render path, by the preview with and without the interface, and after Apply. Text that sits on the wallpaper gets its own compact
/// backing instead (tabs, clock, captions), tinted from the active title's colours.
/// </summary>
public partial class MainWindow
{
    private Border? _bgPvDim;

    private bool WallpaperDimOn => S.Settings.TvWallpaperDim && !S.Settings.TvOledBlack;

    /// <summary>The dimming brush every wallpaper surface uses (null = no dimming).</summary>
    private Brush? WallpaperDimBrush() => WallpaperDimOn ? TryFindResource("T_8C150F11") as Brush ?? new SolidColorBrush(Color.FromArgb(0x8C, 0x15, 0x0F, 0x11)) : null;

    /// <summary>Applies the single dimming layer to the TV background and the background preview. Called by every render path.</summary>
    private void ApplyTvDim()
    {
        if (WallpaperDimOn && !MutedWallpaperFirst) TvArtDim.SetResourceReference(Border.BackgroundProperty, "T_8C150F11"); // v1.61 Muted: local gradients instead
        else TvArtDim.Background = Brushes.Transparent;
        TvArtFootScrim.Visibility = Visibility.Collapsed;
        TvArtLeftShade.Visibility = Visibility.Collapsed;
        TvArtTopShade.Visibility = Visibility.Collapsed;
        if (_bgPvDim is not null)
        {
            if (WallpaperDimOn) _bgPvDim.SetResourceReference(Border.BackgroundProperty, "T_8C150F11");
            else _bgPvDim.Background = Brushes.Transparent;
        }
    }

    private Color? _tvTint;

    /// <summary>
    /// The compact backings behind tabs, the clock and captions take the active title's mid colour, darkened enough that light text
    /// keeps at least ~7:1 on it even with dimming off (bright pink or orange art included). Stronger when the wallpaper isn't dimmed.
    /// </summary>
    private void SetTvContrastTint(Color? mid)
    {
        _tvTint = mid;
        var c = mid ?? Color.FromRgb(0x15, 0x0F, 0x11);
        // darken towards ≤ 12 % luminance, keep the hue
        double l = TvAppearance.Luminance((c.R, c.G, c.B));
        double k = l > 0.012 ? Math.Sqrt(0.012 / l) : 1;
        k = Math.Min(k, 0.5);
        var dark = Color.FromRgb((byte)(c.R * k), (byte)(c.G * k), (byte)(c.B * k));
        bool dim = WallpaperDimOn;
        var chip = new SolidColorBrush(Color.FromArgb(dim ? (byte)0x9E : (byte)0xC8, dark.R, dark.G, dark.B)); chip.Freeze();
        var cap = new SolidColorBrush(Color.FromArgb(dim ? (byte)0xA8 : (byte)0xD0, dark.R, dark.G, dark.B)); cap.Freeze();
        Resources["TvChipBrush"] = chip;
        Resources["TvCaptionBrush"] = cap;
        var accent = (TryFindResource("AccentBrush") as SolidColorBrush)?.Color ?? Color.FromRgb(0xF2, 0xA4, 0x88);
        var active = new SolidColorBrush(Color.FromArgb(0xF2, accent.R, accent.G, accent.B)); active.Freeze();
        Resources["TvTabActiveBrush"] = active;
    }

    private void SetWallpaperDim(bool on, string how)
    {
        if (S.Settings.TvWallpaperDim == on) return;
        S.Settings.TvWallpaperDim = on; S.SaveSettings();
        ApplyTvDim();
        SetTvContrastTint(_tvTint);
        Log.Info($"TV Settings: Dim wallpapers → {(on ? "on" : "off")} ({how})");
    }
}
