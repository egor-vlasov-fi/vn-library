using System.IO;
using System.Windows;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Models;
using VNLibrary.Core.Steam;
using VNLibrary.Core.Storage;
using VNLibrary.Services;
using VNLibrary.ViewModels;
using VNLibrary.Views;

namespace VNLibrary;

/// <summary>
/// v1.50 Import from Steam inside TV Mode: an in-app picker (the sheet Add to Game Shelf uses) instead of the Desktop window with
/// checkboxes. Same scan (<see cref="SteamLibraryScanner"/>) and the same import (<see cref="SteamImportWindow.BuildEntries"/> +
/// <see cref="CommitSteamImport"/>): installed apps, tools and redistributables hidden unless asked for, already-in-library apps shown
/// but not selectable, Search, Select all shown, Clear and an explicit Import. A toggles the focused game, B / Esc closes and puts
/// focus back on what opened it. The import goes to the shelf that opened the picker (VN Library or Game Shelf); a Game Shelf game
/// that "Show Steam games" is already showing is kept as a saved card (same id) instead of added twice. Desktop Mode keeps its window.
/// v1.52 Game Shelf: a Show control (All owned / Installed only) over the same owned list and cache (steam-owned.json) Link to Steam and
/// the Steam games view use; the cached list shows at once and a refresh runs behind it. Search by title or exact AppID over the whole
/// list, 40 rows a page. An owned game that isn't installed is saved with its AppID (no download, no install; Install in Steam is its
/// Details action). A game a saved card already is (its AppID, or steam:&lt;id&gt; among its ids) is shown as "Saved card" and never
/// imported twice. The Steam games view setting is never changed by this picker.
/// </summary>
public partial class MainWindow
{
    private sealed class SteamPick
    {
        public required List<SteamApp> Apps;
        public Dictionary<int, SteamApp> ByApp = new();
        public string? Root;
        public HashSet<int> Selected = new();
        public Dictionary<int, string> SelectedNames = new();
        public HashSet<int> Existing = new();
        public string Query = "";
        public bool ShowTools;
        public bool Games;
        public required string How;
        public required FrameworkElement Anchor;
        public required Action<List<EntryViewModel>> Done;
        public int? Preselect;
        // v1.52 All owned (Game Shelf only)
        public bool AllOwned;
        public List<SteamOwnedGame>? Owned;
        public SteamOwnedState OwnedState = SteamOwnedState.Ok;
        public bool OwnedLoading;
        public DateTime? OwnedFetched;
        public int Page;
        public bool Dirty;
        public CancellationTokenSource? OwnedLoad;
    }

    private const int SteamPickPageSize = 40;
    private SteamPick? _steamPick;

    /// <summary>Scans Steam (off the UI thread), then opens the picker. <paramref name="done"/> gets the cards added or kept.</summary>
    private async void OpenTvSteamImport(FrameworkElement anchor, int? preselect, string how, Action<List<EntryViewModel>> done)
    {
        bool games = GamesActive;
        _vm.SetStatus("Looking for installed Steam games…");
        var debugRoot = DebugEnv("VNLIBRARY_DEBUG_STEAM_ROOT");
        var svc = games ? SteamOwned : null;
        var (root, apps, cached) = await Task.Run(() =>
        {
            var r = debugRoot is { Length: > 0 } d ? d : S.DetectSteamRoot();
            var c = svc?.LoadCached(); // v1.52 the last account list, shown at once
            if (r is null) return ((string?)null, new List<SteamApp>(), c);
            try { return (r, SteamLibraryScanner.Scan(r).Apps.ToList(), c); }
            catch (Exception ex) { Log.Error("Steam scan failed", ex); return (r, new List<SteamApp>(), c); }
        });
        if (games != GamesActive) { Log.Info("Steam import picker: the shelf changed during the scan; not opened"); return; }
        _vm.SetStatus("");
        var saved = _vm.Entries.Where(x => !_steamView.ContainsKey(x.Id)).ToList();
        var existing = SteamImportRules.SteamAppIds(saved.Select(x => x.Model));
        if (games)
            foreach (var m in _gdoc.Meta)
                if (saved.FirstOrDefault(v => v.Id == m.EntryId) is { } owner && !HasNoLaunch(owner.Model))
                    foreach (var id in m.AllIds())
                        if (id.StartsWith("steam:", StringComparison.Ordinal) && int.TryParse(id.AsSpan(6), out int a)) existing.Add(a);
        var pick = new SteamPick
        {
            Apps = apps.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList(), Root = root, Games = games, How = how, Anchor = anchor, Done = done, Preselect = preselect,
            Existing = existing,
        };
        foreach (var a in pick.Apps) pick.ByApp.TryAdd(a.AppId, a);
        if (games)
        {
            if (cached is not null && cached.Games.Count > 0) { pick.Owned = cached.Games; pick.OwnedFetched = cached.FetchedUtc; }
            pick.OwnedState = svc!.HasKey ? SteamOwnedState.Ok : SteamOwnedState.NoKey;
            pick.OwnedLoading = svc.HasKey;
            pick.AllOwned = pick.Owned is not null || svc.HasKey; // All owned is the default whenever the account list is (or can be) there
        }
        if (preselect is int p && !pick.Existing.Contains(p) && (apps.Any(a => a.AppId == p) || pick.Owned?.Any(g => g.AppId == p) == true))
        {
            pick.Selected.Add(p);
            if (!apps.Any(a => a.AppId == p)) pick.AllOwned = true;
        }
        _steamPick?.OwnedLoad?.Cancel();
        _steamPick = pick;
        Log.Info($"Steam import picker ({how}) for {(games ? "Game Shelf" : "VN Library")}: {apps.Count} installed app(s) in {root ?? "(Steam not found)"}, {apps.Count(a => a.IsTool)} tool(s) hidden, "
            + $"{apps.Count(a => pick.Existing.Contains(a.AppId))} already in the library{(preselect is int pp ? $", AppID {pp} pre-selected" : "")}"
            + (games ? $"; owned list {(pick.Owned is null ? "not cached" : $"cached ({pick.Owned.Count})")}, key {(svc!.HasKey ? "saved" : "none")}, scope {(pick.AllOwned ? "All owned" : "Installed only")}" : ""));
        RenderSteamPick(preselect is int f ? $"app{f}" : null, quiet: false);
        if (games && pick.OwnedLoading) _ = LoadSteamPickOwnedAsync(pick, "open");
    }

    /// <summary>v1.52 refreshes the account list behind the open picker; the page is redrawn in place (focus kept) when it arrives.</summary>
    private async Task LoadSteamPickOwnedAsync(SteamPick p, string why)
    {
        p.OwnedLoad?.Cancel();
        var cts = new CancellationTokenSource();
        p.OwnedLoad = cts;
        p.OwnedLoading = true;
        var svc = SteamOwned;
        var root = p.Root;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        SteamOwnedList? list; SteamOwnedState state; bool fresh;
        try { (list, state, fresh) = await Task.Run(() => svc.RefreshAsync(SteamOwnedService.AccountId(root), cts.Token)); }
        catch (OperationCanceledException) { return; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { (list, state, fresh) = (null, SteamOwnedState.Unreachable, false); }
        if (_steamPick != p || cts.IsCancellationRequested) { Log.Info("Steam import picker: account list arrived after the picker closed; dropped"); return; }
        p.OwnedLoading = false;
        p.OwnedState = state;
        if (list is not null && (list.Games.Count > 0 || p.Owned is null)) { p.Owned = list.Games; p.OwnedFetched = list.FetchedUtc; }
        Log.Info($"Steam import picker: account list {state}{(list is null ? ", none" : $", {list.Games.Count} game(s){(fresh ? " (fresh)" : " (kept)")}")} in {sw.ElapsedMilliseconds} ms ({why})");
        if (p.Owned is null && p.AllOwned && p.ByApp.Count > 0 && state != SteamOwnedState.Ok) p.AllOwned = false; // nothing to show: back to the installed list
        RedrawSteamPickInPlace();
    }

    /// <summary>Redraws the open picker keeping focus; when another page or the keyboard is in front, it is redrawn on return instead.</summary>
    private void RedrawSteamPickInPlace()
    {
        if (_steamPick is not { } p) return;
        if (TvSheetOpen && _tvSheetName == "steam import") RenderSteamPick(FocusedSheetKey(), quiet: true);
        else p.Dirty = true;
    }

    private List<SteamImportRules.PickGame> SteamPickShown(SteamPick p)
    {
        var inst = p.Apps.Where(a => p.ShowTools || !a.IsTool || p.Selected.Contains(a.AppId)).Select(a => new SteamImportRules.PickGame(a.AppId, a.Name, true, a.IsTool));
        return SteamImportRules.Arrange(inst, p.Owned, p.Games && p.AllOwned, p.Query);
    }

    private bool SteamPickCanImport(SteamPick p, int appId) => !p.Existing.Contains(appId);

    /// <summary>Game Shelf: the Library card with no executable that is this Steam app (by any of its ids), if any.</summary>
    private EntryViewModel? SteamPickLinkTarget(SteamPick p, int appId) =>
        p.Games && GameEntryFor($"steam:{appId}") is { } vm && HasNoLaunch(vm.Model) && !_steamView.ContainsKey(vm.Id) ? vm : null;

    private string SteamPickOwnedNote(SteamPick p) =>
        p.OwnedLoading && p.Owned is null ? "Reading your Steam library…"
        : p.Owned is null ? p.OwnedState switch
        {
            SteamOwnedState.NoKey => "Needs a Steam Web API key",
            SteamOwnedState.NoAccount => "No Steam account on this PC",
            SteamOwnedState.PrivateProfile => "Steam profile game details are private",
            SteamOwnedState.InvalidKey => "Steam refused the key",
            _ => "Steam couldn't be reached",
        }
        : $"{p.Owned.Count} games{(p.OwnedLoading ? " · updating…" : p.OwnedState != SteamOwnedState.Ok && p.OwnedFetched is { } f ? $" · list from {f.ToLocalTime():d MMM}" : "")}";

    private void RenderSteamPick(string? focusKey, bool quiet = true)
    {
        if (_steamPick is not { } p) return;
        p.Dirty = false;
        var drawClock = System.Diagnostics.Stopwatch.StartNew();
        void Again(string key) => RenderSteamPick(key);
        var shown = SteamPickShown(p);
        int pages = Math.Max(1, (shown.Count + SteamPickPageSize - 1) / SteamPickPageSize);
        p.Page = Math.Clamp(p.Page, 0, pages - 1);
        var page = shown.Skip(p.Page * SteamPickPageSize).Take(SteamPickPageSize).ToList();
        int n = p.Selected.Count;
        bool owned = p.Games && p.AllOwned;
        // Select all shown only for a short, filtered list: never 400 games by accident
        var canAll = shown.Where(a => SteamPickCanImport(p, a.AppId) && !p.Selected.Contains(a.AppId)).ToList();
        bool allOffered = !owned || p.Query.Length > 0;
        var rows = new List<SheetRow>
        {
            new(null, false, p.Query.Length == 0 ? (owned ? "Search your Steam games…" : "Search installed games…") : $"Search: “{p.Query}”", false, "Search Steam games", () => AskSteamPickSearch())
                { Glyph = MenuGlyphs.Search, Key = "search", Note = p.Query.Length == 0 ? "Title or AppID" : $"{shown.Count} match{(shown.Count == 1 ? "" : "es")}" },
        };
        if (p.Query.Length > 0)
            rows.Add(new(null, false, "Clear search", false, "Clear search", () => { p.Query = ""; p.Page = 0; Log.Info("Steam import picker: search cleared"); Again("search"); })
                { Glyph = "", Key = "clearq", Stay = true });
        if (p.Games)
        {
            rows.Add(new(null, false, "All owned", p.AllOwned, "Show all owned Steam games", () =>
            {
                if (p.Owned is null)
                {
                    _vm.SetStatus(p.OwnedLoading ? "Still reading your Steam library…" : SteamOwnedService.Explain(p.OwnedState), error: !p.OwnedLoading);
                    if (!p.OwnedLoading && SteamOwned.HasKey) _ = LoadSteamPickOwnedAsync(p, "retry");
                    if (!p.OwnedLoading) { Again("owned"); return; }
                }
                p.AllOwned = true; p.Page = 0; Log.Info("Steam import picker: show All owned"); Again("owned");
            }) { Glyph = "", Key = "owned", Stay = true, SavedText = "Showing", Note = SteamPickOwnedNote(p) });
            rows.Add(new(null, false, "Installed only", !p.AllOwned, "Show installed Steam games only", () => { p.AllOwned = false; p.Page = 0; Log.Info("Steam import picker: show Installed only"); Again("installed"); })
                { Glyph = "", Key = "installed", Stay = true, SavedText = "Showing", Note = p.Root is null ? "Steam wasn't found" : $"{p.Apps.Count(a => !a.IsTool)} on this PC" });
            if (p.Owned is null && !p.OwnedLoading && p.OwnedState is SteamOwnedState.NoKey or SteamOwnedState.InvalidKey)
                rows.Add(new(null, false, p.OwnedState == SteamOwnedState.NoKey ? "Enter Steam Web API key…" : "Change Steam Web API key…", false, "Steam Web API key", () => AskSteamPickKey(p))
                    { Glyph = "", Key = "key", Note = "Kept on this PC only" });
        }
        if (allOffered)
            rows.Add(new(null, false, "Select all shown", false, "Select all shown", () =>
            {
                foreach (var a in canAll) { p.Selected.Add(a.AppId); p.SelectedNames[a.AppId] = a.Name; }
                Log.Info($"Steam import picker: select all shown → {p.Selected.Count}"); Again("import");
            }) { Glyph = "", Key = "all", Stay = true, Enabled = canAll.Count > 0, Note = canAll.Count > 0 ? $"{canAll.Count} more" : "All chosen" });
        rows.Add(new(null, false, "Clear", false, "Clear selection", () => { p.Selected.Clear(); p.SelectedNames.Clear(); Log.Info("Steam import picker: cleared"); Again(allOffered ? "all" : "search"); })
            { Glyph = "", Key = "clear", Stay = true, Enabled = n > 0, Note = n > 0 ? $"{n} chosen" : "Nothing chosen" });
        rows.Add(new(null, false, n == 0 ? "Import" : $"Import {n} game{(n == 1 ? "" : "s")}", false, n == 0 ? "Import" : $"Import {n}", () => CommitSteamPick())
            { Glyph = MenuGlyphs.Save, Primary = true, Key = "import", Enabled = n > 0, Note = (p.Games ? "Saved as Game Shelf cards" : "Added to VN Library") + (n > 0 ? " · ≡ Menu imports from anywhere" : "") }); // v1.53
        string heading = p.Root is null && !owned ? "Steam wasn't found"
            : owned && p.Owned is null ? (p.OwnedLoading ? "Reading your Steam library…" : "Installed on this PC")
            : shown.Count == 0 ? "No titles match"
            : $"{(owned ? "Your Steam games" : "Installed on this PC")} · {shown.Count}{(pages > 1 ? $" · page {p.Page + 1} of {pages}" : "")}";
        rows.Add(new(null, false, heading, false, "", () => { }) { Heading = true });
        if (p.Page > 0)
            rows.Add(new(null, false, "Previous page", false, "Previous page", () => { p.Page--; Again("prev"); }) { Glyph = "", Key = "prev", Stay = true, Note = $"{p.Page * SteamPickPageSize} above" });
        foreach (var a in page)
        {
            var app = a;
            bool can = SteamPickCanImport(p, app.AppId), on = p.Selected.Contains(app.AppId);
            p.ByApp.TryGetValue(app.AppId, out var inst);
            string state = inst is null ? "Not installed" : !inst.InstallFolderExists ? "Folder missing" : !inst.FullyInstalled ? "Update pending" : inst.IsTool ? "Tool" : "Installed";
            string saved = !can ? " · Saved card"
                : SteamPickLinkTarget(p, app.AppId) is not null ? " · Links to your card"
                : p.Games && _steamView.Values.Any(g => g.AppId == app.AppId) ? " · Shown by Steam games" : "";
            string edition = SteamEditions.Of(app.AppId) is { } ed ? $" · {ed.Label}" : "";
            string note = $"{state}{saved}{edition}";
            var root = p.Root;
            rows.Add(new SheetRow(null, false, app.Name, on, $"{app.Name}, AppID {app.AppId}, {state}{saved}", () =>
            {
                if (!SteamPickCanImport(p, app.AppId)) { Log.Info($"Steam import picker: {app.AppId} '{app.Name}' is a saved card; not selectable"); return; }
                if (!p.Selected.Remove(app.AppId)) { p.Selected.Add(app.AppId); p.SelectedNames[app.AppId] = app.Name; }
                else p.SelectedNames.Remove(app.AppId);
                Log.Info($"Steam import picker: {app.AppId} '{app.Name}' {(p.Selected.Contains(app.AppId) ? "selected" : "unselected")} ({p.Selected.Count} chosen; {state})");
                Again($"app{app.AppId}");
            })
            {
                Key = $"app{app.AppId}", Stay = true, Enabled = can, SavedText = "Selected", Note = note, Sub = $"AppID {app.AppId}", ThumbShape = SheetThumb.Poster,
                Thumb = root is null ? null : () => Task.FromResult(SteamArtwork.FindCached(root, app.AppId).Cover),
            });
        }
        if (p.Page < pages - 1)
            rows.Add(new(null, false, "Next page", false, "Next page", () => { p.Page++; Again("next"); }) { Glyph = "", Key = "next", Stay = true, Note = $"{shown.Count - (p.Page + 1) * SteamPickPageSize} more" });
        if (p.Apps.Any(a => a.IsTool))
            rows.Add(new(null, false, p.ShowTools ? "Hide tools and redistributables" : "Show tools and redistributables", false, "Show tools", () => { p.ShowTools = !p.ShowTools; Again("tools"); })
                { Glyph = "", Key = "tools", Stay = true, Note = $"{p.Apps.Count(a => a.IsTool)} hidden" });
        string reason = owned && p.Owned is null && !p.OwnedLoading ? SteamOwnedService.Explain(p.OwnedState) + " " : "";
        string sub = p.Root is null && !owned ? "Steam wasn't found on this PC. Set its folder in Settings › Steam." :
            reason + "A chooses games; Import saves them. " + (p.Games ? "Games that aren't installed are saved too (nothing is downloaded); Install in Steam is in their Details." : "Imported games become Steam editions in VN Library.");
        string? fk = focusKey;
        if (fk is "next" or "prev") fk = page.FirstOrDefault(a => SteamPickCanImport(p, a.AppId)) is { } fp ? $"app{fp.AppId}" : fk;
        if (fk is not null && fk.StartsWith("app", StringComparison.Ordinal) && !page.Any(a => $"app{a.AppId}" == fk)) fk = null;
        OpenTvSheet("Import from Steam", sub, rows, p.Anchor, "steam import", focusKey: fk ?? (n > 0 ? "import" : page.FirstOrDefault(a => SteamPickCanImport(p, a.AppId)) is { } f ? $"app{f.AppId}" : "search"),
            onCancel: () => CloseSteamPick("cancelled"), width: Math.Clamp(TvLayoutWidth() - 160, 640, 1120), quiet: quiet); // compact rows: more games in view
        long built = drawClock.ElapsedMilliseconds;
        Dispatcher.BeginInvoke(() => Log.Info($"Steam import picker: page {p.Page + 1}/{pages} ({page.Count} of {shown.Count}) built in {built} ms, on screen in {drawClock.ElapsedMilliseconds} ms"), DispatcherPriority.ApplicationIdle);
    }

    private void AskSteamPickSearch()
    {
        if (_steamPick is not { } p) return;
        AskName("Search Steam games", p.Query, "Search", text =>
        {
            if (_steamPick != p) return;
            p.Query = text.Trim();
            p.Page = 0;
            var found = SteamPickShown(p);
            Log.Info($"Steam import picker: search '{p.Query}' ({(p.Games && p.AllOwned ? "All owned" : "Installed only")}) → {found.Count} shown"
                + (found.Count > 0 ? $": {string.Join("; ", found.Take(5).Select(a => $"{a.AppId} '{a.Name}' {(p.ByApp.ContainsKey(a.AppId) ? "installed" : "not installed")}{(SteamPickCanImport(p, a.AppId) ? "" : ", saved card")}"))}" : ""));
            RenderSteamPick(null);
        }, () => { if (_steamPick == p) RenderSteamPick("search"); }, maxLength: 60, freeText: true);
    }

    /// <summary>v1.52 the key from inside the picker: saved, then the account list is read for the picker. The Steam games view is left as it is.</summary>
    private void AskSteamPickKey(SteamPick p)
    {
        AskName("Steam Web API key", "", "Save", text =>
        {
            if (_steamPick != p) return;
            try
            {
                SteamOwned.SaveKey(text);
                Log.Info("Steam account: Web API key saved from Import from Steam (DPAPI, this PC only)");
                p.OwnedState = SteamOwnedState.Ok; p.AllOwned = true;
                RenderSteamPick("owned");
                _ = LoadSteamPickOwnedAsync(p, "key entered");
            }
            catch (ArgumentException ex) { _vm.SetStatus(ex.Message, error: true); RenderSteamPick("key"); }
        }, () => { if (_steamPick == p) RenderSteamPick("key"); }, maxLength: 64, freeText: true, secret: true,
           note: "Copy your key from steamcommunity.com/dev/apikey, then press Paste (or Ctrl+V). Done saves it; B or Esc cancels.");
    }

    /// <summary>v1.53 ≡ (Menu) while the picker is open with games chosen: Import, from any row. Nothing chosen: not handled (Window menu).</summary>
    private bool SteamPickMenuImport(string how)
    {
        if (_tvSheetName != "steam import" || _steamPick is not { Selected.Count: > 0 } p) return false;
        Log.Info($"Steam import picker: ≡ → Import {p.Selected.Count} ({how})");
        CloseTvSheet("Menu: Import", () => { if (_steamPick == p) CommitSteamPick(); }); // as the Import row does; one import only (CommitSteamPick clears _steamPick)
        return true;
    }

    /// <summary>v1.53 B (or Esc) in the picker with games chosen: "Exit without importing N games?" Stay keeps the choice, page and focus.</summary>
    private bool SteamPickConfirmExit(string how)
    {
        if (_tvSheetName != "steam import" || _steamPick is not { Selected.Count: > 0 } p) return false;
        int n = p.Selected.Count;
        double scroll = TvSheetScroll.VerticalOffset;
        string? focusKey = PadNavigator.FocusOf(this) is System.Windows.Controls.Button fb && _sheetRowKeys.TryGetValue(fb, out var fk) ? fk : "import";
        Log.Info($"Steam import picker: {how} with {n} chosen → asking before leaving");
        OpenTvSheet($"Exit without importing {n} game{(n == 1 ? "" : "s")}?", "Your choice is kept if you stay.",
        [
            new(null, false, "Stay", false, "Stay in Import from Steam", () => { RenderSteamPick(focusKey); Dispatcher.BeginInvoke(() => TvSheetScroll.ScrollToVerticalOffset(scroll), DispatcherPriority.Loaded); Log.Info($"Steam import picker: stayed ({n} chosen kept)"); }) { Key = "stay", Primary = true, Glyph = MenuGlyphs.Back },
            new(null, false, "Exit without importing", false, "Exit without importing", () => { CloseSteamPick($"exit without importing {n}"); }) { Key = "exit", Glyph = MenuGlyphs.Remove, Note = "Nothing is imported or installed" },
        ], p.Anchor, "steam import exit", onCancel: () => RenderSteamPick(focusKey), width: Math.Clamp(TvLayoutWidth() - 400, 560, 820));
        return true;
    }

    private void CloseSteamPick(string how)
    {
        if (_steamPick is not { } p) return;
        _steamPick = null;
        p.OwnedLoad?.Cancel();
        Log.Info($"Steam import picker closed ({how})");
        if (p.Anchor.IsVisible) PadNavigator.SetFocus(p.Anchor);
        QueueTvHints();
    }

    private void CommitSteamPick()
    {
        if (_steamPick is not { } p) return;
        _steamPick = null;
        p.OwnedLoad?.Cancel();
        if (p.Games != GamesActive) { Log.Warn("Steam import picker: the shelf changed before Import; nothing imported"); return; }
        var result = ImportSteamApps(p.Games, p.Selected.ToList(), p.ByApp, p.Root, p.Existing, id => p.SelectedNames.GetValueOrDefault(id) ?? p.Owned?.FirstOrDefault(g => g.AppId == id)?.Name, $"TV picker, {p.How}");
        Log.Info($"Steam import picker: imported {result.Count} of {p.Selected.Count} chosen into {(p.Games ? "Game Shelf" : "VN Library")} ({p.How}); "
            + $"not installed [{string.Join(", ", result.Where(r => string.IsNullOrEmpty(r.Model.SteamInstallDir)).Select(r => r.Model.SteamAppId))}], no install requested");
        p.Done(result);
        if (result.Count > 0) Dispatcher.BeginInvoke(() => { RefreshTvLists("Steam import"); FocusTvGame(result[0], "cover"); }, DispatcherPriority.Loaded);
        else if (p.Anchor.IsVisible) PadNavigator.SetFocus(p.Anchor);
    }

    /// <summary>v1.62 the picker's import, shared with Add from Steam and Quick Search: the Steam games view's card kept (Game Shelf),
    /// a no-executable card linked, installed editions built from the scan, owned ones saved with AppID and name (nothing downloaded or
    /// installed). Never twice: <paramref name="existing"/> and the library's own Steam AppIDs are skipped. Returns the cards added or kept.</summary>
    private List<EntryViewModel> ImportSteamApps(bool games, List<int> chosen, Dictionary<int, SteamApp> byApp, string? root, HashSet<int> existingIn, Func<int, string?> nameOf, string how)
    {
        var p = new { Games = games, ByApp = byApp, Root = root, Existing = existingIn };
        EntryViewModel? LinkTarget(int appId) => games && GameEntryFor($"steam:{appId}") is { } lvm && HasNoLaunch(lvm.Model) && !_steamView.ContainsKey(lvm.Id) ? lvm : null;
        var chosenIds = chosen.ToList();
        var result = new List<EntryViewModel>();
        // Game Shelf: a game the Steam view is already showing keeps its card (and id) and becomes saved
        if (p.Games)
            foreach (var id in chosenIds.ToList())
                if (_steamView.FirstOrDefault(kv => kv.Value.AppId == id).Key is var vid && vid != Guid.Empty && _vm.Entries.FirstOrDefault(v => v.Id == vid) is { } vvm)
                {
                    KeepSteamViewGame(vvm, "Import from Steam");
                    result.Add(vvm);
                    chosenIds.Remove(id);
                }
        // a Game Shelf Library card with no executable for the same game (any of its ids) gets Steam's launch: one card, never two
        foreach (var id in chosenIds.ToList())
            if (LinkTarget(id) is { } card)
            {
                p.ByApp.TryGetValue(id, out var a);
                card.Model.Source = EntrySource.Steam; card.Model.SteamAppId = id; card.Model.SteamInstallDir = a?.InstallPath; card.Model.SteamLibraryPath = a?.LibraryPath;
                if (a is null) card.Model.SteamOwnershipLinked = true;
                var ids = MetaOf(card.Id).AlsoIds;
                if (!ids.Contains($"steam:{id}")) ids.Add($"steam:{id}");
                card.Refresh();
                Log.Info($"Steam import picker: AppID {id} linked to the existing card '{card}' ({card.Id}), which had no executable; installed {a is not null}");
                result.Add(card);
                chosenIds.Remove(id);
                SaveLibrary();
            }
        var existing = SteamImportRules.SteamAppIds(_vm.Entries.Where(x => !_steamView.ContainsKey(x.Id)).Select(x => x.Model));
        existing.UnionWith(p.Existing);
        var installedChosen = chosenIds.Where(p.ByApp.ContainsKey).Select(id => p.ByApp[id]).ToList();
        var entries = SteamImportWindow.BuildEntries(installedChosen, p.Root, existing);
        // v1.52 owned, not installed: AppID and name only (no download, no install request)
        foreach (var id in chosenIds.Where(id => !p.ByApp.ContainsKey(id) && !existing.Contains(id)))
        {
            string name = nameOf(id) ?? $"Steam app {id}";
            entries.Add(SteamImportRules.OwnedEntry(id, name));
        }
        if (entries.Count > 0) result.AddRange(CommitSteamImport(entries, how));
        foreach (var vm in result.Where(r => r.Model.CoverFile is null && r.Model.SteamAppId is int)) _ = SavedSteamCoverAsync(vm);
        if (games && result.Count > 0) GsSteamImported(result); // v1.62 every Steam add on Game Shelf is matched to its store page (was the picker's Done only)
        if (!games) foreach (var vm in result) _ = AutoLinkVndbAsync(vm, "Steam import"); // v1.64 its VNDB work (Series, Details) by VNDB's Steam links
        return result;
    }

    /// <summary>v1.52 a saved Steam card with no local Steam art (an owned game that isn't installed) gets Steam's library capsule,
    /// copied into the card's own artwork so it shows offline. The Steam view's cached copy is reused when it has one.</summary>
    private async Task SavedSteamCoverAsync(EntryViewModel vm)
    {
        if (vm.Model.SteamAppId is not int appId) return;
        var dir = S.Games.CacheDir($"steam:{appId}");
        var file = Path.Combine(dir, "cover.jpg");
        var catalog = S.Catalog;
        bool fixture = DebugEnv("VNLIBRARY_DEBUG_STEAM_API") is { Length: > 0 };
        var root = _steamArtworkRoot;
        try
        {
            var got = await Task.Run(async () =>
            {
                if (File.Exists(file)) return file;
                // v1.53 the picture the import picker showed: Steam's own local library cache (it has new apps' portraits too)
                if (root is not null && SteamArtwork.FindCached(root, appId).Cover is { } cached && File.Exists(cached)) return cached;
                if (fixture) return null;
                Directory.CreateDirectory(dir);
                return await DownloadSteamCapsuleAsync(catalog, appId, file).ConfigureAwait(false) ? file : null;
            });
            bool shown = _vm.Entries.Contains(vm), hidden = !shown && (_shelfVn.Contains(vm) || _shelfGames.Contains(vm)); // v1.64 an add into the shelf that isn't shown
            if (got is null || vm.Model.CoverFile is not null || !(shown || hidden)) return;
            vm.Model.CoverFile = S.Store.ImportArt(vm.Id, got, ArtKind.Cover);
            MarkCoverAutomatic(vm); // v1.53 Refresh artwork may replace it later; a cover the user picks never carries this mark
            vm.RefreshArtwork();
            if (shown) SaveLibrary(); else SaveBothShelves("Steam cover");
            Log.Info($"Steam import: AppID {appId} cover saved with the card{(hidden ? " (shelf not shown)" : "")}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Net.Http.HttpRequestException) { Log.Warn($"Steam import: AppID {appId} cover not saved ({ex.GetType().Name})"); }
    }
}
