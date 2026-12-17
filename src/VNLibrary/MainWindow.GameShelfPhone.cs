using System.Net.Http;
using VNLibrary.Core.Models;
using VNLibrary.Core.Inbox;
using System.Windows.Threading;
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
    private string? _gamePhoneError;
    private bool _gsSyncRunning;
    private DispatcherTimer? _gsSyncLabelReset;

    private void TvPhoneSync_Click(object sender, System.Windows.RoutedEventArgs e) => _ = GameShelfSyncNowAsync("header › Sync from phone");

    /// <summary>
    /// v1.46 Sync from phone on Game Shelf (header button, Want to play's bar, F5): the same sync as VN Library's Sync now (VN adds
    /// and removals, then Game Shelf's), started at once, on the page you're on. A second press while one runs only says so.
    /// The button shows "Syncing…", then "Up to date", what arrived, or why it failed, for a few seconds.
    /// </summary>
    private async Task GameShelfSyncNowAsync(string how)
    {
        if (!PhoneInbox.Connected) { ShowGsSyncResult("Not connected", "Add from phone isn't set up: TV Settings › Add from phone.", error: true); return; }
        if (_gsSyncRunning || PhoneInbox.Syncing || _gamePhoneBusy || _phoneChecking)
        {
            _vm.SetStatus("Already syncing with your phone…");
            Log.Info($"Game Shelf: Sync from phone ({how}) while a sync runs: not started twice");
            if (_gsSyncRunning) return;
            // a scheduled check is mid-flight: wait for it, then run (the press is never lost)
            for (int i = 0; i < 100 && (PhoneInbox.Syncing || _gamePhoneBusy || _phoneChecking); i++) await Task.Delay(100);
            if (_gsSyncRunning || PhoneInbox.Syncing || _gamePhoneBusy) return;
        }
        _gsSyncRunning = true;
        _gsSyncLabelReset?.Stop();
        SetGsSyncLabel("Syncing…");
        _vm.SetStatus("Syncing with your phone…");
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Log.Info($"Game Shelf: Sync from phone ({how})");
        try
        {
            var vn = await PhoneInbox.SyncAsync($"Game Shelf › {how}");
            if (vn?.Error is { } err) { ShowGsSyncResult("Couldn't sync", $"Couldn't sync with your phone: {PlainSyncError(err)}", error: true); _phoneFailures++; return; }
            int vnNew = vn is null ? 0 : vn.Imported;
            var games = await SyncGamePhoneAsync(how, force: true);
            if (games is null && _gamePhoneError is { } gerr) { ShowGsSyncResult("Couldn't sync", $"Couldn't sync Game Shelf with your phone: {PlainSyncError(gerr)}", error: true); return; }
            _phoneFailures = 0; _phoneRetryAfter = null;
            int n = games ?? 0;
            string label = n == 0 ? "Up to date" : n == 1 ? "1 change" : $"{n} changes";
            string text = n == 0 ? "Up to date: nothing new from your phone." : n == 1 ? "Want to play: 1 change from your phone." : $"Want to play: {n} changes from your phone.";
            if (!GamesActive) // v1.69 the same header action on VN Library: say what reached Want to read first
            {
                label = vnNew == 0 && n == 0 ? "Up to date" : vnNew == 1 ? "1 added" : vnNew > 1 ? $"{vnNew} added" : label;
                text = vnNew == 0 ? (n == 0 ? "Up to date: nothing new from your phone." : $"Want to read is up to date. Game Shelf: {n} change(s) from your phone.")
                     : $"Want to read: {vnNew} added from your phone." + (n > 0 ? $" Game Shelf: {n} change(s)." : "");
            }
            else if (vnNew > 0) text += $" VN Library: {vnNew} added to Want to read.";
            ShowGsSyncResult(label, text, error: false);
            if (vn is not null) ReportPhoneSyncCue(vn);
            Log.Info($"Game Shelf: Sync from phone done in {sw.ElapsedMilliseconds} ms ({n} game change(s), {vnNew} VN)");
        }
        finally
        {
            _gsSyncRunning = false;
            SchedulePhoneCheck(null, "after Sync from phone");
        }
    }

    /// <summary>v1.46 a network failure in words (the technical text stays in the log).</summary>
    private static string PlainSyncError(string err) =>
        err.Contains("refused", StringComparison.OrdinalIgnoreCase) || err.Contains("No such host", StringComparison.OrdinalIgnoreCase)
        || err.Contains("host is known", StringComparison.OrdinalIgnoreCase) || err.Contains("network", StringComparison.OrdinalIgnoreCase)
            ? "the phone inbox can't be reached (offline, or the service is down). It tries again by itself."
        : err.Contains("time", StringComparison.OrdinalIgnoreCase) ? "the phone inbox didn't answer in time. It tries again by itself."
        : err.Contains("429") ? "the phone inbox asked to slow down. It tries again in a minute."
        : err.Contains("unauthorized", StringComparison.OrdinalIgnoreCase) ? "the connection code was refused: connect again in TV Settings › Add from phone."
        : err;

    private void ReportPhoneSyncCue(VNLibrary.Core.Inbox.InboxSyncResult r) { if (r.Imported > 0 && _tv) Cue(UiCue.Confirm, "phone inbox imported"); }

    private void ShowGsSyncResult(string label, string status, bool error)
    {
        _vm.SetStatus(status, error: error);
        SetGsSyncLabel(label);
        _gsSyncLabelReset ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _gsSyncLabelReset.Stop();
        _gsSyncLabelReset.Tick -= ResetGsSyncLabel; _gsSyncLabelReset.Tick += ResetGsSyncLabel;
        _gsSyncLabelReset.Start();
    }

    private void ResetGsSyncLabel(object? s, EventArgs e) { _gsSyncLabelReset?.Stop(); SetGsSyncLabel("Sync from phone"); }

    /// <summary>The header button and Want to play's bar button say the same thing; neither is rebuilt (focus stays where it is).</summary>
    private void SetGsSyncLabel(string text)
    {
        TvPhoneSyncText.Text = text;
        System.Windows.Automation.AutomationProperties.SetName(TvPhoneSyncButton, text == "Sync from phone" ? "Sync from phone" : $"Sync from phone: {text}");
        if (_gsBar?.Children.OfType<System.Windows.Controls.Button>().FirstOrDefault(b => b.Tag is "gssync") is { } bar)
        {
            if (bar.Content is System.Windows.Controls.StackPanel sp && sp.Children.OfType<System.Windows.Controls.TextBlock>().LastOrDefault() is { } t) t.Text = text;
            System.Windows.Automation.AutomationProperties.SetName(bar, text == "Sync from phone" ? "Sync from phone" : $"Sync from phone: {text}");
        }
        if (_tv) { FitTvHeader(); QueueTvHints(); }
    }
    private string? _gameSharedSig;

    private void InitGamePhone()
    {
        GameWantChanged += () => _gameWantDirty = true;
        // v1.47 IGDB through the phone inbox service (it holds IGDB's credentials); without a connection the keyless sources answer
        S.Catalog.Remote = () => PhoneInbox.Connection;
    }

    /// <summary>v1.47 matched library games with their titles (for the phone's "In Game Shelf" and for never adding one twice).</summary>
    private List<(GameEntryMeta Meta, string Title)> MatchedLibrary()
    {
        var titles = GameModels.ToDictionary(e => e.Id, e => e.Title);
        return _gdoc.Meta.Where(m => m.CatalogId is not null && titles.ContainsKey(m.EntryId)).Select(m => (m, titles[m.EntryId])).ToList();
    }

    /// <summary>The regular check (v1.46: given the count from the shared /v1/health answer, no request of its own): a sync only
    /// when the phone changed something or this PC's list did.</summary>
    private async Task CheckGamePhoneAsync(int? waiting)
    {
        if (_gamePhoneBusy || PhoneInbox.Connection is null) return;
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

    /// <returns>v1.46 changes applied, or null when it didn't run or failed (<see cref="_gamePhoneError"/> says why).</returns>
    private async Task<int?> SyncGamePhoneAsync(string how, bool force)
    {
        _gamePhoneError = null;
        if (_gamePhoneBusy || !_gameShelfLoaded || PhoneInbox.Connection is not { } c) return null;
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
                _gamePhoneError = "the phone inbox doesn't know Game Shelf yet (update the service)";
                return null;
            }
            int applied = 0;
            var added = new List<string>();
            var library = MatchedLibrary();
            foreach (var op in ops)
            {
                var (result, note) = GameInboxRules.Apply(op, _gdoc.Want, DateTime.UtcNow, library); // v1.47 a game already here is "present"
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
                if (GsPageShown && !GsDetailsOpen) RebuildGsKeepFocus(); // v1.46 Discover's "Saved" badges follow too
                _vm.SetStatus(applied == 1 ? "Want to play: 1 change from your phone." : $"Want to play: {applied} changes from your phone.");
                foreach (var id in added.Where(i => !GameIds.IsManual(i))) _ = FillPhoneWantAsync(id); // details and pictures cached for offline Details
            }
            var snap = GameInboxRules.Snapshot(_gdoc.Want, w => GameShelfRules.EntryFor(w, GameModels, _gdoc.Meta) is not null, DateTime.UtcNow, MatchedLibrary());
            var sig = snap["items"]!.ToJsonString() + snap["library"]?.ToJsonString();
            if (force || _gameWantDirty || sig != _gameSharedSig)
            {
                if (await api.PutWantAsync(snap, CancellationToken.None)) { _gameSharedSig = sig; _gameWantDirty = false; Log.Info($"Game Shelf phone: Want to play shared ({_gdoc.Want.Count} game(s))"); }
            }
            Log.Info($"Game Shelf phone: sync ({how}) {ops.Count} change(s), {applied} applied, {sw.ElapsedMilliseconds} ms");
            return applied;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or InvalidOperationException)
        {
            Log.Warn($"Game Shelf phone: sync failed ({ex.GetType().Name}: {ex.Message}); the next check tries again");
            _gamePhoneError = ex is TaskCanceledException ? "the phone inbox didn't answer in time" : ex.Message;
            return null;
        }
        finally { _gamePhoneBusy = false; }
    }
}
