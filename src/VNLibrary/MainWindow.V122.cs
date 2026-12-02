using System.Windows;
using VNLibrary.Core;
using VNLibrary.Core.Models;
using VNLibrary.Services;
using VNLibrary.ViewModels;

namespace VNLibrary;

/// <summary>
/// v1.22 TV usability pass: Want to read as a third top-level tab (TV header and Desktop top bar; LB / RB step through
/// Library ↔ Continue ↔ Want to read), plus the shared glue for the TV game menu sheet and collections (see MainWindow.TvMenu.cs).
/// v1.23: Want to read is a real page of this window in both modes (MainWindow.WantPage.cs).
/// </summary>
public partial class MainWindow
{
    /// <summary>The order of the top-level tabs.</summary>
    private static readonly LibraryPage[] TabOrder = [LibraryPage.Library, LibraryPage.Continue, LibraryPage.WantToRead];

    /// <summary>LB / RB: one tab left or right; the ends stay where they are.</summary>
    private void StepTab(int dir, string how)
    {
        if (_tv) { StepTvTab(dir, how); return; } // v1.27 five TV tabs
        var page = _tv ? _tvPage : _vm.Page;
        int at = Math.Max(0, Array.IndexOf(TabOrder, page));
        int to = Math.Clamp(at + dir, 0, TabOrder.Length - 1);
        if (to == at) { Log.Info($"Tabs: {how} on {page} (already the {(dir < 0 ? "first" : "last")} tab)"); if (!_tv) SwitchPageByPad(page); return; }
        var target = TabOrder[to];
        if (_tv) TvSwitch(target, how);
        else SwitchPageByPad(target);
    }

    private void OpenWishlistTab(string how) => OpenWishlist(PadNavigator.FocusOf(this) as FrameworkElement, $"tab, {how}", tab: true);

    private void NavWishlist_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Page != LibraryPage.WantToRead) Log.Info("Navigate to WantToRead (top bar)");
        _vm.Page = LibraryPage.WantToRead;
    }
}
