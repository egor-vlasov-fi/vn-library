using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using VNLibrary.Core.Models;
using VNLibrary.ViewModels;

namespace VNLibrary;

/// <summary>
/// v1.25 motion in TV Mode: one small, consistent set of transitions, sized by Settings → TV Mode → Motion (Off / Subtle / Full;
/// Windows reduced motion wins). Every transition is interruptible: a new one replaces the running one on the same element, the
/// content is in place and focusable from the first frame (only opacity and a render transform animate, never layout), and
/// input is never blocked while it plays.
/// </summary>
public partial class MainWindow
{
    private static readonly IEasingFunction MotionEase = new CubicEase { EasingMode = EasingMode.EaseOut };

    /// <summary>
    /// A page's content arrives: fade from 35 % plus a small shift. <paramref name="dir"/> −1 / +1 = came from the left / right
    /// page (horizontal shift, like moving along the tabs); 0 = vertical (opened). Full adds a little depth (scale).
    /// </summary>
    private void PageEntrance(FrameworkElement el, int dir, int subtleMs = 190)
    {
        var level = TvMotion;
        if (level == MotionLevel.Off || DebugNoFx("entrance")) { StopMotion(el); return; }
        // v1.30: a short fade only. Any transform on a whole TV page (the old 0.985→1 zoom, and even the
        // 16 px shift) re-rendered the page every frame: ~105 ms frames for ~0.5–0.9 s when entering Continue
        // at 1080p. Opacity alone composites cheaply. Covers keep their own Left/Right rail motion.
        if (DebugNoFx("v129")) { PageEntranceV129(el, dir, subtleMs); return; } // measurement only: the old zoom entrance
        var dur = Ms(Math.Min(subtleMs, 150));
        var fade = new DoubleAnimation(0.4, 1, dur) { EasingFunction = MotionEase };
        if (!DebugNoFx("cache"))
        {
            // Composite a cached bitmap of the page while it fades, then drop the cache so live content stays crisp.
            // v1.44.2 at the page's real pixel density: RenderAtScale 1 cached the 1920×1080 layout and stretched it 2× on a 4K TV
            // (measured on the LG: the whole page went soft for the fade, then snapped sharp)
            var cache = new BitmapCache { RenderAtScale = CacheScale(el, inTvScale: _tv), SnapsToDevicePixels = true };
            el.CacheMode = cache;
            fade.Completed += (_, _) => { if (ReferenceEquals(el.CacheMode, cache)) el.CacheMode = null; };
        }
        el.BeginAnimation(OpacityProperty, DebugNoFx("fade") ? null : fade);
        if (el.RenderTransform is TransformGroup { Children: [TranslateTransform tt, ScaleTransform st] })
        {
            tt.BeginAnimation(TranslateTransform.XProperty, null); tt.BeginAnimation(TranslateTransform.YProperty, null); tt.X = tt.Y = 0;
            st.BeginAnimation(ScaleTransform.ScaleXProperty, null); st.BeginAnimation(ScaleTransform.ScaleYProperty, null); st.ScaleX = st.ScaleY = 1;
        }
    }

    private void PageEntranceV129(FrameworkElement el, int dir, int subtleMs)
    {
        var level = TvMotion; var dur = Ms(subtleMs);
        el.BeginAnimation(OpacityProperty, new DoubleAnimation(0.35, 1, dur) { EasingFunction = MotionEase });
        var (tt, st) = MotionTransforms(el);
        double shift = Motion.Offset(level, dir == 0 ? 10 : 16);
        tt.BeginAnimation(TranslateTransform.XProperty, dir == 0 ? null : new DoubleAnimation(dir * shift, 0, dur) { EasingFunction = MotionEase });
        tt.BeginAnimation(TranslateTransform.YProperty, dir != 0 ? null : new DoubleAnimation(shift, 0, dur) { EasingFunction = MotionEase });
        double s0 = level == MotionLevel.Full ? Motion.EntranceScale(level) + 0.025 : 1;
        var sa = s0 >= 1 ? null : new DoubleAnimation(s0, 1, dur) { EasingFunction = MotionEase };
        st.BeginAnimation(ScaleTransform.ScaleXProperty, sa); st.BeginAnimation(ScaleTransform.ScaleYProperty, sa);
    }

    /// <summary>Panels, menus and sheets: a short fade with a small rise (from 0 opacity).</summary>
    /// <param name="cache">v1.38.3 composite the panel as one texture (at the TV scale) while it moves, then draw it live again:
    /// for a large panel whose content stays put during the entrance (Want to read's Details on Previous / Next).</param>
    private void PanelEntrance(FrameworkElement el, int subtleMs = 160, double rise = 12, bool cache = false)
    {
        var level = TvMotion;
        if (level == MotionLevel.Off) { StopMotion(el); return; }
        var dur = Ms(subtleMs);
        var fade = new DoubleAnimation(0, 1, dur) { EasingFunction = MotionEase };
        if (cache) SlideCache(el, fade, inTvScale: true);
        el.BeginAnimation(OpacityProperty, fade);
        var (tt, st) = MotionTransforms(el);
        tt.BeginAnimation(TranslateTransform.XProperty, null);
        var rising = new DoubleAnimation(Motion.Offset(level, rise), 0, dur) { EasingFunction = MotionEase };
        // v1.46 adorners (the controller halo) are placed by layout and don't follow a render transform: re-place them once the panel lands.
        rising.Completed += (_, _) => System.Windows.Documents.AdornerLayer.GetAdornerLayer(el)?.Update();
        tt.BeginAnimation(TranslateTransform.YProperty, rising);
        double s0 = Motion.EntranceScale(level);
        var sa = s0 >= 1 ? null : new DoubleAnimation(s0, 1, dur) { EasingFunction = MotionEase };
        st.BeginAnimation(ScaleTransform.ScaleXProperty, sa);
        st.BeginAnimation(ScaleTransform.ScaleYProperty, sa);
    }

    /// <summary>Ends any motion on the element at once (skip: the user moved or pressed B; or motion is off).</summary>
    private static void StopMotion(FrameworkElement el)
    {
        el.BeginAnimation(OpacityProperty, null);
        el.CacheMode = null;
        el.Opacity = 1;
        if (el.RenderTransform is TransformGroup { Children: [TranslateTransform tt, ScaleTransform st] })
        {
            tt.BeginAnimation(TranslateTransform.XProperty, null); tt.BeginAnimation(TranslateTransform.YProperty, null); tt.X = tt.Y = 0;
            st.BeginAnimation(ScaleTransform.ScaleXProperty, null); st.BeginAnimation(ScaleTransform.ScaleYProperty, null); st.ScaleX = st.ScaleY = 1;
        }
    }

    private static (TranslateTransform, ScaleTransform) MotionTransforms(FrameworkElement el)
    {
        if (el.RenderTransform is TransformGroup { Children: [TranslateTransform t0, ScaleTransform s0] }) return (t0, s0);
        var tt = new TranslateTransform();
        var st = new ScaleTransform();
        el.RenderTransformOrigin = new Point(0.5, 0.4);
        el.RenderTransform = new TransformGroup { Children = { tt, st } };
        return (tt, st);
    }

    /// <summary>Tab order of the TV pages, for the direction of a page transition.</summary>
    private static int TvPageOrder(LibraryPage p) => p switch { LibraryPage.Library => 0, LibraryPage.Continue => 1, LibraryPage.WantToRead => 2, _ => 1 };
}
