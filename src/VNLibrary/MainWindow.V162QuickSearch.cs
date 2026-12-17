using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Games;
using VNLibrary.Core.Models;
using VNLibrary.Core.Steam;
using VNLibrary.Core.Vndb;
using VNLibrary.Services;
using VNLibrary.ViewModels;

namespace VNLibrary;

/// <summary>
/// v1.62 Quick Search (the header's Search on Library, both shelves): one field, results under it as you type, from the launcher (the
/// library and Want to read / Want to play, at once), the Steam store (title or AppID) and VNDB (VN Library: title, alternate names,
/// v-ids). Steam and VNDB are asked after a short pause; an answer for an older query is dropped, so fast typing or backspacing never
/// shows results for text that is no longer in the field; the focused result stays put while others arrive. A launcher entry linked
/// to the same Steam AppID or VNDB id is one row with its sources shown; different editions and uncertain matches stay separate rows.
/// A / Enter / a click opens the result's actions (nothing is added or launched by opening it); B / Esc goes back to the result or
/// closes the panel. Adds keep the query and the focus, and the row's status changes at once.
/// </summary>
public partial class MainWindow
{
    private sealed class QuickSearchState
    {
        public required bool Games { get; init; }
        public int Ticket;
        public CancellationTokenSource? Cts;
        public DispatcherTimer? Debounce;
        public string SteamFor = "", VndbFor = "";
        public List<SteamSearchHit>? Steam; public bool SteamBusy, SteamFailed;
        public List<DiscoverVn>? Vndb; public bool VndbBusy, VndbFailed;
        public HashSet<int> Owned = new(); public bool OwnedKnown;
        public Dictionary<int, SteamApp> Installed = new(); public string? Root;
        public DateTime OpenedUtc = DateTime.UtcNow;
        /// <summary>Decoded covers by URL / file (results re-render as sources answer).</summary>
        public Dictionary<string, Task<ImageSource?>> Covers = new();
        /// <summary>v1.64 the result Details was opened from and the list's scroll then: B from Details comes back to it.</summary>
        public string? ReturnKey; public double ReturnScroll;
    }

    private sealed record QsItem(string Key, string Kind, string Title, int Rank, EntryViewModel? Entry = null, WantToReadItem? Want = null, GameWantItem? GameWant = null,
        SteamSearchHit? Steam = null, DiscoverVn? Vn = null);

    private QuickSearchState? _qs;
    private LauncherPanel? _qsPanel;
    private const int QsDebounceMs = 350;

    private void OpenQuickSearch(FrameworkElement anchor, string how)
    {
        if (!_tv) return;
        if (TvSheetOpen) CloseTvSheet("Quick Search", null);
        bool games = GamesActive;
        var p = _qsPanel ??= BuildQuickSearchPanel(anchor);
        p.Anchor = anchor;
        // the last search comes back (same shelf, within ten minutes): reopening after Details finds the same results
        if (_qs is not { } st || st.Games != games || DateTime.UtcNow - st.OpenedUtc > TimeSpan.FromMinutes(10))
        {
            _qs?.Cts?.Cancel();
            st = _qs = new QuickSearchState { Games = games };
            p.Box.Text = "";
        }
        st.OpenedUtc = DateTime.UtcNow;
        p.Sub.Text = games ? "Game Shelf · Steam" : "VN Library · Steam · VNDB";
        p.Hint.Text = games ? "Search your games and Steam" : "Search your library, Steam and VNDB";
        p.Result.Text = "";
        p.Buttons.Children.Clear();
        p.Buttons.Children.Add(PanelButton("Close", "qsclose", () => CloseQuickSearch("Close button")));
        _ = LoadQsSteamStateAsync(st);
        RenderQuickSearch(st, null);
        ShowLauncherPanel(p, how);
        if (_tvPadPrompts && p.Box.Text.Length == 0) OpenOsk(p.Box, "Quick Search opened with the controller"); // the same path as Search VNDB
    }

    private LauncherPanel BuildQuickSearchPanel(FrameworkElement anchor)
    {
        var p = BuildLauncherPanel("Quick Search", "Search", "Quick Search", "Search", 1000, anchor);
        p.Title.Visibility = Visibility.Collapsed; // one prominent field: the destination line says where it looks
        p.EnterActivatesFirst = true;
        p.OnClose = how => CloseQuickSearch(how);
        p.OnActivate = (row, how) => OpenQsActions(row, how);
        p.OnQuery = () => { if (_qs is { } st) QsQueryChanged(st); };
        return p;
    }

    private void CloseQuickSearch(string how)
    {
        if (_qsPanel is not { } p) return;
        _qs?.Debounce?.Stop();
        HideLauncherPanel(p, how);
    }

    /// <summary>Ownership (the account's cached owned list) and this PC's installs, for the Steam rows' statuses.</summary>
    private async Task LoadQsSteamStateAsync(QuickSearchState st)
    {
        var svc = SteamOwned;
        var debugRoot = DebugEnv("VNLIBRARY_DEBUG_STEAM_ROOT");
        var (root, apps, owned) = await Task.Run(() =>
        {
            var r = debugRoot is { Length: > 0 } d ? d : S.DetectSteamRoot();
            var o = svc.LoadCached();
            if (r is null) return ((string?)null, new List<SteamApp>(), o);
            try { return (r, SteamLibraryScanner.Scan(r).Apps.ToList(), o); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or InvalidOperationException) { return (r, new List<SteamApp>(), o); }
        });
        if (_qs != st) return;
        st.Root = root;
        st.Installed = apps.GroupBy(a => a.AppId).ToDictionary(g => g.Key, g => g.First());
        st.OwnedKnown = owned is { Games.Count: > 0 };
        st.Owned = owned?.Games.Select(g => g.AppId).ToHashSet() ?? new();
        if (PanelOpen && ReferenceEquals(_panel, _qsPanel)) RenderQuickSearch(st, null);
        // v1.62 with a saved key, a missing or old list is refreshed (as Add from Steam does), so an owned edition shows as Owned
        if (!svc.HasKey || owned is { } oc && DateTime.UtcNow - oc.FetchedUtc < TimeSpan.FromHours(6)) return;
        try
        {
            var (list, state, _) = await Task.Run(() => svc.RefreshAsync(SteamOwnedService.AccountId(root), CancellationToken.None));
            if (_qs != st) return;
            if (list is { Games.Count: > 0 }) { st.Owned = list.Games.Select(g => g.AppId).ToHashSet(); st.OwnedKnown = true; }
            Log.Info($"Quick Search: account list {state}{(list is null ? ", none" : $", {list.Games.Count} game(s)")}");
            if (PanelOpen && ReferenceEquals(_panel, _qsPanel)) RenderQuickSearch(st, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Net.Http.HttpRequestException or OperationCanceledException) { Log.Info($"Quick Search: account list not refreshed ({ex.GetType().Name}); ownership stays as cached"); }
    }

    private void QsQueryChanged(QuickSearchState st)
    {
        var q = _qsPanel!.Box.Text.Trim();
        st.Ticket++;
        st.Cts?.Cancel();
        // the remote answers belong to the old text: gone at once (never shown for a query that is no longer typed)
        if (st.SteamFor != q) { st.Steam = null; st.SteamFailed = false; }
        if (st.VndbFor != q) { st.Vndb = null; st.VndbFailed = false; }
        st.SteamBusy = st.VndbBusy = q.Length >= 2;
        st.Debounce ??= MakeQsDebounce(st);
        st.Debounce.Stop();
        if (q.Length >= 2) st.Debounce.Start();
        RenderQuickSearch(st, null);
    }

    private DispatcherTimer MakeQsDebounce(QuickSearchState st)
    {
        var t = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(QsDebounceMs) };
        t.Tick += (_, _) => { t.Stop(); if (_qs == st) _ = RunQsRemoteAsync(st, _qsPanel!.Box.Text.Trim()); };
        return t;
    }

    /// <summary>Steam and VNDB for <paramref name="q"/>, both at once; each answer is used only while it is still the current text.</summary>
    private async Task RunQsRemoteAsync(QuickSearchState st, string q)
    {
        int ticket = st.Ticket;
        st.Cts?.Cancel();
        var cts = st.Cts = new CancellationTokenSource();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        bool Current() => _qs == st && st.Ticket == ticket && _qsPanel!.Box.Text.Trim() == q;
        Log.Info($"Quick Search: '{q}' → Steam{(st.Games ? "" : " and VNDB")} (ticket {ticket})");
        async Task SteamAsync()
        {
            List<SteamSearchHit>? hits;
            if (TitleMatch.SteamAppIdOf(q) is int app)
            {
                var info = await Task.Run(() => S.SteamStore.GetWithStateAsync(app, null, ct: cts.Token), cts.Token).ConfigureAwait(true);
                hits = info.Info is { Name: { Length: > 0 } n } ? [new SteamSearchHit(app, n, $"https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/{app}/capsule_sm_120.jpg")] : info.Failed ? null : [];
            }
            else hits = await Task.Run(() => S.SteamStore.SearchAsync(q, cts.Token), cts.Token).ConfigureAwait(true);
            if (!Current()) { Log.Info($"Quick Search: Steam answer for '{q}' (ticket {ticket}) dropped: the text changed"); return; }
            st.SteamFor = q; st.Steam = hits; st.SteamBusy = false; st.SteamFailed = hits is null;
            Log.Info($"Quick Search: Steam '{q}' → {(hits is null ? "unavailable" : $"{hits.Count}: {string.Join(" | ", hits.Take(6).Select(h => $"{h.AppId} {h.Name}"))}")} in {sw.ElapsedMilliseconds} ms");
            RenderQuickSearch(st, null);
        }
        async Task VndbAsync()
        {
            if (st.Games) { st.VndbBusy = false; return; }
            List<DiscoverVn>? found;
            try
            {
                await DebugVsNetwork(q, cts.Token);
                var (filter, sort) = VndbTitleSearch.Request(q);
                found = await S.Vndb.DiscoverAsync(filter, VndbDiscovery.VnFields, VndbTitleSearch.PageSize, cts.Token, sort, reverse: false);
            }
            catch (OperationCanceledException) when (!Current()) { return; }
            catch (Exception ex) when (ex is VndbException or System.Net.Http.HttpRequestException or OperationCanceledException or IOException) { Log.Warn($"Quick Search: VNDB '{q}' failed: {ex.Message}"); found = null; }
            if (!Current()) { Log.Info($"Quick Search: VNDB answer for '{q}' (ticket {ticket}) dropped: the text changed"); return; }
            st.VndbFor = q; st.Vndb = found; st.VndbBusy = false; st.VndbFailed = found is null;
            Log.Info($"Quick Search: VNDB '{q}' → {(found is null ? "unavailable" : $"{found.Count}: {string.Join(" | ", found.Take(6).Select(v => $"{v.Id} {v.Title}"))}")} in {sw.ElapsedMilliseconds} ms");
            RenderQuickSearch(st, null);
        }
        try { await Task.WhenAll(SteamAsync(), VndbAsync()); }
        catch (OperationCanceledException) { }
    }

    /// <summary>The results for the field's text: launcher entries now, Steam and VNDB as they arrive (merged with the entries they are).</summary>
    private List<QsItem> QsItems(QuickSearchState st, string q)
    {
        var items = new List<QsItem>();
        if (q.Length == 0) return items;
        int? qApp = TitleMatch.SteamAppIdOf(q);
        string? qVn = TitleMatch.VndbIdOf(q);
        int Best(string? title, params string?[] alts)
        {
            int best = -1;
            foreach (var t in new[] { title }.Concat(alts))
                if (!string.IsNullOrWhiteSpace(t) && TitleMatch.Rank(t, q) is var r and >= 0 && (best < 0 || r < best)) best = r;
            return best;
        }
        // the library (the active shelf; the Steam games view's cards are not saved, so they are left out)
        foreach (var vm in _vm.Entries.Where(e => !_steamView.ContainsKey(e.Id)))
        {
            int r = qApp is int a ? (vm.Model.SteamAppId == a ? 0 : -1) : qVn is { } v ? (string.Equals(vm.Model.VndbId, v, StringComparison.OrdinalIgnoreCase) ? 0 : -1)
                : Best(vm.Title, [vm.Model.ImportedTitle, vm.Model.Vndb?.Title, vm.Model.Vndb?.OriginalTitle, vm.Model.Vndb?.ReleaseTitle, .. vm.Model.Aliases ?? []]);
            if (r >= 0) items.Add(new QsItem($"qse{vm.Id:N}", "local", vm.Title, r, Entry: vm));
        }
        if (!st.Games)
            foreach (var w in Wishlist.Items())
            {
                int r = qApp is int a ? (w.SteamAppIds.Contains(a) ? 0 : -1) : qVn is { } v ? (string.Equals(w.VnId, v, StringComparison.OrdinalIgnoreCase) ? 0 : -1) : Best(w.Title, w.AltTitle);
                if (r >= 0 && !items.Any(i => i.Entry?.Model.VndbId is { } vid && string.Equals(vid, w.VnId, StringComparison.OrdinalIgnoreCase))) items.Add(new QsItem($"qsw{w.VnId}", "want", w.Title, r, Want: w));
            }
        else
            foreach (var w in _gdoc.Want)
            {
                int r = qApp is int a ? (w.Id == $"steam:{a}" ? 0 : -1) : Best(w.Title);
                if (r >= 0 && !items.Any(i => i.Entry is { } e && GameEntryFor(w.Id)?.Id == e.Id)) items.Add(new QsItem($"qsg{w.Id}", "gwant", w.Title, r, GameWant: w));
            }
        items = items.OrderBy(i => i.Rank).ThenBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase).Take(30).ToList();
        // Steam: an edition the launcher already has (the same AppID) is that row, not a second one
        if (st.SteamFor == q && st.Steam is { } hits)
            foreach (var h in hits.Take(12))
            {
                bool local = _vm.Entries.Any(e => !_steamView.ContainsKey(e.Id) && e.Model.SteamAppId == h.AppId)
                    || (!st.Games && Wishlist.Items().Any(w => w.SteamAppIds.Contains(h.AppId) && items.Any(i => i.Want == w)))
                    || (st.Games && _gdoc.Want.Any(w => w.Id == $"steam:{h.AppId}"));
                if (!local) items.Add(new QsItem($"qss{h.AppId}", "steam", h.Name, 10, Steam: h));
            }
        // VNDB: a work the launcher has (a card linked to it, or saved in Want to read) is that row
        if (st.VndbFor == q && st.Vndb is { } vns)
            foreach (var vn in vns.Take(12))
            {
                bool local = _vm.Entries.Any(e => string.Equals(e.Model.VndbId, vn.Id, StringComparison.OrdinalIgnoreCase)) || Wishlist.Contains(vn.Id);
                if (local && !items.Any(i => i.Want?.VnId == vn.Id || string.Equals(i.Entry?.Model.VndbId, vn.Id, StringComparison.OrdinalIgnoreCase)) && Wishlist.Get(vn.Id) is { } sw0)
                    items.Add(new QsItem($"qsw{sw0.VnId}", "want", sw0.Title, 10, Want: sw0)); // found by VNDB's own names (alternate titles)
                else if (!local) items.Add(new QsItem($"qsv{vn.Id}", "vndb", vn.Title, 20, Vn: vn));
            }
        return items;
    }

    private void RenderQuickSearch(QuickSearchState st, string? focusKey)
    {
        if (_qsPanel is not { } p || _qs != st) return;
        var keep = focusKey ?? (PadNavigator.FocusOf(this) is Button fb && p.List.IsAncestorOf(fb) ? fb.Tag as string : null);
        string q = p.Box.Text.Trim();
        var items = QsItems(st, q);
        p.List.Children.Clear();
        string? section = null;
        foreach (var it in items)
        {
            string sec = it.Kind switch { "steam" => "Steam store", "vndb" => "VNDB", _ => st.Games ? "Your games" : "Your library" };
            if (sec != section)
            {
                section = sec;
                var h = new TextBlock { Text = sec.ToUpperInvariant(), FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(8, p.List.Children.Count == 0 ? 0 : 14, 0, 6), Foreground = SourceBrush(it.Kind is "steam" ? "steam" : it.Kind is "vndb" ? "vndb" : "local") };
                p.List.Children.Add(h);
            }
            p.List.Children.Add(QsRow(st, it));
        }
        if (q.Length == 0)
            p.List.Children.Add(new TextBlock { Text = st.Games ? "Type a game's name, a Steam AppID or a store link." : "Type a title (any of its names), a Steam AppID, a store link or a VNDB id (v1234).", FontSize = 20, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8, 10, 8, 8), Foreground = Brushes.White });
        else if (items.Count == 0 && !st.SteamBusy && !st.VndbBusy)
            p.List.Children.Add(new TextBlock { Text = $"Nothing matches “{q}”{(st.SteamFailed || st.VndbFailed ? " in the sources that answered" : "")}.", FontSize = 20, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8, 10, 8, 8), Foreground = Brushes.White });
        // the sources' states: loading, a count, or unavailable (the others keep working)
        int nLocal = items.Count(i => i.Kind is "local" or "want" or "gwant");
        string Src(string name, bool busy, bool failed, int? n) => busy ? $"{name}: searching…" : failed ? $"{name}: couldn't be reached" : n is int c ? $"{name}: {c}" : $"{name}: —";
        p.Status.Text = q.Length < 2 ? (q.Length == 0 ? "" : $"{(st.Games ? "Your games" : "Library")}: {nLocal} · type one more letter for Steam{(st.Games ? "" : " and VNDB")}")
            : string.Join("  ·  ", new[] { $"{(st.Games ? "Your games" : "Library")}: {nLocal}", Src("Steam", st.SteamBusy, st.SteamFailed, st.SteamFor == q ? st.Steam?.Count : null), st.Games ? null : Src("VNDB", st.VndbBusy, st.VndbFailed, st.VndbFor == q ? st.Vndb?.Count : null) }.Where(x => x is not null));
        // the focused result stays focused while other results arrive
        if (keep is not null)
        {
            p.Root.UpdateLayout();
            if (FindPanelTag(p, keep) is { } again) { PadNavigator.SetFocus(again); PanelReveal(p, again); }
            else PanelFocus(p, (FrameworkElement?)PanelRows(p).FirstOrDefault() ?? p.Box);
        }
        QueueTvHints();
    }

    private Button QsRow(QuickSearchState st, QsItem it)
    {
        Func<Task<ImageSource?>>? Cached(string key, Func<Task<ImageSource?>>? make) => make is null ? null : () => st.Covers.TryGetValue(key, out var t) ? t : st.Covers[key] = make();
        var chips = new List<PanelChip>();
        string source, sourceKind, detail = "";
        Func<Task<ImageSource?>>? cover = null;
        bool portrait = true;
        switch (it.Kind)
        {
            case "local":
            {
                var m = it.Entry!.Model;
                source = st.Games ? "Game Shelf" : "VN Library"; sourceKind = "local";
                chips.Add(new("In library", "lib"));
                if (m.SteamAppId is int a)
                {
                    detail = $"Steam AppID {a}{(SteamEditions.Of(a) is { } ed ? $" · {ed.Label}" : "")}";
                    chips.Add(new(InstallCheck.Of(m) == InstallState.Installed ? "Installed" : "Not installed", InstallCheck.Of(m) == InstallState.Installed ? "ok" : "unknown"));
                    chips.Add(st.Owned.Contains(a) ? new("Owned", "ok") : new("Ownership unknown", "unknown"));
                }
                else if (!string.IsNullOrEmpty(m.Edition)) detail = m.Edition!;
                if (m.VndbId is { Length: > 0 } vid) chips.Add(new($"VNDB {vid}", "vndb"));
                if (_queue.Contains(it.Entry.Id)) chips.Add(new("In Play Next", "info"));
                var vm = it.Entry;
                cover = () => Task.FromResult(vm.Cover);
                break;
            }
            case "want":
            {
                var w = it.Want!;
                source = "Want to read"; sourceKind = "local";
                chips.Add(new("In Want to read", "lib"));
                chips.Add(new($"VNDB {w.VnId}", "vndb"));
                foreach (var a in w.SteamAppIds.Take(2)) chips.Add(new($"Steam {a}", "steam"));
                detail = string.Join(" · ", new[] { w.AltTitle, w.Released?.Length >= 4 ? w.Released[..4] : null }.Where(x => !string.IsNullOrEmpty(x)));
                cover = () => Task.Run(() => (ImageSource?)Wishlist.Cover(w, 120));
                break;
            }
            case "gwant":
            {
                var w = it.GameWant!;
                source = "Want to play"; sourceKind = "local";
                chips.Add(new("In Want to play", "lib"));
                if (w.Id.StartsWith("steam:", StringComparison.Ordinal)) chips.Add(new($"Steam {w.Id[6..]}", "steam"));
                detail = w.Year is int y ? y.ToString() : "";
                var file = w.CoverFile;
                cover = file is null ? null : () => Task.Run(() => (ImageSource?)Art.Load(S.Paths.ResolveArt(file), 120));
                break;
            }
            case "steam":
            {
                var h = it.Steam!;
                source = "Steam store"; sourceKind = "steam";
                detail = $"AppID {h.AppId}{(SteamEditions.Of(h.AppId) is { } ed ? $" · {ed.Label}" : "")}";
                chips.Add(st.Owned.Contains(h.AppId) ? new("Owned", "ok") : new(st.OwnedKnown ? "Not in your owned list" : "Ownership unknown", "unknown"));
                chips.Add(st.Installed.TryGetValue(h.AppId, out var ia) && ia.FullyInstalled ? new("Installed", "ok") : new("Not installed", "unknown"));
                chips.Add(new($"Not in {(st.Games ? "Game Shelf" : "VN Library")}", "info"));
                portrait = false;
                var tiny = h.Tiny;
                cover = tiny is null ? null : async () => await S.Screenshots.GetAsync(tiny) is { } path ? await Task.Run(() => (ImageSource?)Art.Load(path, 184)) : null;
                break;
            }
            default:
            {
                var vn = it.Vn!;
                source = "VNDB"; sourceKind = "vndb";
                chips.Add(new($"VNDB {vn.Id}", "vndb"));
                chips.Add(new("Not in VN Library", "info"));
                detail = string.Join(" · ", new[] { vn.AltTitle, vn.Released?.Length >= 4 ? vn.Released[..4] : null }.Where(x => !string.IsNullOrEmpty(x)));
                var img = vn.ImageUrl;
                cover = img is null || vn.ImageSexual > 1 ? null : async () => await S.Screenshots.GetAsync(img) is { } path ? await Task.Run(() => (ImageSource?)Art.Load(path, 120)) : null;
                break;
            }
        }
        var row = PanelRow(it.Key, source, sourceKind, it.Title, detail, chips, $"{it.Title}, {source}{(detail.Length > 0 ? $", {detail}" : "")}, {string.Join(", ", chips.Select(c => c.Text))}", cover: it.Kind == "local" ? cover : Cached(it.Key, cover), portrait: portrait);
        row.DataContext = it;
        row.Click += (_, _) => OpenQsActions(row, "click");
        return row;
    }

    /// <summary>A result's actions (a sheet over the panel; B returns to the same result). Nothing happens by opening it.</summary>
    private void OpenQsActions(Button row, string how)
    {
        if (_qs is not { } st || row.DataContext is not QsItem it || _qsPanel is not { } p) return;
        var rows = new List<SheetRow>();
        void Back() => Dispatcher.BeginInvoke(() => { if (_qs == st && PanelOpen) { RenderQuickSearch(st, it.Key); } }, DispatcherPriority.Loaded);
        string title = it.Title, sub;
        switch (it.Kind)
        {
            case "local":
            {
                var vm = it.Entry!;
                sub = $"In {(st.Games ? "Game Shelf" : "VN Library")}";
                rows.Add(new(null, false, "Open Details", false, $"Open Details of {vm.Title}", () => QsOpenDetails(() => { if (st.Games) OpenGsDetailsForEntry(vm, null, "Quick Search"); else OpenTvDetails(vm, "play", "Quick Search"); }, vm.Title, it.Key)) { Glyph = MenuGlyphs.Details, Key = "details", Primary = true });
                if (!_queue.Contains(vm.Id)) rows.Add(new(null, false, "Add to Play Next", false, "Add to Play Next", () => { AddToPlayNext(vm, "Quick Search"); p.Result.Text = $"“{vm.Title}” is next in Play Next."; Back(); }) { Glyph = MenuGlyphs.Queue, Key = "queue" });
                if (vm.Model.SteamAppId is int a) rows.Add(new(null, false, "Trailer & news", false, "Trailer and news", () => OpenStoreHub(new SteamMediaSubject(vm.Title, a, vm.Model.Demo?.FullSteamAppId, "Quick Search"), row, null)) { Glyph = "", Key = "media", Note = $"AppID {a}" });
                if (vm.Model.VndbId is { Length: > 0 } vid) QsVndbLinkRows(rows, vid, Back);
                break;
            }
            case "want":
            {
                var w = it.Want!;
                sub = "In Want to read";
                rows.Add(new(null, false, "Open Details", false, $"Open Details of {w.Title}", () => QsOpenDetails(() => QsOpenVnDetails(WantDdRow(w), st), w.Title, it.Key)) { Glyph = MenuGlyphs.Details, Key = "details", Primary = true });
                QsVndbLinkRows(rows, w.VnId, Back);
                break;
            }
            case "gwant":
            {
                var w = it.GameWant!;
                sub = "In Want to play";
                rows.Add(new(null, false, "Open Details", false, $"Open Details of {w.Title}", () => QsOpenDetails(() => OpenGsDetails(new GdSubject { Id = w.Id }, null, "Quick Search"), w.Title, it.Key)) { Glyph = MenuGlyphs.Details, Key = "details", Primary = true });
                break;
            }
            case "steam":
            {
                var h = it.Steam!;
                bool owned = st.Owned.Contains(h.AppId), inst = st.Installed.ContainsKey(h.AppId);
                sub = $"Steam AppID {h.AppId} · {(owned ? "owned" : st.OwnedKnown ? "not in your owned list" : "ownership unknown")} · {(inst ? "installed" : "not installed")}";
                rows.Add(new(null, false, $"Add to {(st.Games ? "Game Shelf" : "VN Library")}", false, $"Add {h.Name} to the library", () => QsAddSteam(st, h, it.Key)) { Glyph = MenuGlyphs.Save, Key = "add", Primary = true,
                    Note = inst ? "This PC's installed edition" : "A Steam card (nothing is downloaded or installed)" });
                if (st.Games) rows.Add(new(null, false, "Save to Want to play", false, "Save to Want to play", () => { SaveWantGame(new GameHit($"steam:{h.AppId}", h.Name, null, "On Steam", h.Tiny, true), null, "Quick Search"); p.Result.Text = $"Saved “{h.Name}” to Want to play."; Back(); }) { Glyph = MenuGlyphs.Save, Key = "want" });
                rows.Add(new(null, false, "Trailer & news", false, "Trailer and news", () => OpenStoreHub(new SteamMediaSubject(h.Name, h.AppId, null, "Quick Search"), row, null)) { Glyph = "", Key = "media" });
                rows.Add(new(null, false, "Open the store page", false, "Open the Steam store page", () => OpenSteamUrl($"https://store.steampowered.com/app/{h.AppId}/", "store page (Quick Search)")) { Glyph = MenuGlyphs.Open, Key = "store", Note = "Opens outside VN Library" });
                break;
            }
            default:
            {
                var vn = it.Vn!;
                sub = $"VNDB {vn.Id}";
                var drow = new Views.DiscoverRow { Result = new DiscoverResult(vn, 0, "", LibraryEditionsOf(vn.Id).Count > 0), IsSaved = Wishlist.Contains(vn.Id) };
                rows.Add(new(null, false, "Save to Want to read", false, $"Save {vn.Title} to Want to read", () =>
                {
                    Wishlist.SaveFound(vn, "Quick Search");
                    _ = FetchDdSavedAsync(vn.Id);
                    p.Result.Text = $"Saved “{vn.Title}” to Want to read.";
                    Log.Info($"Quick Search: {vn.Id} '{vn.Title}' saved to Want to read");
                    Back();
                }) { Glyph = MenuGlyphs.Save, Key = "want", Primary = true });
                rows.Add(new(null, false, "Open Details", false, $"Open Details of {vn.Title}", () => QsOpenDetails(() => QsOpenVnDetails(drow, st), vn.Title, it.Key)) { Glyph = MenuGlyphs.Details, Key = "details" });
                QsVndbLinkRows(rows, vn.Id, Back);
                break;
            }
        }
        Log.Info($"Quick Search: actions for '{it.Title}' ({it.Kind}, {how}): {string.Join(", ", rows.Select(r => r.Label))}");
        OpenTvSheet(title, sub, rows, row, "quick search actions", back: Back, onCancel: () => { if (_qs == st && PanelOpen && row.IsVisible) PanelFocus(p, row); else Back(); },
            width: Math.Clamp(TvLayoutWidth() - 400, 600, 880));
    }

    private void QsVndbLinkRows(List<SheetRow> rows, string vnId, Action back)
    {
        string url = $"https://vndb.org/{vnId}";
        rows.Add(new(null, false, "Open on VNDB", false, "Open on VNDB", () => WantOpenUrl(url, "vndb.org")) { Glyph = MenuGlyphs.Open, Key = "vndb", Note = url });
        rows.Add(new(null, false, "Copy VNDB link", false, "Copy VNDB link", () =>
        {
            var where = ClipboardSink.SetText(S.Paths.Root, url);
            Log.Info($"Quick Search: VNDB link {url} copied ({(where == "clipboard" ? "clipboard" : Path.GetFileName(where))})");
            if (_qsPanel is { } p) p.Result.Text = $"Copied {url}";
            back();
        }) { Glyph = "", Key = "copy" });
    }

    /// <summary>Details opens over the library; the panel steps aside (the search comes back with Search).</summary>
    private void QsOpenDetails(Action open, string title, string? key = null)
    {
        if (TvSheetOpen) CloseTvSheet("Open Details", null); // v1.64 nothing of the search is left over Details
        if (OskOpen) CloseOsk(keep: true, "Open Details");
        if (_qs is { } st) { st.ReturnKey = key; st.ReturnScroll = _qsPanel?.Scroll.VerticalOffset ?? 0; }
        if (_qsPanel is { } p) { p.Root.Visibility = Visibility.Collapsed; if (ReferenceEquals(_panel, p)) _panel = null; }
        Log.Info($"Quick Search: Details of '{title}' (the search, result {key ?? "?"} and scroll {_qs?.ReturnScroll:0} are kept for B)");
        open();
    }

    /// <summary>v1.64 B from Details: Quick Search again on the result it was opened from, at the same scroll.</summary>
    private void QsBackFromDetails(QuickSearchState st)
    {
        if (_qsPanel is not { } p || _qs != st) { EnsureTvFocus(); return; }
        OpenQuickSearch(p.Anchor, "back from Details");
        if (st.ReturnKey is not { } key) return;
        RenderQuickSearch(st, key);
        p.Root.UpdateLayout();
        p.Scroll.ScrollToVerticalOffset(st.ReturnScroll);
        if (FindPanelTag(p, key) is { } row) { PadNavigator.SetFocus(row); PanelReveal(p, row); p.LastRow = row; }
        Log.Info($"Quick Search: back from Details on {key} → {PadNavigator.DescribeFocus(this)}, scroll {p.Scroll.VerticalOffset:0}");
        QueueTvHints();
    }

    private void QsOpenVnDetails(Views.DiscoverRow row, QuickSearchState st)
    {
        _ddStandalone = true;
        _ddReturn = () => QsBackFromDetails(st);
        // v1.64 the title card shows the cover the result showed (its downloaded file, decoded at the card's size); 1.62–1.63 gave the row
        // no cover, so the card showed the title text. A saved title's own poster (Want to read) is kept when it has one.
        if (row.Cover is null && row.Result.Vn is { ImageUrl: { Length: > 0 } url } dv && dv.ImageSexual <= 1)
        {
            var target = row;
            _ = Task.Run(async () => await S.Screenshots.GetAsync(url) is { } path ? Art.Load(path, 460) : null).ContinueWith(t =>
            {
                if (t.IsCompletedSuccessfully && t.Result is { } img && target.Cover is null) { target.Cover = img; Log.Info($"Quick Search: Details title card for {dv.Id} uses the result's cover ({img.Width:0}x{img.Height:0})"); }
                else if (!t.IsCompletedSuccessfully || t.Result is null) Log.Info($"Quick Search: Details title card for {dv.Id}: no usable cover (the title text stays)");
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }
        _ddTrail.Clear();
        _ddList = [row]; _ddIndex = 0; _ddOrder = [0]; _ddWant = false;
        OpenDdPage();
        Dispatcher.BeginInvoke(FocusDdActions, DispatcherPriority.Loaded);
    }

    /// <summary>Add a Steam result: the same import as Add from Steam (this PC's installed edition, else a card with its AppID); the
    /// query and focus stay, and the row becomes the library's own row at once.</summary>
    private void QsAddSteam(QuickSearchState st, SteamSearchHit h, string key)
    {
        if (st.Games != GamesActive || _qsPanel is not { } p) return;
        var existing = SteamImportRules.SteamAppIds(_vm.Entries.Where(x => !_steamView.ContainsKey(x.Id)).Select(x => x.Model));
        if (existing.Contains(h.AppId)) { p.Result.Text = $"“{h.Name}” is already in {(st.Games ? "Game Shelf" : "VN Library")}."; RenderQuickSearch(st, key); return; }
        var added = ImportSteamApps(st.Games, [h.AppId], st.Installed, st.Root, existing, _ => h.Name, "Quick Search");
        Log.Info($"Quick Search: Add {h.AppId} '{h.Name}' → {(added.Count > 0 ? $"added as '{added[0].Title}' ({(st.Installed.ContainsKey(h.AppId) ? "installed edition" : "Steam card, not installed")})" : "not added")}");
        p.Result.Text = added.Count > 0 ? $"Added “{h.Name}” to {(st.Games ? "Game Shelf" : "VN Library")}." : $"“{h.Name}” couldn't be added.";
        if (added.Count > 0) { RefreshTvLists("Quick Search"); Cue(UiCue.Confirm, "Quick Search add"); }
        Dispatcher.BeginInvoke(() => RenderQuickSearch(st, added.Count > 0 ? $"qse{added[0].Id:N}" : key), DispatcherPriority.Loaded);
    }
}
