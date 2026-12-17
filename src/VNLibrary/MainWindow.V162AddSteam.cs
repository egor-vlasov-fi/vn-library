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
using VNLibrary.Services;
using VNLibrary.ViewModels;

namespace VNLibrary;

/// <summary>
/// v1.62 Add from Steam: a compact overlay inside the launcher (both libraries) that replaces the long Import from Steam sheet in TV
/// Mode. Same data and the same import as before (<see cref="SteamLibraryScanner"/> for this PC, <see cref="SteamOwnedService"/> for
/// the account's owned list, <see cref="ImportSteamApps"/> for the cards), in one simple flow: type to narrow (partial words, an
/// AppID or a store link), tick one or more games (ticking never imports), press Add once. Owned and Installed are separate facts,
/// each shown only from its own evidence: Installed from the Steam library folders on this PC, Owned from the account's list. When
/// that list can't be read (no key, private profile, Steam unreachable) ownership is "unknown" — never "Not owned" — and the
/// installed games stay usable. Games already in the active library show "In library" (same AppID or the card's own ids) and can't be
/// ticked; a failed add keeps its tick for a retry. B / Esc closes to the control that opened it.
/// </summary>
public partial class MainWindow
{
    private sealed class AddSteamState
    {
        /// <summary>v1.64 the shelf the games go to (the selector in the title row; starts on the shelf that opened the importer).</summary>
        public required Shelf Dest { get; set; }
        public bool Games => Dest == Shelf.Games;
        public required string How { get; init; }
        /// <summary>v1.64 AppIDs on the other shelf (shown as a note on the row: it can be moved from its game menu).</summary>
        public HashSet<int> OtherShelf = new();
        /// <summary>v1.64 rows rendered so far (more come in below as you go down or scroll); the full filtered list is <see cref="Shown"/>.</summary>
        public int Limit = AddSteamPage;
        public List<AddSteamItem> Shown = new();
        public string? ShownKey;
        public bool TagsLoading;
        public Task? TagsTask;
        public Action<List<EntryViewModel>>? Done { get; init; }
        public string? Root;
        public Dictionary<int, SteamApp> Installed = new();
        public List<SteamOwnedGame>? Owned;
        public SteamOwnedState OwnedState = SteamOwnedState.Ok;
        public bool OwnedLoading, Scanning = true;
        public DateTime? OwnedFetched;
        public HashSet<int> Existing = new();
        public HashSet<int> Selected = new();
        public Dictionary<int, string> Names = new();
        public Dictionary<int, string> Failed = new();
        public int AddedCount;
        public string Filter = "All";
        public (int App, string? Name, bool Done)? Lookup;
        public CancellationTokenSource Cancel = new();
        public int Version;
        /// <summary>Decoded covers by AppID: a re-render while typing reuses them (no decode per keystroke).</summary>
        public Dictionary<int, Task<ImageSource?>> Covers = new();
    }

    private sealed record AddSteamItem(int AppId, string Name, bool Installed, bool? Owned, SteamApp? App);

    private AddSteamState? _addSteam;
    private LauncherPanel? _addSteamPanel;
    /// <summary>v1.64 rows rendered per batch (1.62–1.63 rendered the first 60 only: "showing 60 of 409", the list stopped around C).</summary>
    private const int AddSteamPage = 60;

    /// <summary>Opens Add from Steam for the active library (the header's Steam button, Add menus, Link a copy, Want to read's import).
    /// <paramref name="preselect"/>: an AppID ticked and searched for; <paramref name="done"/>: called with the cards added (the
    /// overlay then closes, so the flow that opened it continues).</summary>
    private void OpenAddFromSteam(FrameworkElement anchor, string how, int? preselect = null, Action<List<EntryViewModel>>? done = null)
    {
        if (!_tv) return;
        if (TvSheetOpen) CloseTvSheet("Add from Steam", null);
        _addSteam?.Cancel.Cancel();
        bool games = GamesActive;
        var st = new AddSteamState { Dest = _shelf, How = how, Done = done };
        _addSteam = st;
        var p = _addSteamPanel ??= BuildAddSteamPanel(anchor);
        p.Anchor = anchor;
        p.Box.Text = preselect is int pre ? pre.ToString() : "";
        p.Result.Text = "";
        if (preselect is int ps) { st.Selected.Add(ps); }
        SetAddSteamDest(st, _shelf, null);
        st.Selected.ExceptWith(st.Existing);
        RenderAddSteam(st, focusFirst: false);
        ShowLauncherPanel(p, how);
        _ = LoadAddSteamAsync(st);
    }

    /// <summary>v1.64 the destination shelf: what counts as "already there" follows it; the query and the ticks stay.</summary>
    private void SetAddSteamDest(AddSteamState st, Shelf dest, string? how)
    {
        st.Dest = dest;
        if (dest == _shelf)
        {
            // the existing library: never twice (the same AppID, or a Game Shelf card's own steam: ids)
            var saved = _vm.Entries.Where(x => !_steamView.ContainsKey(x.Id)).ToList();
            // v1.62 any card linked to the AppID counts (a local install of the Steam edition too, e.g. Subarashiki Hibi / CLANNAD), as in Quick Search
            st.Existing = saved.Select(x => x.Model.SteamAppId).OfType<int>().Where(a => a > 0).ToHashSet();
            if (dest == Shelf.Games)
                foreach (var m in _gdoc.Meta)
                    if (saved.FirstOrDefault(v => v.Id == m.EntryId) is { } owner && !HasNoLaunch(owner.Model))
                        foreach (var id in m.AllIds())
                            if (id.StartsWith("steam:", StringComparison.Ordinal) && int.TryParse(id.AsSpan(6), out int a)) st.Existing.Add(a);
        }
        else st.Existing = ShelfSteamIds(dest);
        st.OtherShelf = ShelfSteamIds(dest == Shelf.Games ? Shelf.Vn : Shelf.Games);
        if (_addSteamPanel is { } p)
        {
            p.Sub.Text = st.Done is null ? "Add to" : $"To {ShelfNames.Name(dest)}";
            p.Head.Children.Clear();
            p.Head.Visibility = st.Done is null ? Visibility.Visible : Visibility.Collapsed; // a flow that opened it (Link a copy) adds to the shown shelf
            if (st.Done is null)
                foreach (var sh in new[] { Shelf.Vn, Shelf.Games })
                {
                    var b = PanelChipButton(ShelfNames.Name(sh), sh == Shelf.Games ? "asdest-games" : "asdest-vn", sh == dest, () =>
                    {
                        if (_addSteam != st || st.Dest == sh) return;
                        SetAddSteamDest(st, sh, "selector");
                        RenderAddSteam(st, focusFirst: false, focusTag: sh == Shelf.Games ? "asdest-games" : "asdest-vn");
                    });
                    b.Height = 42; b.FontSize = 18; b.Padding = new Thickness(16, 0, 16, 0); b.Margin = new Thickness(8, 0, 0, 0);
                    AutomationProperties.SetName(b, $"Add to {ShelfNames.Name(sh)}{(sh == dest ? " (selected)" : "")}");
                    p.Head.Children.Add(b);
                }
        }
        if (how is not null)
            Log.Info($"Add from Steam: destination {ShelfNames.Name(dest)} ({how}); {st.Existing.Count} AppID(s) already there, {st.OtherShelf.Count} on the other shelf; {st.Selected.Count} checked kept, query '{_addSteamPanel?.Box.Text}'");
    }

    private LauncherPanel BuildAddSteamPanel(FrameworkElement anchor)
    {
        var p = BuildLauncherPanel("Add from Steam", "Add from Steam", "Search your Steam games", "Search by name or AppID", 1040, anchor);
        p.Chips.Visibility = Visibility.Visible;
        p.ChipsCycle = true;
        p.OnClose = how => CloseAddFromSteam(how);
        p.OnActivate = (row, how) => ToggleAddSteamRow(row, how);
        p.OnToggle = (row, how) => ToggleAddSteamRow(row, how);
        p.OnMenu = how => AddSteamShortcut(how);
        p.OnQuery = () => { if (_addSteam is { } st) { st.Lookup = null; RenderAddSteam(st, focusFirst: false); } };
        p.OnMore = () => _addSteam is { } st && AddSteamMore(st, "down / scroll");
        return p;
    }

    /// <summary>Reads this PC's Steam libraries and the account's owned list (cached first, then refreshed) behind the open overlay.</summary>
    private async Task LoadAddSteamAsync(AddSteamState st)
    {
        var debugRoot = DebugEnv("VNLIBRARY_DEBUG_STEAM_ROOT");
        var svc = SteamOwned;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var (root, apps, cached) = await Task.Run(() =>
        {
            var r = debugRoot is { Length: > 0 } d ? d : S.DetectSteamRoot();
            var c = svc.LoadCached();
            if (r is null) return ((string?)null, new List<SteamApp>(), c);
            try { return (r, SteamLibraryScanner.Scan(r).Apps.ToList(), c); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or InvalidOperationException) { Log.Warn($"Add from Steam: scan failed ({ex.Message})"); return (r, new List<SteamApp>(), c); }
        });
        if (_addSteam != st) return;
        st.Root = root; st.Scanning = false;
        foreach (var a in apps) st.Installed.TryAdd(a.AppId, a);
        if (cached is { Games.Count: > 0 }) { st.Owned = cached.Games; st.OwnedFetched = cached.FetchedUtc; }
        st.OwnedState = svc.HasKey ? SteamOwnedState.Ok : SteamOwnedState.NoKey;
        st.OwnedLoading = svc.HasKey;
        Log.Info($"Add from Steam ({st.How}) for {(st.Games ? "Game Shelf" : "VN Library")}: {apps.Count(a => !a.IsTool)} installed game(s) in {root ?? "(Steam not found)"} ({apps.Count(a => a.IsTool)} tools hidden), owned list {(cached is null ? "not cached" : $"cached ({cached.Games.Count}, {cached.FetchedUtc:yyyy-MM-dd HH:mm} UTC)")}, key {(svc.HasKey ? "saved" : "none")}; {st.Existing.Count} AppID(s) already in the library; {sw.ElapsedMilliseconds} ms");
        RenderAddSteam(st, focusFirst: false);
        _ = LoadAddSteamTagsAsync(st); // v1.64 the Visual Novels filter (cached tags at once, the rest behind the open importer)
        if (!svc.HasKey) return;
        try
        {
            var (list, state, fresh) = await Task.Run(() => svc.RefreshAsync(SteamOwnedService.AccountId(root), st.Cancel.Token));
            if (_addSteam != st) return;
            st.OwnedLoading = false; st.OwnedState = state;
            if (list is not null && (list.Games.Count > 0 || st.Owned is null)) { st.Owned = list.Games; st.OwnedFetched = list.FetchedUtc; }
            Log.Info($"Add from Steam: account list {state}{(list is null ? ", none" : $", {list.Games.Count} game(s){(fresh ? " (fresh)" : " (kept)")}")} in {sw.ElapsedMilliseconds} ms");
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Net.Http.HttpRequestException) { if (_addSteam != st) return; st.OwnedLoading = false; st.OwnedState = SteamOwnedState.Unreachable; }
        RenderAddSteam(st, focusFirst: false);
        if (st.TagsTask is { IsCompleted: false } running) { try { await running; } catch (OperationCanceledException) { return; } }
        if (_addSteam == st) _ = LoadAddSteamTagsAsync(st); // games the fresh account list added
    }

    private List<AddSteamItem> AddSteamItems(AddSteamState st)
    {
        var owned = st.Owned?.Where(g => g.AppId > 0).GroupBy(g => g.AppId).ToDictionary(g => g.Key, g => g.First());
        var map = new Dictionary<int, AddSteamItem>();
        foreach (var a in st.Installed.Values.Where(a => !a.IsTool || st.Selected.Contains(a.AppId)))
            map[a.AppId] = new AddSteamItem(a.AppId, a.Name, a.FullyInstalled || a.InstallFolderExists, owned?.ContainsKey(a.AppId) == true ? true : null, a);
        if (owned is not null)
            foreach (var g in owned.Values)
                if (!map.ContainsKey(g.AppId)) map[g.AppId] = new AddSteamItem(g.AppId, string.IsNullOrWhiteSpace(g.Name) ? $"Steam app {g.AppId}" : g.Name.Trim(), false, true, null);
        if (st.Lookup is { App: var la } lk && !map.ContainsKey(la)) map[la] = new AddSteamItem(la, lk.Name ?? $"Steam app {la}", false, null, null);
        foreach (var n in st.Names) if (!map.ContainsKey(n.Key) && st.Selected.Contains(n.Key)) map[n.Key] = new AddSteamItem(n.Key, n.Value, false, null, null); // ticked from a lookup earlier
        return map.Values.ToList();
    }

    private void RenderAddSteam(AddSteamState st, bool focusFirst, string? focusTag = null)
    {
        if (_addSteamPanel is not { } p || _addSteam != st) return;
        int ver = ++st.Version;
        var keep = focusTag ?? (PadNavigator.FocusOf(this) is Button fb && (p.List.IsAncestorOf(fb) || p.Chips.IsAncestorOf(fb) || p.Buttons.IsAncestorOf(fb) || p.Head.IsAncestorOf(fb)) ? fb.Tag as string : null);
        string q = p.Box.Text.Trim();
        int? qApp = TitleMatch.SteamAppIdOf(q);
        var all = AddSteamItems(st);
        bool ownedKnown = st.Owned is not null;
        RenderAddSteamChips(st, all);
        // v1.64 the whole filtered inventory, searched before any display limit (title words or an exact AppID); rows come in batches
        var shown = all.Where(i => AddSteamFilterHas(st, i))
            .Select(i => (i, r: qApp is int qa ? (i.AppId == qa ? 0 : -1) : TitleMatch.Rank(i.Name, q, i.AppId)))
            .Where(x => x.r >= 0).OrderBy(x => x.r).ThenBy(x => x.i.Name, StringComparer.CurrentCultureIgnoreCase).Select(x => x.i).ToList();
        string key = $"{st.Filter}|{q}";
        bool sameList = key == st.ShownKey;
        if (!sameList) st.Limit = AddSteamPage; // a new query or filter starts at the top again
        st.Shown = shown; st.ShownKey = key;
        // an exact AppID (typed or from a store link) that neither list has: look it up on the store (name only; ownership unknown)
        if (qApp is int lookApp && shown.Count == 0 && st.Lookup?.App != lookApp && st.Filter == "All")
        {
            st.Lookup = (lookApp, null, false);
            _ = Task.Run(() => S.SteamStore.GetAsync(lookApp, null)).ContinueWith(t => Dispatcher.BeginInvoke(() =>
            {
                if (_addSteam != st || st.Lookup?.App != lookApp) return;
                st.Lookup = (lookApp, t.IsCompletedSuccessfully ? t.Result?.Name : null, true);
                Log.Info($"Add from Steam: AppID {lookApp} looked up on the store: {(st.Lookup?.Name ?? "no store page / unavailable")}");
                RenderAddSteam(st, focusFirst: false);
            }), TaskScheduler.Default);
        }
        double scrollWas = p.Scroll.VerticalOffset;
        p.List.Children.Clear();
        foreach (var it in shown.Take(st.Limit)) p.List.Children.Add(AddSteamRow(st, it, ownedKnown));
        if (st.Lookup is { Done: false } && shown.Count == 0)
            p.List.Children.Add(new TextBlock { Text = $"Looking up AppID {st.Lookup?.App} on the Steam store…", FontSize = 20, Margin = new Thickness(8, 12, 8, 12), Foreground = Brushes.White });
        else if (shown.Count == 0 && !st.Scanning)
            p.List.Children.Add(new TextBlock { Text = q.Length > 0 ? $"No Steam games match “{q}”{(st.Filter != "All" ? $" in {AddSteamFilterName(st.Filter)}" : "")}." : st.Filter == "Owned" && !ownedKnown ? "Your account's owned list isn't available, so no game can be shown as owned." : st.Filter == "VN" && st.TagsLoading ? "Reading Steam's tags for your games…" : st.Filter == "VN" ? "None of your games has Steam's Visual Novel tag (games whose tags couldn't be read are under All)." : "No Steam games to show.", FontSize = 20, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8, 12, 8, 12), Foreground = Brushes.White });
        RenderAddSteamFoot(st);
        // focus: kept on the same control when it is still there (a re-render never drops it); the list keeps its scroll position
        p.Root.UpdateLayout();
        if (sameList && !focusFirst) p.Scroll.ScrollToVerticalOffset(scrollWas);
        if (keep is not null && FindPanelTag(p, keep) is { } again) { PadNavigator.SetFocus(again); if (p.List.IsAncestorOf(again)) PanelReveal(p, again); }
        else if (focusFirst && PanelRows(p).FirstOrDefault() is { } first) PanelFocus(p, first);
        else if (keep is not null && keep.StartsWith("asr", StringComparison.Ordinal)) PanelFocus(p, (FrameworkElement?)PanelRows(p).FirstOrDefault() ?? p.Box); // the row left the list (filter)
        else if (keep is not null) PanelFocus(p, p.Box);
        QueueTvHints();
        _ = ver;
    }

    private bool AddSteamFilterHas(AddSteamState st, AddSteamItem i) => st.Filter switch
    {
        "Owned" => i.Owned == true,
        "Installed" => i.Installed,
        "VN" => S.SteamStore.IsVisualNovel(i.AppId) == true, // v1.64 Steam's Visual Novel tag; unknown tags stay under All
        _ => true,
    };

    private static string AddSteamFilterName(string f) => f == "VN" ? "Visual Novels" : f;

    /// <summary>v1.64 the filter chips (All / Owned / Installed / Visual Novels). Rebuilt alone when the tags arrive, focus kept on its chip.</summary>
    private void RenderAddSteamChips(AddSteamState st, List<AddSteamItem>? all = null)
    {
        if (_addSteamPanel is not { } p) return;
        all ??= AddSteamItems(st);
        string? onChip = PadNavigator.FocusOf(this) is Button cf && p.Chips.IsAncestorOf(cf) ? cf.Tag as string : null;
        bool ownedKnown = st.Owned is not null;
        int nOwned = all.Count(i => i.Owned == true), nInst = all.Count(i => i.Installed), nVn = all.Count(i => S.SteamStore.IsVisualNovel(i.AppId) == true);
        p.Chips.Children.Clear();
        foreach (var (key, label) in new[] { ("All", $"All  {all.Count}"), ("Owned", ownedKnown ? $"Owned  {nOwned}" : "Owned  ?"), ("Installed", $"Installed  {nInst}"), ("VN", st.TagsLoading ? $"Visual Novels  {nVn}…" : $"Visual Novels  {nVn}") })
        {
            var chip = PanelChipButton(label, $"asf-{key}", st.Filter == key, () => { st.Filter = key; Log.Info($"Add from Steam: filter {AddSteamFilterName(key)}"); RenderAddSteam(st, focusFirst: false, focusTag: $"asf-{key}"); });
            if (key == "VN") AutomationProperties.SetHelpText(chip, "Games with Steam's Visual Novel tag. Games whose tags aren't known stay under All.");
            p.Chips.Children.Add(chip);
        }
        if (onChip is not null && FindPanelTag(p, onChip) is { } back) { p.Root.UpdateLayout(); PadNavigator.SetFocus(back); }
    }

    /// <summary>One game's row (cover from the cache, decoded once per open and only for rows that are shown).</summary>
    private Button AddSteamRow(AddSteamState st, AddSteamItem it, bool ownedKnown)
    {
        bool inLib = st.Existing.Contains(it.AppId), on = st.Selected.Contains(it.AppId), other = !inLib && st.OtherShelf.Contains(it.AppId);
        string destName = ShelfNames.Name(st.Dest), otherName = ShelfNames.Name(st.Dest == Shelf.Games ? Shelf.Vn : Shelf.Games);
        var chips = new List<PanelChip>();
        if (inLib) chips.Add(new($"On {destName}", "lib"));
        if (other) chips.Add(new($"On {otherName}", "info"));
        chips.Add(it.Owned == true ? new("Owned", "ok") : new(ownedKnown ? "Not in your owned list" : "Ownership unknown", "unknown"));
        chips.Add(it.App is { } ia ? (ia.FullyInstalled ? new("Installed", "ok") : ia.InstallFolderExists ? new("Update pending", "warn") : new("Folder missing", "warn")) : new("Not installed", "unknown"));
        if (S.SteamStore.IsVisualNovel(it.AppId) == true) chips.Add(new("Visual Novel", "vndb"));
        if (st.Failed.TryGetValue(it.AppId, out var why)) chips.Add(new($"Couldn't add: {why}", "warn"));
        string detail = $"AppID {it.AppId}" + (SteamEditions.Of(it.AppId) is { } ed ? $" · {ed.Label}" : "") + (it.App?.IsTool == true ? " · tool" : "");
        var root = st.Root; int app = it.AppId;
        var row = PanelRow($"asr{app}", "Steam", "steam", it.Name, detail, chips,
            $"{it.Name}, AppID {app}, {(it.Owned == true ? "owned" : "ownership unknown")}, {(it.Installed ? "installed" : "not installed")}{(inLib ? $", already on {destName}" : other ? $", on {otherName}" : "")}",
            check: inLib ? true : on, checkEnabled: !inLib,
            cover: root is null ? null : () => st.Covers.TryGetValue(app, out var ct) ? ct : st.Covers[app] = Task.Run(() => SteamArtwork.FindCached(root, app).Cover is { } c && File.Exists(c) ? (ImageSource?)Art.Load(c, 120) : null));
        if (inLib) row.Opacity = 0.62;
        row.DataContext = it;
        row.Click += (_, _) => ToggleAddSteamRow(row, "click");
        return row;
    }

    /// <summary>v1.64 the next batch of rows under the rendered ones (nothing re-rendered: focus, ticks and scroll stay). True when rows came in.</summary>
    private bool AddSteamMore(AddSteamState st, string how)
    {
        if (_addSteamPanel is not { } p || _addSteam != st || st.Shown.Count <= st.Limit) return false;
        bool ownedKnown = st.Owned is not null;
        int from = st.Limit, to = Math.Min(st.Shown.Count, st.Limit + AddSteamPage);
        for (int k = from; k < to; k++) p.List.Children.Add(AddSteamRow(st, st.Shown[k], ownedKnown));
        st.Limit = to;
        RenderAddSteamStatus(st);
        Log.Info($"Add from Steam: rows {from + 1}–{to} of {st.Shown.Count} added ({how}); list scrolled {p.Scroll.VerticalOffset:0}");
        return true;
    }

    private void RenderAddSteamStatus(AddSteamState st)
    {
        if (_addSteamPanel is not { } p) return;
        // the account / PC status (honest about what is known)
        string ownedLine = st.Owned is not null
            ? $"{st.Owned.Count} games on your Steam account{(st.OwnedLoading ? " · updating…" : st.OwnedState != SteamOwnedState.Ok && st.OwnedFetched is { } f ? $" (list from {f.ToLocalTime():d MMM}; {SteamOwnedService.Explain(st.OwnedState)})" : "")}"
            : st.OwnedLoading ? "Reading your Steam account's games…"
            : $"Owned games aren't available. {SteamOwnedService.Explain(st.OwnedState)} Their ownership shows as unknown";
        string pcLine = st.Scanning ? "looking for installed games…" : st.Root is null ? "Steam wasn't found on this PC" : $"{st.Installed.Values.Count(a => !a.IsTool)} installed on this PC";
        p.Status.Text = $"{ownedLine} · {pcLine}{(st.Shown.Count > st.Limit ? $" · {st.Limit} of {st.Shown.Count} shown, more load as you go down" : st.Shown.Count > AddSteamPage ? $" · all {st.Shown.Count} shown" : "")}";
    }

    /// <summary>The status line and the footer: Add n to the destination (≡ / Ctrl+Enter), Steam key… when needed, Cancel / Done.</summary>
    private void RenderAddSteamFoot(AddSteamState st)
    {
        if (_addSteamPanel is not { } p) return;
        RenderAddSteamStatus(st);
        string? onFoot = PadNavigator.FocusOf(this) is Button ff && p.Buttons.IsAncestorOf(ff) ? ff.Tag as string : null;
        p.Buttons.Children.Clear();
        int n = st.Selected.Count(id => !st.Existing.Contains(id));
        string dest = ShelfNames.Name(st.Dest);
        string label = n == 0 ? $"Add to {dest}" : $"Add {n} to {dest}"; // v1.64 the destination is readable before Add or ≡
        var add = PanelButton(label, "asadd", () => CommitAddFromSteam("Add button"), accent: true, automation: n == 0 ? $"Add to {dest} (nothing checked)" : $"Add {n} game{(n == 1 ? "" : "s")} to {dest}");
        add.IsEnabled = n > 0 && !_addSteamBusy;
        // v1.63 the shortcut beside the count: ≡ (Start) with a controller, Ctrl+Enter on the keyboard; it does what this button does
        add.Content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children =
            {
                _tvPadPrompts ? PadGlyph("≡", 0.72) : KeyGlyph("Ctrl+Enter", 0.62),
                new TextBlock { Text = label, Margin = new Thickness(12, 0, 0, 1), VerticalAlignment = VerticalAlignment.Center },
            },
        };
        System.Windows.Automation.AutomationProperties.SetHelpText(add, _tvPadPrompts ? "Shortcut: Menu (≡)" : "Shortcut: Ctrl+Enter");
        p.Buttons.Children.Add(add);
        if (st.Owned is null && !st.OwnedLoading && st.OwnedState is SteamOwnedState.NoKey or SteamOwnedState.InvalidKey)
            p.Buttons.Children.Add(PanelButton("Steam key…", "askey", () => AskAddSteamKey(st), automation: "Enter a Steam Web API key"));
        p.Buttons.Children.Add(PanelButton(st.AddedCount > 0 ? "Done" : "Cancel", "ascancel", () => CloseAddFromSteam(st.AddedCount > 0 ? "Done" : "Cancel")));
        if (onFoot is not null) { p.Root.UpdateLayout(); if (FindPanelTag(p, onFoot) is { } back) PadNavigator.SetFocus(back); }
    }

    /// <summary>v1.64 Steam's tags for the games listed (Visual Novels filter): cached ones at once, the rest asked in batches behind the
    /// open importer (it never waits for them). Only the chips change unless the Visual Novels filter is on.</summary>
    private async Task LoadAddSteamTagsAsync(AddSteamState st)
    {
        if (st.TagsTask is { IsCompleted: false } || DebugEnv("VNLIBRARY_DEBUG_NO_STEAM_TAGS") is { Length: > 0 }) return;
        var store = S.SteamStore;
        var ids = AddSteamItems(st).Select(i => i.AppId).ToList();
        var wanted = await Task.Run(() => store.TagsWanted(ids));
        if (_addSteam != st) return;
        if (wanted.Count == 0) { RenderAddSteamChips(st); return; }
        st.TagsLoading = true; RenderAddSteamChips(st);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        int got = 0;
        var task = Task.Run(() => store.FetchTagsAsync(wanted, st.Cancel.Token));
        st.TagsTask = task;
        try { got = await task; }
        catch (OperationCanceledException) { return; }
        if (_addSteam != st) return;
        st.TagsLoading = false;
        Log.Info($"Add from Steam: Steam tags for {got} of {wanted.Count} game(s) read in {sw.ElapsedMilliseconds} ms ({ids.Count - wanted.Count} cached); {ids.Count(i => store.IsVisualNovel(i) == true)} tagged Visual Novel");
        if (st.Filter == "VN") RenderAddSteam(st, focusFirst: false); else RenderAddSteamChips(st);
    }

    private static Button? FindPanelTag(LauncherPanel p, string tag) =>
        p.List.Children.OfType<Button>().Concat(p.Chips.Children.OfType<Button>()).Concat(p.Buttons.Children.OfType<Button>()).Concat(p.Head.Children.OfType<Button>()).FirstOrDefault(b => b.Tag as string == tag && b.IsVisible && b.IsEnabled);

    private void ToggleAddSteamRow(Button row, string how)
    {
        if (_addSteam is not { } st || row.DataContext is not AddSteamItem it) return;
        if (st.Existing.Contains(it.AppId)) { Log.Info($"Add from Steam: {it.AppId} '{it.Name}' is already on {ShelfNames.Name(st.Dest)}; not checkable ({how})"); _vm.SetStatus($"“{it.Name}” is already on {ShelfNames.Name(st.Dest)}."); return; }
        if (!st.Selected.Remove(it.AppId)) { st.Selected.Add(it.AppId); st.Names[it.AppId] = it.Name; }
        st.Failed.Remove(it.AppId);
        Log.Info($"Add from Steam: {it.AppId} '{it.Name}' {(st.Selected.Contains(it.AppId) ? "checked" : "unchecked")} ({how}); {st.Selected.Count} checked; row {(_addSteamPanel?.List.Children.IndexOf(row) ?? -1) + 1} of {st.Limit} rendered, list scrolled {_addSteamPanel?.Scroll.VerticalOffset:0}");
        Cue(UiCue.Navigate, "Add from Steam check");
        // v1.64 only this row is rebuilt (1.62–1.63 rebuilt the list: with hundreds of rows a tick would stall), focus and scroll stay
        if (_addSteamPanel is { } p && p.List.Children.IndexOf(row) is var at and >= 0)
        {
            bool focused = row.IsKeyboardFocusWithin || ReferenceEquals(PadNavigator.FocusOf(this), row);
            var fresh = AddSteamRow(st, it, st.Owned is not null);
            p.List.Children.RemoveAt(at); p.List.Children.Insert(at, fresh);
            if (ReferenceEquals(p.LastRow, row)) p.LastRow = fresh;
            if (focused) { p.Root.UpdateLayout(); PadNavigator.SetFocus(fresh); p.LastRow = fresh; }
            RenderAddSteamFoot(st);
            QueueTvHints();
        }
        else RenderAddSteam(st, focusFirst: false, focusTag: $"asr{it.AppId}");
    }

    /// <summary>Add: the checked games, once. The result stays in the footer; added games show "In library" at once and are in the
    /// active library; a game that couldn't be added keeps its tick (Add again retries it).</summary>
    /// <summary>v1.63 ≡ (Start) / Ctrl+Enter: the footer's Add from wherever focus is (any row, any scroll position, the field, a chip).
    /// Nothing checked, or an Add already running: nothing happens.</summary>
    private void AddSteamShortcut(string how)
    {
        if (_addSteam is not { } st) return;
        int n = st.Selected.Count(id => !st.Existing.Contains(id));
        if (n == 0 || _addSteamBusy) { Log.Info($"Add from Steam: {how} ignored ({(_addSteamBusy ? "an Add is running" : "nothing checked")})"); return; }
        Log.Info($"Add from Steam: {how} → Add {n} (focus {PadNavigator.DescribeFocus(this)}, list scrolled {_addSteamPanel?.Scroll.VerticalOffset:0})");
        string? at = PadNavigator.FocusOf(this) is Button fb && _addSteamPanel is { } p0 && p0.List.IsAncestorOf(fb) ? fb.Tag as string : null;
        double scroll = _addSteamPanel?.Scroll.VerticalOffset ?? 0;
        CommitAddFromSteam(how);
        // the shortcut keeps you where you were (the row now says In library); the footer button moves on to Done as before
        if (at is not null && _addSteam == st && _addSteamPanel is { } p1 && FindPanelTag(p1, at) is { } again)
        { p1.Scroll.ScrollToVerticalOffset(scroll); PadNavigator.SetFocus(again); PanelReveal(p1, again); p1.LastRow = again; QueueTvHints(); }
    }

    private bool _addSteamBusy;

    private void CommitAddFromSteam(string how)
    {
        if (_addSteamBusy) return;
        _addSteamBusy = true;
        try { CommitAddFromSteamCore(how); } finally { _addSteamBusy = false; }
        if (_addSteam is { } st && _addSteamPanel is not null) RenderAddSteam(st, focusFirst: false); // the Add button's enabled state
    }

    private void CommitAddFromSteamCore(string how)
    {
        if (_addSteam is not { } st || _addSteamPanel is not { } p) return;
        var chosen = st.Selected.Where(id => !st.Existing.Contains(id)).ToList();
        if (chosen.Count == 0) { p.Result.Text = "Check one or more games first."; return; }
        if (st.Done is not null && st.Dest != _shelf) { p.Result.Text = "The library changed; open Add from Steam again."; return; }
        bool intoShown = st.Dest == _shelf; // v1.64 the other shelf: added straight into its list and saved
        var owned = st.Owned?.GroupBy(g => g.AppId).ToDictionary(g => g.Key, g => g.First().Name);
        List<EntryViewModel> added;
        var attempt = chosen;
        if (DebugEnv("VNLIBRARY_DEBUG_ADD_FAIL") is { Length: > 0 } fx && int.TryParse(fx, out int failId) && chosen.Contains(failId)) // verification only: one game's add fails
        { attempt = chosen.Where(id => id != failId).ToList(); Log.Info($"Debug: Add from Steam fails AppID {failId} (VNLIBRARY_DEBUG_ADD_FAIL)"); }
        Func<int, string?> nameOf = id => st.Names.GetValueOrDefault(id) ?? owned?.GetValueOrDefault(id);
        try
        {
            added = attempt.Count == 0 ? new()
                : intoShown ? ImportSteamApps(st.Games, attempt, st.Installed, st.Root, st.Existing, nameOf, $"Add from Steam, {st.How}")
                : ImportSteamAppsToHidden(st.Dest, attempt, st.Installed, st.Root, nameOf, $"Add from Steam, {st.How}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Log.Warn($"Add from Steam: import failed ({ex.Message})");
            foreach (var id in chosen) st.Failed[id] = "couldn't save the library";
            p.Result.Text = $"Nothing was added: {ex.Message}. The games stay checked; press Add to try again.";
            RenderAddSteam(st, focusFirst: false, focusTag: "asadd");
            return;
        }
        var got = added.Select(v => v.Model.SteamAppId).OfType<int>().ToHashSet();
        var failed = chosen.Where(id => !got.Contains(id)).ToList();
        foreach (var id in got) { st.Selected.Remove(id); st.Existing.Add(id); st.Failed.Remove(id); }
        foreach (var id in failed) st.Failed[id] = "not added (see the log)";
        st.AddedCount += added.Count;
        string Names(IEnumerable<int> ids) => string.Join(", ", ids.Select(id => $"“{st.Names.GetValueOrDefault(id) ?? owned?.GetValueOrDefault(id) ?? $"AppID {id}"}”").Take(4)) + (ids.Count() > 4 ? $" and {ids.Count() - 4} more" : "");
        p.Result.Text = (added.Count > 0 ? $"Added {added.Count} to {(st.Games ? "Game Shelf" : "VN Library")}: {Names(got)}." : "")
            + (failed.Count > 0 ? $" {failed.Count} couldn't be added: {Names(failed)}. Still checked — press Add to try again." : "");
        Log.Info($"Add from Steam: Add ({how}) → {added.Count} added [{string.Join(", ", got)}], {failed.Count} failed [{string.Join(", ", failed)}] into {(st.Games ? "Game Shelf" : "VN Library")}");
        if (added.Count > 0) { if (intoShown) RefreshTvLists("Add from Steam"); Cue(UiCue.Confirm, "Add from Steam"); }
        if (st.Done is { } done && added.Count > 0 && failed.Count == 0)
        {
            // opened by a flow (Link a copy, Want to read's import): it continues with the cards
            CloseAddFromSteam("added", refocus: false);
            done(added);
            return;
        }
        RenderAddSteam(st, focusFirst: false, focusTag: failed.Count > 0 ? "asadd" : "ascancel");
    }

    private void CloseAddFromSteam(string how, bool refocus = true)
    {
        if (_addSteamPanel is not { } p) return;
        var st = _addSteam;
        _addSteam = null;
        st?.Cancel.Cancel();
        if (st is { Selected.Count: > 0 }) Log.Info($"Add from Steam: closed with {st.Selected.Count} checked and not added ({how})");
        if (!refocus) { p.Root.Visibility = Visibility.Collapsed; if (ReferenceEquals(_panel, p)) _panel = null; QueueTvHints(); return; }
        HideLauncherPanel(p, how);
    }

    private void AskAddSteamKey(AddSteamState st)
    {
        AskName("Steam Web API key", "", "Save", text =>
        {
            if (_addSteam != st) return;
            try
            {
                SteamOwned.SaveKey(text);
                Log.Info("Steam account: Web API key saved from Add from Steam (DPAPI, this PC only)");
                st.OwnedState = SteamOwnedState.Ok; st.OwnedLoading = true;
                RenderAddSteam(st, focusFirst: false);
                _ = LoadAddSteamAsync(st);
            }
            catch (ArgumentException ex) { _addSteamPanel!.Result.Text = ex.Message; }
        }, () => { if (_addSteam == st && _addSteamPanel is { } p) PanelFocus(p, FindPanelTag(p, "askey") ?? (FrameworkElement)p.Box); }, maxLength: 64, freeText: true, secret: true,
           note: "Copy your key from steamcommunity.com/dev/apikey, then press Paste (or Ctrl+V). Done saves it; B or Esc cancels.");
    }
}
