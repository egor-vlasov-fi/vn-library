using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Models;
using VNLibrary.Services;

namespace VNLibrary;

/// <summary>
/// v1.38 two optional TV Mode looks (TV Settings › Appearance).
/// <list type="bullet">
/// <item><b>OLED Black</b>: the base is true #000000. No wallpaper and no full-screen gradient: the artwork layers behind the
/// pages, Details and Want to read are not drawn. Every theme colour inside TV Mode goes through
/// <see cref="TvAppearance.OledMap"/> (titles white, metadata and tags neutral grey, raised surfaces just above black); the
/// accent is near-white unless a TV accent was chosen. Posters and screenshots are pictures and keep their colours. The layout
/// is unchanged.</item>
/// <item><b>Cinematic Lighting</b>: a soft glow in the picture's own colours behind the focused poster (carousels, rails,
/// Series) and behind the large screenshot (Details, gallery). It is a heavily blurred, tiny copy of that same picture, a
/// little larger than it and faded to nothing at its edge, drawn under the page content: it stays next to the artwork, the
/// picture itself stays sharp and opaque, and text is never washed over. A new picture cross-fades, so a blue frame's glow
/// turns amber with the next one. Works with any poster, including the user's own.</item>
/// </list>
/// </summary>
public partial class MainWindow
{
    private readonly List<string> _oledKeys = new();
    private readonly List<(Border Element, Brush Was)> _oledBacks = new();
    private bool _oledApplied;

    private bool OledOn => _tv && S.Settings.TvOledBlack;
    private bool LightingOn => _tv && S.Settings.TvCinematicLighting;

    /// <summary>The Series shelf's page-wide wash: the normal look only (OLED Black has no full-screen wash; lighting is local).</summary>
    private bool SeriesGlowAllowed => !S.Settings.TvOledBlack && !S.Settings.TvCinematicLighting;
    private double SeriesGlowOpacity => 0.42;

    /// <summary>Put OLED Black on or off for TV Mode (also called when TV Mode starts and ends).</summary>
    public void ApplyTvOled()
    {
        bool on = OledOn;
        foreach (var k in _oledKeys) TvRoot.Resources.Remove(k);
        _oledKeys.Clear();
        foreach (var (el, was) in _oledBacks) el.Background = was;
        _oledBacks.Clear();
        // the artwork layers behind whole pages: not drawn with OLED Black (a transparent mask; their own show/hide logic is untouched)
        var layers = new List<FrameworkElement> { TvDetailsArtTint, TvDetailsArtFrame, TvDetailsLeftScrim, TvDetailsBottomScrim, TvDetailsTopScrim, TvDdSingleArt, TvDdArtHost };
        // the shades laid over the main artwork (left and bottom) are gradients in the theme's hue: with no artwork they would tint the black
        layers.AddRange(TvArtHost.Children.OfType<Border>().Where(b => b.Background is GradientBrush));
        // the Series shelf's own shade (it tones down the page-wide wash, which OLED Black doesn't draw)
        if (_seriesRoot is not null) layers.AddRange(_seriesRoot.Children.OfType<Border>().Where(b => b.Tag is "seriesshade"));
        foreach (var layer in layers) layer.OpacityMask = on ? Brushes.Transparent : null;
        if (on)
        {
            bool ownAccent = TvAppearance.AccentOf(S.Settings.TvAccent).Hex is not null;
            foreach (var (name, a, r, g, b) in ThemeService.DesignColors())
            {
                if (name.Contains("Accent", StringComparison.Ordinal) || AccentTintKeys.Contains(name)) continue; // the accent has its own rule (ApplyTvAccent)
                var m = TvAppearance.OledMap(a, r, g, b);
                var brush = new SolidColorBrush(Color.FromArgb(m.A, m.R, m.G, m.B));
                brush.Freeze();
                TvRoot.Resources[name] = brush;
                _oledKeys.Add(name);
            }
            // page backgrounds written as a fixed near-black: true black
            void Walk(DependencyObject d)
            {
                if (d is Border { Background: SolidColorBrush { Color: { A: 0xFF, R: < 0x12, G: < 0x12, B: < 0x12 } c } bg } bd && c != Colors.Black && bd.ReadLocalValue(Border.BackgroundProperty) is SolidColorBrush)
                { _oledBacks.Add((bd, bg)); bd.Background = Brushes.Black; }
                foreach (var ch in LogicalTreeHelper.GetChildren(d).OfType<DependencyObject>()) Walk(ch);
            }
            Walk(TvRoot);
            Log.Info($"OLED Black on: {_oledKeys.Count} theme colours neutral, {_oledBacks.Count} page background(s) black, accent {(ownAccent ? S.Settings.TvAccent : "near-white")}; Cinematic Lighting {(S.Settings.TvCinematicLighting ? "on" : "off")}");
        }
        else if (_oledApplied) Log.Info("OLED Black off");
        _oledApplied = on;
        if (!LightingOn) HideAllGlows();
    }

    // ---------- Cinematic Lighting ----------

    /// <summary>One glow: two blurred layers that cross-fade, on a canvas under a page's content.</summary>
    private sealed class ArtGlow
    {
        public readonly Canvas Layer = new() { IsHitTestVisible = false };
        private readonly Image _a = Make(), _b = Make();
        private bool _frontA;
        private ImageSource? _shown;
        private Rect _at;

        public ArtGlow() { Layer.Children.Add(_a); Layer.Children.Add(_b); }

        private static Image Make()
        {
            var img = new Image { Stretch = Stretch.Fill, Opacity = 0, IsHitTestVisible = false };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.Linear);
            if (DebugNoFx("glowbake")) { img.Effect = new BlurEffect { Radius = 90, RenderingBias = RenderingBias.Performance }; img.OpacityMask = GlowMask; } // measurement only: the v1.38.2 live blur
            return img;
        }

        /// <summary>Brightest right behind the picture, gone at the edge: it never reaches across the page.</summary>
        private static readonly RadialGradientBrush GlowMask = Frozen(new RadialGradientBrush(new GradientStopCollection { new(Colors.White, 0), new(Color.FromArgb(0xD0, 0xFF, 0xFF, 0xFF), 0.52), new(Color.FromArgb(0x48, 0xFF, 0xFF, 0xFF), 0.8), new(Colors.Transparent, 1) })
            { RadiusX = 0.5, RadiusY = 0.5, Center = new Point(0.5, 0.5), GradientOrigin = new Point(0.5, 0.5) });
        private static T Frozen<T>(T f) where T : Freezable { f.Freeze(); return f; }

        /// <summary>
        /// v1.38.3 the glow as a finished picture. Until v1.38.2 each layer was the 14 px thumbnail stretched to the glow's size with a
        /// live BlurEffect (radius 90) and a radial OpacityMask: WPF re-ran that blur and mask on every frame in which anything over
        /// or under it moved, ~10–20 ms of render-thread work per frame at 4K. Details' open (a cached large screenshot lights up
        /// during the slide), its Back, and Want to read's Previous / Next (two layers cross-fading under the moving page) then
        /// presented at 30–55 fps. The same blur and mask are now drawn once, small (192 px wide, in the glow's proportions),
        /// and the layers only scale and fade a plain bitmap. A soft gradient upscales without visible change.
        /// </summary>
        internal static BitmapSource Baked(BitmapSource soft, Rect glow)
        {
            const int bw = 192;
            int bh = Math.Clamp((int)Math.Round(bw * glow.Height / Math.Max(1, glow.Width)), 24, 640);
            double radius = Math.Clamp(90 * bw / Math.Max(1, glow.Width), 2, 60); // the old 90 (in the glow's own units) at this size
            int rkey = (int)Math.Round(radius * 2);
            var key = (bh << 8) | rkey;
            lock (BakedCache)
            {
                var byShape = BakedCache.GetOrCreateValue(soft);
                if (byShape.TryGetValue(key, out var hit)) return hit;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var done = DebugNoFx("glowrtb") ? BakeWithEffect(soft, bw, bh, rkey / 2.0) : BakePixels(soft, bw, bh, rkey / 2.0);
                BakeMs += sw.Elapsed.TotalMilliseconds; Bakes++;
#if DEBUG
                if (DebugNoFx("glowcmp")) Compare(done, BakeWithEffect(soft, bw, bh, rkey / 2.0), $"{bw}x{bh} r{rkey / 2.0}");
#endif
                if (byShape.Count > 8) byShape.Clear(); // a handful of shapes per picture (rails, Details, the gallery)
                byShape[key] = done;
                return done;
            }
        }

        /// <summary>
        /// The glow in plain arithmetic (well under a millisecond): the thumbnail stretched with bilinear filtering (WPF's Linear),
        /// a Gaussian blur (three box passes; transparent beyond the edges, as the old effect's spill was cut at the layer's box)
        /// and the radial fade. Frozen, so it can be shown anywhere.
        /// </summary>
        private static BitmapSource BakePixels(BitmapSource soft, int bw, int bh, double radius)
        {
            int tw = soft.PixelWidth, th = soft.PixelHeight;
            var sp = TinyPixels.GetValue(soft, s =>
            {
                // read once per picture: the thumbnail is a lazy scaler over the full picture (each read scales it again)
                BitmapSource src = s.Format == PixelFormats.Pbgra32 ? s : new FormatConvertedBitmap(s, PixelFormats.Pbgra32, null, 0);
                var px = new byte[s.PixelWidth * s.PixelHeight * 4];
                src.CopyPixels(px, s.PixelWidth * 4, 0);
                return px;
            });
            var a = new float[bw * bh * 4];
            for (int y = 0; y < bh; y++)
            {
                double sy = Math.Clamp((y + 0.5) * th / bh - 0.5, 0, th - 1);
                int y0 = (int)sy, y1 = Math.Min(th - 1, y0 + 1); float fy = (float)(sy - y0);
                for (int x = 0; x < bw; x++)
                {
                    double sx = Math.Clamp((x + 0.5) * tw / bw - 0.5, 0, tw - 1);
                    int x0 = (int)sx, x1 = Math.Min(tw - 1, x0 + 1); float fx = (float)(sx - x0);
                    for (int c = 0; c < 4; c++)
                    {
                        float top = sp[(y0 * tw + x0) * 4 + c] * (1 - fx) + sp[(y0 * tw + x1) * 4 + c] * fx;
                        float bot = sp[(y1 * tw + x0) * 4 + c] * (1 - fx) + sp[(y1 * tw + x1) * 4 + c] * fx;
                        a[(y * bw + x) * 4 + c] = top * (1 - fy) + bot * fy;
                    }
                }
            }
            // Gaussian (sigma = radius / 3, as WPF's BlurEffect) as three box blurs
            double sigma = radius / 3;
            int n = 3;
            double wIdeal = Math.Sqrt(12 * sigma * sigma / n + 1);
            int wl = (int)Math.Floor(wIdeal); if (wl % 2 == 0) wl--;
            int m = (int)Math.Round((12 * sigma * sigma - n * wl * wl - 4 * n * wl - 3 * n) / (-4.0 * wl - 4));
            var b = new float[a.Length];
            for (int i = 0; i < n; i++)
            {
                int r = ((i < m ? wl : wl + 2) - 1) / 2;
                if (r <= 0) continue;
                Box(a, b, bw, bh, r, horizontal: true);
                Box(b, a, bw, bh, r, horizontal: false);
            }
            // the radial fade: brightest in the middle, gone at the box's edge (same stops as the old OpacityMask)
            var outp = new byte[a.Length];
            for (int y = 0; y < bh; y++)
                for (int x = 0; x < bw; x++)
                {
                    double dx = ((x + 0.5) / bw - 0.5) / 0.5, dy = ((y + 0.5) / bh - 0.5) / 0.5;
                    double k = MaskAt(Math.Sqrt(dx * dx + dy * dy));
                    for (int c = 0; c < 4; c++) outp[(y * bw + x) * 4 + c] = (byte)Math.Clamp(Math.Round(a[(y * bw + x) * 4 + c] * k), 0, 255);
                }
            var bmp = BitmapSource.Create(bw, bh, 96, 96, PixelFormats.Pbgra32, null, outp, bw * 4);
            bmp.Freeze();
            return bmp;
        }

        private static double MaskAt(double d)
        {
            (double At, double A)[] stops = [(0, 1), (0.52, 0xD0 / 255.0), (0.8, 0x48 / 255.0), (1, 0)];
            if (d >= 1) return 0;
            for (int i = 1; i < stops.Length; i++)
                if (d <= stops[i].At) { double t = (d - stops[i - 1].At) / (stops[i].At - stops[i - 1].At); return stops[i - 1].A + (stops[i].A - stops[i - 1].A) * t; }
            return 0;
        }

        /// <summary>One box-blur pass (radius r) along rows or columns, four channels at once; outside the picture counts as transparent.</summary>
        private static void Box(float[] from, float[] to, int w, int h, int r, bool horizontal)
        {
            int len = horizontal ? w : h, lines = horizontal ? h : w;
            int step = horizontal ? 4 : w * 4; // distance between neighbours along the pass
            float inv = 1f / (2 * r + 1);
            for (int l = 0; l < lines; l++)
            {
                int start = horizontal ? l * w * 4 : l * 4;
                float s0 = 0, s1 = 0, s2 = 0, s3 = 0;
                for (int i = 0; i <= r && i < len; i++) { int k = start + i * step; s0 += from[k]; s1 += from[k + 1]; s2 += from[k + 2]; s3 += from[k + 3]; }
                for (int i = 0; i < len; i++)
                {
                    int o = start + i * step;
                    to[o] = s0 * inv; to[o + 1] = s1 * inv; to[o + 2] = s2 * inv; to[o + 3] = s3 * inv;
                    int add = i + r + 1, sub = i - r;
                    if (add < len) { int k = start + add * step; s0 += from[k]; s1 += from[k + 1]; s2 += from[k + 2]; s3 += from[k + 3]; }
                    if (sub >= 0) { int k = start + sub * step; s0 -= from[k]; s1 -= from[k + 1]; s2 -= from[k + 2]; s3 -= from[k + 3]; }
                }
            }
        }

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<BitmapSource, byte[]> TinyPixels = new();

        /// <summary>The same picture through WPF's own BlurEffect and OpacityMask (software rendering, several ms): the reference.</summary>
        private static BitmapSource BakeWithEffect(BitmapSource soft, int bw, int bh, double radius)
        {
            var blur = new DrawingVisual { Effect = new BlurEffect { Radius = radius, KernelType = KernelType.Gaussian, RenderingBias = RenderingBias.Quality } };
            RenderOptions.SetBitmapScalingMode(blur, BitmapScalingMode.Linear);
            using (var dc = blur.RenderOpen()) dc.DrawImage(soft, new Rect(0, 0, bw, bh));
            var blurred = new RenderTargetBitmap(bw, bh, 96, 96, PixelFormats.Pbgra32);
            blurred.Render(blur);
            blurred.Freeze();
            var masked = new DrawingVisual();
            using (var dc = masked.RenderOpen()) { dc.PushOpacityMask(GlowMask); dc.DrawImage(blurred, new Rect(0, 0, bw, bh)); dc.Pop(); }
            var done = new RenderTargetBitmap(bw, bh, 96, 96, PixelFormats.Pbgra32);
            done.Render(masked);
            done.Freeze();
            return done;
        }

#if DEBUG
        /// <summary>v1.38.3 measurement only: how far the arithmetic glow is from WPF's effect-rendered one (0–255 per channel).</summary>
        private static void Compare(BitmapSource mine, BitmapSource reference, string what)
        {
            int w = mine.PixelWidth, h = mine.PixelHeight;
            var p = new byte[w * h * 4]; var q = new byte[w * h * 4];
            mine.CopyPixels(p, w * 4, 0); reference.CopyPixels(q, w * 4, 0);
            long sum = 0; int max = 0; long sa = 0, sb = 0;
            for (int i = 0; i < p.Length; i++) { int d = Math.Abs(p[i] - q[i]); sum += d; max = Math.Max(max, d); if (i % 4 == 3) { sa += p[i]; sb += q[i]; } }
            Log.Info($"Debug glow compare {what}: mean diff {(double)sum / p.Length:0.00}, max {max}, mean alpha {(double)sa / (w * h):0.0} vs {(double)sb / (w * h):0.0}");
        }
#endif

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<BitmapSource, Dictionary<int, BitmapSource>> BakedCache = new();
        internal static double BakeMs; internal static int Bakes;

        /// <param name="picture">Bounds of the sharp picture in the layer's coordinates.</param>
        public void Show(ImageSource? source, Rect picture, double strength, int ms)
        {
            var soft = source is null ? null : TinyCover.Of(source);
            if (soft is null || picture.Width < 8 || picture.Height < 8) { Hide(ms); return; }
            // how far the light reaches past the picture: about a fifth of its shorter side, so it stays beside the artwork
            // (a wide screenshot's glow ends before the text column next to it)
            double grow = Math.Min(picture.Width, picture.Height) * 0.22;
            var r = new Rect(picture.X - grow, picture.Y - grow, picture.Width + 2 * grow, picture.Height + 2 * grow);
            var front = _frontA ? _a : _b;
            if (ReferenceEquals(_shown, soft))
            {
                // the same picture moved (a rail glided): follow it
                if (r != _at)
                {
                    if (!DebugNoFx("glowbake") && (Math.Abs(r.Width - _at.Width) > 1 || Math.Abs(r.Height - _at.Height) > 1)) front.Source = Baked((BitmapSource)soft, r); // v1.38.3 its shape changed
                    Place(front, r); _at = r;
                }
                return;
            }
            var next = _frontA ? _b : _a;
            _frontA = !_frontA;
            _shown = soft; _at = r;
            next.Source = DebugNoFx("glowbake") ? soft : Baked(soft, r);
            Place(next, r);
            Fade(next, strength, ms);
            Fade(front, 0, ms);
        }

        public void Hide(int ms)
        {
            if (_shown is null) return;
            _shown = null;
            Fade(_a, 0, ms); Fade(_b, 0, ms);
        }

        private static void Place(Image img, Rect r) { Canvas.SetLeft(img, r.X); Canvas.SetTop(img, r.Y); img.Width = r.Width; img.Height = r.Height; }

        private static void Fade(Image img, double to, int ms)
        {
            if (ms <= 0) { img.BeginAnimation(UIElement.OpacityProperty, null); img.Opacity = to; return; }
            img.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
        }
    }

    private ArtGlow? _glowMain, _glowDetails, _glowDd, _glowSeries;
    private DispatcherTimer? _glowSettle;
    private FrameworkElement? _glowFocus;

    private int GlowMs => Animate ? (int)Ms(320).TotalMilliseconds : 0;
    /// <summary>Stronger on true black (nothing else lights the page), gentler over artwork backgrounds.</summary>
    private double GlowStrength => S.Settings.TvOledBlack ? 0.62 : 0.5;

    private void InitLighting()
    {
        // the large screenshots: the glow follows whatever picture they show
        foreach (var img in new[] { TvGalleryPreview, TvDdPreview })
        {
            DependencyPropertyDescriptor.FromProperty(Image.SourceProperty, typeof(Image)).AddValueChanged(img, (_, _) => QueueShotGlow());
            img.SizeChanged += (_, _) => QueueShotGlow();
            img.IsVisibleChanged += (_, _) => QueueShotGlow();
        }
    }

    private bool _shotGlowQueued;
    private void QueueShotGlow()
    {
        if (_shotGlowQueued) return;
        _shotGlowQueued = true;
        Dispatcher.BeginInvoke(() => { _shotGlowQueued = false; UpdateShotGlows(); }, DispatcherPriority.Loaded);
    }

    private ArtGlow GlowIn(ref ArtGlow? glow, Panel host, int index)
    {
        if (glow is not null) return glow;
        glow = new ArtGlow();
        if (host is Grid) { Grid.SetRowSpan(glow.Layer, 9); Grid.SetColumnSpan(glow.Layer, 9); }
        host.Children.Insert(Math.Clamp(index, 0, host.Children.Count), glow.Layer);
        return glow;
    }

    private static Rect? BoundsIn(FrameworkElement el, Visual layer)
    {
        if (!el.IsVisible || el.ActualWidth < 4 || el.ActualHeight < 4) return null;
        try { return el.TransformToVisual(layer).TransformBounds(new Rect(0, 0, el.ActualWidth, el.ActualHeight)); }
        catch (InvalidOperationException) { return null; }
    }

    /// <summary>Details and the gallery: light from the large screenshot (the picture's drawn area, not its whole cell).</summary>
    private void UpdateShotGlows()
    {
        Update(ref _glowDetails, TvDetailsBackdrop, TvDetailsBackdrop.Children.Count, TvGalleryPreview, TvDetailsOpen);
        Update(ref _glowDd, TvDdPage, TvDdPage.Children.IndexOf(TvDdCard), TvDdPreview, TvDdOpen);

        void Update(ref ArtGlow? glow, Panel host, int index, Image img, bool open)
        {
            if (!LightingOn || !open || img.Source is null || DebugNoFx("glow")) { glow?.Hide(GlowMs); return; }
            var g = GlowIn(ref glow, host, index);
            if (BoundsIn(img, g.Layer) is not { } cell) { g.Hide(GlowMs); return; }
            // Stretch=Uniform: the picture is centred in its cell
            double pw = img.Source.Width, ph = img.Source.Height;
            var pic = cell;
            if (img.Stretch == Stretch.Uniform && pw > 0 && ph > 0)
            {
                double s = Math.Min(cell.Width / pw, cell.Height / ph);
                pic = new Rect(cell.X + (cell.Width - pw * s) / 2, cell.Y + (cell.Height - ph * s) / 2, pw * s, ph * s);
            }
            g.Show(img.Source, pic, GlowStrength, GlowMs);
        }
    }

    /// <summary>Carousels, rails and grids: light from the focused poster. Called on every TV focus change.</summary>
    private void UpdateFocusGlow(FrameworkElement? focused)
    {
        _glowFocus = focused;
        if (!LightingOn) { _glowMain?.Hide(0); _glowSeries?.Hide(0); return; }
        Dispatcher.BeginInvoke(PlaceFocusGlow, DispatcherPriority.Loaded);
        // a carousel glides the focused poster into place: follow it once it has settled
        _glowSettle ??= new DispatcherTimer(TimeSpan.FromMilliseconds(360), DispatcherPriority.Background, (_, _) => { _glowSettle!.Stop(); PlaceFocusGlow(); }, Dispatcher);
        _glowSettle.Stop();
        _glowSettle.Start();
    }

    private void PlaceFocusGlow()
    {
        if (!LightingOn) return;
        var f = _glowFocus;
        bool series = SeriesOpen && f is not null && _seriesRoot!.IsAncestorOf(f);
        if (series)
        {
            var gs = GlowIn(ref _glowSeries, _seriesRoot!, 1);
            var pic = PosterOf(f!);
            if (pic is not null && BoundsIn(pic, gs.Layer) is { } r) gs.Show(pic.Source, r, GlowStrength, GlowMs); else gs.Hide(GlowMs);
            return;
        }
        var g = GlowIn(ref _glowMain, TvArtHost, TvArtHost.Children.Count);
        // only while the page itself is in view (Details, sheets and other pages cover it and have their own light)
        var poster = f is not null && !TvPageCovered && TvScaled.IsAncestorOf(f) ? PosterOf(f) : null;
        if (poster is not null && BoundsIn(poster, g.Layer) is { } at) g.Show(poster.Source, at, GlowStrength, GlowMs);
        else g.Hide(GlowMs);
    }

    /// <summary>The poster picture inside a focused cover, rail card or poster button (null for buttons, tabs and tiles without one).</summary>
    private static Image? PosterOf(FrameworkElement f)
    {
        Image? best = null;
        void Walk(DependencyObject d, int depth)
        {
            if (depth > 14) return;
            int n = VisualTreeHelper.GetChildrenCount(d);
            for (int i = 0; i < n; i++)
            {
                var c = VisualTreeHelper.GetChild(d, i);
                if (c is Image { Source: not null, IsVisible: true } img && img.ActualHeight >= 120 && img.ActualWidth >= 80 && img.Opacity > 0.9 && img.Effect is null
                    && (best is null || img.ActualWidth * img.ActualHeight >= best.ActualWidth * best.ActualHeight)) best = img;
                Walk(c, depth + 1);
            }
        }
        Walk(f, 0);
        return best;
    }

    private void HideAllGlows()
    {
        foreach (var g in new[] { _glowMain, _glowDetails, _glowDd, _glowSeries }) g?.Hide(0);
    }
}
