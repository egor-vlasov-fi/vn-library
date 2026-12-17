using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace VNLibrary.Controls;

/// <summary>
/// v1.65 a compact header button's label (Add from Steam, Pick something, New collection…) shown on mouse hover or controller focus as a
/// small chip under the button, drawn in the adorner layer. Before, the label was a Collapsed TextBlock inside the button: revealing it
/// widened the button, and because the header's right group is right-aligned, everything to its left (Search) slid left by the label's
/// width and back again when the pointer left — the pointer heading for Search ended up beside it. The chip takes no layout space and
/// never takes the mouse, so every header button keeps its place and hit area.
/// </summary>
public sealed class HoverLabel : Adorner
{
    private readonly Border _chip;

    private HoverLabel(FrameworkElement owner, string text) : base(owner)
    {
        IsHitTestVisible = false;
        var tb = new TextBlock { Text = text, FontSize = 20, VerticalAlignment = VerticalAlignment.Center };
        tb.SetResourceReference(TextBlock.ForegroundProperty, "T_FFF8F1EC");
        _chip = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 4, 12, 6), Child = tb, IsHitTestVisible = false };
        _chip.SetResourceReference(Border.BackgroundProperty, "T_E6150F11");
        AddVisualChild(_chip);
    }

    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) => _chip;

    protected override Size MeasureOverride(Size constraint)
    {
        _chip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return AdornedElement.RenderSize;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        // under the button, centred on it, but never past the button's right edge (the header's right side is the screen edge)
        var own = AdornedElement.RenderSize;
        var s = _chip.DesiredSize;
        double x = Math.Min((own.Width - s.Width) / 2, own.Width - s.Width + 6);
        _chip.Arrange(new Rect(new Point(x, own.Height + 6), s));
        return finalSize;
    }

    /// <summary>Shows <paramref name="text"/> under <paramref name="b"/> while the mouse is over it or it has focus.</summary>
    public static void Attach(Control b, string text)
    {
        HoverLabel? shown = null;
        void Sync()
        {
            bool want = b.IsVisible && (b.IsMouseOver || b.IsFocused);
            var layer = AdornerLayer.GetAdornerLayer(b);
            if (want && shown is null && layer is not null) { shown = new HoverLabel(b, text); layer.Add(shown); }
            else if (!want && shown is not null) { AdornerLayer.GetAdornerLayer(b)?.Remove(shown); shown = null; }
        }
        b.MouseEnter += (_, _) => Sync();
        b.MouseLeave += (_, _) => Sync();
        b.GotFocus += (_, _) => Sync();
        b.LostFocus += (_, _) => Sync();
        b.IsVisibleChanged += (_, _) => Sync();
    }
}
