using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Services;

namespace VNLibrary.Controls;

/// <summary>What a focused title can show behind a list: a wide picture (file or decoded), else its cover (file or decoded).</summary>
public sealed record FocusArt(string? WidePath, string? CoverPath, ImageSource? WideImage = null, ImageSource? CoverImage = null);

/// <summary>
/// v1.50 a full-screen background that follows the focused card of a list (Game Shelf Series, VN Library Series): the title's own
/// screenshot or wide artwork; without one, its cover heavily blurred (CPU, once) over a gradient of the cover's colours; without
/// any artwork, the neutral page. A request waits until focus has settled (~140 ms), resolves and decodes off the UI thread, and is
/// dropped when focus has moved on (newest request wins). Decoded pictures are kept in a small shared cache, so going back and forth
/// is instant. Never a running blur effect: the soft layer is a small pre-blurred bitmap the GPU scales up.
/// </summary>
public sealed class FocusBackdrop : Grid
{
    private static readonly Color Neutral = Color.FromRgb(0x0B, 0x08, 0x09);
    private static readonly LinkedList<(string Key, BitmapSource Bmp)> Cache = new();
    internal static long CachedBytes() { lock (Cache) return Cache.Sum(c => (long)c.Bmp.PixelWidth * c.Bmp.PixelHeight * 4); } // v1.57 measurement
    private const int CacheMax = 16;

    private readonly Border _grad = new() { Background = new SolidColorBrush(Neutral) };
    private readonly Image _soft = new() { Stretch = Stretch.UniformToFill, Opacity = 0, IsHitTestVisible = false };
    private readonly Image _a = new() { Stretch = Stretch.UniformToFill, Opacity = 0, IsHitTestVisible = false };
    private readonly Image _b = new() { Stretch = Stretch.UniformToFill, Opacity = 0, IsHitTestVisible = false };
    private bool _frontA;
    private readonly DispatcherTimer _settle;
    private Func<FocusArt?>? _pending;
    private string? _pendingKey, _shownKey;
    private int _ver;

    /// <summary>Opacity of the wide picture (the page's own shade sits above it).</summary>
    public double WideOpacity { get; set; } = 0.9;
    public bool Animate { get; set; } = true;
    /// <summary>Width the wide picture is decoded at (never wider than the file).</summary>
    public int DecodeWidth { get; set; } = 1920;
    /// <summary>For the log: the screen this backdrop belongs to.</summary>
    public string Name2 { get; set; } = "list";

    public FocusBackdrop()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        RenderOptions.SetBitmapScalingMode(_soft, BitmapScalingMode.Linear);
        RenderOptions.SetBitmapScalingMode(_a, BitmapScalingMode.HighQuality);
        RenderOptions.SetBitmapScalingMode(_b, BitmapScalingMode.HighQuality);
        Children.Add(_grad); Children.Add(_soft); Children.Add(_a); Children.Add(_b);
        _settle = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(140) };
        _settle.Tick += (_, _) => { _settle.Stop(); Run(); };
    }

    /// <summary>Focus moved to the title <paramref name="key"/>; <paramref name="resolve"/> runs off the UI thread once focus settles.</summary>
    public void Request(string key, Func<FocusArt?> resolve, bool now = false)
    {
        if (key == _shownKey && _pending is null) return;
        _pendingKey = key; _pending = resolve;
        ++_ver; // anything still loading is stale now
        _settle.Stop();
        if (now) Run(); else _settle.Start();
    }

    /// <summary>The neutral page (nothing focused, or the list closed).</summary>
    public void Clear()
    {
        _settle.Stop(); _pending = null; _pendingKey = null; _shownKey = null; ++_ver;
        Show(null, null, null, "cleared");
    }

    private void Run()
    {
        if (_pending is not { } resolve || _pendingKey is not { } key) return;
        _pending = null;
        int v = ++_ver;
        int dw = DecodeWidth;
        Task.Run(() =>
        {
            var art = resolve();
            if (art is null || v != _ver) return (Wide: (BitmapSource?)null, Soft: (BitmapSource?)null, Colors: (Color[]?)null, What: "no artwork");
            BitmapSource? wide = art.WideImage as BitmapSource;
            if (wide is null && art.WidePath is { } wp)
            {
                int native = Art.PixelSize(wp)?.Width ?? dw;
                wide = Cached($"{wp}|{Math.Min(dw, native)}", () => Art.LoadUpTo(wp, dw));
            }
            // very wide art (a 3:1 banner) is shown whole across the top over its own blurred copy, never zoomed to fill the height
            if (wide is not null) return (Wide: wide, Soft: (double)wide.PixelWidth / wide.PixelHeight > 2.0 ? Art.SoftenImage(wide, 96, 6) : null, Colors: Edge(wide), What: $"wide {wide.PixelWidth}x{wide.PixelHeight}");
            BitmapSource? soft = art.CoverPath is { } cp ? Cached($"{cp}|soft", () => Art.LoadSoft(cp, 96, 6)) : null;
            soft ??= Art.SoftenImage(art.CoverImage, 96, 6);
            return soft is null ? (Wide: (BitmapSource?)null, Soft: (BitmapSource?)null, Colors: (Color[]?)null, What: "no artwork")
                : (Wide: (BitmapSource?)null, Soft: soft, Colors: Edge(soft), What: "blurred cover");
        }).ContinueWith(t =>
        {
            if (v != _ver || !t.IsCompletedSuccessfully) return; // focus moved on: a newer request owns the backdrop
            _shownKey = key;
            Show(t.Result.Wide, t.Result.Soft, t.Result.Colors, t.Result.What);
            Log.Info($"Focus backdrop ({Name2}): '{key}' → {t.Result.What}");
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private void Show(BitmapSource? wide, BitmapSource? soft, Color[]? colors, string what)
    {
        Color l = colors?[0] ?? Neutral, r = colors?[1] ?? Neutral;
        _grad.Background = new LinearGradientBrush(new GradientStopCollection { new(Dark(l), 0), new(Dark(Mix(l, r)), 0.55), new(Dark(r), 1) }, 0);
        _soft.Source = soft;
        Fade(_soft, soft is null ? 0 : 0.7);
        var front = _frontA ? _a : _b; var back = _frontA ? _b : _a;
        if (wide is null) { Fade(front, 0); Fade(back, 0); return; }
        back.Source = wide;
        bool band = (double)wide.PixelWidth / wide.PixelHeight > 2.0;
        back.Stretch = band ? Stretch.Uniform : Stretch.UniformToFill;
        back.VerticalAlignment = band ? VerticalAlignment.Top : VerticalAlignment.Center;
        back.OpacityMask = band ? BandMask : null;
        Fade(back, WideOpacity); Fade(front, 0);
        _frontA = !_frontA;
    }

    private void Fade(UIElement e, double to)
    {
        if (!Animate) { e.BeginAnimation(OpacityProperty, null); e.Opacity = to; return; }
        e.BeginAnimation(OpacityProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(260)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseInOut } });
    }

    private static readonly Brush BandMask = MakeBand();
    private static Brush MakeBand()
    {
        var m = new LinearGradientBrush(new GradientStopCollection { new(Color.FromArgb(0x40, 0, 0, 0), 0), new(Colors.Black, 0.18), new(Colors.Black, 0.6), new(Color.FromArgb(0, 0, 0, 0), 1) }, new Point(0, 0), new Point(0, 1));
        m.Freeze();
        return m;
    }

    private static Color[] Edge(BitmapSource b) { var e = ArtEdges.All(b); return [e.Left, e.Right]; }
    private static Color Dark(Color c) => Color.FromRgb((byte)(c.R * 0.5), (byte)(c.G * 0.5), (byte)(c.B * 0.5));
    private static Color Mix(Color a, Color b) => Color.FromRgb((byte)((a.R + b.R) / 2), (byte)((a.G + b.G) / 2), (byte)((a.B + b.B) / 2));

    private static BitmapSource? Cached(string key, Func<BitmapSource?> load)
    {
        lock (Cache)
            for (var n = Cache.First; n is not null; n = n.Next)
                if (n.Value.Key == key) { Cache.Remove(n); Cache.AddFirst(n); return n.Value.Bmp; }
        var bmp = load();
        if (bmp is null) return null;
        if (!bmp.IsFrozen && bmp.CanFreeze) bmp.Freeze();
        lock (Cache) { Cache.AddFirst((key, bmp)); while (Cache.Count > CacheMax) Cache.RemoveLast(); }
        return bmp;
    }
}
