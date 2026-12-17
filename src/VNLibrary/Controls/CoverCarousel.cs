using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using VNLibrary.Core.Input;
using VNLibrary.Core.Models;

namespace VNLibrary.Controls;

/// <summary>
/// v1.31 the cover carousel the owner approved on Continue (v1.29), shared by Continue, the Library Carousel view and the Discover
/// rail: the selected cover is full size at <see cref="RailLayout.Left"/>, the others smaller and fading, and every cover glides
/// (Canvas.Left, scale, opacity) to its place in the direction of input. Animations never use From, so fast presses and reversals
/// continue from where each cover is; Motion Off places them at once. After the glide's time every cover is put exactly at rest.
/// Covers far outside the window are collapsed (large libraries stay cheap).
/// </summary>
public sealed class CoverCarousel(Func<MotionLevel> motion, IEasingFunction ease, Dispatcher dispatcher)
{
    public RailLayout Geometry { get; set; }
    public List<FrameworkElement> Items { get; } = new();
    public int Index { get; set; }
    /// <summary>Covers further than this from the selected one are not drawn (they are off screen anyway).</summary>
    public int KeepBefore { get; set; } = int.MaxValue / 2;
    public int KeepAfter { get; set; } = int.MaxValue / 2;
    /// <summary>Only the selected cover takes focus (the D-pad enters on it).</summary>
    public bool FocusSelectedOnly { get; set; } = true;
    private int _probe;

    /// <summary>A cover ready for the carousel: scaled from its bottom-left corner, at the rail's top.</summary>
    public T Prepare<T>(T cover) where T : FrameworkElement
    {
        cover.RenderTransformOrigin = Origin;
        cover.RenderTransform = new ScaleTransform(1, 1);
        Canvas.SetTop(cover, Geometry.Top);
        return cover;
    }

    /// <summary>Place every cover for <see cref="Index"/>; animated per the Motion level when <paramref name="animate"/>.</summary>
    /// <summary>v1.32 centred rails scale each cover about its own centre (upright, uniform); the left-anchored rail from its bottom-left.</summary>
    private Point Origin => Geometry.Centered ? new Point(0.5, 0.5) : new Point(0, 1);

    /// <summary>v1.32 every cover takes the geometry's size (the rail grew or shrank with the window or the TV UI size).</summary>
    public void Resize()
    {
        foreach (var p in Items) { p.Width = Geometry.Width; p.Height = Geometry.Height; Canvas.SetTop(p, Geometry.Top); p.RenderTransformOrigin = Origin; }
    }

    /// <summary>
    /// v1.53 the glide while a direction is held or reversed (moves under 470 ms apart: the previous glide still in flight). The full glide (460 ms at Motion Full) is
    /// longer than the 120 ms hold-to-repeat, so each step restarted it before the last one landed and the selected cover trailed the
    /// input by most of a cover, and kept travelling after release or a reversal. A rapid move glides in at most this long.
    /// </summary>
    public const int RapidGlideMs = 140;

    public void Place(bool animate, bool rapid = false)
    {
        int n = Items.Count;
        if (n == 0) return;
        Index = Math.Clamp(Index, 0, n - 1);
        int ms = animate ? Motion.StripGlide(motion()) : 0;
        if (rapid && ms > RapidGlideMs) ms = RapidGlideMs;
        var dur = TimeSpan.FromMilliseconds(ms);
        for (int i = 0; i < n; i++)
        {
            var p = Items[i];
            bool keep = i >= Index - KeepBefore && i <= Index + KeepAfter;
            p.Visibility = keep ? Visibility.Visible : Visibility.Collapsed;
            if (FocusSelectedOnly) p.Focusable = i == Index;
            if (!keep) continue;
            var (x, scale, opacity) = Geometry.Place(i, Index);
            if (p.RenderTransform is not ScaleTransform st) { p.RenderTransform = st = new ScaleTransform(1, 1); }
            p.RenderTransformOrigin = Origin;
            if (ms == 0)
            {
                p.BeginAnimation(Canvas.LeftProperty, null); Canvas.SetLeft(p, x);
                st.BeginAnimation(ScaleTransform.ScaleXProperty, null); st.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                st.ScaleX = st.ScaleY = scale;
                p.BeginAnimation(UIElement.OpacityProperty, null); p.Opacity = opacity;
                continue;
            }
            // No From: each animation starts where the cover is now, so fast presses never replay a stale glide.
            if (double.IsNaN(Canvas.GetLeft(p))) Canvas.SetLeft(p, x);
            p.BeginAnimation(Canvas.LeftProperty, new DoubleAnimation(x, dur) { EasingFunction = ease });
            var sa = new DoubleAnimation(scale, dur) { EasingFunction = ease };
            st.BeginAnimation(ScaleTransform.ScaleXProperty, sa);
            st.BeginAnimation(ScaleTransform.ScaleYProperty, sa);
            p.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(opacity, dur) { EasingFunction = ease });
        }
    }

    /// <summary>
    /// v1.65 the covers at a position between two selections while a pointer drags the carousel (2.4 = 40 % of the way from cover 2
    /// to cover 3): each cover's place, scale and opacity are blended from its two resting places, so the drag hands over to the
    /// normal glide (<see cref="Place"/> has no From) without a jump. Running glides stop: the pointer owns the covers.
    /// </summary>
    public void PlaceAt(double pos)
    {
        int n = Items.Count;
        if (n == 0) return;
        pos = Math.Clamp(pos, 0, n - 1);
        int k = (int)Math.Floor(pos), k2 = Math.Min(n - 1, k + 1);
        double t = pos - k;
        int near = (int)Math.Round(pos);
        for (int i = 0; i < n; i++)
        {
            var p = Items[i];
            bool keep = i >= near - KeepBefore - 1 && i <= near + KeepAfter + 1;
            p.Visibility = keep ? Visibility.Visible : Visibility.Collapsed;
            if (!keep) continue;
            var (x1, s1, o1) = Geometry.Place(i, k);
            var (x2, s2, o2) = Geometry.Place(i, k2);
            if (p.RenderTransform is not ScaleTransform st) { p.RenderTransform = st = new ScaleTransform(1, 1); }
            p.RenderTransformOrigin = Origin;
            p.BeginAnimation(Canvas.LeftProperty, null); Canvas.SetLeft(p, x1 + (x2 - x1) * t);
            st.BeginAnimation(ScaleTransform.ScaleXProperty, null); st.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            st.ScaleX = st.ScaleY = s1 + (s2 - s1) * t;
            p.BeginAnimation(UIElement.OpacityProperty, null); p.Opacity = o1 + (o2 - o1) * t;
        }
    }

    /// <summary>v1.65 how far the pointer moves for one cover while dragging: the selected cover's distance to its neighbour's place.</summary>
    public double DragPitch => Geometry.Centered ? Geometry.Width / 2 + Geometry.Gap + Geometry.Width * Geometry.Small / 2 : Geometry.SmallPitch;

    /// <summary>Once the glide's time is up, every cover is put exactly at rest (whatever interrupted an animation meanwhile).</summary>
    public void SettleLater(Action settle)
    {
        int ver = ++_probe;
        var t = new DispatcherTimer(TimeSpan.FromMilliseconds(Motion.StripGlide(motion()) + 120), DispatcherPriority.Background, (s, _) =>
        {
            ((DispatcherTimer)s!).Stop();
            if (ver != _probe || Items.Count == 0) return;
            settle();
        }, dispatcher);
        t.Start();
    }

    /// <summary>"0:-420 s0.74 o0.30 | …" for the logs.</summary>
    public string Describe() => string.Join(" | ", Items.Select((p, i) => p.Visibility != Visibility.Visible ? null
        : $"{i}:{Canvas.GetLeft(p):0} s{(p.RenderTransform as ScaleTransform)?.ScaleX ?? 1:0.00} o{p.Opacity:0.00}").Where(s => s is not null));
}
