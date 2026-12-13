using System.Collections.Concurrent;
using System.IO;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Models;
using VNLibrary.Core.Storage;
using VNLibrary.Services;
using VNLibrary.ViewModels;
using VNLibrary.Core.Games;
using VNLibrary.Core.Steam;

namespace VNLibrary;

/// <summary>
/// v1.53 Steam portraits that exist. The import picker showed 007 First Light's portrait from Steam's own local library cache;
/// the saved card asked only the plain capsule URL (…/apps/3768760/library_600x900_2x.jpg), which Steam no longer serves for apps
/// published since 2025 (their art sits in a hashed folder), so the card got the "OF" placeholder and the catalog fell back to the
/// landscape store header (cropped in Details). Every Steam capsule download now asks Steam where the file is first.
/// </summary>
public partial class MainWindow
{
    /// <summary>Steam's 2:3 library capsule for an app into <paramref name="file"/>: the store's own asset path first, then the plain URL.</summary>
    private static async Task<bool> DownloadSteamCapsuleAsync(GameCatalog catalog, int appId, string file, CancellationToken ct = default)
    {
        if (await catalog.SteamAssetsAsync(appId, ct).ConfigureAwait(false) is { Capsule: { } cap } && await catalog.DownloadFileAsync(cap, file, ct).ConfigureAwait(false))
            return true;
        return await catalog.DownloadFileAsync(GameCatalog.SteamCover(appId), file, ct).ConfigureAwait(false);
    }

    // ---------- v1.53 automatic Game Shelf backgrounds ----------

    /// <summary>
    /// Entry id → local pictures a Game Shelf card can use as its automatic background (no custom background, set or banner):
    /// Steam screenshots (gameplay frames) first, then Steam's library hero (key art without store text), then the catalog's own
    /// screenshots. Read by <see cref="ResolveHeroArt"/> off the UI thread; filled by <see cref="RefreshGameAutoArt"/>.
    /// </summary>
    internal static readonly ConcurrentDictionary<Guid, string[]> GameAutoShots = new();

    private string GameAutoDir(int appId) => Path.Combine(S.Games.CacheDir($"steam:{appId}"), "auto");

    private void RefreshGameAutoArt(EntryViewModel vm)
    {
        var list = new List<string>();
        try
        {
            if (vm.Model.SteamAppId is int app && Directory.Exists(GameAutoDir(app)))
                list.AddRange(Directory.EnumerateFiles(GameAutoDir(app), "shot-*.*").Order().Concat(Directory.EnumerateFiles(GameAutoDir(app), "hero.*")));
            var meta = AllGameMeta.FirstOrDefault(m => m.EntryId == vm.Id);
            if (meta?.CatalogId is { } cid && S.Games.ReadInfo(cid) is { } info)
                list.AddRange(info.Shots.Select(x => S.Paths.ResolveArt(x.File)).OfType<string>().Where(File.Exists));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn($"Game Shelf: automatic background for '{vm.Title}' unreadable ({ex.Message})"); }
        if (list.Count > 0) GameAutoShots[vm.Id] = list.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(); else GameAutoShots.TryRemove(vm.Id, out _);
    }

    /// <summary>Steam screenshots (up to four, full size) and the library hero for a Steam card, into its cache (once; <paramref name="refresh"/> asks again).</summary>
    private async Task<int> DownloadSteamAutoArtAsync(int appId, bool refresh, CancellationToken ct = default)
    {
        var dir = GameAutoDir(appId);
        if (!refresh && Directory.Exists(dir) && Directory.EnumerateFiles(dir).Any()) return 0;
        if (DebugEnv("VNLIBRARY_DEBUG_STEAM_API") is { Length: > 0 } && DebugEnv("VNLIBRARY_DEBUG_STEAM_ASSETS") is not { Length: > 0 }) return 0; // fixtures: no live Steam
        var catalog = S.Catalog;
        var a = await catalog.SteamAssetsAsync(appId, ct, refresh).ConfigureAwait(false);
        if (a is null) return -1;
        int n = 0;
        Directory.CreateDirectory(dir);
        foreach (var (url, i) in a.Screenshots.Take(4).Select((u, i) => (u, i)))
            if (await catalog.DownloadFileAsync(url, Path.Combine(dir, $"shot-{i + 1:00}{GameCatalog.Ext(url)}"), ct).ConfigureAwait(false)) n++;
        if (a.Hero is { } hero && await catalog.DownloadFileAsync(hero, Path.Combine(dir, "hero" + GameCatalog.Ext(hero)), ct).ConfigureAwait(false)) n++;
        return n;
    }

    private bool _gameAutoQueued;

    /// <summary>On Game Shelf load: every card's automatic background is known; Steam cards without any picture fetch theirs, one at a time.</summary>
    private void QueueGameAutoArt()
    {
        if (_gameAutoQueued) return;
        _gameAutoQueued = true;
        var cards = GameVmsAll().ToList();
        foreach (var vm in cards) RefreshGameAutoArt(vm);
        var need = cards.Where(v => v.Model.SteamAppId is int && string.IsNullOrEmpty(v.Model.BackgroundFile) && string.IsNullOrEmpty(v.Model.BannerFile) && !GameAutoShots.ContainsKey(v.Id)).ToList();
        var noCover = cards.Where(v => v.Model.SteamAppId is int && v.Model.CoverFile is null && SteamViewGame(v.Id) is null).ToList();
        if (need.Count == 0 && noCover.Count == 0) return;
        _ = Task.Run(async () =>
        {
            await Task.Delay(4000).ConfigureAwait(false); // after startup settles
            foreach (var vm in need)
            {
                int got = await DownloadSteamAutoArtAsync(vm.Model.SteamAppId!.Value, refresh: false).ConfigureAwait(false);
                await Dispatcher.InvokeAsync(() =>
                {
                    RefreshGameAutoArt(vm);
                    Log.Info($"Game Shelf: automatic background for '{vm.Title}': {(got < 0 ? "Steam unavailable" : $"{got} Steam picture(s)")}, {GameAutoShots.GetValueOrDefault(vm.Id)?.Length ?? 0} candidate(s)");
                    if (_tv && ReferenceEquals(_vm.Selected, vm)) { _heroKey = null; UpdateTvArt(); }
                });
            }
        });
        foreach (var vm in noCover) _ = SavedSteamCoverAsync(vm); // v1.53 a saved Steam card still without a cover (Black Flag Resynced) heals once
    }

    // ---------- v1.53 Refresh artwork ----------

    private const string AutoCoverMarker = "cover-auto.txt";
    /// <summary>v1.53 saved works whose first screenshot was asked for this session (one download each).</summary>
    private readonly HashSet<string> _wantArtAsked = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The card's cover came from Steam automatically (marked when saved), so Refresh may replace it; anything else is the user's.</summary>
    private bool CoverIsAutomatic(EntryViewModel vm)
    {
        if (vm.Model.CoverFile is not { } cf) return true;
        try
        {
            var marker = Path.Combine(S.Paths.Root, "art", vm.Id.ToString("N"), AutoCoverMarker);
            return File.Exists(marker) && File.ReadAllText(marker).Trim() == Path.GetFileName(cf);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    private void MarkCoverAutomatic(EntryViewModel vm)
    {
        if (vm.Model.CoverFile is not { } cf) return;
        try { var dir = Path.Combine(S.Paths.Root, "art", vm.Id.ToString("N")); Directory.CreateDirectory(dir); File.WriteAllText(Path.Combine(dir, AutoCoverMarker), Path.GetFileName(cf)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn($"Steam import: cover marker for '{vm.Title}' not written ({ex.Message})"); }
    }

    /// <summary>
    /// More actions › Refresh artwork: Steam's capsule, hero and screenshots for this card are asked for again (remembered misses
    /// cleared). A user-chosen cover, its crop, the custom background, rotation sets and metadata are never touched. On failure the last
    /// good artwork stays and the status says so.
    /// </summary>
    private async Task RefreshGameArtwork(EntryViewModel vm, string how)
    {
        if (vm.Model.SteamAppId is not int appId) { _vm.SetStatus($"{vm.Title} has no Steam app to refresh artwork from."); return; }
        _vm.SetStatus($"Refreshing artwork for {vm.Title}…");
        Log.Info($"Refresh artwork: '{vm.Title}' (Steam app {appId}, {how})");
        foreach (var d in new[] { S.Games.CacheDir($"steam:{appId}") }.Concat(AllGameMeta.Where(m => m.EntryId == vm.Id && m.CatalogId is not null).Select(m => S.Games.CacheDir(m.CatalogId!))))
            try { var none = Path.Combine(d, "cover-portrait.none"); if (File.Exists(none)) { File.Delete(none); Log.Info($"Refresh artwork: cleared a remembered miss ({Path.GetFileName(d)})"); } } catch (IOException) { }
        bool autoCover = CoverIsAutomatic(vm);
        var catalog = S.Catalog;
        var tmp = Path.Combine(S.Games.CacheDir($"steam:{appId}"), "cover-refresh.jpg");
        var (coverOk, pics) = await Task.Run(async () =>
        {
            bool c = false;
            if (autoCover)
            {
                _ = await catalog.SteamAssetsAsync(appId, default, refresh: true).ConfigureAwait(false);
                if (await DownloadSteamCapsuleAsync(catalog, appId, tmp).ConfigureAwait(false) && Art.PixelSize(tmp) is { } px && Core.Games.GameArtRules.IsPortraitVariant(px.Width, px.Height, GsCardW, GsCardH)) c = true;
                else try { File.Delete(tmp); } catch (IOException) { }
            }
            int n = await DownloadSteamAutoArtAsync(appId, refresh: true).ConfigureAwait(false);
            return (c, n);
        });
        string coverText = !autoCover ? "your cover kept" : coverOk ? "Steam cover updated" : "no Steam cover (kept the last one)";
        if (coverOk)
        {
            try
            {
                vm.Model.CoverFile = S.Store.ImportArt(vm.Id, tmp, ArtKind.Cover);
                MarkCoverAutomatic(vm);
                vm.RefreshArtwork(); SaveLibrary();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { coverText = $"cover not saved ({ex.Message})"; }
            finally { try { File.Delete(tmp); } catch (IOException) { } }
        }
        RefreshGameAutoArt(vm);
        _heroKey = null; if (_tv) UpdateTvArt();
        if (GsDetailsOpen && GdEntry() == vm) { _gdBackFor = null; RenderGsDetails(); }
        string picsText = pics < 0 ? "Steam couldn't be reached for screenshots" : $"{pics} Steam picture(s)";
        _vm.SetStatus($"{vm.Title}: {coverText}; {picsText}.", error: pics < 0 && !coverOk);
        Log.Info($"Refresh artwork: '{vm.Title}': {coverText}; {picsText}; automatic background candidates {GameAutoShots.GetValueOrDefault(vm.Id)?.Length ?? 0}");
    }

    // ---------- v1.53 Game Shelf screenshot viewer: Set as background / Add to rotation ----------

    /// <summary>
    /// X in the Game Shelf screenshot viewer: this screenshot as the card's background (the full-screen preview with framing, then
    /// Apply) or into a wallpaper set, as VN Library's screenshots do. The cached file is the largest the catalog gave (Steam's
    /// original screenshot, IGDB's 1080p). Back from the preview returns to the same screenshot in the viewer.
    /// </summary>
    private void OpenGdShotActions(string how)
    {
        if (!GdBigOpen || GdEntry() is not { } vm || SteamViewGame(vm.Id) is not null || _gdShotFiles.ElementAtOrDefault(_gdShotIdx) is not { } rel || S.Paths.ResolveArt(rel) is not { } path || !File.Exists(path)) return;
        int index = _gdShotIdx;
        var anchor = (System.Windows.FrameworkElement?)_gdBigHost ?? _gdRoot!;
        string size = Art.PixelSize(path) is { } px ? $"{px.Width}×{px.Height}" : "";
        void Back() => Dispatcher.BeginInvoke(() => { if (GsDetailsOpen) OpenGdBig(index, "back from screenshot actions"); }, DispatcherPriority.Loaded);
        Log.Info($"Game Details: screenshot {index + 1} actions ({how}) for '{vm.Title}' {size}");
        OpenTvSheet("Use this screenshot", $"{vm.Title} · {size}",
        [
            new(null, false, "Set as background…", false, "Set as background", () => PreviewGdShotAsBackground(vm, path, index, rotation: false)) { Glyph = MenuGlyphs.Picture, Key = "setbg", Primary = true, Note = "Preview and frame it, then Apply" },
            new(null, false, "Add to rotation…", false, "Add to rotation", () => PreviewGdShotAsBackground(vm, path, index, rotation: true)) { Glyph = "", Key = "rotate", Note = "Into a wallpaper set" },
        ], anchor, "game screenshot actions", onCancel: Back, width: Math.Clamp(TvLayoutWidth() - 300, 600, 900), hintColumn: true);
    }

    private void PreviewGdShotAsBackground(EntryViewModel vm, string path, int index, bool rotation)
    {
        CloseGdBig(null);
        var anchor = _gdActions?.Children.OfType<System.Windows.FrameworkElement>().FirstOrDefault(x => x.Tag is "gda-more") ?? (System.Windows.FrameworkElement)_gdRoot!;
        var f = new BgFind { Vm = vm, Anchor = anchor, Back = () => Dispatcher.BeginInvoke(() => { if (GsDetailsOpen) OpenGdBig(index, "back from the background preview"); }, DispatcherPriority.Loaded), Vn = false, Query = vm.Title, DefaultQuery = vm.Title, Sources = [BgSource.Wallhaven] };
        _bgFind = f;
        Log.Info($"Game Details: screenshot {index + 1} → background preview{(rotation ? " (Add to rotation)" : "")}");
        StartBgPreview(f, new BgHit(BgSource.File, Sanitize(Path.GetFileNameWithoutExtension(path)), path, path, "", 0, 0, null), "rotation");
        if (rotation) _bgAfterReady = () => OpenAddToRotation(f, null);
    }
}
