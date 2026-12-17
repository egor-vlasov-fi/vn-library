using System.IO;
using System.Windows;
using VNLibrary.Core;
using VNLibrary.Core.Games;
using VNLibrary.Core.Models;
using VNLibrary.Core.Steam;
using VNLibrary.ViewModels;
using VNLibrary.Views;

namespace VNLibrary;

/// <summary>
/// v1.64 records across the two shelves: Add from Steam can add to the shelf that isn't shown, and a game added to the wrong one moves
/// from its game menu (Move to Game Shelf / Move to VN Library). Both shelves are in memory (the shown one in <c>_vm.Entries</c>, the other
/// in <c>_shelfVn</c> / <c>_shelfGames</c>) and each has its own file, so a move is: the same record (same id: its artwork, framing,
/// screenshots, notes and play history are keyed by it and stay put) taken out of one list and put into the other, then both files saved.
/// Only launcher data changes; game files, saves and Steam are never touched. A destination that already has the same Steam AppID refuses
/// the move (both records stay as they are) and says which card has it.
/// </summary>
public partial class MainWindow
{
    private List<EntryViewModel> HiddenShelfList(Shelf s) => s == Shelf.Games ? _shelfGames : _shelfVn;

    /// <summary>The saved cards of a shelf (the shown one's list or the hidden one's); Game Shelf's Steam view cards aren't records.</summary>
    private IEnumerable<EntryViewModel> ShelfCards(Shelf s) => (s == _shelf ? _vm.Entries.ToList() : HiddenShelfList(s)).Where(v => !_steamView.ContainsKey(v.Id));

    /// <summary>The card on <paramref name="s"/> that has Steam AppID <paramref name="app"/> (its own AppID, or for Game Shelf one of the
    /// card's linked steam: ids), other than <paramref name="except"/>.</summary>
    private EntryViewModel? ShelfCardWithApp(Shelf s, int app, Guid? except = null)
    {
        var cards = ShelfCards(s).Where(v => v.Id != except).ToList();
        if (cards.FirstOrDefault(v => v.Model.SteamAppId == app) is { } direct) return direct;
        if (s != Shelf.Games) return null;
        string key = $"steam:{app}";
        foreach (var m in _gdoc.Meta)
            if (m.EntryId != except && m.AllIds().Contains(key, StringComparer.Ordinal) && cards.FirstOrDefault(v => v.Id == m.EntryId) is { } linked) return linked;
        return null;
    }

    /// <summary>Every Steam AppID a shelf already has (never added twice).</summary>
    private HashSet<int> ShelfSteamIds(Shelf s)
    {
        var cards = ShelfCards(s).ToList();
        var set = cards.Select(v => v.Model.SteamAppId).OfType<int>().Where(a => a > 0).ToHashSet();
        if (s == Shelf.Games)
        {
            var ids = cards.Select(v => v.Id).ToHashSet();
            foreach (var m in _gdoc.Meta.Where(m => ids.Contains(m.EntryId)))
                foreach (var id in m.AllIds())
                    if (id.StartsWith("steam:", StringComparison.Ordinal) && int.TryParse(id.AsSpan(6), out int a)) set.Add(a);
        }
        return set;
    }

    /// <summary>Both files (library.json and games.json): after a record crossed shelves.</summary>
    private bool SaveBothShelves(string why)
    {
        try { S.Store.Save(VnModels); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Saving library failed", ex);
            _vm.SetStatus($"Couldn't save the library: {ex.Message}", error: true);
            return false;
        }
        return !_gameShelfLoaded || SaveGameShelf(why);
    }

    /// <summary>Why <paramref name="vm"/> can't move to <paramref name="to"/> now (null: it can).</summary>
    private string? MoveBlocked(EntryViewModel vm, Shelf to)
    {
        if (to == _shelf) return $"It's already on {ShelfNames.Name(to)}.";
        if (_steamView.ContainsKey(vm.Id)) return "This Steam game isn't saved to Game Shelf yet. Add it first, then move it.";
        if (S.ActiveSession?.Entry.Id == vm.Id) return "It's running. Close the game first.";
        if (!_vm.Entries.Contains(vm)) return "It isn't on this shelf any more.";
        if (vm.Model.SteamAppId is int app && app > 0 && ShelfCardWithApp(to, app) is { } clash)
            return $"{ShelfNames.Name(to)} already has “{clash.Title}” with the same Steam AppID ({app}). Nothing was moved: both stay where they are.";
        return null;
    }

    /// <summary>Moves a card of the shown shelf to the other shelf (game menu). True when it moved.</summary>
    private bool MoveEntryToShelf(EntryViewModel vm, Shelf to, string how)
    {
        var from = _shelf;
        if (MoveBlocked(vm, to) is { } why)
        {
            Log.Info($"Move to {ShelfNames.Name(to)}: '{vm.Title}' ({vm.Id}, AppID {vm.Model.SteamAppId?.ToString() ?? "none"}) not moved ({how}): {why}");
            ShowTvToast($"“{vm.Title}” wasn't moved", ok: false, sub: why);
            _vm.SetStatus(why, error: true);
            return false;
        }
        var visible = _vm.View.Cast<EntryViewModel>().ToList();
        int idx = visible.IndexOf(vm);
        // this shelf's own lists let go of it (Play Next, collections, Want to play's link); its data stays on disk under the same id
        _queue.Remove(vm.Id);
        foreach (var c in _vm.Collections.Of(vm.Id).ToList()) _vm.Collections.Remove(c.Id, vm.Id);
        _vm.Entries.Remove(vm);
        var dest = HiddenShelfList(to);
        dest.Add(vm);
        if (to == Shelf.Games && vm.Model.SteamAppId is int app && app > 0)
        {
            var meta = MetaOf(vm.Id);
            if (!meta.AlsoIds.Contains($"steam:{app}")) meta.AlsoIds.Add($"steam:{app}");
            if (string.IsNullOrEmpty(meta.CatalogId)) meta.CatalogId = GameIds.Of(GameIds.Steam, app.ToString()); // its store page, as a Steam add on Game Shelf
        }
        if (ReferenceEquals(_vm.Selected, vm) || _vm.Selected is null)
        {
            var rest = _vm.View.Cast<EntryViewModel>().ToList();
            _vm.Selected = rest.Count == 0 ? null : rest[Math.Clamp(idx, 0, rest.Count - 1)];
        }
        bool saved = SaveBothShelves($"moved from {ShelfNames.Name(from)}");
        Log.Info($"Move to {ShelfNames.Name(to)} ({how}): '{vm.Title}' ({vm.Id}) AppID {vm.Model.SteamAppId?.ToString() ?? "none"}, play {vm.Model.PlayTimeSeconds ?? 0} s, cover {(vm.Model.CoverFile is null ? "none" : "kept")}; "
            + $"{ShelfNames.Name(from)} now {_vm.Entries.Count}, {ShelfNames.Name(to)} now {dest.Count}; saved {saved}");
        if (!saved) return false;
        RefreshTvLists($"moved to {ShelfNames.Name(to)}");
        if ((from == Shelf.Games || to == Shelf.Games) && SteamMode != SteamShelfMode.Off) _ = ApplySteamViewAsync("card moved between shelves");
        ShowTvToast($"Moved to {ShelfNames.Name(to)}", ok: true, sub: vm.Title);
        if (to == Shelf.Vn) _ = AutoLinkVndbAsync(vm, "moved to VN Library");
        _vm.SetStatus($"Moved “{vm.Title}” to {ShelfNames.Name(to)}. Its artwork, play time and settings went with it.");
        Cue(UiCue.Confirm, "moved between shelves");
        return true;
    }

    /// <summary>Add from Steam into the shelf that isn't shown: the same records as an add on that shelf (installed editions from the scan,
    /// owned ones with AppID and name), put straight into its list and saved. Nothing is downloaded or installed.</summary>
    private List<EntryViewModel> ImportSteamAppsToHidden(Shelf to, List<int> chosen, Dictionary<int, SteamApp> byApp, string? root, Func<int, string?> nameOf, string how)
    {
        var dest = HiddenShelfList(to);
        var existing = ShelfSteamIds(to);
        var ids = chosen.Where(id => !existing.Contains(id)).Distinct().ToList();
        var entries = SteamImportWindow.BuildEntries(ids.Where(byApp.ContainsKey).Select(id => byApp[id]).ToList(), root, existing);
        foreach (var id in ids.Where(id => !byApp.ContainsKey(id)))
            entries.Add(SteamImportRules.OwnedEntry(id, nameOf(id) ?? $"Steam app {id}"));
        var imports = SteamImportRules.WithoutDuplicates(ShelfCards(to).Select(v => v.Model), entries, out var skipped);
        var added = new List<EntryViewModel>();
        foreach (var entry in imports)
        {
            entry.ImportedTitle ??= entry.Title;
            SteamImportRules.ApplyNewTitleControllerDefaults(entry, gameShelf: to == Shelf.Games);
            var vm = new EntryViewModel(entry);
            dest.Add(vm);
            added.Add(vm);
            if (to == Shelf.Games && entry.SteamAppId is int a)
            {
                var meta = MetaOf(vm.Id);
                if (!meta.AlsoIds.Contains($"steam:{a}")) meta.AlsoIds.Add($"steam:{a}");
                meta.CatalogId ??= GameIds.Of(GameIds.Steam, a.ToString());
            }
        }
        if (added.Count > 0 && !SaveBothShelves($"Steam import into {ShelfNames.Name(to)}")) throw new IOException("the library couldn't be saved");
        Log.Info($"Steam import ({how}) into {ShelfNames.Name(to)} (not shown): {added.Count} added [{string.Join(", ", added.Select(a => a.Model.SteamAppId))}], {skipped.Count} skipped");
        foreach (var vm in added.Where(r => r.Model.CoverFile is null && r.Model.SteamAppId is int)) _ = SavedSteamCoverAsync(vm);
        if (to == Shelf.Games && SteamMode != SteamShelfMode.Off && added.Count > 0) _ = ApplySteamViewAsync("Steam import into Game Shelf");
        if (to == Shelf.Vn) foreach (var vm in added) _ = AutoLinkVndbAsync(vm, "Steam import (VN Library not shown)");
        return added;
    }
}
