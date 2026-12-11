using System.IO;
using System.Windows;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Models;
using VNLibrary.Core.Steam;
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
/// </summary>
public partial class MainWindow
{
    private sealed class SteamPick
    {
        public required List<SteamApp> Apps;
        public string? Root;
        public HashSet<int> Selected = new();
        public HashSet<int> Existing = new();
        public string Query = "";
        public bool ShowTools;
        public bool Games;
        public required string How;
        public required FrameworkElement Anchor;
        public required Action<List<EntryViewModel>> Done;
        public int? Preselect;
    }

    private SteamPick? _steamPick;

    /// <summary>Scans Steam (off the UI thread), then opens the picker. <paramref name="done"/> gets the cards added or kept.</summary>
    private async void OpenTvSteamImport(FrameworkElement anchor, int? preselect, string how, Action<List<EntryViewModel>> done)
    {
        bool games = GamesActive;
        _vm.SetStatus("Looking for installed Steam games…");
        var debugRoot = DebugEnv("VNLIBRARY_DEBUG_STEAM_ROOT");
        var (root, apps) = await Task.Run(() =>
        {
            var r = debugRoot is { Length: > 0 } d ? d : S.DetectSteamRoot();
            if (r is null) return ((string?)null, new List<SteamApp>());
            try { return (r, SteamLibraryScanner.Scan(r).Apps.ToList()); }
            catch (Exception ex) { Log.Error("Steam scan failed", ex); return (r, new List<SteamApp>()); }
        });
        if (games != GamesActive) { Log.Info("Steam import picker: the shelf changed during the scan; not opened"); return; }
        _vm.SetStatus("");
        var pick = new SteamPick
        {
            Apps = apps.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList(), Root = root, Games = games, How = how, Anchor = anchor, Done = done, Preselect = preselect,
            Existing = SteamImportRules.SteamAppIds(_vm.Entries.Where(x => !_steamView.ContainsKey(x.Id)).Select(x => x.Model)),
        };
        if (preselect is int p && apps.Any(a => a.AppId == p) && !pick.Existing.Contains(p)) pick.Selected.Add(p);
        _steamPick = pick;
        Log.Info($"Steam import picker ({how}) for {(games ? "Game Shelf" : "VN Library")}: {apps.Count} installed app(s) in {root ?? "(Steam not found)"}, {apps.Count(a => a.IsTool)} tool(s) hidden, "
            + $"{apps.Count(a => pick.Existing.Contains(a.AppId))} already in the library{(preselect is int pp ? $", AppID {pp} pre-selected" : "")}");
        RenderSteamPick(preselect is int f ? $"app{f}" : null, quiet: false);
    }

    private IEnumerable<SteamApp> SteamPickShown(SteamPick p)
    {
        var q = p.Query.Trim();
        return p.Apps.Where(a => (p.ShowTools || !a.IsTool || p.Selected.Contains(a.AppId))
            && (q.Length == 0 || a.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase) || a.AppId.ToString() == q));
    }

    private bool SteamPickCanImport(SteamPick p, SteamApp a) => !p.Existing.Contains(a.AppId);

    /// <summary>Game Shelf: the Library card with no executable that is this Steam app (by any of its ids), if any.</summary>
    private EntryViewModel? SteamPickLinkTarget(SteamPick p, int appId) =>
        p.Games && GameEntryFor($"steam:{appId}") is { } vm && HasNoLaunch(vm.Model) && !_steamView.ContainsKey(vm.Id) ? vm : null;

    private void RenderSteamPick(string? focusKey, bool quiet = true)
    {
        if (_steamPick is not { } p) return;
        void Again(string key) => RenderSteamPick(key);
        var shown = SteamPickShown(p).ToList();
        int n = p.Selected.Count;
        int selectable = shown.Count(a => SteamPickCanImport(p, a) && !p.Selected.Contains(a.AppId));
        var rows = new List<SheetRow>
        {
            new(null, false, p.Query.Length == 0 ? "Search installed games…" : $"Search: “{p.Query}”", false, "Search installed Steam games", () => AskSteamPickSearch())
                { Glyph = MenuGlyphs.Search, Key = "search", Note = p.Query.Length == 0 ? "Name or AppID" : $"{shown.Count} match{(shown.Count == 1 ? "" : "es")}" },
            new(null, false, $"Select all shown", false, "Select all shown", () => { foreach (var a in shown.Where(a => SteamPickCanImport(p, a))) p.Selected.Add(a.AppId); Log.Info($"Steam import picker: select all shown → {p.Selected.Count}"); Again("import"); })
                { Glyph = "", Key = "all", Stay = true, Enabled = selectable > 0, Note = selectable > 0 ? $"{selectable} more" : "All chosen" },
            new(null, false, "Clear", false, "Clear selection", () => { p.Selected.Clear(); Log.Info("Steam import picker: cleared"); Again("all"); })
                { Glyph = "", Key = "clear", Stay = true, Enabled = n > 0, Note = n > 0 ? $"{n} chosen" : "Nothing chosen" },
            new(null, false, n == 0 ? "Import" : $"Import {n} game{(n == 1 ? "" : "s")}", false, n == 0 ? "Import" : $"Import {n}", () => CommitSteamPick())
                { Glyph = MenuGlyphs.Save, Primary = true, Key = "import", Enabled = n > 0, Note = p.Games ? "Saved as Game Shelf cards" : "Added to VN Library" },
            new(null, false, p.Root is null ? "Steam wasn't found" : shown.Count == 0 ? "No titles match" : $"Installed on this PC · {shown.Count}", false, "", () => { }) { Heading = true },
        };
        foreach (var a in shown)
        {
            var app = a;
            bool can = SteamPickCanImport(p, app), on = p.Selected.Contains(app.AppId);
            string note = !can ? "In library"
                : SteamPickLinkTarget(p, app.AppId) is { } lt ? $"Links to your card" 
                : p.Games && _steamView.Values.Any(g => g.AppId == app.AppId) ? "Shown by Steam games"
                : !app.InstallFolderExists ? "Folder missing" : !app.FullyInstalled ? "Update pending" : app.IsTool ? "Tool" : "";
            var root = p.Root;
            rows.Add(new SheetRow(null, false, app.Name, on, $"{app.Name}{(can ? "" : ", in library")}", () =>
            {
                if (!p.Selected.Remove(app.AppId)) p.Selected.Add(app.AppId);
                Log.Info($"Steam import picker: {app.AppId} '{app.Name}' {(p.Selected.Contains(app.AppId) ? "selected" : "unselected")} ({p.Selected.Count} chosen)");
                Again($"app{app.AppId}");
            })
            {
                Key = $"app{app.AppId}", Stay = true, Enabled = can, SavedText = "Selected", Note = note.Length > 0 ? note : null, ThumbShape = SheetThumb.Poster,
                Thumb = root is null ? null : () => Task.FromResult(SteamArtwork.FindCached(root, app.AppId).Cover),
            });
        }
        if (p.Apps.Any(a => a.IsTool))
            rows.Add(new(null, false, p.ShowTools ? "Hide tools and redistributables" : "Show tools and redistributables", false, "Show tools", () => { p.ShowTools = !p.ShowTools; Again("tools"); })
                { Glyph = "", Key = "tools", Stay = true, Note = $"{p.Apps.Count(a => a.IsTool)} hidden" });
        string sub = p.Root is null ? "Steam wasn't found on this PC. Set its folder in Settings › Steam." :
            "A chooses games; Import saves them. " + (p.Games ? "Imported games are saved cards (Show Steam games only shows them)." : "Imported games become Steam editions in VN Library.");
        OpenTvSheet("Import from Steam", sub, rows, p.Anchor, "steam import", focusKey: focusKey ?? (n > 0 ? "import" : shown.FirstOrDefault(a => SteamPickCanImport(p, a)) is { } f ? $"app{f.AppId}" : "search"),
            onCancel: () => CloseSteamPick("cancelled"), width: Math.Clamp(TvLayoutWidth() - 160, 640, 1120), quiet: quiet); // compact rows: more games in view
    }

    private void AskSteamPickSearch()
    {
        if (_steamPick is not { } p) return;
        AskName("Search installed Steam games", p.Query, "Search", text =>
        {
            if (_steamPick != p) return;
            p.Query = text.Trim();
            Log.Info($"Steam import picker: search '{p.Query}' → {SteamPickShown(p).Count()} shown");
            RenderSteamPick(null);
        }, () => { if (_steamPick == p) RenderSteamPick("search"); }, maxLength: 60, freeText: true);
    }

    private void CloseSteamPick(string how)
    {
        if (_steamPick is not { } p) return;
        _steamPick = null;
        Log.Info($"Steam import picker closed ({how})");
        if (p.Anchor.IsVisible) PadNavigator.SetFocus(p.Anchor);
        QueueTvHints();
    }

    private void CommitSteamPick()
    {
        if (_steamPick is not { } p) return;
        _steamPick = null;
        if (p.Games != GamesActive) { Log.Warn("Steam import picker: the shelf changed before Import; nothing imported"); return; }
        var chosen = p.Apps.Where(a => p.Selected.Contains(a.AppId)).ToList();
        var result = new List<EntryViewModel>();
        // Game Shelf: a game the Steam view is already showing keeps its card (and id) and becomes saved
        if (p.Games)
            foreach (var a in chosen.ToList())
                if (_steamView.FirstOrDefault(kv => kv.Value.AppId == a.AppId).Key is var vid && vid != Guid.Empty && _vm.Entries.FirstOrDefault(v => v.Id == vid) is { } vvm)
                {
                    KeepSteamViewGame(vvm, "Import from Steam");
                    result.Add(vvm);
                    chosen.Remove(a);
                }
        // a Game Shelf Library card with no executable for the same game (any of its ids) gets Steam's launch: one card, never two
        foreach (var a in chosen.ToList())
            if (SteamPickLinkTarget(p, a.AppId) is { } card)
            {
                card.Model.Source = EntrySource.Steam; card.Model.SteamAppId = a.AppId; card.Model.SteamInstallDir = a.InstallPath; card.Model.SteamLibraryPath = a.LibraryPath;
                card.Refresh();
                Log.Info($"Steam import picker: AppID {a.AppId} linked to the existing card '{card}' ({card.Id}), which had no executable");
                result.Add(card);
                chosen.Remove(a);
                SaveLibrary();
            }
        var existing = SteamImportRules.SteamAppIds(_vm.Entries.Where(x => !_steamView.ContainsKey(x.Id)).Select(x => x.Model));
        var entries = SteamImportWindow.BuildEntries(chosen, p.Root, existing);
        if (entries.Count > 0) result.AddRange(CommitSteamImport(entries, $"TV picker, {p.How}"));
        Log.Info($"Steam import picker: imported {result.Count} of {p.Selected.Count} chosen into {(p.Games ? "Game Shelf" : "VN Library")} ({p.How})");
        p.Done(result);
        if (result.Count > 0) Dispatcher.BeginInvoke(() => { RefreshTvLists("Steam import"); FocusTvGame(result[0], "cover"); }, DispatcherPriority.Loaded);
        else if (p.Anchor.IsVisible) PadNavigator.SetFocus(p.Anchor);
    }
}
