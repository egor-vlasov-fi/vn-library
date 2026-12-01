using System.Windows;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Models;
using VNLibrary.Services;
using VNLibrary.ViewModels;

namespace VNLibrary;

/// <summary>
/// v1.22 TV usability pass: Want to read as a third top-level tab (TV header and Desktop top bar; LB / RB step through
/// Library ↔ Continue ↔ Want to read), plus the shared glue for the TV game menu sheet and collections (see MainWindow.TvMenu.cs).
/// </summary>
public partial class MainWindow
{
    /// <summary>The order of the top-level tabs. Want to read is a screen over the launcher, not a page.</summary>
    private static readonly string[] TabOrder = ["Library", "Continue", "Want to read"];

    /// <summary>LB / RB: one tab left or right; RB on Continue opens Want to read, LB on Library stays.</summary>
    private void StepTab(int dir, string how)
    {
        var page = _tv ? _tvPage : _vm.Page;
        int at = page == LibraryPage.Library ? 0 : 1;
        int to = Math.Clamp(at + dir, 0, TabOrder.Length - 1);
        if (to == at) { Log.Info($"Tabs: {how} on {TabOrder[at]} (already the {(dir < 0 ? "first" : "last")} tab)"); if (!_tv) SwitchPageByPad(page); return; }
        if (to == 2) { OpenWishlistTab(how); return; }
        var target = to == 0 ? LibraryPage.Library : LibraryPage.Continue;
        if (_tv) TvSwitch(target, how);
        else SwitchPageByPad(target);
    }

    private void OpenWishlistTab(string how)
    {
        var origin = PadNavigator.FocusOf(this) as FrameworkElement;
        OpenWishlist(origin, $"tab, {how}", tab: true);
    }

    private void NavWishlist_Click(object sender, RoutedEventArgs e) => OpenWishlist(sender as FrameworkElement, "top bar", tab: true);

    /// <summary>While Want to read is open, the TV header and the Desktop top bar mark it as the current tab.</summary>
    private void SetWishlistTabActive(bool on)
    {
        NavWishlist.Tag = on ? "active" : null;
        if (on)
        {
            TvTabWishlist.Tag = "active";
            TvTabLibrary.Tag = TvTabContinue.Tag = "";
        }
        else
        {
            TvTabWishlist.Tag = "";
            if (_tv) UpdateTvEmptyStates();
        }
    }

    /// <summary>LB in Want to read: the Continue tab, with focus on its first game.</summary>
    private void ShowContinueAfterWishlist()
    {
        if (_tv) Dispatcher.BeginInvoke(() => TvSwitch(LibraryPage.Continue, "LB from Want to read"), DispatcherPriority.Loaded);
        else SwitchPageByPad(LibraryPage.Continue);
    }
}
