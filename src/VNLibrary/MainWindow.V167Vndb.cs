using System.Windows;
using VNLibrary.Core;
using VNLibrary.Core.Models;
using VNLibrary.Core.Storage;
using VNLibrary.Core.Vndb;
using VNLibrary.ViewModels;
using VNLibrary.Views;

namespace VNLibrary;

/// <summary>
/// v1.67 Link to VNDB / Change VNDB link for one edition (game menu, Artwork &amp; more, the Desktop context menu). The existing picker
/// (<see cref="VndbWindow"/>): the current match first, other results of a title search below it, search by title, work id (v88) or a
/// VNDB link; an unlinked local edition with an engine-only title searches by its install folder's name. The new link is applied only
/// after the picker closes with Link (or Unlink); Cancel / Back, a failed lookup or a failed save keep the old link. The same library
/// record is updated: only VNDB fields change (<see cref="VndbLink.Apply"/>), so launch settings, status, play time, collections, artwork
/// and screenshots stay. A manual link or Unlink is remembered so automatic Steam linking leaves the edition alone.
/// </summary>
public partial class MainWindow
{
    /// <summary>The menu label: "Link to VNDB" when unlinked, "Change VNDB link" when linked; the note names the current match.</summary>
    private static (string Label, string Note) VndbMenuText(EntryViewModel vm) =>
        string.IsNullOrWhiteSpace(vm.Model.VndbId)
            ? ("Link to VNDB", "Search by title, id or VNDB link")
            : ("Change VNDB link", $"Now {vm.Model.VndbId}{(vm.Model.Vndb?.Title is { Length: > 0 } t ? $" · {t}" : "")}");

    private void LinkVndb(EntryViewModel target, Action? after = null)
    {
        var vm = _vm.Entries.FirstOrDefault(x => x.Id == target.Id);
        if (vm is null) { after?.Invoke(); return; }
        var before = vm.Model.Clone();
        Log.Info($"VNDB link for {vm.Id} ('{vm}'), currently {VndbLink.Describe(vm.Model)}");
        var dlg = new VndbWindow(vm.Model.Clone()) { Owner = this };
        ScaleForTv(dlg);
        bool ok = dlg.ShowDialog() == true;
        try
        {
            if (!ok || (dlg.Result is null && !dlg.UnlinkRequested)) { Log.Info($"VNDB link for '{vm}': cancelled; kept {VndbLink.Describe(vm.Model)}"); return; }
            var updated = vm.Model.Clone();
            try
            {
                if (dlg.UnlinkRequested) UnlinkVndbFields(updated);
                else VndbLink.Apply(updated, before, dlg.Result!, S.Store);
            }
            catch (Exception ex)
            {
                Log.Error("Applying the VNDB link failed", ex);
                _vm.SetStatus($"Couldn't apply the VNDB link: {ex.Message}", error: true);
                return;
            }
            vm.Update(updated);
            if (!SaveLibrary())
            {
                // the old link stays usable: memory back to what is still on disk
                vm.Update(before);
                Log.Warn($"VNDB link for '{vm}': saving failed; kept {VndbLink.Describe(before)}");
                return;
            }
            NoteManualVndb(vm, dlg.UnlinkRequested ? null : updated.VndbId);
            _vm.OnEntryChanged();
            if (ReferenceEquals(vm, _vm.Selected)) { _heroKey = null; UpdateHero(); UpdateHeroText(); vm.EnsureShotsLoaded(); }
            RefreshTvDetailsAfterRelink(vm);
            string what = dlg.UnlinkRequested ? $"Unlinked \"{vm.Title}\" from VNDB." : $"Linked \"{vm.Title}\" to VNDB: {VndbLink.Describe(updated)}{(updated.Vndb?.Title is { Length: > 0 } t ? $" ({t})" : "")}.";
            _vm.SetStatus(what);
            Log.Info($"VNDB link for '{vm}': {VndbLink.Describe(before)} → {VndbLink.Describe(updated)}; play time {updated.PlayTimeSeconds} s, cover {(updated.CoverFile is null ? "none" : "own")}, background {(updated.BackgroundFile is null ? "none" : "own")} kept");
            if (!dlg.UnlinkRequested) _ = ClassifyDemosAsync("VNDB link changed", [vm]); // v1.39 the linked release may be a trial
        }
        finally { after?.Invoke(); }
    }

    /// <summary>The same fields Game settings › Unlink clears (the cached VNDB cover too); nothing of the user's.</summary>
    private void UnlinkVndbFields(LibraryEntry e)
    {
        S.Store.RemoveArt(e.Id, ArtKind.VndbCover);
        e.VndbId = e.VndbReleaseId = null;
        e.Vndb = null;
        e.VndbExtra = null;
    }

    /// <summary>A link chosen or removed by hand: automatic Steam linking (v1.64) never changes this edition again.</summary>
    private void NoteManualVndb(EntryViewModel vm, string? vnId)
    {
        AutoLinkTried()[vm.Id.ToString("N")] = vnId is null ? "manual:unlinked" : $"manual:{vnId}";
        SaveAutoLinkTried();
    }

    /// <summary>TV Details on screen for this edition: text, Series, screenshots and art follow the new link at once.</summary>
    private void RefreshTvDetailsAfterRelink(EntryViewModel vm)
    {
        if (!_tv || !TvDetailsOpen || !ReferenceEquals(TvDetails.DataContext, vm)) return;
        FillTvDetailsText(vm);
        _tvDescFull = TvDetailsDescription.Text = vm.HasDescription ? vm.Description : "No description yet.";
        UpdateTvDetailsSeries(vm);
        PrepareTvShots(vm);
        LoadTvShots(vm, _tvShotSource);
        LoadTvDetailsArt(vm, ++_tvDetailsVersion);
        FitTvAbout();
        Log.Info($"TV Details: '{vm}' refreshed for its new VNDB link ({VndbLink.Describe(vm.Model)})");
    }
}
