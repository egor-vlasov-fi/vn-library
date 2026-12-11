using System.IO;
using System.Windows;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Games;
using VNLibrary.Core.Models;
using VNLibrary.Core.Steam;
using VNLibrary.Services;
using VNLibrary.ViewModels;

namespace VNLibrary;

/// <summary>
/// v1.50 a Game Shelf game in Library without an executable: "Add to Library" on a saved game (Details › More actions) and "Add
/// from Want to play…" (Add to Game Shelf) make one library card for the game's catalog id: its metadata, cover (the user's chosen
/// cover too), screenshots and ids come from the same cache the Want to play card uses. It stays a catalog entry until "Link a local
/// copy…" gives that same card an executable (Play then appears), or a Steam import of the same game gives it Steam's launch. The
/// Want to play item stays (removable on its own). Adding twice, a phone sync or a Steam import never makes a second card: every
/// path looks the game up by any of its ids first (<see cref="GameEntryFor"/>).
/// </summary>
public partial class MainWindow
{
    /// <summary>A Game Shelf card that can't start anything yet (a local card with no executable).</summary>
    private static bool HasNoLaunch(LibraryEntry e) => e.Source == EntrySource.Local && string.IsNullOrWhiteSpace(e.ExePath);

    /// <summary>Adds the saved game to Library as a card with no executable (or returns the card it already has).</summary>
    private async Task<EntryViewModel?> AddWantToLibrary(string id, string how)
    {
        if (GameIds.Normalize(id) is not { } nid) return null;
        if (GameEntryFor(nid) is { } existing)
        {
            if (SteamViewGame(existing.Id) is not null) KeepSteamViewGame(existing, how);
            if (GameWant(nid) is { } lw && lw.EntryId != existing.Id) { lw.EntryId = existing.Id; SaveGameShelf("linked"); }
            Log.Info($"Game Shelf: {nid} is already in Library as '{existing}' ({existing.Id}); nothing added ({how})");
            _vm.SetStatus($"\"{existing.Title}\" is already in your Library.");
            return existing;
        }
        if (!GamesActive) return null;
        var w = GameWant(nid);
        var info = S.Games.ReadInfo(nid);
        if (info is null && w is null) info = await GameInfoAsync(nid);
        if (!GamesActive) return null;
        if (GameEntryFor(nid) is { } raced)
        {
            if (SteamViewGame(raced.Id) is not null) KeepSteamViewGame(raced, how);
            return raced;
        }
        var entry = new LibraryEntry { Source = EntrySource.Local, Edition = "", Title = info?.Title ?? w?.Title ?? nid, RemapperEnabled = false };
        var vm = new EntryViewModel(entry);
        _vm.Entries.Add(vm);
        var m = MetaOf(vm.Id);
        m.CatalogId = nid;
        m.Year = info?.Year ?? w?.Year;
        if (info is not null)
        {
            try { ApplyGameMatch(vm, info, how); }
            catch (InvalidOperationException ex) { Log.Error("Game Shelf: add to Library match refused", ex); }
        }
        else
        {
            entry.CoverFile = w?.CoverFile;
            vm.Refresh();
            m.CatalogTitle = w?.Title;
            SaveLibrary();
        }
        if (w is not null)
        {
            w.EntryId = vm.Id;
            if (w.CoverFile is { Length: > 0 } cover && S.Paths.ResolveArt(cover) is { } art && File.Exists(art))
            {
                entry.CoverFile = cover;
                vm.Refresh();
            }
        }
        SaveGameShelf($"{nid} added to Library");
        _gameWantDirty = true;
        GameWantChanged?.Invoke();
        Log.Info($"Game Shelf: '{vm.Title}' ({nid}) added to Library with no executable ({how}); entry {vm.Id}{(w is null ? "" : ", Want to play kept")}");
        _vm.SetStatus($"Added \"{vm.Title}\" to Library. Link a copy whenever you have one.");
        RefreshTvLists("added to Library");
        return vm;
    }

    private async Task UpdateLinkedSteamInstallAsync(EntryViewModel vm, GdSubject subject)
    {
        if (vm.Model.SteamAppId is not int appId) return;
        var debugRoot = DebugEnv("VNLIBRARY_DEBUG_STEAM_ROOT");
        try
        {
            var installed = await Task.Run(() =>
            {
                var root = debugRoot is { Length: > 0 } ? debugRoot : S.DetectSteamRoot();
                return root is null ? null : SteamLibraryScanner.Scan(root).Apps.FirstOrDefault(a => a.AppId == appId && a.FullyInstalled);
            });
            if (!GsDetailsOpen || _gd != subject || vm.Model.SteamAppId != appId) return;
            if (vm.Model.SteamInstallDir == installed?.InstallPath && vm.Model.SteamLibraryPath == installed?.LibraryPath) return;
            vm.Model.SteamInstallDir = installed?.InstallPath;
            vm.Model.SteamLibraryPath = installed?.LibraryPath;
            SaveLibrary();
            RenderGsDetails();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Steam install status could not be checked ({ex.GetType().Name})");
        }
    }

    private bool SteamNeedsInstall(EntryViewModel vm) =>
        SteamViewGame(vm.Id) is { Installed: false }
        || (vm.Model.SteamOwnershipLinked && string.IsNullOrEmpty(vm.Model.SteamInstallDir));

    private void OpenGsLinkCopy(EntryViewModel vm, string how, FrameworkElement? from = null)
    {
        var anchor = from ?? PadNavigator.FocusOf(this) as FrameworkElement ?? TvRoot;
        if (!_tv)
        {
            GsLinkLocalCopy(vm, how);
            return;
        }
        void Back() { if (anchor.IsVisible) PadNavigator.SetFocus(anchor); else EnsureTvFocus(); }
        OpenTvSheet("Link a copy", vm.Title,
        [
            new(null, false, "Link to Steam…", false, "Link to Steam", () => _ = OpenGsSteamLinkAsync(vm, anchor, how))
                { Key = "steam", Glyph = "", Note = "Choose an owned edition" },
            new(null, false, "Link a local copy…", false, "Link a local copy", () => { GsLinkLocalCopy(vm, how); Back(); })
                { Key = "local", Glyph = MenuGlyphs.LinkLocal, Note = "Choose its executable" },
        ], anchor, "game link copy", onCancel: Back, hintColumn: true);
    }

    private async Task OpenGsSteamLinkAsync(EntryViewModel vm, FrameworkElement anchor, string how)
    {
        const string sheet = "game link Steam";
        var svc = SteamOwned;
        var debugRoot = DebugEnv("VNLIBRARY_DEBUG_STEAM_ROOT");
        using var request = new CancellationTokenSource();
        bool reading = true;
        void Back() => OpenGsLinkCopy(vm, how, anchor);
        OpenTvSheet("Link to Steam", vm.Title,
            [new(null, false, "Reading your Steam library…", false, "Reading Steam library", () => { }) { Enabled = false }],
            anchor, sheet, onCancel: () => { if (reading) request.Cancel(); Back(); });
        SteamOwnedGame[] games;
        Dictionary<int, SteamApp> installed;
        SteamOwnedState state;
        try
        {
            (games, installed, state) = await Task.Run(async () =>
            {
                var root = debugRoot is { Length: > 0 } ? debugRoot : S.DetectSteamRoot();
                var apps = root is null ? [] : SteamLibraryScanner.Scan(root).Apps.Where(a => a.FullyInstalled && !a.IsTool).ToArray();
                var (list, status, _) = await svc.RefreshAsync(SteamOwnedService.AccountId(root), request.Token);
                var all = apps.Select(a => new SteamOwnedGame(a.AppId, a.Name)).Concat(list?.Games ?? [])
                    .DistinctBy(g => g.AppId).ToArray();
                return (all, apps.DistinctBy(a => a.AppId).ToDictionary(a => a.AppId), status);
            });
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { return; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            games = [];
            installed = new();
            state = SteamOwnedState.Unreachable;
        }
        finally { reading = false; }
        if (request.IsCancellationRequested || !TvSheetOpen || _tvSheetName != sheet || !GamesActive || !HasNoLaunch(vm.Model)) return;
        var meta = FindMeta(vm.Id);
        var info = _gd?.EntryId == vm.Id ? _gdInfo : null;
        info ??= meta?.CatalogId is { } catalogId ? S.Games.ReadInfo(catalogId) : null;
        var confirmed = SteamShelfView.SteamIdsOf(meta?.CatalogId, info).ToHashSet();
        foreach (var id in meta?.AlsoIds ?? []) confirmed.UnionWith(SteamShelfView.SteamIdsOf(id, null));
        // v1.51 verified editions of the confirmed game (GTA V Legacy 271590 ↔ Enhanced 3240220) sit next to each other above the rest;
        // only explicit AppID pairs (SteamEditions), never a title guess, and never an edition the account doesn't own.
        var suggested = SteamEditions.Expand(confirmed).ToHashSet();
        // only when the account list was actually read: an unreachable list never makes an edition "not owned"
        var missing = state == SteamOwnedState.Ok ? SteamEditions.MissingSiblings(games, confirmed) : [];
        Log.Info($"Game Shelf: Link to Steam for '{vm.Title}': {games.Length} owned/installed, confirmed [{string.Join(", ", confirmed)}], suggested owned [{string.Join(", ", SteamEditions.Arrange(games, confirmed).Where(g => suggested.Contains(g.AppId)).Select(g => g.AppId))}]{(missing.Count > 0 ? $", verified editions not owned [{string.Join(", ", missing.Select(m => m.AppId))}]" : "")}");

        void Show(string query, int page)
        {
            const int pageSize = 20;
            var found = SteamEditions.Arrange(games, confirmed, query).ToArray();
            var rows = new List<SheetRow>();
            if (games.Length > 0)
                rows.Add(new(null, false, query.Length == 0 ? "Search by title or AppID…" : $"Search · {query}", false, "Search owned Steam games",
                    () => AskName("Search owned Steam games", query, "Search", q => Show(q.Trim(), 0), () => Show(query, page), freeText: true))
                    { Key = "search", Glyph = MenuGlyphs.Search });
            foreach (var game in found.Skip(page * pageSize).Take(pageSize))
            {
                installed.TryGetValue(game.AppId, out var app);
                rows.Add(new(null, false, game.Name, false, $"{game.Name}, Steam AppID {game.AppId}",
                    () => LinkGsSteamCopy(vm, game, app, anchor))
                    { Key = game.AppId.ToString(), Glyph = "",
                        Note = $"{game.AppId} · {(app is null ? "Not installed" : "Installed")}{(confirmed.Contains(game.AppId) ? " · Catalog match" : suggested.Contains(game.AppId) ? $" · {SteamEditions.Of(game.AppId)?.Label} edition" : "")}" });
            }
            if (page == 0 && query.Length == 0)
                foreach (var m in missing)
                    rows.Insert(Math.Min(rows.Count, 1 + games.Count(g => suggested.Contains(g.AppId))), new(null, false, m.Name, false, $"{m.Name}, Steam AppID {m.AppId}, not in your Steam library", () => { })
                        { Key = "missing" + m.AppId, Glyph = "", Enabled = false, Note = $"{m.AppId} · Not in your Steam library" });
            if (found.Length == 0) rows.Add(new(null, false, "No Steam games to show", false, "No Steam games to show", () => { }) { Enabled = false });
            if (page > 0) rows.Add(new(null, false, "Previous page", false, "Previous page", () => Show(query, page - 1)) { Key = "prev" });
            if ((page + 1) * pageSize < found.Length) rows.Add(new(null, false, "Next page", false, "Next page", () => Show(query, page + 1)) { Key = "next" });
            string note = state == SteamOwnedState.Ok || games.Length > 0 ? $"{vm.Title} · Choose the Steam edition to link" : SteamOwnedService.Explain(state);
            OpenTvSheet("Link to Steam", note, rows, anchor, sheet,
                focusKey: found.Skip(page * pageSize).FirstOrDefault()?.AppId.ToString(), onCancel: Back,
                width: Math.Clamp(TvLayoutWidth() - 180, 640, 1050), hintColumn: true);
        }
        Show("", 0);
    }

    private void LinkGsSteamCopy(EntryViewModel vm, SteamOwnedGame game, SteamApp? app, FrameworkElement anchor)
    {
        if (!GamesActive || !GameVms.Contains(vm) || !HasNoLaunch(vm.Model)) return;
        if (GameVms.Any(v => v.Id != vm.Id && SteamViewGame(v.Id) is null && v.Model.SteamAppId == game.AppId))
        {
            _vm.SetStatus("That Steam edition is already linked to a Library card.", error: true);
            OpenGsLinkCopy(vm, "Steam link", anchor);
            return;
        }
        vm.Model.Source = EntrySource.Steam;
        vm.Model.SteamAppId = game.AppId;
        vm.Model.SteamOwnershipLinked = true;
        vm.Model.SteamInstallDir = app?.InstallPath;
        vm.Model.SteamLibraryPath = app?.LibraryPath;
        var ids = MetaOf(vm.Id).AlsoIds;
        string steamId = $"steam:{game.AppId}";
        if (!ids.Contains(steamId)) ids.Add(steamId);
        vm.Refresh();
        SaveLibrary();
        Log.Info($"Game Shelf: linked Steam AppID {game.AppId} to '{vm.Title}' ({vm.Id}); installed {app is not null}");
        if (GsDetailsOpen && _gd?.EntryId == vm.Id)
        {
            RenderGsDetails();
            FocusGdAction(app is null ? "gda-install" : "gda-play");
        }
        else if (anchor.IsVisible) PadNavigator.SetFocus(anchor);
        _ = ApplySteamViewAsync("linked copy");
    }

    /// <summary>Link a local copy… for a card that has none: the executable picker, then the same card can Play.</summary>
    private void GsLinkLocalCopy(EntryViewModel vm, string how)
    {
        string? exe;
        var dbg = Views.EditEntryWindow.DebugPickExe ?? DebugEnv("VNLIBRARY_DEBUG_PICK_EXE");
        if (dbg is { Length: > 0 }) { exe = dbg == "cancel" ? null : dbg; Log.Info($"Debug: executable picker → {exe ?? "cancelled"}"); }
        else if (DebugHooks) { Log.Info("Debug: executable picker cancelled (no real dialog in a test window)"); exe = null; }
        else
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = $"Choose the executable of {vm.Title}", Filter = "Programs|*.exe;*.bat;*.cmd;*.lnk|All files|*.*" };
            exe = dlg.ShowDialog(this) == true ? dlg.FileName : null;
        }
        if (exe is null) { Log.Info($"Game Shelf: link a local copy of '{vm}' cancelled ({how})"); return; }
        if (GameShelfRules.SameExecutable(GameVms.Where(v => v.Id != vm.Id).Select(v => v.Model), exe) is { } same)
        {
            Log.Info($"Game Shelf: '{exe}' is already '{same.Title}'; not linked to '{vm}' ({how})");
            _vm.SetStatus($"That executable is already in Game Shelf as \"{same.Title}\".", error: true);
            return;
        }
        vm.Model.ExePath = exe;
        vm.Model.WorkingDirectory = Path.GetDirectoryName(exe);
        vm.Refresh();
        SaveLibrary();
        Log.Info($"Game Shelf: local copy linked to '{vm}' ({vm.Id}) ({how}): {exe}");
        _vm.SetStatus($"\"{vm.Title}\" is ready to play.");
        if (GsDetailsOpen && _gd is { } gd && gd.EntryId == vm.Id) { RenderGsDetails(); Dispatcher.BeginInvoke(() => FocusGdAction("gda-play"), DispatcherPriority.Loaded); }
        else if (GsPageShown) RebuildGsKeepFocus();
    }

    /// <summary>Add from Want to play…: the saved games that have no Library card yet, as a picker.</summary>
    private void OpenGsAddFromWant(FrameworkElement anchor)
    {
        var rows = new List<SheetRow>();
        foreach (var w in _gdoc.Want.OrderByDescending(x => x.SavedUtc))
        {
            var item = w;
            bool inLib = GameEntryFor(w.Id) is not null;
            rows.Add(new SheetRow(null, false, w.Year is int y ? $"{w.Title} ({y})" : w.Title, false, $"Add {w.Title} to Library", () => _ = AddWantToLibrary(item.Id, "Add from Want to play"))
            {
                Key = w.Id, Enabled = !inLib, Note = inLib ? "In Library" : w.Origin == "phone" ? "From phone" : null, ThumbShape = SheetThumb.Poster,
                Thumb = () => Task.FromResult(S.Paths.ResolveArt(item.CoverFile ?? CachedCoverFile(item.Id))),
            });
        }
        if (rows.Count == 0) rows.Add(new SheetRow(null, false, "Nothing on Want to play yet", false, "Nothing on Want to play", () => { }) { Enabled = false, Glyph = MenuGlyphs.Save });
        OpenTvSheet("Add from Want to play", "The game gets a Library card now; link its executable later (or never)", rows, anchor, "game add from want",
            width: Math.Clamp(TvLayoutWidth() - 160, 640, 1120), hintColumn: true);
    }
}

/// <summary>
/// v1.50 Series for Steam-imported games: a card known by a store id (steam:524220) gets its IGDB game from IGDB's external-game
/// mapping (<see cref="GameCatalog.ResolveIgdbAsync"/>), never by title. A verified answer is kept on the card's metadata
/// (<see cref="GameEntryMeta.IgdbId"/>, plus the id among its other ids so the same game saved from IGDB is recognised) while its
/// catalog id, Steam launch, artwork and history stay as they are; Series then works as for any IGDB game. "none" and "ambiguous" are
/// remembered (asked again after 7 days or on Refresh details). Want to play items with a store id keep the answer in their cache folder.
/// </summary>
public partial class MainWindow
{
    private sealed record IgdbLink(string? IgdbId, string? State, DateTime? CheckedUtc);

    /// <summary>The store id to resolve for this Details page (null when the page already has an IGDB id).</summary>
    private string? GdStoreId()
    {
        var id = GdId();
        if (GameIds.Split(id) is { Kind: GameIds.Igdb }) return null;
        if (GameIds.Split(id) is { Kind: GameIds.Steam or GameIds.Gog }) return id;
        return GdEntry()?.Model.SteamAppId is int app ? GameIds.Of(GameIds.Steam, app.ToString()) : null;
    }

    /// <summary>The IGDB id Series uses: the page's own, else the card's verified association.</summary>
    private string? GdSeriesId()
    {
        var id = GdId();
        if (GameIds.Split(id) is { Kind: GameIds.Igdb }) return id;
        if (_gd?.EntryId is Guid g && FindMeta(g)?.IgdbId is { } known) return known;
        return GdStoreId() is { } sid ? ReadIgdbLink(sid)?.IgdbId : null;
    }

    private string IgdbLinkFile(string storeId) => Path.Combine(S.Games.CacheDir(storeId), "igdb.json");

    private IgdbLink? ReadIgdbLink(string storeId)
    {
        try { var f = IgdbLinkFile(storeId); return File.Exists(f) ? System.Text.Json.JsonSerializer.Deserialize<IgdbLink>(File.ReadAllText(f)) : null; }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Resolves (if needed) and loads the Series of this Details page.</summary>
    private async Task ResolveGdIgdbAsync(int ver, bool force = false)
    {
        if (GameIds.Split(GdId()) is { Kind: GameIds.Igdb }) { await LoadGdSeriesAsync(ver, GdId()); return; }
        if (GdStoreId() is not { } storeId) return;
        var meta = _gd?.EntryId is Guid g ? FindMeta(g) : null;
        var link = meta is not null ? new IgdbLink(meta.IgdbId, meta.IgdbState, meta.IgdbCheckedUtc) : ReadIgdbLink(storeId);
        if (link?.IgdbId is { } known && !force) { await LoadGdSeriesAsync(ver, known); return; }
        if (!force && link is { State: "none" or "ambiguous", CheckedUtc: DateTime c } && DateTime.UtcNow - c < GameSeriesRules.FreshFor) return;
        var catalog = S.Catalog;
        var (igdb, state) = await Task.Run(() => catalog.ResolveIgdbAsync(storeId));
        Log.Info($"Game Shelf: {storeId} → IGDB: {state}{(igdb is null ? "" : $" {igdb}")} ({(meta is null ? "no card" : "card " + meta.EntryId)})");
        if (state is "ok" or "none" or "ambiguous")
        {
            var now = DateTime.UtcNow;
            if (meta is not null)
            {
                // a verified answer replaces an older one; a failed lookup never removes one
                if (igdb is not null || link?.IgdbId is null) { meta.IgdbId = igdb; meta.IgdbState = state; }
                meta.IgdbCheckedUtc = now;
                if (igdb is not null && !meta.AlsoIds.Contains(igdb)) meta.AlsoIds.Add(igdb);
                if (_gdoc.Meta.Contains(meta)) SaveGameShelf($"{storeId} resolved to IGDB");
            }
            else
            {
                try { Directory.CreateDirectory(S.Games.CacheDir(storeId)); File.WriteAllText(IgdbLinkFile(storeId), System.Text.Json.JsonSerializer.Serialize(new IgdbLink(igdb, state, now))); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn($"Game Shelf: IGDB link for {storeId} not saved ({ex.Message})"); }
            }
        }
        var use = igdb ?? link?.IgdbId;
        if (use is not null && ver == _gdVer && GsDetailsOpen) await LoadGdSeriesAsync(ver, use);
    }
}
