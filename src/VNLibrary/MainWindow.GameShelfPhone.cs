using System.Net.Http;
using VNLibrary.Core;
using VNLibrary.Core.Games;
using VNLibrary.Services;

namespace VNLibrary;

/// <summary>
/// v1.45 Game Shelf and the phone: the Mini App's Want to play adds and removals arrive here (own endpoints, never the VN queue),
/// are saved to games.json and only then acknowledged; afterwards the phone gets a read-only Want to play list (titles, years,
/// covers, installed or not: no paths or settings). Runs after every phone sync and from the 45-second check; an inbox older than
/// 1.45 answers 404 and Game Shelf simply has no phone side.
/// </summary>
public partial class MainWindow
{
    private bool _gamePhoneBusy, _gameWantDirty, _gamePhoneUnsupportedLogged;
    private string? _gameSharedSig;

    private void InitGamePhone()
    {
        GameWantChanged += () => _gameWantDirty = true;
    }

    /// <summary>The 45-second check: one small request; a sync only when the phone changed something or this PC's list did.</summary>
    private async Task CheckGamePhoneAsync()
    {
        if (_gamePhoneBusy || PhoneInbox.Connection is not { } c) return;
        int? waiting;
        try { using var api = new GameInboxApi(c); waiting = await api.WaitingAsync(CancellationToken.None); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException) { return; }
        if (waiting is > 0 || (waiting is not null && _gameWantDirty)) await SyncGamePhoneAsync(waiting is > 0 ? "phone changes waiting" : "Want to play changed here", force: false);
    }

    /// <summary>A game saved on the phone may arrive with only its title: year, note and cover come from the catalog (cached), and the
    /// phone gets the fuller list at the next check.</summary>
    private async Task FillPhoneWantAsync(string id)
    {
        var info = await GameInfoAsync(id);
        if (info is null || GameWant(id) is not { } w) return;
        bool changed = false;
        if (w.Year is null && info.Year is int y) { w.Year = y; changed = true; }
        if (string.IsNullOrWhiteSpace(w.Note) && info.Kind is { Length: > 0 } k) { w.Note = k; changed = true; }
        if (w.CoverUrl is null && info.CoverUrl is { } cu) { w.CoverUrl = cu; changed = true; }
        if (w.CoverFile is null && info.CoverFile is { } cf) { w.CoverFile = cf; changed = true; }
        if (!changed) return;
        SaveGameShelf($"phone item {id} filled from the catalog");
        _gameWantDirty = true;
        if (GsPageShown && _gsTab == TvTab.Want && !GsDetailsOpen) RebuildGsKeepFocus();
    }

    private async Task SyncGamePhoneAsync(string how, bool force)
    {
        if (_gamePhoneBusy || !_gameShelfLoaded || PhoneInbox.Connection is not { } c) return;
        _gamePhoneBusy = true;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            using var api = new GameInboxApi(c);
            var ops = await api.OpsAsync(CancellationToken.None);
            if (ops is null)
            {
                if (!_gamePhoneUnsupportedLogged) Log.Info("Game Shelf phone: this inbox doesn't know Game Shelf yet (older service); skipped");
                _gamePhoneUnsupportedLogged = true;
                return;
            }
            int applied = 0;
            var added = new List<string>();
            foreach (var op in ops)
            {
                var (result, note) = GameInboxRules.Apply(op, _gdoc.Want, DateTime.UtcNow);
                if (result == "applied" && op.Action == "add" && GameWant(op.GameId) is { } w)
                {
                    w.EntryId = GameEntryFor(w.Id)?.Id; // already in the library (matched): linked, never added twice
                    w.CoverFile ??= CachedCoverFile(w.Id);
                    added.Add(w.Id);
                }
                if (result == "applied") { SaveGameShelf($"phone {op.Action} #{op.Id}"); applied++; }
                await api.AckAsync(op.Id, result, note, CancellationToken.None); // after the save: a lost ack only repeats as "present" / "absent"
                Log.Info($"Game Shelf phone: #{op.Id} {op.Action} {op.GameId} '{op.Title}' → {result}{(note is null ? "" : $" ({note})")}");
            }
            if (applied > 0)
            {
                _gameWantDirty = true;
                UpdateWishlistButtons();
                if (GsPageShown && _gsTab == TvTab.Want && !GsDetailsOpen) RebuildGsKeepFocus();
                _vm.SetStatus(applied == 1 ? "Want to play: 1 change from your phone." : $"Want to play: {applied} changes from your phone.");
                foreach (var id in added.Where(i => !GameIds.IsManual(i))) _ = FillPhoneWantAsync(id); // details and pictures cached for offline Details
            }
            var snap = GameInboxRules.Snapshot(_gdoc.Want, w => GameShelfRules.EntryFor(w, GameModels, _gdoc.Meta) is not null, DateTime.UtcNow);
            var sig = snap["items"]!.ToJsonString();
            if (force || _gameWantDirty || sig != _gameSharedSig)
            {
                if (await api.PutWantAsync(snap, CancellationToken.None)) { _gameSharedSig = sig; _gameWantDirty = false; Log.Info($"Game Shelf phone: Want to play shared ({_gdoc.Want.Count} game(s))"); }
            }
            Log.Info($"Game Shelf phone: sync ({how}) {ops.Count} change(s), {applied} applied, {sw.ElapsedMilliseconds} ms");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or InvalidOperationException)
        {
            Log.Warn($"Game Shelf phone: sync failed ({ex.GetType().Name}: {ex.Message}); the next check tries again");
        }
        finally { _gamePhoneBusy = false; }
    }
}
