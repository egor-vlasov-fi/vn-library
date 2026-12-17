using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Models;
using VNLibrary.Core.Steam;
using VNLibrary.ViewModels;

namespace VNLibrary;

/// <summary>
/// v1.39 demos. An edition is classified from metadata about that exact app or release — Steam's own app type for its AppID
/// (read from Steam's local app cache, offline), else VNDB's release type for its linked release — and only when neither is
/// available from a title hint such as "Demo". The user's "Mark as demo" / "Mark as full game" always wins and is kept.
/// A demo keeps its own launch, play time and AppID; it may show the full work's artwork and metadata, but it never counts as
/// owning the work: Want to read, Discover and the Series shelf say "Demo in library" and keep the full work's own actions.
/// </summary>
public partial class MainWindow
{
    private readonly Dictionary<int, SteamAppKind?> _steamKinds = new();
    private int _demoScanVersion;

    /// <summary>Steam's record of these apps (cached for the session; apps Steam's cache doesn't know are remembered as unknown).</summary>
    private async Task<Dictionary<int, SteamAppKind>> SteamKindsAsync(IEnumerable<int> appIds)
    {
        var ask = appIds.Where(a => a > 0 && !_steamKinds.ContainsKey(a)).Distinct().ToList();
        if (ask.Count > 0)
        {
            var root = S.DetectSteamRoot();
            var path = DebugEnv("VNLIBRARY_DEBUG_STEAM_ROOT") is { Length: > 0 } dr ? dr : root; // verification: a copied Steam folder
            var got = path is null ? new Dictionary<int, SteamAppKind>() : await Task.Run(() => SteamAppInfo.Read(path, ask));
            foreach (var a in ask) _steamKinds[a] = got.GetValueOrDefault(a);
            Log.Info($"Demo: Steam app types {string.Join(", ", ask.Select(a => $"{a}={(got.TryGetValue(a, out var k) ? $"{k.Type}{(k.ParentAppId is int p ? $"(parent {p})" : "")}" : "unknown")}"))}");
        }
        return appIds.Where(a => _steamKinds.GetValueOrDefault(a) is not null).Distinct().ToDictionary(a => a, a => _steamKinds[a]!);
    }

    /// <summary>
    /// Classify editions whose metadata wasn't checked for their current AppID / release (all of them when <paramref name="force"/>).
    /// Steam's app cache first (no network); VNDB's release only for editions Steam can't answer; the title hint last.
    /// </summary>
    private async Task ClassifyDemosAsync(string why, IEnumerable<EntryViewModel>? only = null, bool force = false)
    {
        int ver = ++_demoScanVersion;
        var list = (only ?? _vm.Entries).ToList();
        var todo = list.Where(vm => force || vm.Model.Demo is null || vm.Model.Demo.CheckedKey != DemoRules.KeyFor(vm.Model)).ToList();
        if (todo.Count == 0) return;
        var kinds = await SteamKindsAsync(todo.Select(vm => vm.Model.SteamAppId ?? 0));
        int changed = 0;
        foreach (var vm in todo)
        {
            var e = vm.Model;
            if (!_vm.Entries.Contains(vm)) continue; // removed meanwhile
            string? steamType = null, rtype = null; int? parent = null;
            string? key = DemoRules.KeyFor(e);
            if (e.SteamAppId is int app && kinds.TryGetValue(app, out var k)) { steamType = k.Type; parent = k.ParentAppId; }
            else if (e.VndbReleaseId is { Length: > 0 } rid && e.VndbId is { Length: > 0 } vid && DebugEnv("VNLIBRARY_DEBUG_VNDB_FAIL") != "1")
            {
                try
                {
                    var rel = await S.Vndb.GetReleaseAsync(rid);
                    rtype = rel?.RTypeFor(vid);
                    key = $"vndb:{rid.ToLowerInvariant()}";
                }
                catch (Exception ex) { Log.Info($"Demo: release {rid} of '{e.Title}' not checked on VNDB ({ex.GetBaseException().Message}); title hint used for now"); key = null; }
            }
            else if (e.SteamAppId is int) key = null; // Steam's cache doesn't know it yet (not installed or updated): asked again next time
            var next = DemoRules.Classify(e.Demo, steamType, parent, rtype, e.ImportedTitle ?? e.Title, key, DateTime.UtcNow);
            bool was = e.IsDemo;
            if (e.Demo is { } old && old.Detected == next.Detected && old.Source == next.Source && old.FullSteamAppId == next.FullSteamAppId && old.CheckedKey == next.CheckedKey) continue;
            e.Demo = next;
            changed++;
            Log.Info($"Demo: '{e.Title}' ({key ?? "no metadata"}) → {DemoRules.Describe(next)}{(next.FullSteamAppId is int fp ? $", full game AppID {fp}" : "")}{(was != e.IsDemo ? " (changed)" : "")}");
            if (was != e.IsDemo) vm.Refresh();
        }
        if (ver != _demoScanVersion && only is null) Log.Info("Demo: a newer check is running");
        if (changed > 0)
        {
            SaveLibrary();
            AfterDemoChange();
        }
        Log.Info($"Demo: checked {todo.Count} edition(s) ({why}); {changed} updated; demos now: {(string.Join(", ", _vm.Entries.Where(x => x.Model.IsDemo).Select(x => $"'{x.Title}'")) is { Length: > 0 } d ? d : "none")}");
    }

    /// <summary>Mark as demo (true) / Mark as full game (false) / back to what metadata says (null). Kept through restarts.</summary>
    private void SetDemoManual(EntryViewModel vm, bool? manual, string how)
    {
        vm.Model.Demo = DemoRules.WithManual(vm.Model.Demo, manual);
        vm.Refresh();
        SaveLibrary();
        Log.Info($"Demo: '{vm.Title}' set to {DemoRules.Describe(vm.Model.Demo)} ({how})");
        _vm.SetStatus(manual switch
        {
            true => $"“{vm.Title}” is marked as a demo. It keeps its own play time and launch; the full work isn't counted as owned.",
            false => $"“{vm.Title}” is marked as the full game.",
            _ => $"“{vm.Title}” follows its metadata again ({DemoRules.Describe(vm.Model.Demo)}).",
        });
        AfterDemoChange();
    }

    /// <summary>Everything that shows ownership follows a changed classification (Want to read, Discover badges).</summary>
    private void AfterDemoChange()
    {
        if (WantPageShown || _tvPage == LibraryPage.WantToRead) ReloadWant(_wantSelectedId, keepScroll: true);
        if (_tv) RefreshTvDiscoverBadges();
    }

    /// <summary>The menu row that corrects the classification (label, note).</summary>
    private static (string Label, string Note) DemoMenuText(EntryViewModel vm) =>
        vm.Model.IsDemo ? ("Mark as full game", DemoRules.Describe(vm.Model.Demo)) : ("Mark as demo", DemoRules.Describe(vm.Model.Demo));

    private void ToggleDemo(EntryViewModel vm, string how) => SetDemoManual(vm, !vm.Model.IsDemo, how);

    /// <summary>A full (non-demo) edition of this VNDB work is in the library.</summary>
    private bool OwnsFullEdition(string vnId) => LibraryEditionsOf(vnId).Any(e => !e.Model.IsDemo);

    /// <summary>The library's editions of a work that are full games (Play, Play Next and "In your library" use these).</summary>
    private List<EntryViewModel> FullEditionsOf(string vnId) => LibraryEditionsOf(vnId).Where(e => !e.Model.IsDemo).ToList();

    /// <summary>
    /// v1.39 the Steam store page of a saved work's full edition: a non-trial release VNDB lists, else Steam's own "parent" of a demo
    /// of it (Steam's app cache, or a classified demo in the library). Never the demo's own page.
    /// </summary>
    private int? WantStoreApp(WantToReadItem i, IEnumerable<WantLibraryMatch>? matches = null)
    {
        var parents = i.TrialSteamAppIds.Select(a => (a, k: _steamKinds.GetValueOrDefault(a))).Where(x => x.k is { IsDemo: true, ParentAppId: int })
            .ToDictionary(x => x.a, x => x.k!.ParentAppId!.Value);
        var linked = (matches ?? WantToRead.Match(i, _vm.Entries.Select(x => x.Model))).Where(m => m.Demo)
            .Select(m => _vm.Entries.FirstOrDefault(x => x.Id == m.EntryId)?.Model.Demo?.FullSteamAppId ?? 0);
        return WantToRead.StoreAppId(i, parents, linked);
    }

    /// <summary>Steam's record of a saved work's trial AppIDs (for <see cref="WantStoreApp"/>), read once in the background.</summary>
    private void PrimeWantSteamKinds(WantToReadItem i, Action after)
    {
        var ask = i.TrialSteamAppIds.Where(a => !_steamKinds.ContainsKey(a)).ToList();
        if (ask.Count == 0) return;
        _ = SteamKindsAsync(ask).ContinueWith(_ => after(), TaskScheduler.FromCurrentSynchronizationContext());
    }

    /// <summary>Run the first check once the window is up (offline for Steam editions).</summary>
    private void ScheduleDemoScan() =>
        Dispatcher.BeginInvoke(() => _ = ClassifyDemosAsync("startup"), DispatcherPriority.ApplicationIdle);

    /// <summary>
    /// v1.39 verification only (debug-window launches): Discover Details of one VNDB work, built through Discover's own row rule
    /// (<see cref="Views.DiscoverWindow.MakeRow"/>: the cover and the artwork filter as on the Discover page).
    /// </summary>
    private async Task DebugOpenDiscoverDetails(string vnId)
    {
        try
        {
            var got = await S.Vndb.DiscoverByIdsAsync([vnId], Core.Vndb.VndbDiscovery.VnFields, CancellationToken.None);
            if (got.FirstOrDefault() is not { } vn) { Log.Warn($"Debug: {vnId} not found on VNDB"); return; }
            var row = Views.DiscoverWindow.MakeRow(new Core.Vndb.DiscoverResult(vn, 0, "Debug", OwnsFullEdition(vn.Id)));
            row.IsSaved = Services.Wishlist.Contains(vn.Id);
            Log.Info($"Debug: Discover Details of {vn.Id} '{vn.Title}' (cover sexual {vn.ImageSexual}, violence {vn.ImageViolence}; note '{row.CoverNote}', cover url {(row.CoverUrl is null ? "none" : "kept")}; Hide NSFW artwork {(Core.Vndb.ArtFilter.HideNsfw ? "on" : "off")})");
            _ddStandalone = true;
            _ddReturn = null;
            _ddTrail.Clear();
            _ddList = [row]; _ddIndex = 0; _ddOrder = [0]; _ddWant = false;
            OpenDdPage();
            _ = Dispatcher.BeginInvoke(FocusDdActions, DispatcherPriority.Loaded);
        }
        catch (Exception ex) { Log.Warn($"Debug: Discover Details of {vnId} failed: {ex.GetBaseException().Message}"); }
    }
}
