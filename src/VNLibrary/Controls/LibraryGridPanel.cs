using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace VNLibrary.Controls;

/// <summary>A pixel-scrolled poster grid that creates containers only around the viewport.</summary>
public sealed class LibraryGridPanel : VirtualizingPanel
{
    internal const double ColumnWidth = 272;
    internal const double RowHeight = 570;
    private ScrollViewer? _scroll;
    internal int Columns { get; private set; } = 1;

    protected override Size MeasureOverride(Size available)
    {
        if (_scroll is null)
        {
            for (DependencyObject? p = this; p is not null; p = VisualTreeHelper.GetParent(p))
            {
                if (p is not ScrollViewer scroll) continue;
                _scroll = scroll;
                scroll.ScrollChanged += OnScrollChanged;
                Unloaded += DetachScroll;
                break;
            }
        }

        Columns = Math.Max(1, (int)(available.Width / ColumnWidth));
        int count = ItemsControl.GetItemsOwner(this)?.Items.Count ?? 0;
        int rows = (count + Columns - 1) / Columns;
        double offset = _scroll?.VerticalOffset ?? 0;
        double height = _scroll?.ViewportHeight ?? 0;
        int first = Math.Clamp((int)(offset / RowHeight) - 1, 0, Math.Max(0, rows - 1)) * Columns;
        int end = Math.Min(count, Math.Max(first / Columns + 2, (int)Math.Ceiling((offset + height) / RowHeight) + 1) * Columns);

        var children = InternalChildren;
        var generator = ItemContainerGenerator;
        if (generator is null || count == 0) return new Size(available.Width, rows * RowHeight);
        for (int child = children.Count - 1; child >= 0; child--)
        {
            var position = new GeneratorPosition(child, 0);
            int index = generator.IndexFromGeneratorPosition(position);
            if (index >= first && index < end) continue;
            if (children[child].IsKeyboardFocusWithin)
            {
                children[child].Measure(new Size(ColumnWidth, RowHeight));
                continue;
            }
            generator.Remove(position, 1);
            RemoveInternalChildRange(child, 1);
        }

        var start = generator.GeneratorPositionFromIndex(first);
        int slot = start.Offset == 0 ? start.Index : start.Index + 1;
        using (generator.StartAt(start, GeneratorDirection.Forward, allowStartAtRealizedItem: true))
        {
            for (int index = first; index < end; index++, slot++)
            {
                if (generator.GenerateNext(out bool created) is not UIElement child) break;
                if (created)
                {
                    InsertInternalChild(slot, child);
                    generator.PrepareItemContainer(child);
                }
                child.Measure(new Size(ColumnWidth, RowHeight));
            }
        }
        return new Size(available.Width, rows * RowHeight);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        for (int child = 0; child < InternalChildren.Count; child++)
        {
            int index = ItemContainerGenerator.IndexFromGeneratorPosition(new GeneratorPosition(child, 0));
            if (index >= 0)
                InternalChildren[child].Arrange(new Rect(index % Columns * ColumnWidth, index / Columns * RowHeight, ColumnWidth, RowHeight));
        }
        return finalSize;
    }

    protected override void OnItemsChanged(object sender, ItemsChangedEventArgs args)
    {
        if (args.Action is System.Collections.Specialized.NotifyCollectionChangedAction.Remove
            or System.Collections.Specialized.NotifyCollectionChangedAction.Replace
            or System.Collections.Specialized.NotifyCollectionChangedAction.Move)
            RemoveInternalChildRange(args.Position.Index, args.ItemUICount);
        InvalidateMeasure();
    }

    private void DetachScroll(object sender, RoutedEventArgs e)
    {
        if (_scroll is not null) _scroll.ScrollChanged -= OnScrollChanged;
        _scroll = null;
        Unloaded -= DetachScroll;
    }

    private void OnScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (e.VerticalChange != 0 || e.ViewportHeightChange != 0) InvalidateMeasure();
    }
}

