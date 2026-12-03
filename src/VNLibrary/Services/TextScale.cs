using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using VNLibrary.Core;

namespace VNLibrary.Services;

/// <summary>
/// v1.11 text size. Every VN Library window's text is scaled by <see cref="Factor"/>: the built-in default
/// (<see cref="BaseBoost"/>, larger than v1.10) times the user's Text size setting. Applied live, without restarting.
/// <para>
/// Works on the sizes the XAML already uses: each element whose font size is set (locally, by a style or a template) is
/// remembered at its original size and set to original × factor; elements that inherit their size follow their parent.
/// Explicit line heights, two-line caption limits and fixed control heights grow with the text, so labels wrap instead of
/// being clipped and buttons stay usable. Large display headings (the banner title, ≥ <see cref="DisplaySize"/>) keep
/// their own fitting logic and are left alone.
/// </para>
/// </summary>
public static class TextScale
{
    /// <summary>The default is larger than v1.10's sizes (body text, buttons, captions, settings).</summary>
    public const double BaseBoost = 1.1;
    public const double DisplaySize = 30;

    public static double UserScale { get; private set; } = 1.0;
    public static double Factor => BaseBoost * UserScale;

    private static readonly DependencyProperty BaseFontSizeProperty = DependencyProperty.RegisterAttached("BaseFontSize", typeof(double), typeof(TextScale), new PropertyMetadata(double.NaN));
    private static readonly DependencyProperty BaseLineHeightProperty = DependencyProperty.RegisterAttached("BaseLineHeight", typeof(double), typeof(TextScale), new PropertyMetadata(double.NaN));
    private static readonly DependencyProperty BaseMaxHeightProperty = DependencyProperty.RegisterAttached("BaseMaxHeight", typeof(double), typeof(TextScale), new PropertyMetadata(double.NaN));
    private static readonly DependencyProperty BaseHeightProperty = DependencyProperty.RegisterAttached("BaseHeight", typeof(double), typeof(TextScale), new PropertyMetadata(double.NaN));
    /// <summary>Set on elements whose size code manages itself (e.g. the banner title).</summary>
    public static readonly DependencyProperty ExcludeProperty = DependencyProperty.RegisterAttached("Exclude", typeof(bool), typeof(TextScale),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits)); // v1.16: inherited, so a whole layout (TV Mode) can opt out
    public static void SetExclude(DependencyObject d, bool v) => d.SetValue(ExcludeProperty, v);
    public static bool GetExclude(DependencyObject d) => (bool)d.GetValue(ExcludeProperty);

    public static event Action? Changed;

    /// <summary>Hook every element as it loads (windows, templates, menus and popups included). Call once at startup.</summary>
    public static void Init(double userScale)
    {
        UserScale = Clamp(userScale);
        EventManager.RegisterClassHandler(typeof(FrameworkElement), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _) => Apply((FrameworkElement)s)), true);
        // WPF broadcasts Loaded only into subtrees that have Loaded handlers, so the class handler above misses most of a
        // window's initial tree: walk whole windows when they load, and menus/tooltips when they open.
        // Every element raises SizeChanged on its first layout (generated covers, gallery tiles, dialog lists included).
        EventManager.RegisterClassHandler(typeof(FrameworkElement), FrameworkElement.SizeChangedEvent, new SizeChangedEventHandler((s, _) => Apply((FrameworkElement)s)), true);
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _) => Walk((DependencyObject)s)), true);
        EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent, new RoutedEventHandler((s, _) => Walk((DependencyObject)s)), true);
        EventManager.RegisterClassHandler(typeof(ToolTip), ToolTip.OpenedEvent, new RoutedEventHandler((s, _) => Walk((DependencyObject)s)), true);
        Log.Info($"Text size {UserScale:P0} (factor {Factor:0.###})");
    }

    public static double Clamp(double v) => double.IsFinite(v) ? Math.Clamp(Math.Round(v, 2), Core.Models.AppSettings.MinTextScale, Core.Models.AppSettings.MaxTextScale) : 1.0;

    /// <summary>Change the size live in every open window.</summary>
    public static void Set(double userScale)
    {
        double v = Clamp(userScale);
        if (Math.Abs(v - UserScale) < 0.001) return;
        UserScale = v;
        foreach (Window w in Application.Current.Windows) Walk(w);
        Changed?.Invoke();
    }

    private static readonly HashSet<DependencyObject> Pending = new();

    /// <summary>
    /// Scale content generated later (shelf covers, gallery tiles, language buttons) once layout has settled. Calls are
    /// coalesced; setting an unchanged size is cheap, so walking a window's tree costs little.
    /// </summary>
    public static void Queue(DependencyObject root)
    {
        if (!Pending.Add(root) || Pending.Count > 1) return;
        root.Dispatcher.BeginInvoke(() =>
        {
            var items = Pending.ToList();
            Pending.Clear();
            foreach (var r in items) Walk(r);
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private static void Walk(DependencyObject root)
    {
        if (root is FrameworkElement fe) Apply(fe);
        int n = root is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetChildrenCount(root) : 0;
        for (int i = 0; i < n; i++) Walk(VisualTreeHelper.GetChild(root, i));
        // Popups (menus, tooltips) live in their own trees; they are rescaled when they next open (Loaded).
    }

    private static bool Owns(DependencyObject d, DependencyProperty p)
    {
        var src = DependencyPropertyHelper.GetValueSource(d, p).BaseValueSource;
        return src is not (BaseValueSource.Default or BaseValueSource.Inherited or BaseValueSource.Unknown);
    }

    private static readonly DependencyProperty AppliedFactorProperty = DependencyProperty.RegisterAttached("AppliedFactor", typeof(double), typeof(TextScale), new PropertyMetadata(double.NaN));

    private static void Apply(FrameworkElement e)
    {
        if (GetExclude(e)) return;
        double f = Factor;
        if ((double)e.GetValue(AppliedFactorProperty) == f) return; // already at this size (cheap path during resizes)
        e.SetValue(AppliedFactorProperty, f);
        // Font size: remember the original the first time, then always derive from it (no compounding).
        double baseSize = (double)e.GetValue(BaseFontSizeProperty);
        if (double.IsNaN(baseSize) && Owns(e, TextElement.FontSizeProperty))
        {
            baseSize = (double)e.GetValue(TextElement.FontSizeProperty);
            e.SetValue(BaseFontSizeProperty, baseSize);
        }
        if (!double.IsNaN(baseSize) && baseSize < DisplaySize) e.SetValue(TextElement.FontSizeProperty, Math.Round(baseSize * f, 2));

        if (e is TextBlock tb)
        {
            double lh = (double)tb.GetValue(BaseLineHeightProperty);
            if (double.IsNaN(lh) && Owns(tb, TextBlock.LineHeightProperty) && double.IsFinite(tb.LineHeight) && tb.LineHeight > 0)
            {
                lh = tb.LineHeight; tb.SetValue(BaseLineHeightProperty, lh);
            }
            if (!double.IsNaN(lh) && (double.IsNaN(baseSize) || baseSize < DisplaySize)) tb.LineHeight = Math.Round(lh * f, 2);
            // A line limit expressed as MaxHeight (e.g. two-line cover captions) grows with the lines.
            double mh = (double)tb.GetValue(BaseMaxHeightProperty);
            if (double.IsNaN(mh) && Owns(tb, FrameworkElement.MaxHeightProperty) && double.IsFinite(tb.MaxHeight) && !double.IsNaN(lh))
            {
                mh = tb.MaxHeight; tb.SetValue(BaseMaxHeightProperty, mh);
            }
            if (!double.IsNaN(mh)) tb.MaxHeight = Math.Round(mh * f, 2) + 1; // +1: layout rounding must not drop the last line
        }
        else if (e is ButtonBase or TextBoxBase or ComboBox)
        {
            // Fixed-height controls grow with their label (never shrink below their designed height: hit targets stay).
            double h = (double)e.GetValue(BaseHeightProperty);
            if (double.IsNaN(h) && Owns(e, FrameworkElement.HeightProperty) && double.IsFinite(e.Height))
            {
                h = e.Height; e.SetValue(BaseHeightProperty, h);
            }
            if (!double.IsNaN(h)) e.Height = Math.Round(h * Math.Max(1, f), 1);
        }
    }

    /// <summary>A size computed in code (e.g. Runs built at runtime), scaled the same way.</summary>
    public static double Scaled(double size) => Math.Round(size * Factor, 2);
}
