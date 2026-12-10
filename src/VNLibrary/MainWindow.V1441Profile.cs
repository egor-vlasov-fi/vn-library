using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Models;
using VNLibrary.Core.Vndb;
using VNLibrary.Services;
using VNLibrary.ViewModels;

namespace VNLibrary;

/// <summary>
/// v1.44.1 My Profile pickers. Avatar: a game's poster, Browse, and Recent screenshots from VN Library's own sources (screenshots
/// it captured and Steam screenshots of library games; general Pictures folders are no longer scanned). Every picture shows its
/// round crop first (Use this picture / Choose another). Background: Automatic, Screenshots from the Favorite VN (yours and
/// VNDB's), Screenshots from other titles, A picture on this PC (Browse) and Search Google Images. A chosen picture is processed
/// off the UI thread (the same cached processing as the page background) and shown on the page itself, with its colours, before it
/// is used; Back / B / a click outside go back to the background and colours that were there. Lists show thumbnails, decoded small
/// off the UI thread and cached (library covers already in memory are used as they are).
/// </summary>
public partial class MainWindow
{
    private sealed record ProfShot(string Path, DateTime TakenUtc, Guid EntryId, string Title, string Work, bool FromSteam);

    private List<ProfShot>? _profShots;
    private long _profShotsAt;
    private bool _profShotsRunning;
    private readonly List<Action> _profShotsWaiting = new();
    private int _profPreviewVer;
    private (string Path, string Key, BitmapSource Bmp, ProfileLook Look, string Label, string How)? _profPreview;

    private FrameworkElement ProfSheetAnchor => (FrameworkElement?)ProfAnchor("edit") ?? _profCard!;

    // ---------- The library's screenshots (listed off the UI thread, kept 30 s) ----------

    /// <summary>Lists every library screenshot (VN Library's captures and Steam's for Steam games), then runs <paramref name="then"/>
    /// on the UI thread. A fresh list (under 30 s old) is used as it is.</summary>
    private void PrepareProfileShots(Action? then)
    {
        if (_profShots is not null && Environment.TickCount64 - _profShotsAt < 30_000) { then?.Invoke(); return; }
        if (then is not null) _profShotsWaiting.Add(then);
        if (_profShotsRunning) return;
        _profShotsRunning = true;
        var eds = _vm.Entries.Select(e => (e.Id, e.Title, Work: ProfileStats.WorkKey(e.Model), Dir: S.Paths.ScreenshotsDir(e.Id), App: e.IsSteam ? e.Model.SteamAppId : null)).ToList();
        var sw = Stopwatch.StartNew();
        Task.Run(() =>
        {
            string? root = null; bool tried = false;
            var all = new List<ProfShot>();
            foreach (var ed in eds)
            {
                string? steam = null;
                if (ed.App is int a)
                {
                    if (!tried) { tried = true; try { root = App.Services.DetectSteamRoot(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { } }
                    steam = SteamScreenshots.FindFolder(root, a);
                }
                foreach (var p in PersonalScreenshots.List(ed.Dir, steam)) all.Add(new ProfShot(p.Path, p.TakenUtc, ed.Id, ed.Title, ed.Work, p.FromSteam));
            }
            return all.DistinctBy(s => s.Path, StringComparer.OrdinalIgnoreCase).OrderByDescending(s => s.TakenUtc).ToList();
        }).ContinueWith(t =>
        {
            _profShotsRunning = false;
            if (t.IsCompletedSuccessfully) { _profShots = t.Result; _profShotsAt = Environment.TickCount64; }
            else { _profShots ??= new(); Log.Warn($"My Profile: library screenshots not listed: {t.Exception?.GetBaseException().Message}"); }
            Log.Info($"My Profile: {_profShots.Count} library screenshot(s) listed in {sw.ElapsedMilliseconds} ms");
            var waiting = _profShotsWaiting.ToList();
            _profShotsWaiting.Clear();
            foreach (var w in waiting) w();
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    /// <summary>Runs <paramref name="open"/> once the screenshot list is there, but only if the sheet that asked is still the one shown.</summary>
    private void WithProfileShots(Action open)
    {
        if (_profShots is not null && Environment.TickCount64 - _profShotsAt < 30_000) { open(); return; }
        int sheet = _tvSheetVersion;
        PrepareProfileShots(() => { if (ProfileOpen && TvSheetOpen && sheet == _tvSheetVersion) open(); });
    }

    private static Func<Task<string?>> FileSource(string path) => () => Task.FromResult<string?>(path);

    private string? PickPictureFile(string title, string initialDir)
    {
        if (DebugEnv("VNLIBRARY_DEBUG_PICK_IMAGE") is { Length: > 0 } dbg) // verification only ("cancel" = the dialog was cancelled)
        {
            Log.Info($"My Profile: {title}: debug pick '{dbg}'");
            return dbg == "cancel" ? null : dbg;
        }
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = title, Filter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.webp|All files|*.*", InitialDirectory = initialDir };
        return dlg.ShowDialog(this) == true ? dlg.FileName : null;
    }

    // ---------- Avatar ----------

    private void OpenAvatarSheet() => OpenAvatarSheet(null);

    private void OpenAvatarSheet(string? focusKey, bool quiet = false)
    {
        if (!ProfileOpen) return;
        var rows = new List<SheetRow>
        {
            new(null, false, "A game's poster", false, "Use a game's poster", () => OpenAvatarGameSheet(null)) { Glyph = "", Opens = true, Key = "games", Note = "From your library" },
            new(null, false, "Browse for a picture…", false, "Browse for a picture", BrowseAvatar) { Glyph = "", Opens = true, Key = "browse", Note = "Any picture on this PC" },
        };
        var shots = _profShots is not null && Environment.TickCount64 - _profShotsAt < 30_000 ? _profShots : null;
        if (shots is null)
            rows.Add(new SheetRow(null, false, "Looking for your screenshots…", false, "Looking for your screenshots", () => { }) { Glyph = "", Enabled = false, Key = "wait" });
        else if (shots.Count > 0)
        {
            rows.Add(new SheetRow(null, false, "Recent screenshots", false, "Recent screenshots", () => { }) { Heading = true });
            foreach (var s in shots.Take(8))
            {
                var path = s.Path; var title = s.Title;
                rows.Add(new SheetRow(null, false, title, false, $"Use a screenshot of {title}, {s.TakenUtc.ToLocalTime():d MMM yyyy}",
                    () => ConfirmAvatar(FileSource(path), $"screenshot of '{title}'", portrait: false, back: () => OpenAvatarSheet(path)))
                { Thumb = FileSource(path), ThumbShape = SheetThumb.Round, Note = s.TakenUtc.ToLocalTime().ToString("d MMM yyyy"), Key = path, Opens = true });
            }
        }
        if (!string.IsNullOrWhiteSpace(S.Settings.ProfileAvatar))
            rows.Insert(0, new SheetRow(null, false, "Adjust framing…", false, "Adjust the framing of your avatar", AdjustAvatar) // v1.44.2
            { Glyph = "\uE7A8", Opens = true, Key = "adjust", Note = S.Settings.ProfileAvatarFraming is { Length: > 0 } af ? FramingNote(ProfileFraming.Parse(af)) : "Zoom and move" });
        if (!string.IsNullOrWhiteSpace(S.Settings.ProfileAvatar))
            rows.Add(new SheetRow(null, false, "Reset to my initial", false, "Reset avatar", () => ResetAvatar("sheet")) { Glyph = "", Key = "reset" });
        const string sub = "A poster, a screenshot from your library or any picture you browse to. You see the round crop before it is used.";
        OpenTvSheet("Choose avatar", sub, rows, ProfSheetAnchor, "profile avatar", back: () => OpenEditProfileSheet("avatar"), focusKey: focusKey,
            onCancel: () => FocusProfile("edit"), width: TvMenuWidth + 120, quiet: quiet);
        if (shots is null) WithProfileShots(() => OpenAvatarSheet(FocusedSheetKey(rows) ?? focusKey, quiet: true));
    }

    /// <summary>The <see cref="SheetRow.Key"/> of the focused row of the open sheet (built from <paramref name="rows"/>), if any.</summary>
    private string? FocusedSheetKey(List<SheetRow> rows)
    {
        var buttons = TvSheetRows.Children.OfType<Button>().ToList();
        int i = PadNavigator.FocusOf(this) is Button b ? buttons.IndexOf(b) : -1;
        var choices = rows.Where(r => !r.Heading).ToList();
        return i >= 0 && i < choices.Count ? choices[i].Key : null;
    }

    private void OpenAvatarGameSheet(string? focusKey)
    {
        var rows = _vm.Entries.Where(e => e.Cover is not null && !e.CoverIsPlaceholder)
            .GroupBy(e => ProfileStats.WorkKey(e.Model), StringComparer.OrdinalIgnoreCase).Select(g => g.OrderBy(e => e.Model.IsDemo).First())
            .OrderByDescending(e => e.EffectiveLastPlayedUtc ?? e.Model.AddedUtc).Take(60)
            .Select(e =>
            {
                var vm = e; string key = e.Id.ToString();
                return new SheetRow(null, false, e.Title, false, $"Use the poster of {e.Title}", () => AvatarFromEntry(vm, back: () => OpenAvatarGameSheet(key)))
                { ThumbImage = e.Cover, ThumbShape = SheetThumb.Poster, Key = key, Opens = true };
            }).ToList();
        if (rows.Count == 0) rows.Add(new SheetRow(null, false, "No posters in your library yet", false, "No posters", () => { }) { Enabled = false });
        OpenTvSheet("A game's poster", "The top of the poster becomes your round avatar; you see it before it is used.", rows, ProfSheetAnchor, "profile avatar games",
            back: () => OpenAvatarSheet("games"), focusKey: focusKey, onCancel: () => FocusProfile("edit"), width: TvMenuWidth + 120);
    }

    private void AvatarFromEntry(EntryViewModel e, Action back)
    {
        var paths = S.Paths; var cover = e.Model.EffectiveCoverFile; string title = e.Title;
        ConfirmAvatar(() => Task.FromResult(paths.ResolveArt(cover)), $"poster of '{title}'", portrait: true, back);
    }

    private void BrowseAvatar()
    {
        var file = PickPictureFile("Choose avatar", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures));
        if (file is null) { Log.Info("My Profile: avatar Browse cancelled"); return; } // the sheet stays as it was
        ConfirmAvatar(FileSource(file), "browsed", portrait: false, back: () => OpenAvatarSheet("browse"));
    }

    // ---------- Background ----------

    private void OpenBackgroundSheet(string? focusKey = null)
    {
        if (!ProfileOpen) return;
        var m = BuildProfileModel();
        bool custom = S.Settings.ProfileBackground is { Length: > 0 };
        var fav = m.Favorite;
        var paths = S.Paths; var shots = S.Screenshots;
        var rows = new List<SheetRow>
        {
            new(null, false, "Automatic", !custom, "Background: automatic", () => SetProfileBackground(null, null, "automatic"))
            {
                SavedText = "Chosen", Key = "auto", Sub = fav is { } f ? $"Artwork of {f.Title}" : $"Built-in until you choose a {FavoriteLabel}",
                Thumb = fav is null ? null : FavoriteArtSource(fav.Model, paths, shots), ThumbShape = SheetThumb.Wide,
            },
        };
        if (fav is not null)
        {
            string work = ProfileStats.WorkKey(fav.Model), title = fav.Title;
            rows.Add(new SheetRow(null, false, $"Screenshots from {FavoriteLabel}", false, $"Screenshots from your {FavoriteLabel}, {title}",
                () => OpenBgTitleShots(work, title, back: () => OpenBackgroundSheet("favshots"))) { Glyph = "", Opens = true, Key = "favshots", Sub = title });
        }
        rows.Add(new SheetRow(null, false, "Screenshots from other titles…", false, "Screenshots from other titles", () => OpenBgTitlesSheet(null)) { Glyph = "", Opens = true, Key = "titles" });
        rows.Add(new SheetRow(null, false, "A picture on this PC…", false, "A picture on this PC", BrowseBackground) { Glyph = "", Opens = true, Key = "pics", Note = "Browse" });
        rows.Add(new SheetRow(null, false, "Search Google Images", false, "Search Google Images", () => { if (fav is not null) OpenImageSearch(fav.Title); })
        {
            Glyph = "", Stay = true, Key = "google", Enabled = fav is not null,
            Sub = fav is null ? $"Choose a {FavoriteLabel} first, or open a title's screenshots" : $"“{ImageSearch.Query(fav.Title)}” opens in your browser",
        });
        if (custom) rows.Insert(1, new SheetRow(null, false, "Adjust framing…", false, "Adjust the framing of your background", AdjustBackground) // v1.44.2
            { Glyph = "\uE7A8", Opens = true, Key = "adjust", Sub = S.Settings.ProfileBackgroundLabel ?? "Your picture", Note = FramingNote(BgFramingInUse) });
        if (custom) rows.Add(new SheetRow(null, false, "Reset to automatic", false, "Reset background", () => SetProfileBackground(null, null, "reset")) { Glyph = "", Key = "reset" });
        string sub = (custom ? $"Now: {S.Settings.ProfileBackgroundLabel ?? "a picture you chose"}. " : "") + "The page's colours follow the background; you see a picture on the page before it is used.";
        OpenTvSheet("Background", sub, rows, ProfSheetAnchor, "profile background", back: () => OpenEditProfileSheet("bg"), focusKey: focusKey,
            onCancel: () => FocusProfile("edit"), width: TvMenuWidth + 160);
    }

    /// <summary>The Favorite VN's artwork as the automatic background uses it (wide art, else the cover), found off the UI thread.</summary>
    private static Func<Task<string?>> FavoriteArtSource(LibraryEntry fav, Core.Storage.AppPaths paths, ScreenshotCache shots) => () =>
    {
        var choice = ResolveHeroArt(fav, paths, shots, allowDownload: false);
        string? p = choice.Display == HeroDisplay.Wide && choice.Path is { } wp && File.Exists(wp) ? wp : paths.ResolveArt(fav.EffectiveCoverFile);
        return Task.FromResult(p);
    };

    private List<EntryViewModel> EditionsOfWork(string work) =>
        _vm.Entries.Where(e => string.Equals(ProfileStats.WorkKey(e.Model), work, StringComparison.OrdinalIgnoreCase)).ToList();

    private static List<VndbImage> WorkGallery(IEnumerable<EntryViewModel> editions) =>
        editions.OrderBy(e => e.Model.IsDemo).SelectMany(e => e.Gallery).DistinctBy(g => g.Url).ToList();

    private void OpenBgTitlesSheet(string? focusKey)
    {
        WithProfileShots(() =>
        {
            var shots = S.Screenshots;
            var mine = (_profShots ?? new()).GroupBy(s => s.Work, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
            var works = _vm.Entries.GroupBy(e => ProfileStats.WorkKey(e.Model), StringComparer.OrdinalIgnoreCase)
                .Select(g => (Key: g.Key, Vm: g.OrderBy(e => e.Model.IsDemo).ThenByDescending(e => e.EffectiveLastPlayedUtc ?? DateTime.MinValue).First(),
                              Mine: mine.GetValueOrDefault(g.Key) ?? new List<ProfShot>(), Gallery: WorkGallery(g)))
                .Where(w => w.Mine.Count + w.Gallery.Count > 0)
                .OrderByDescending(w => w.Vm.EffectiveLastPlayedUtc ?? w.Vm.Model.AddedUtc).Take(80).ToList();
            var rows = works.Select(w =>
            {
                string key = w.Key, title = w.Vm.Title;
                int n = w.Mine.Count + w.Gallery.Count;
                // the list never downloads: a picture already on this PC (yours, or VNDB's cached one), else the poster in memory
                string? local = w.Mine.FirstOrDefault()?.Path
                    ?? w.Gallery.Take(3).Select(g => shots.TryGet(g.Url) ?? (g.Thumbnail is { } tu ? shots.TryGet(tu) : null)).FirstOrDefault(x => x is not null);
                return new SheetRow(null, false, title, false, $"Screenshots from {title}, {n}", () => OpenBgTitleShots(key, title, back: () => OpenBgTitlesSheet(key)))
                {
                    Thumb = local is null ? null : FileSource(local), ThumbImage = local is null && !w.Vm.CoverIsPlaceholder ? w.Vm.Cover : null,
                    ThumbShape = local is null ? SheetThumb.Poster : SheetThumb.Wide,
                    Note = n == 1 ? "1 screenshot" : $"{n} screenshots", Key = key, Opens = true,
                };
            }).ToList();
            if (rows.Count == 0) rows.Add(new SheetRow(null, false, "No screenshots yet", false, "No screenshots", () => { }) { Enabled = false, Sub = "Take one while playing, or link a title to VNDB" });
            OpenTvSheet("Screenshots from other titles", "Yours and VNDB's, per title.", rows, ProfSheetAnchor, "profile background titles",
                back: () => OpenBackgroundSheet("titles"), focusKey: focusKey, onCancel: () => FocusProfile("edit"), width: TvMenuWidth + 160);
        });
    }

    private void OpenBgTitleShots(string work, string title, Action back, string? focusKey = null)
    {
        WithProfileShots(() =>
        {
            var shots = S.Screenshots;
            var mine = (_profShots ?? new()).Where(s => string.Equals(s.Work, work, StringComparison.OrdinalIgnoreCase)).ToList();
            var gallery = WorkGallery(EditionsOfWork(work));
            Action again(string key) => () => OpenBgTitleShots(work, title, back, key);
            var rows = new List<SheetRow>();
            if (mine.Count > 0)
            {
                rows.Add(new SheetRow(null, false, "My screenshots", false, "My screenshots", () => { }) { Heading = true });
                foreach (var s in mine.Take(40))
                {
                    string path = s.Path, when = s.TakenUtc.ToLocalTime().ToString("d MMM yyyy, HH:mm");
                    rows.Add(new SheetRow(null, false, s.FromSteam ? "Steam screenshot" : "My screenshot", false, $"My screenshot of {title}, {when}",
                        () => PreviewBackground(FileSource(path), $"Screenshot of {title}", "library screenshot", again(path)))
                    { Thumb = FileSource(path), Note = when, Key = path, Opens = true });
                }
            }
            if (gallery.Count > 0)
            {
                rows.Add(new SheetRow(null, false, "From VNDB", false, "From VNDB", () => { }) { Heading = true });
                for (int i = 0; i < Math.Min(gallery.Count, 40); i++)
                {
                    var g = gallery[i]; int n = i + 1;
                    rows.Add(new SheetRow(null, false, $"VNDB screenshot {n}", false, $"VNDB screenshot {n} of {title}",
                        () => PreviewBackground(async () => shots.TryGet(g.Url) ?? await shots.GetAsync(g.Url), $"VNDB screenshot of {title}", "VNDB screenshot", again(g.Url)))
                    {
                        Thumb = async () => shots.TryGet(g.Url) ?? (g.Thumbnail is { } tu ? shots.TryGet(tu) ?? await shots.GetAsync(tu) : await shots.GetAsync(g.Url)),
                        Note = $"{g.Width} × {g.Height}", Key = g.Url, Opens = true,
                    });
                }
            }
            if (rows.Count == 0)
                rows.Add(new SheetRow(null, false, "No screenshots for this title yet", false, "No screenshots", () => { })
                { Enabled = false, Sub = "Take one while playing, or link the title to VNDB in its Details" });
            rows.Add(new SheetRow(null, false, "Search Google Images", false, $"Search Google Images for {title}", () => OpenImageSearch(title))
            { Glyph = "", Stay = true, Key = "google", Sub = $"“{ImageSearch.Query(title)}”; then use A picture on this PC…" });
            OpenTvSheet("Screenshots", title, rows, ProfSheetAnchor, "profile background shots", back: back, focusKey: focusKey,
                onCancel: () => FocusProfile("edit"), width: TvMenuWidth + 160);
        });
    }

    private void BrowseBackground()
    {
        // a picture saved from the browser (Search Google Images) is usually in Downloads
        string downloads = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        var file = PickPictureFile("Choose a background", Directory.Exists(downloads) ? downloads : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures));
        if (file is null) { Log.Info("My Profile: background Browse cancelled"); return; }
        PreviewBackground(FileSource(file), $"Picture: {System.IO.Path.GetFileNameWithoutExtension(file)}", "browsed", back: () => OpenBackgroundSheet("pics"));
    }

    private void OpenImageSearch(string title)
    {
        string q = ImageSearch.Query(title), url = ImageSearch.Url(title);
        Log.Info($"My Profile: Google Images for “{q}”");
        _vm.SetStatus($"Google Images: “{q}”. Save a picture you like, then choose A picture on this PC….");
        if (Environment.GetEnvironmentVariable("VNLIBRARY_DEBUG_NO_LAUNCH") == "1") { Log.Info($"Debug: browser not opened (VNLIBRARY_DEBUG_NO_LAUNCH): {url}"); return; }
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            Log.Warn($"My Profile: browser not opened: {ex.Message}");
            _vm.SetStatus("The browser couldn't be opened.", error: true);
        }
    }

    /// <summary>The previewed picture goes; the background and colours in use come back.</summary>
    private void EndBgPreview()
    {
        ++_profPreviewVer;
        CancelFramer("closed (back)"); // v1.44.2 the framing in use comes back with the picture
        if (_profPreview is null) return;
        _profPreview = null;
        if (ProfileOpen) ShowProfileBackdrop(_profBgBmp, _profBgLook, fade: Animate && !_bgAdjust);
        Log.Info("My Profile: background preview closed; the background in use is back");
    }

    /// <summary>A custom background (a copy in the profile folder, so moving or deleting the original doesn't matter), or automatic
    /// (null). The Favorite VN is not touched. A previewed picture's processed copy is reused, so nothing is processed again.</summary>
    private void SetProfileBackground(string? source, string? label, string how, (string Key, BitmapSource Bmp, ProfileLook Look)? prepared = null, ArtFraming? framing = null)
    {
        var old = S.Settings.ProfileBackground;
        string? rel = null;
        if (source is not null)
        {
            try
            {
                if (prepared is null && Art.Load(source, 64) is null) throw new IOException("not a picture VN Library can read");
                var dir = System.IO.Path.Combine(S.Paths.Root, "profile");
                Directory.CreateDirectory(dir);
                rel = System.IO.Path.Combine("profile", $"background-{DateTime.UtcNow:yyyyMMddHHmmss}{System.IO.Path.GetExtension(source).ToLowerInvariant()}");
                string full = System.IO.Path.Combine(S.Paths.Root, rel);
                File.Copy(source, full, overwrite: true);
                if (prepared is { } pr)
                {
                    string key = ProfileBgKey(full, false), cache = ProfileCacheDir;
                    try
                    {
                        File.Copy(System.IO.Path.Combine(cache, $"bg-{pr.Key}.jpg"), System.IO.Path.Combine(cache, $"bg-{key}.jpg"), overwrite: true);
                        File.Copy(System.IO.Path.Combine(cache, $"bg-{pr.Key}.look"), System.IO.Path.Combine(cache, $"bg-{key}.look"), overwrite: true);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Info($"My Profile: processed copy not kept ({ex.Message}); it is made again next time"); }
                    _profBgKey = key; _profBgBmp = pr.Bmp; _profBgLook = pr.Look; // shown as it is: no second fade, nothing processed again
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
            {
                Log.Warn($"My Profile: background from {how} not saved: {ex.Message}");
                _vm.SetStatus($"That picture couldn't be used: {ex.Message}", error: true);
                if (ProfileOpen) { ShowProfileBackdrop(_profBgBmp, _profBgLook, fade: false); Dispatcher.BeginInvoke(() => FocusProfile("edit"), DispatcherPriority.Loaded); }
                return;
            }
        }
        S.Settings.ProfileBackground = rel;
        S.Settings.ProfileBackgroundLabel = rel is null ? null : label;
        S.Settings.ProfileBackgroundFraming = rel is null || framing is not { IsDefault: false } fset ? null : ProfileFraming.Serialize(fset); // v1.44.2
        S.SaveSettings();
        if (old != rel) DeleteOldAvatar(old, rel); // the same "only our own copies in profile\" rule as the avatar
        Log.Info($"My Profile: background → {(rel is null ? "automatic" : $"{rel} ({label}), framing {S.Settings.ProfileBackgroundFraming ?? "default"}")} ({how}); Favorite VN unchanged ({ProfileFavoriteKey ?? "none"})");
        _vm.SetStatus(rel is null ? "Background: automatic." : "Background saved.");
        if (!ProfileOpen) return;
        RefreshProfileBackdrop(show: true, "background changed");
        BuildProfile();
        Dispatcher.BeginInvoke(() => FocusProfile("edit"), DispatcherPriority.Loaded);
    }

    /// <summary>v1.44.2 a short note for a framing ("Fill · 140 %", "Fit").</summary>
    private static string FramingNote(ArtFraming f) => f.Fit == ArtFit.Fit ? "Fit" : f.IsDefault ? "Fill" : $"Fill · {f.Zoom * 100:0} %";
}
