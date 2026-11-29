using System.Windows;
using System.Windows.Controls;
using VNLibrary.ViewModels;

namespace VNLibrary.Controls;

/// <summary>Library grid: a poster card for an edition, a plain tile for the trailing Add item.</summary>
public sealed class LibraryItemStyleSelector : StyleSelector
{
    public Style? EntryStyle { get; set; }
    public Style? AddTileStyle { get; set; }

    public override Style? SelectStyle(object item, DependencyObject container) =>
        item is AddTileItem ? AddTileStyle : EntryStyle;
}
