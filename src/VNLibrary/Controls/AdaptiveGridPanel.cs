using System.Windows;
using System.Windows.Controls;
using VNLibrary.Core.Models;

namespace VNLibrary.Controls;

/// <summary>
/// Lays children out in equal-width columns sized around <see cref="ItemWidth"/>: as many columns as fit at about that
/// width, then each column flexes slightly so the row uses the available width. Items in a small library keep the
/// chosen size instead of stretching to fill the window.
/// </summary>
public sealed class AdaptiveGridPanel : Panel
{
    public static readonly DependencyProperty ItemWidthProperty = DependencyProperty.Register(nameof(ItemWidth), typeof(double), typeof(AdaptiveGridPanel),
        new FrameworkPropertyMetadata(160.0, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty SpacingProperty = DependencyProperty.Register(nameof(Spacing), typeof(double), typeof(AdaptiveGridPanel),
        new FrameworkPropertyMetadata(18.0, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty RowSpacingProperty = DependencyProperty.Register(nameof(RowSpacing), typeof(double), typeof(AdaptiveGridPanel),
        new FrameworkPropertyMetadata(22.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public double ItemWidth { get => (double)GetValue(ItemWidthProperty); set => SetValue(ItemWidthProperty, value); }
    public double Spacing { get => (double)GetValue(SpacingProperty); set => SetValue(SpacingProperty, value); }
    public double RowSpacing { get => (double)GetValue(RowSpacingProperty); set => SetValue(RowSpacingProperty, value); }

    private int _columns = 1;
    private double _itemWidth;
    private readonly List<double> _rowHeights = new();

    /// <summary>Collapsed children (e.g. the hidden Add tile) take no slot.</summary>
    private IEnumerable<UIElement> Visible() => InternalChildren.Cast<UIElement>().Where(c => c.Visibility != Visibility.Collapsed);

    protected override Size MeasureOverride(Size available)
    {
        (_columns, _itemWidth) = PosterGrid.Compute(available.Width, ItemWidth, Spacing);
        _rowHeights.Clear();
        double rowH = 0;
        foreach (UIElement c in InternalChildren) if (c.Visibility == Visibility.Collapsed) c.Measure(new Size(0, 0));
        var visible = Visible().ToList();
        for (int i = 0; i < visible.Count; i++)
        {
            var child = visible[i];
            child.Measure(new Size(_itemWidth, double.PositiveInfinity));
            rowH = Math.Max(rowH, child.DesiredSize.Height);
            if (i % _columns == _columns - 1 || i == visible.Count - 1) { _rowHeights.Add(rowH); rowH = 0; }
        }
        double h = _rowHeights.Sum() + Math.Max(0, _rowHeights.Count - 1) * RowSpacing;
        double w = double.IsInfinity(available.Width) ? _columns * _itemWidth + (_columns - 1) * Spacing : available.Width;
        return new Size(w, h);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        (_columns, _itemWidth) = PosterGrid.Compute(finalSize.Width, ItemWidth, Spacing);
        double y = 0;
        int row = 0, i = 0;
        foreach (UIElement c in InternalChildren)
        {
            if (c.Visibility == Visibility.Collapsed) { c.Arrange(new Rect(0, 0, 0, 0)); continue; }
            int col = i % _columns;
            if (col == 0 && i > 0) { y += RowHeight(row) + RowSpacing; row++; }
            c.Arrange(new Rect(col * (_itemWidth + Spacing), y, _itemWidth, RowHeight(row)));
            i++;
        }
        return finalSize;
    }

    private double RowHeight(int row) => row < _rowHeights.Count ? _rowHeights[row] : 0;
}
