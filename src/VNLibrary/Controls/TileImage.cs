using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace VNLibrary.Controls;

/// <summary>
/// v1.57 a poster tile's picture. WPF keeps the render-side realization of every bitmap it has drawn (textures, scaled copies) for
/// as long as that bitmap object lives, and a title's cover lives for the whole session in its view model. So every poster that was
/// ever shown kept a few MB: v1.56 grew by about 1.3 GB browsing a 400-title library. This control draws a copy of
/// <see cref="Picture"/> made at the tile's own size on screen (device pixels, never above the source's width), which belongs to
/// the tile and goes away with it when a virtualized grid or strip lets the tile go. The long-lived cover itself is never drawn.
/// Same pixels for the eye: a high-quality downscale to the size it is shown at (before, the same downscale happened while drawing).
/// The cover used for export, Details, viewers and wallpapers is untouched.
/// </summary>
public sealed class TileImage : Image
{
    public static readonly DependencyProperty PictureProperty = DependencyProperty.Register(nameof(Picture), typeof(ImageSource), typeof(TileImage),
        new PropertyMetadata(null, (d, _) => ((TileImage)d).Refresh()));

    /// <summary>Extra width over the shown size (a tile that zooms on focus); 1 = exactly the shown size.</summary>
    public static readonly DependencyProperty HeadroomProperty = DependencyProperty.Register(nameof(Headroom), typeof(double), typeof(TileImage),
        new PropertyMetadata(1.0, (d, _) => ((TileImage)d).Refresh()));

    public ImageSource? Picture { get => (ImageSource?)GetValue(PictureProperty); set => SetValue(PictureProperty, value); }
    public double Headroom { get => (double)GetValue(HeadroomProperty); set => SetValue(HeadroomProperty, value); }

    private int _madeWidth;
    private ImageSource? _madeFrom;

    public TileImage()
    {
        Loaded += (_, _) => Refresh();
        Unloaded += (_, _) => { Source = null; _madeFrom = null; _madeWidth = 0; }; // the copy goes with the tile
        SizeChanged += (_, e) => { if (e.NewSize.Width > _shownWidth * 1.05 || _madeFrom is null || ReferenceEquals(Source, Picture)) Refresh(); };
    }

    private double _shownWidth;

    private void Refresh()
    {
        var pic = Picture;
        if (pic is not BitmapSource src || src.PixelWidth < 2 || !IsLoaded)
        {
            Source = IsLoaded ? pic : null; // a vector placeholder or nothing: as given
            _madeFrom = pic; _madeWidth = 0;
            return;
        }
        double w = ActualWidth > 0 ? ActualWidth : Width;
        double h = ActualHeight > 0 ? ActualHeight : Height;
        if (!(w > 0) || !(h > 0))
        {
            // no size yet (an Image without a picture measures to nothing): lay out with the picture itself; SizeChanged swaps in
            // the sized copy during the same layout pass, before anything is drawn
            if (!ReferenceEquals(Source, pic)) Source = pic;
            _madeFrom = null; _madeWidth = 0;
            return;
        }
        _shownWidth = w;
        double scale = DeviceScale();
        // UniformToFill: the picture covers the box, so the needed width follows the box's larger relative side
        double aspect = (double)src.PixelWidth / src.PixelHeight;
        double needW = Stretch == Stretch.UniformToFill ? Math.Max(w, h * aspect) : Stretch == Stretch.Uniform ? Math.Min(w, h * aspect) : w;
        int want = (int)Math.Ceiling(needW * scale * Math.Max(1, Headroom));
        want = Math.Clamp(want, 16, src.PixelWidth);
        if (ReferenceEquals(_madeFrom, pic) && Source is not null && want <= _madeWidth) return;
        Source = Copy(src, want);
        _madeFrom = pic; _madeWidth = want;
    }

    /// <summary>Device pixels per unit here: the monitor's DPI and every layout scale above (TV Mode's UI size).</summary>
    private double DeviceScale()
    {
        try
        {
            var ps = PresentationSource.FromVisual(this);
            if (ps?.RootVisual is not Visual root) return 1;
            var t = TransformToAncestor(root);
            var p0 = t.Transform(new Point(0, 0)); var p1 = t.Transform(new Point(100, 0));
            double layout = Math.Abs(p1.X - p0.X) / 100;
            double dpi = ps.CompositionTarget?.TransformToDevice.M11 ?? 1;
            return Math.Max(0.25, layout * dpi);
        }
        catch (InvalidOperationException) { return 1; }
    }

    /// <summary>A plain frozen bitmap <paramref name="width"/> pixels wide (the source itself when no smaller copy is needed is still copied:
    /// drawing the shared source would tie its realization to the session).</summary>
    internal static BitmapSource Copy(BitmapSource src, int width)
    {
        try
        {
            double k = (double)width / src.PixelWidth;
            BitmapSource scaled = k < 0.999 ? new TransformedBitmap(src, new ScaleTransform(k, k)) : src;
            var fmt = scaled.Format == PixelFormats.Pbgra32 || scaled.Format == PixelFormats.Bgr32 ? scaled.Format : PixelFormats.Pbgra32;
            if (scaled.Format != fmt) scaled = new FormatConvertedBitmap(scaled, fmt, null, 0);
            int pw = scaled.PixelWidth, ph = scaled.PixelHeight, stride = pw * 4;
            var px = new byte[stride * ph];
            scaled.CopyPixels(px, stride, 0);
            var b = BitmapSource.Create(pw, ph, 96, 96, fmt, null, px, stride);
            b.Freeze();
            return b;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NotSupportedException) { return src; }
    }
}
