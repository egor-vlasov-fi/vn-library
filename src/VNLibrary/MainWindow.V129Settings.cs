using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Input;
using VNLibrary.Core.Models;
using VNLibrary.Services;
using VNLibrary.ViewModels;
using VNLibrary.Views;

namespace VNLibrary;

/// <summary>
/// v1.29 general Settings inside TV Mode: the same form as the desktop window, hosted as a page (couch-sized), so it matches the
/// rest of TV Mode and never opens a separate window. B goes back one level (a control → its section in the sidebar → closes);
/// closing returns to the exact tab and control that opened it. The page scrolls with a short glide when focus moves and
/// continuously with the right stick. Desktop Mode keeps the Settings window.
/// </summary>
public partial class MainWindow
{
    private SettingsWindow? _tvSettings;
    private (FrameworkElement? Focus, TvTab Tab, LibraryPage Page)? _tvSettingsFrom;
    private bool TvSettingsOpen => TvSettingsPage.Visibility == Visibility.Visible;

    private void OpenTvSettings(FrameworkElement? focus, string how)
    {
        if (TvSettingsOpen) return;
        var game = TvGameOf(focus) ?? _vm.Selected;
        Log.Info($"Settings opened as a TV page ({how}) on {CurrentTvTab}; focus {PadNavigator.DescribeFocus(this)}; game {(game is null ? "none" : $"'{game}'")}");
        SettingsWindow.PadModeActive = () => _pad.PadMode;
        SettingsWindow.GlideMs = () => Motion.Duration(TvMotion, 170);
        SettingsWindow? dlg = null;
        dlg = new SettingsWindow(1.3, game?.Title, game is null ? null : _ =>
        {
            // The focused game's controller profile: the TV controller page over Settings; back on the same button afterwards.
            OpenTvController(game, () => Dispatcher.BeginInvoke(() => { if (dlg is not null && TvSettingsOpen) { PadNavigator.SetFocus(dlg.ProfileButton); QueueTvHints(); } }, DispatcherPriority.Loaded));
            return false;
        });
        var root = dlg.Detach();
        _tvSettings = dlg;
        _tvSettingsFrom = (focus, CurrentTvTab, _tvPage);
        dlg.Finished += CloseTvSettings;
        TvSettingsHost.Child = root;
        TvSettingsPage.Visibility = Visibility.Visible;
        Cue(UiCue.Confirm, "Settings opened");
        if (Animate) PanelEntrance(TvSettingsCard, 180, 16);
        Dispatcher.BeginInvoke(() => { QueueTvHints(); Log.Info($"TV Settings page: focus {PadNavigator.DescribeFocus(this)}"); }, DispatcherPriority.Loaded);
    }

    private void CloseTvSettings()
    {
        if (_tvSettings is not { } dlg) return;
        var from = _tvSettingsFrom;
        _tvSettings = null; _tvSettingsFrom = null;
        dlg.StopScrollGlide();
        TvSettingsHost.Child = null;
        TvSettingsPage.Visibility = Visibility.Collapsed;
        try { dlg.Close(); } catch (InvalidOperationException) { }
        Cue(UiCue.Back, "Settings closed");
        ApplySettingsAfterClose();
        if (dlg.ImportRequested is { } importFile) { Dispatcher.BeginInvoke(() => OpenImportPreview(importFile, from?.Focus), DispatcherPriority.Loaded); return; }
        Dispatcher.BeginInvoke(() =>
        {
            if (!_tv) return;
            if (from is { } f && CurrentTvTab != f.Tab) GoTvTab(f.Tab, "back from Settings");
            if (from?.Focus is { IsVisible: true } fe && IsAncestorOf(fe)) { PadNavigator.SetFocus(fe); OnTvFocus(fe); }
            else EnsureTvFocus();
            QueueTvHints();
            Log.Info($"TV Settings closed; {CurrentTvTab}, focus back on {PadNavigator.DescribeFocus(this)}");
        }, DispatcherPriority.Loaded);
    }

    /// <summary>B: a control → its section in the sidebar; the sidebar (or Done) → close. The rest goes to the form's own rules.</summary>
    private void HandleTvSettingsPad(NavCommand cmd)
    {
        if (_tvSettings is not { } dlg) return;
        var f = PadNavigator.FocusOf(this) as FrameworkElement;
        switch (cmd)
        {
            case NavCommand.Back:
                if (f is not null && dlg.Owns(f) && !dlg.InSidebar(f) && !dlg.IsDone(f)) dlg.HandlePad(cmd);
                else dlg.Finish();
                break;
            case NavCommand.Accept:
                if (f is not null && dlg.Owns(f)) PadNavigator.Activate(f);
                else PadNavigator.SetFocus(dlg.ProfileButton.IsVisible ? dlg.ProfileButton : f ?? (FrameworkElement)TvSettingsHost);
                break;
            case NavCommand.Up or NavCommand.Down or NavCommand.Left or NavCommand.Right:
                dlg.HandlePad(cmd);
                break;
            case NavCommand.PrevTab or NavCommand.NextTab or NavCommand.Details or NavCommand.Menu:
                break; // Settings first: nothing behind it reacts
        }
        QueueTvHints();
    }

    /// <summary>Keys on the Settings page: Esc / Backspace go back one level like B; arrows move like the D-pad (sliders change).</summary>
    private bool TvSettingsKey(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (Keyboard.FocusedElement is TextBox) return key == Key.Escape && Do(NavCommand.Back);
        return key switch
        {
            Key.Escape or Key.Back => Do(NavCommand.Back),
            Key.Up => Do(NavCommand.Up), Key.Down => Do(NavCommand.Down), Key.Left => Do(NavCommand.Left), Key.Right => Do(NavCommand.Right),
            Key.Enter or Key.Space => Do(NavCommand.Accept),
            Key.PageUp or Key.PageDown => PageKeyScroll(key),
            _ => false,
        };
        bool Do(NavCommand c) { HandleTvSettingsPad(c); return true; }
    }
}
