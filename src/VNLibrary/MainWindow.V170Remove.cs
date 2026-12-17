using System.Windows;
using System.Windows.Threading;
using VNLibrary.Core.Models;
using VNLibrary.Core;
using VNLibrary.Services;
using VNLibrary.ViewModels;

namespace VNLibrary;

/// <summary>
/// v1.70 Remove from Library in TV Mode: Game menu › Game settings › <b>Remove from Library</b> (VN Library; Game Shelf keeps its own
/// Remove from Game Shelf). A confirmation sheet names the title; Keep it (or B) cancels. Only VN Library's entry goes, the same way the
/// Desktop editor's Remove does (its copied artwork and per-entry data, its Play Next place, a running session's link): installed game
/// files, Steam ownership and saves are never touched, and nothing is uninstalled. Other entries are separate records, so removing a
/// Steam demo leaves the full game (or another edition of the same VN) alone. Steam import only runs when asked, so a removed title
/// stays removed through refresh and restart, and an explicit Import from Steam can add it again (it is no longer "already in library").
/// Afterwards focus goes to the poster that takes its place (next, else previous), or the empty Library's Add.
/// </summary>
public partial class MainWindow
{
    private void ConfirmRemoveFromLibrary(EntryViewModel vm, FrameworkElement anchor, string how)
    {
        if (GamesActive) { ConfirmRemoveFromGameShelf(vm, anchor, how); return; }
        string where = vm.Model.Source == EntrySource.Steam && vm.Model.SteamAppId is { } app
            ? $"Steam keeps the game (app {app}); nothing is uninstalled and saves stay."
            : string.IsNullOrWhiteSpace(vm.Model.ExePath) ? "No game files are touched." : "The game's folder and saves stay.";
        var rows = new List<SheetRow>
        {
            new(null, false, "Keep it", false, "Keep it (cancel)", () => { if (anchor is { IsVisible: true }) PadNavigator.SetFocus(anchor); QueueTvHints(); }) { Glyph = MenuGlyphs.Back, Key = "cancel" },
            new(null, false, "Remove from Library", false, $"Remove {vm.Title} from Library", () => RemoveFromVnLibrary(vm, how)) { Glyph = MenuGlyphs.Remove, Key = "remove", Primary = true },
        };
        Log.Info($"Remove from Library: confirmation for '{vm.Title}' {vm.Id} ({how})");
        OpenTvSheet($"Remove “{vm.Title}” from Library?", $"Only VN Library's entry goes (play time, notes and artwork kept for it). {where}", rows, anchor, "library remove", focusKey: "cancel",
            onCancel: () => { Log.Info($"Remove from Library: kept '{vm.Title}' (cancelled)"); if (anchor is { IsVisible: true }) PadNavigator.SetFocus(anchor); else EnsureTvFocus(); QueueTvHints(); },
            width: Math.Clamp(TvLayoutWidth() - 240, 640, 900));
    }

    private void RemoveFromVnLibrary(EntryViewModel vm, string how)
    {
        if (!_vm.Entries.Contains(vm)) return;
        var order = _vm.View.Cast<EntryViewModel>().ToList();
        int at = order.IndexOf(vm);
        var next = at < 0 ? null : order.Skip(at + 1).FirstOrDefault() ?? order.Take(at).LastOrDefault();
        if (GameMenuOpen) CloseGameMenu("removed");
        if (TvDetailsOpen) CloseTvDetails("removed from Library", refocus: false, animate: false);
        if (S.ActiveSession?.Entry.Id == vm.Id) S.SetSession(null);
        _playClock.Abandon(vm.Id);
        _vm.Entries.Remove(vm);
        _queue.Remove(vm.Id);
        S.Store.DeleteEntryData(vm.Id);
        if (ReferenceEquals(_vm.Selected, vm) || _vm.Selected is null) _vm.Selected = next;
        bool saved = SaveLibrary();
        Log.Info($"Remove from Library: '{vm.Title}' {vm.Id} ({vm.Model.Source}{(vm.Model.SteamAppId is { } a ? $" app {a}" : "")}) removed ({how}); saved {saved}; game files, Steam and saves untouched; {_vm.Entries.Count} entries left");
        if (saved) _vm.SetStatus($"Removed \"{vm.Title}\" from the library. Game files were not touched.");
        Cue(UiCue.Confirm, "removed from library");
        RefreshTvLists("removed from Library");
        UpdateTvEmptyStates();
        Dispatcher.BeginInvoke(() =>
        {
            if (next is not null && _vm.Entries.Contains(next)) { _vm.Selected = next; if (!FocusWall(next, "removed")) FocusTvGame(next, "cover"); }
            else if (TvAddButton.IsVisible) PadNavigator.SetFocus(TvAddButton);
            else EnsureTvFocus();
            Log.Info($"Remove from Library: focus {PadNavigator.DescribeFocus(this)}");
            QueueTvHints();
        }, DispatcherPriority.Loaded);
    }
}
