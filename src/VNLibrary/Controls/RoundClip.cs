using System.Windows;
using System.Windows.Media;

namespace VNLibrary.Controls;

/// <summary>
/// v1.22: clips an element to a rounded rectangle of its own size. <c>ClipToBounds</c> always clips square, so a cover inside a
/// rounded border kept square corners that poked out past a rounded focus outline (the "gaps at the corners" seen on the TV
/// shelf). With this, the art, its border, the focus outline and the glow all share one corner radius.
/// </summary>
public static class RoundClip
{
    public static readonly DependencyProperty RadiusProperty = DependencyProperty.RegisterAttached("Radius", typeof(double), typeof(RoundClip),
        new PropertyMetadata(0.0, OnRadiusChanged));

    public static double GetRadius(DependencyObject d) => (double)d.GetValue(RadiusProperty);
    public static void SetRadius(DependencyObject d, double value) => d.SetValue(RadiusProperty, value);

    private static void OnRadiusChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement fe) return;
        fe.SizeChanged -= OnSizeChanged;
        if ((double)e.NewValue > 0) { fe.SizeChanged += OnSizeChanged; Apply(fe); }
        else fe.ClearValue(UIElement.ClipProperty);
    }

    private static void OnSizeChanged(object sender, SizeChangedEventArgs e) => Apply((FrameworkElement)sender);

    private static void Apply(FrameworkElement fe)
    {
        double r = GetRadius(fe), w = fe.ActualWidth, h = fe.ActualHeight;
        if (w <= 0 || h <= 0) return;
        var g = new RectangleGeometry(new Rect(0, 0, w, h), r, r);
        g.Freeze();
        fe.Clip = g;
    }
}
