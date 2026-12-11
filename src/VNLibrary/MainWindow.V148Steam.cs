using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Games;
using VNLibrary.Core.Models;
using VNLibrary.Core.Steam;
using VNLibrary.Services;
using VNLibrary.ViewModels;

namespace VNLibrary;

/// <summary>
/// v1.48 Game Shelf › Library › Steam games: Off, Installed or All owned. Installed shows the Steam games installed on this PC (the
/// scan Import from Steam uses); All owned adds the account's other games through Steam's Web API (Install in Steam). These cards
/// are the Steam view's: they are not written to games.json, so switching the view Off takes them away again and a refresh can never
/// duplicate anything. A game already saved on Game Shelf (same AppID, or matched to steam:&lt;id&gt;) keeps its own card, launch
/// settings, artwork and history; VN Library's Steam titles stay on VN Library. A Want to play game with the same AppID is linked to
/// its card (Installed / On Steam on its poster, Play through Steam / Install in Steam in Details); Want to play is never filled.
/// Keep on Game Shelf turns a view card into a saved one (then it has Game settings, Artwork, favorites, Play Next).
/// </summary>
public partial class MainWindow
{
    private readonly Dictionary<Guid, SteamShelfGame> _steamView = new();
    private readonly Dictionary<Guid, GameEntryMeta> _steamViewMeta = new();
    private SteamOwnedService? _steamOwnedSvc;
    private SteamOwnedState _steamOwnedState = SteamOwnedState.Ok;
    private string _steamViewNote = "";
    private DateTime? _steamOwnedFetched;
    private int _steamViewVer;
    private CancellationTokenSource? _steamRefresh;
    private SteamShelfMode _steamRefreshMode;
    private bool _steamViewBusy;
    private Button? _gsSteamButton;

    private SteamShelfMode SteamMode => SteamShelfView.Parse(S.Settings.GameSteamView);
    private string SteamShelfModeName => SteamShelfView.Name(SteamMode);
    private SteamShelfGame? SteamViewGame(Guid id) => _steamView.GetValueOrDefault(id);

    private SteamOwnedService SteamOwned => _steamOwnedSvc ??= new SteamOwnedService(S.Paths.Root, apiBase: DebugEnv("VNLIBRARY_DEBUG_STEAM_API") is { Length: > 0 } b ? b : null);

    /// <summary>The bar button beside Add a game (Game Shelf's Library), and the first refresh when a view is on.</summary>
    private void InitSteamView()
    {
        _gsSteamButton = GsBarButton(SteamButtonText(), "", "gssteam", () => OpenSteamViewSheet(_gsSteamButton!, null));
        _gsSteamButton.Height = 58; _gsSteamButton.Margin = new Thickness(14, 0, 0, 0);
        TvFilterBar.Children.Add(_gsSteamButton);
        _gsSteamButton.Visibility = GamesActive ? Visibility.Visible : Visibility.Collapsed;
        if (SteamMode != SteamShelfMode.Off) _ = ApplySteamViewAsync("startup");
    }

    private string SteamButtonText() => _steamViewBusy ? "Steam: updating…" : $"Steam: {SteamShelfModeName}";

    private void UpdateSteamButton()
    {
        if (_gsSteamButton is null) return;
        _gsSteamButton.Visibility = GamesActive ? Visibility.Visible : Visibility.Collapsed;
        if (_gsSteamButton.Content is StackPanel sp && sp.Children.OfType<TextBlock>().LastOrDefault() is { } t) t.Text = SteamButtonText();
        AutomationProperties.SetName(_gsSteamButton, $"Steam games: {SteamShelfModeName}");
    }

    /// <summary>Off / Installed / All owned, the key, and a refresh. The current mode is marked; a note says what All owned needs.</summary>
    private void OpenSteamViewSheet(FrameworkElement anchor, string? focusKey)
    {
        var mode = SteamMode;
        int inst = _steamView.Values.Count(g => g.Installed), owned = _steamView.Values.Count(g => !g.Installed);
        string ownedNote = !SteamOwned.HasKey ? "Needs a Steam Web API key"
            : _steamOwnedState != SteamOwnedState.Ok ? (_steamOwnedFetched is { } f ? $"Last list {f.ToLocalTime():d MMM HH:mm}" : "Not available")
            : mode == SteamShelfMode.Owned ? $"{owned} more, not installed" : "Installed + the rest of the account";
        var rows = new List<SheetRow>
        {
            new(null, false, "Off", mode == SteamShelfMode.Off, "Steam games off", () => SetSteamMode(SteamShelfMode.Off, "sheet")) { Glyph = "", Key = "off", SavedText = "Selected", Note = "Only saved cards" },
            new(null, false, "Installed", mode == SteamShelfMode.Installed, "Installed Steam games", () => SetSteamMode(SteamShelfMode.Installed, "sheet")) { Glyph = "", Key = "installed", SavedText = "Selected", Note = mode == SteamShelfMode.Installed ? $"{inst} shown" : "Play through Steam" },
            new(null, false, "All owned", mode == SteamShelfMode.Owned, "All owned Steam games", () => SetSteamMode(SteamShelfMode.Owned, "sheet")) { Glyph = "", Key = "owned", SavedText = "Selected", Note = ownedNote },
            new(null, false, SteamOwned.HasKey ? "Change Steam Web API key…" : "Enter Steam Web API key…", false, "Steam Web API key", () => AskSteamKey(anchor)) { Glyph = "", Key = "key", Note = "Kept on this PC only" },
        };
        if (mode != SteamShelfMode.Off) rows.Add(new(null, false, "Refresh Steam games", false, "Refresh Steam games", () => _ = ApplySteamViewAsync("Refresh")) { Glyph = "", Key = "refresh" });
        if (SteamOwned.HasKey) rows.Add(new(null, false, "Forget the key", false, "Forget the Steam Web API key", () => { SteamOwned.ForgetKey(); _steamOwnedState = SteamOwnedState.NoKey; Log.Info("Steam account: key forgotten"); if (SteamMode == SteamShelfMode.Owned) _ = ApplySteamViewAsync("key forgotten"); }) { Glyph = "", Key = "forget" });
        string sub = _steamViewNote.Length > 0 ? _steamViewNote : "Saved cards and Want to play stay as they are; these cards are only shown, not saved.";
        OpenTvSheet("Steam games in Game Shelf", sub, rows, anchor, "steam view", focusKey: focusKey ?? SteamShelfView.Setting(mode).ToLowerInvariant().Replace("owned", "owned"),
            onCancel: () => { if (anchor.IsVisible) PadNavigator.SetFocus(anchor); QueueTvHints(); }, width: Math.Clamp(TvLayoutWidth() - 200, 640, 1000), hintColumn: true);
    }

    private void SetSteamMode(SteamShelfMode mode, string how)
    {
        S.Settings.GameSteamView = SteamShelfView.Setting(mode);
        _settingsSave?.Stop(); _settingsSave?.Start();
        Log.Info($"Game Shelf: Steam games → {SteamShelfView.Name(mode)} ({how})");
        _ = ApplySteamViewAsync($"mode {SteamShelfView.Name(mode)}");
    }

    private void AskSteamKey(FrameworkElement anchor)
    {
        AskName("Steam Web API key", "", "Save", text =>
        {
            try
            {
                SteamOwned.SaveKey(text);
                Log.Info("Steam account: Web API key saved (DPAPI, this PC only)");
                _vm.SetStatus("Steam Web API key saved on this PC.");
                if (SteamMode != SteamShelfMode.Owned) SetSteamMode(SteamShelfMode.Owned, "key entered"); else _ = ApplySteamViewAsync("key entered");
            }
            catch (ArgumentException ex) { _vm.SetStatus(ex.Message, error: true); Log.Info("Steam account: the text entered isn't a Web API key"); }
        }, () => { if (anchor.IsVisible) PadNavigator.SetFocus(anchor); Log.Info("Steam account: key entry cancelled"); }, maxLength: 64, freeText: true, secret: true,
           note: (SteamOwned.HasKey ? "A key is saved on this PC; it isn't shown. Entering a new one replaces it. " : "")
                 + "Copy your key from steamcommunity.com/dev/apikey, then press Paste (or Ctrl+V). Done saves it; B or Esc cancels."); // v1.50
    }

    /// <summary>Scans (and for All owned, asks Steam), then shows the result: cards added, updated or taken away in place.</summary>
    private async Task ApplySteamViewAsync(string why)
    {
        var requested = SteamMode;
        if (_steamRefresh is not null && _steamRefreshMode == requested && why is not ("key entered" or "key forgotten")) return;
        _steamRefresh?.Cancel();
        var refresh = new CancellationTokenSource();
        _steamRefresh = refresh;
        _steamRefreshMode = requested;
        try { await RefreshSteamViewAsync(why, refresh.Token); }
        catch (OperationCanceledException) when (refresh.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (_steamRefresh == refresh) _vm.SetStatus("Steam games could not be refreshed.", error: true);
            Log.Warn($"Steam refresh failed ({ex.GetType().Name})");
        }
        finally
        {
            if (_steamRefresh == refresh)
            {
                _steamRefresh = null;
                _steamViewBusy = false;
                UpdateSteamButton();
            }
            refresh.Dispose();
        }
    }

    private async Task RefreshSteamViewAsync(string why, CancellationToken token)
    {
        int ver = ++_steamViewVer;
        var mode = SteamMode;
        _steamViewBusy = mode != SteamShelfMode.Off; UpdateSteamButton();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var probe = StartSteamViewProbe(sw);
        using var probeCancellation = probe is null ? default : token.Register(() => Dispatcher.BeginInvoke(probe.Stop));
        List<SteamApp> installed = new();
        SteamOwnedList? owned = null;
        var state = SteamOwnedState.Ok;
        bool fresh = false;
        string? root = null;
        if (mode != SteamShelfMode.Off)
        {
            var svc = SteamOwned;
            var debugInstalled = DebugEnv("VNLIBRARY_DEBUG_STEAM_ROOT");
            (installed, owned, state, fresh, root) = await Task.Run(async () =>
            {
                var r = debugInstalled is { Length: > 0 } d ? d : S.DetectSteamRoot();
                var apps = r is null ? new List<SteamApp>() : SteamLibraryScanner.Scan(r).Apps.ToList();
                SteamOwnedList? o = null; var st = SteamOwnedState.Ok; bool fr = false;
                if (mode == SteamShelfMode.Owned)
                    (o, st, fr) = await svc.RefreshAsync(SteamOwnedService.AccountId(r), token).ConfigureAwait(false);
                return (apps, o, st, fr, r);
            });
        }
        var fetchMs = sw.ElapsedMilliseconds;
        if (ver != _steamViewVer || token.IsCancellationRequested) { probe?.Stop(); return; }
        _steamOwnedState = mode == SteamShelfMode.Owned ? state : SteamOwnedState.Ok;
        _steamOwnedFetched = owned?.FetchedUtc;
        var vnApps = VnModels.Where(e => e.SteamAppId is int).Select(e => e.SteamAppId!.Value).ToList();
        var savedVms = GameVms.Where(v => !_steamView.ContainsKey(v.Id)).ToList();
        // Snapshot the identity fields before reading cached catalog metadata on the worker.
        var saved = savedVms.Select(v => new LibraryEntry { Id = v.Id, SteamAppId = v.Model.SteamAppId }).ToArray();
        var meta = _gdoc.Meta.Select(m => new GameEntryMeta { EntryId = m.EntryId, AlsoIds = m.AllIds().ToList() }).ToArray();
        var want = _gdoc.Want.Select(w => new GameWantItem { Id = w.Id }).ToArray();
        var catalog = S.Games;
        var wantInfo = new Dictionary<string, GameInfo?>();
        var result = mode == SteamShelfMode.Off ? new SteamShelfResult() : await Task.Run(() =>
            SteamShelfView.Build(mode, installed, owned?.Games, saved, meta, vnApps, want, id =>
            {
                if (!wantInfo.TryGetValue(id, out var info)) wantInfo[id] = info = catalog.ReadInfo(id);
                return info;
            }));
        if (ver != _steamViewVer || token.IsCancellationRequested) { probe?.Stop(); return; }
        // Cards can be saved or linked while Steam is responding.
        var coveredNow = GameVms.Where(v => !_steamView.ContainsKey(v.Id)).Select(v => v.Model.SteamAppId).OfType<int>().ToHashSet();
        foreach (var m in _gdoc.Meta)
            foreach (var id in m.AllIds())
                if (id.StartsWith("steam:", StringComparison.Ordinal) && int.TryParse(id.AsSpan(6), out int app)) coveredNow.Add(app);
        result.Shown.RemoveAll(g => coveredNow.Contains(g.AppId));
        var mergeMs = sw.ElapsedMilliseconds - fetchMs;
        ApplySteamViewResult(result, root, wantInfo);
        FinishSteamViewProbe(probe, sw, fetchMs, mergeMs);
        _steamViewNote = mode switch
        {
            SteamShelfMode.Off => "",
            SteamShelfMode.Installed => installed.Count == 0 && root is null ? "Steam wasn't found on this PC." : $"{result.Shown.Count} installed Steam game{(result.Shown.Count == 1 ? "" : "s")} shown; {result.CoveredBySaved.Count} already saved, {result.InVnLibrary.Count} on VN Library.",
            _ => (state == SteamOwnedState.Ok ? "" : SteamOwnedService.Explain(state) + (owned is not null ? $" Showing the list from {owned.FetchedUtc.ToLocalTime():d MMM HH:mm}." : "") + " ")
                 + $"{result.Shown.Count(g => g.Installed)} installed and {result.Shown.Count(g => !g.Installed)} not installed shown; {result.CoveredBySaved.Count} already saved, {result.InVnLibrary.Count} on VN Library.",
        };
        Log.Info($"Game Shelf: Steam games {SteamShelfView.Name(mode)} ({why}) in {sw.ElapsedMilliseconds} ms: {installed.Count} installed app(s) scanned"
            + (mode == SteamShelfMode.Owned ? $", account list {(owned is null ? "none" : $"{owned.Games.Count} game(s){(fresh ? " (fresh)" : $" (kept from {owned.FetchedUtc:u})")}")}, state {state}" : "")
            + $"; shown {result.Shown.Count} (installed {result.Shown.Count(g => g.Installed)}), covered by saved cards [{string.Join(",", result.CoveredBySaved.Order())}], VN Library {result.InVnLibrary.Count}"
            + $", Want to play linked [{string.Join(", ", result.Shown.Where(g => g.WantId is not null).Select(g => $"{g.AppId}→{g.WantId}"))}]");
        if (mode == SteamShelfMode.Owned && state != SteamOwnedState.Ok && why.StartsWith("mode", StringComparison.Ordinal)) _vm.SetStatus(SteamOwnedService.Explain(state));
    }

    private void ApplySteamViewResult(SteamShelfResult result, string? root, Dictionary<string, GameInfo?> wantInfo)
    {
        var want = result.Shown.ToDictionary(g => g.EntryId);
        var list = GamesActive ? null : _shelfGames;
        var current = GamesActive ? _vm.Entries.ToList() : _shelfGames.ToList();
        var known = current.ToDictionary(v => v.Id);
        int removed = 0, added = 0;
        foreach (var vm in current.Where(v => _steamView.ContainsKey(v.Id) && !want.ContainsKey(v.Id)).ToList())
        {
            current.Remove(vm);
            _steamView.Remove(vm.Id); _steamViewMeta.Remove(vm.Id); _queue.Remove(vm.Id);
            CancelSteamCover(vm);
            removed++;
        }

        foreach (var g in result.Shown)
        {
            var meta = new GameEntryMeta { EntryId = g.EntryId, CatalogId = g.WantId ?? $"steam:{g.AppId}", CatalogTitle = g.Name, AlsoIds = [$"steam:{g.AppId}"] };
            if (g.WantId is { } wid && wantInfo.GetValueOrDefault(wid) is { } wi) { meta.Year = wi.Year; meta.CatalogTitle = wi.Title; }
            _steamViewMeta[g.EntryId] = meta;
            if (known.TryGetValue(g.EntryId, out var u))
            {
                if (_steamView.TryGetValue(g.EntryId, out var old) && old.Installed != g.Installed)
                {
                    u.Model.SteamInstallDir = g.InstallPath; u.Model.SteamLibraryPath = g.LibraryPath; u.Refresh();
                }
                _steamView[g.EntryId] = g;
                continue;
            }
            _steamView[g.EntryId] = g;
            var entry = new LibraryEntry
            {
                Id = g.EntryId, Title = g.Name, ImportedTitle = g.Name, Edition = "Steam", Source = EntrySource.Steam, SteamAppId = g.AppId,
                SteamInstallDir = g.InstallPath, SteamLibraryPath = g.LibraryPath, RemapperEnabled = false,
            };
            var vm = new EntryViewModel(entry, deferArtwork: true);
            current.Add(vm);
            added++;
        }
        _steamArtworkRoot = root;
        if (added > 0 || removed > 0)
        {
            if (list is null) _vm.Entries.ReplaceAll(current);
            else { list.Clear(); list.AddRange(current); }
        }
        if (_vm.Selected is null || !_vm.Entries.Contains(_vm.Selected)) _vm.Selected = _vm.View.Cast<EntryViewModel>().FirstOrDefault();
        if (_vm.Selected is { } selected) RequestSteamCover(selected);
        if (GsPageShown && (added > 0 || removed > 0) && !GsDetailsOpen) RebuildGsKeepFocus();
        Log.Info($"Game Shelf: Steam view cards +{added} −{removed}; {_steamView.Count} shown (nothing saved to games.json)");
    }

    private DispatcherTimer? StartSteamViewProbe(System.Diagnostics.Stopwatch clock)
    {
        if (DebugEnv("VNLIBRARY_DEBUG_STEAM_TIMING") != "1") return null;
        long last = clock.ElapsedMilliseconds;
        long max = 0;
        var timer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(10) };
        timer.Tick += (_, _) =>
        {
            long now = clock.ElapsedMilliseconds;
            max = Math.Max(max, now - last);
            last = now;
            timer.Tag = max;
        };
        timer.Start();
        return timer;
    }

    private void FinishSteamViewProbe(DispatcherTimer? timer, System.Diagnostics.Stopwatch clock, long fetchMs, long mergeMs)
    {
        if (timer is null) return;
        long commit = clock.ElapsedMilliseconds;
        Dispatcher.BeginInvoke(() =>
        {
            timer.Stop();
            Log.Info($"Steam timing: scan/fetch/parse {fetchMs} ms; merge {mergeMs} ms; collection {commit - fetchMs - mergeMs} ms; total through layout {clock.ElapsedMilliseconds} ms; max input dispatcher interval {timer.Tag ?? 0} ms");
        }, DispatcherPriority.ApplicationIdle);
    }

    private string? _steamArtworkRoot;
    private readonly Dictionary<EntryViewModel, CancellationTokenSource> _steamCoverJobs = new();
    private readonly SemaphoreSlim _steamCoverGate = new(3);

    private void SteamCardArtworkAvailable(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: EntryViewModel vm }) RequestSteamCover(vm);
    }

    private void SteamCardArtworkUnloaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: EntryViewModel vm } && !ReferenceEquals(_vm.Selected, vm))
            CancelSteamCover(vm);
    }

    private void CancelSteamCover(EntryViewModel vm)
    {
        if (_steamCoverJobs.Remove(vm, out var job)) job.Cancel();
    }

    private void RequestSteamCover(EntryViewModel vm)
    {
        if (SteamViewGame(vm.Id) is not { } game || vm.Model.CoverFile is not null || _steamCoverJobs.ContainsKey(vm)) return;
        var job = new CancellationTokenSource();
        _steamCoverJobs.Add(vm, job);
        _ = LoadSteamCoverAsync(vm, game, job);
    }

    /// <summary>A card without Steam's cached art gets Steam's library capsule (600×900) into the game cache, three at a time.</summary>
    private async Task LoadSteamCoverAsync(EntryViewModel vm, SteamShelfGame game, CancellationTokenSource job)
    {
        int appId = game.AppId;
        var root = _steamArtworkRoot;
        var wantCover = game.WantId is { } id ? S.Paths.ResolveArt(GameWant(id)?.CoverFile) : null;
        var dir = S.Games.CacheDir($"steam:{appId}");
        var file = Path.Combine(dir, "cover.jpg");
        var catalog = S.Catalog;
        var token = job.Token;
        bool fixture = DebugEnv("VNLIBRARY_DEBUG_STEAM_API") is { Length: > 0 };
        bool timing = DebugEnv("VNLIBRARY_DEBUG_STEAM_TIMING") == "1";
        try
        {
            var art = await Task.Run(async () =>
            {
                await _steamCoverGate.WaitAsync(token).ConfigureAwait(false);
                try
                {
                    if (root is not null && SteamArtwork.FindCached(root, appId).Cover is { } cached) return cached;
                    if (wantCover is not null && File.Exists(wantCover)) return wantCover;
                    if (File.Exists(file)) return file;
                    if (fixture) return null;
                    Directory.CreateDirectory(dir);
                    var url = $"https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/{appId}/library_600x900_2x.jpg";
                    return await catalog.DownloadFileAsync(url, file, token).ConfigureAwait(false) ? file : null;
                }
                finally { _steamCoverGate.Release(); }
            });
            if (art is not null && !job.IsCancellationRequested)
            {
                vm.Model.CoverFile = art;
                vm.RefreshArtwork();
            }
            if (timing) Log.Info($"Steam artwork: AppID {appId} {(art is null ? "no local art" : "cover loaded")}");
        }
        catch (OperationCanceledException) when (job.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Steam artwork: AppID {appId} ({ex.GetType().Name})");
        }
        finally
        {
            if (_steamCoverJobs.GetValueOrDefault(vm) == job) _steamCoverJobs.Remove(vm);
            job.Dispose();
        }
    }

    /// <summary>Keep on Game Shelf: the view card becomes a saved card (same id; its AppID then covers it on every refresh).</summary>
    private void KeepSteamViewGame(EntryViewModel vm, string how)
    {
        if (!_steamView.Remove(vm.Id, out var g)) return;
        vm.Model.SteamOwnershipLinked = true;
        if (_steamViewMeta.Remove(vm.Id, out var meta)) { _gdoc.Meta.RemoveAll(m => m.EntryId == vm.Id); _gdoc.Meta.Add(meta); }
        if (g.WantId is { } w && GameWant(w) is { } item) item.EntryId = vm.Id;
        SaveGameShelf($"kept Steam {g.AppId}");
        Log.Info($"Game Shelf: Steam view card '{vm}' ({g.AppId}) kept as a saved card ({how})");
        _vm.SetStatus($"\"{vm.Title}\" is now a saved Game Shelf card.");
    }

    /// <summary>The Steam app this catalog game is, when the Steam view knows the account has it (installed or owned).</summary>
    private int? SteamAppFor(string id)
    {
        var apps = SteamShelfView.SteamIdsOf(id, S.Games.ReadInfo(id)).ToHashSet();
        return _steamView.Values.FirstOrDefault(g => apps.Contains(g.AppId))?.AppId;
    }

    /// <summary>Install in Steam: Steam's own install dialog for the app (steam://install/&lt;id&gt;). Nothing is installed by the launcher.</summary>
    private void InstallInSteam(int appId, string title, string how)
    {
        var uri = $"steam://install/{appId}";
        if (DryRunLaunch) { Log.Info($"Debug: Install in Steam not opened (VNLIBRARY_DEBUG_NO_LAUNCH): {uri} for '{title}' ({how})"); _vm.SetStatus($"Install in Steam: {title} (test run, Steam not opened)."); return; }
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri) { UseShellExecute = true });
            Log.Info($"Game Shelf: Install in Steam {uri} for '{title}' ({how})");
            _vm.SetStatus($"Steam is opening the install dialog for {title}.");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log.Error("Install in Steam failed", ex);
            _vm.SetStatus("Steam couldn't be opened. Is it installed?", error: true);
        }
    }

    /// <summary>X on a Steam view card: what makes sense for a card that isn't saved.</summary>
    private void OpenSteamViewCardSheet(EntryViewModel vm, FrameworkElement anchor, string part, Guid? rowId)
    {
        var g = _steamView[vm.Id];
        var restore = TvGameRestore(vm, part, rowId);
        var rows = new List<SheetRow>();
        if (g.Installed) rows.Add(new(null, false, "Play through Steam", false, "Play through Steam", () => Launch(vm, "Steam card menu")) { Glyph = MenuGlyphs.Play, Primary = true, Key = "play" });
        else rows.Add(new(null, false, "Install in Steam", false, "Install in Steam", () => InstallInSteam(g.AppId, vm.Title, "Steam card menu")) { Glyph = MenuGlyphs.Open, Primary = true, Key = "install" });
        rows.Add(new(null, false, "Details", false, "Details", () => OpenGsDetailsForEntry(vm, anchor, "Steam card menu")) { Glyph = MenuGlyphs.Details, Shortcut = ("Y", "I"), Key = "details" });
        rows.Add(new(null, false, "Keep on Game Shelf", false, "Keep on Game Shelf", () => KeepSteamViewGame(vm, "Steam card menu")) { Glyph = MenuGlyphs.Save, Key = "keep", Note = "Settings, artwork, favorites" });
        rows.Add(new(null, false, "Steam games…", false, "Steam games view", () => OpenSteamViewSheet(_gsSteamButton ?? anchor, null)) { Glyph = "", Key = "view", Note = SteamShelfModeName, Opens = true });
        OpenTvSheet(vm.Title, g.Installed ? "Steam · installed (shown by Steam games)" : "In your Steam library · not installed", rows, anchor, "steam card", onCancel: restore, width: TvMenuWidth);
    }
}
