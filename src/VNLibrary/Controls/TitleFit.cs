using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;

namespace VNLibrary.Controls;

/// <summary>
/// v1.61.2 complete titles: a heading that would be trimmed at its own size first gets smaller, a step at a time, down to
/// <see cref="MinFontSizeProperty"/> (kept legible at TV distance); its line count (MaxHeight / LineHeight) stays, so the layout
/// around it never grows. Only a name too long even at the minimum size is ellipsized, and the full name stays in the
/// automation name and the tooltip. A FontSize set from code (a layout switch) becomes the new base size.
/// </summary>
public static class TitleFit
{
    public static readonly DependencyProperty MinFontSizeProperty = DependencyProperty.RegisterAttached("MinFontSize", typeof(double), typeof(TitleFit),
        new PropertyMetadata(0.0, OnMin));
    public static double GetMinFontSize(DependencyObject d) => (double)d.GetValue(MinFontSizeProperty);
    public static void SetMinFontSize(DependencyObject d, double v) => d.SetValue(MinFontSizeProperty, v);

    private sealed class State { public double Base, BaseLine, Lines, Fitted; public bool Queued, Busy; }
    private static readonly DependencyProperty StateProperty = DependencyProperty.RegisterAttached("TitleFitState", typeof(State), typeof(TitleFit));

    /// <summary>Lines the heading may use (from MaxHeight / LineHeight when set before the fit; else 2).</summary>
    public static readonly DependencyProperty LinesProperty = DependencyProperty.RegisterAttached("Lines", typeof(int), typeof(TitleFit), new PropertyMetadata(0));
    public static void SetLines(DependencyObject d, int v) => d.SetValue(LinesProperty, v);
    public static int GetLines(DependencyObject d) => (int)d.GetValue(LinesProperty);

    private static void OnMin(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock tb || d.GetValue(StateProperty) is State) return;
        var st = new State();
        d.SetValue(StateProperty, st);
        Capture(tb, st);
        DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock)).AddValueChanged(tb, (_, _) => Queue(tb));
        DependencyPropertyDescriptor.FromProperty(TextBlock.FontSizeProperty, typeof(TextBlock)).AddValueChanged(tb, (_, _) =>
        {
            if (st.Busy || Math.Abs(tb.FontSize - st.Fitted) < 0.01) return;
            Capture(tb, st); Queue(tb); // set from code: the new base
        });
        tb.SizeChanged += (_, a) => { if (a.WidthChanged) Queue(tb); };
        tb.Loaded += (_, _) => Queue(tb);
    }

    private static void Capture(TextBlock tb, State st)
    {
        st.Base = tb.FontSize;
        double lh = double.IsNaN(tb.LineHeight) || tb.LineHeight <= 0 ? tb.FontSize * 1.15 : tb.LineHeight;
        st.BaseLine = lh / tb.FontSize;
        int lines = (int)tb.GetValue(LinesProperty);
        st.Lines = lines > 0 ? lines : !double.IsInfinity(tb.MaxHeight) && tb.MaxHeight > 0 ? Math.Max(1, Math.Round(tb.MaxHeight / lh)) : 2;
        st.Fitted = tb.FontSize;
    }

    private static void Queue(TextBlock tb)
    {
        if (tb.GetValue(StateProperty) is not State st || st.Queued) return;
        st.Queued = true;
        tb.Dispatcher.BeginInvoke(() => { st.Queued = false; Fit(tb, st); }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>Fits now (the caller changed the text or the width and wants the result in the same frame).</summary>
    public static void FitNow(TextBlock tb) { if (tb.GetValue(StateProperty) is State st) Fit(tb, st); }

    private static void Fit(TextBlock tb, State st)
    {
        double width = tb.ActualWidth > 0 ? tb.ActualWidth : double.IsNaN(tb.Width) ? 0 : tb.Width;
        // a centred / left-aligned block is only as wide as its lines: the room is its parent's
        if ((width <= 0 || tb.HorizontalAlignment != HorizontalAlignment.Stretch) && tb.Parent is FrameworkElement p && p.ActualWidth > 0)
            width = Math.Min(p.ActualWidth - tb.Margin.Left - tb.Margin.Right, double.IsInfinity(tb.MaxWidth) ? double.MaxValue : tb.MaxWidth);
        if (width <= 0 || string.IsNullOrEmpty(tb.Text)) return;
        double min = Math.Min(GetMinFontSize(tb), st.Base);
        st.Busy = true;
        try
        {
            double size = st.Base;
            while (true)
            {
                double lh = Math.Round(size * st.BaseLine);
                if (Lines(tb, width, size, lh) <= st.Lines || size <= min) { Apply(tb, st, size, lh); break; }
                size = Math.Max(min, size - 2);
            }
            if (string.IsNullOrEmpty(tb.ToolTip as string) || tb.ToolTip as string != tb.Text) tb.ToolTip = tb.Text;
        }
        finally { st.Busy = false; }
    }

    private static void Apply(TextBlock tb, State st, double size, double lh)
    {
        st.Fitted = size;
        if (Math.Abs(tb.FontSize - size) > 0.01) tb.FontSize = size;
        if (Math.Abs(tb.LineHeight - lh) > 0.01) tb.LineHeight = lh;
        double max = lh * st.Lines + 2;
        if (Math.Abs(tb.MaxHeight - max) > 0.5) tb.MaxHeight = max;
    }

    /// <summary>Verification: "'text' 44 px, 2 of 2 lines, complete" (or "TRIMMED").</summary>
    public static string Describe(TextBlock tb)
    {
        double lh = double.IsNaN(tb.LineHeight) || tb.LineHeight <= 0 ? tb.FontSize * 1.15 : tb.LineHeight;
        double width = tb.ActualWidth;
        double need = width > 0 ? Lines(tb, width, tb.FontSize, lh) : -1;
        double allowed = Math.Max(1, Math.Floor((tb.MaxHeight + 0.5) / lh));
        return $"'{tb.Text}' {tb.FontSize:0} px, width {width:0}, {need:0} of {allowed:0} lines, {(need <= allowed ? "complete" : "TRIMMED")}, visible {tb.IsVisible}";
    }

    /// <summary>How many lines the text takes at this size and width (wrapping as the block does).</summary>
    private static double Lines(TextBlock tb, double width, double size, double lh)
    {
        var probe = new TextBlock
        {
            Text = tb.Text, FontFamily = tb.FontFamily, FontStyle = tb.FontStyle, FontWeight = tb.FontWeight, FontStretch = tb.FontStretch, FontSize = size,
            LineHeight = lh, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, TextWrapping = tb.TextWrapping == TextWrapping.NoWrap ? TextWrapping.Wrap : tb.TextWrapping,
        };
        probe.Measure(new Size(width, double.PositiveInfinity));
        return Math.Round(probe.DesiredSize.Height / lh);
    }
}
