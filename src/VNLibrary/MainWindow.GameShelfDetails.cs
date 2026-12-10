using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Games;
using VNLibrary.Core.Input;
using VNLibrary.Core.Models;
using VNLibrary.Services;
using VNLibrary.ViewModels;
using VNLibrary.Views;

namespace VNLibrary;

/// <summary>
/// v1.45 Game Shelf Details: one screen for a catalog result, a Want to play game and a library game. Title, cover, year, edition,
/// description and the available screenshots; the actions follow what the game is (saved, installed, matched). Shows at once with
/// what is known and fills in from the cache or the catalog (off the UI thread). B / Esc goes back to where it was opened.
/// </summary>
public partial class MainWindow
{
    private sealed class GdSubject
    {
        public string? Id;
        public GameHit? Hit;
        public Guid? EntryId;
        public GsCard? Card;
    }

    private Grid? _gdRoot, _gdBigHost;
    private Image? _gdCover, _gdGlow, _gdBig;
    private TextBlock? _gdTitle, _gdSub, _gdSource, _gdText, _gdLaunch;
    private WrapPanel? _gdActions;
    private StackPanel? _gdShots;
    private ScrollViewer? _gdTextScroll;
    private GdSubject? _gd;
    private GameInfo? _gdInfo;
    private FrameworkElement? _gdAnchor;
    private Action? _gdBack;
    private int _gdVer;
    private string? _gdFocusKey;

    private bool GsDetailsOpen => _gdRoot is { Visibility: Visibility.Visible };

    private void EnsureGsDetails()
    {
        if (_gdRoot is not null) return;
        var host = (Grid)TvDdPage.Parent;
        _gdRoot = new Grid { Visibility = Visibility.Collapsed };
        Grid.SetRowSpan(_gdRoot, 2);
        AutomationProperties.SetName(_gdRoot, "Game Details");
        _gdRoot.Children.Add(new Border { Background = new SolidColorBrush(Color.FromRgb(0x0B, 0x08, 0x09)) });
        _gdGlow = new Image { Stretch = Stretch.UniformToFill, Opacity = 0.32, IsHitTestVisible = false };
        RenderOptions.SetBitmapScalingMode(_gdGlow, BitmapScalingMode.Linear);
        _gdRoot.Children.Add(_gdGlow);
        _gdRoot.Children.Add(new Border { IsHitTestVisible = false, Background = new LinearGradientBrush(Color.FromArgb(0xF2, 0x0B, 0x08, 0x09), Color.FromArgb(0xC0, 0x0B, 0x08, 0x09), 0) });
        var page = new Grid { Margin = new Thickness(72, 40, 72, 112) };
        page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        page.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var crumb = new TextBlock { Text = "GAME SHELF  /  DETAILS", FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 18) };
        crumb.SetResourceReference(TextBlock.ForegroundProperty, "T_FFEADFD9");
        page.Children.Add(crumb);
        var cols = new Grid();
        cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(400) });
        cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
        cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(cols, 1); page.Children.Add(cols);
        var coverFrame = new Border { Width = 400, Height = 600, VerticalAlignment = VerticalAlignment.Top, CornerRadius = new CornerRadius(14), ClipToBounds = true, Background = DiscoverFaceBrush };
        _gdCover = new Image { Stretch = Stretch.UniformToFill };
        RenderOptions.SetBitmapScalingMode(_gdCover, BitmapScalingMode.HighQuality);
        coverFrame.Child = _gdCover;
        cols.Children.Add(coverFrame);
        var text = new Grid();
        text.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        text.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        text.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        text.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetColumn(text, 2); cols.Children.Add(text);
        var head = new StackPanel();
        _gdTitle = new TextBlock { FontFamily = (FontFamily)FindResource("DisplayFont"), FontSize = 54, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, MaxHeight = 140, TextTrimming = TextTrimming.WordEllipsis };
        _gdTitle.SetResourceReference(TextBlock.ForegroundProperty, "T_FFF8F1EC");
        _gdSub = new TextBlock { FontSize = 24, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
        _gdSub.SetResourceReference(TextBlock.ForegroundProperty, "T_FFEADFD9");
        _gdSource = new TextBlock { FontSize = 18, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
        _gdSource.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        _gdLaunch = new TextBlock { FontSize = 18, Margin = new Thickness(0, 4, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        _gdLaunch.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        head.Children.Add(_gdTitle); head.Children.Add(_gdSub); head.Children.Add(_gdSource); head.Children.Add(_gdLaunch);
        text.Children.Add(head);
        _gdActions = new WrapPanel { Margin = new Thickness(0, 22, 0, 8) };
        Grid.SetRow(_gdActions, 1); text.Children.Add(_gdActions);
        _gdTextScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false, Margin = new Thickness(0, 12, 0, 10) };
        _gdText = new TextBlock { FontSize = 22, TextWrapping = TextWrapping.Wrap, LineHeight = 33 };
        _gdText.SetResourceReference(TextBlock.ForegroundProperty, "T_FFF8F1EC");
        _gdTextScroll.Content = _gdText;
        Grid.SetRow(_gdTextScroll, 2); text.Children.Add(_gdTextScroll);
        var shotScroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Margin = new Thickness(-10, 0, -10, 0) };
        _gdShots = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 10, 10, 10) };
        shotScroll.Content = _gdShots;
        Grid.SetRow(shotScroll, 3); text.Children.Add(shotScroll);
        _gdRoot.Children.Add(page);
        // a screenshot, large (A on a thumbnail; B closes it)
        _gdBigHost = new Grid { Visibility = Visibility.Collapsed, Background = new SolidColorBrush(Color.FromArgb(0xF4, 0x05, 0x04, 0x04)) };
        _gdBig = new Image { Stretch = Stretch.Uniform, Margin = new Thickness(72, 40, 72, 112) };
        RenderOptions.SetBitmapScalingMode(_gdBig, BitmapScalingMode.HighQuality);
        _gdBigHost.Children.Add(_gdBig);
        _gdBigHost.MouseLeftButtonUp += (_, _) => CloseGdBig("click");
        _gdRoot.Children.Add(_gdBigHost);
        host.Children.Insert(host.Children.IndexOf(TvDdPage) + 1, _gdRoot);
        Panel.SetZIndex(_gdRoot, Panel.GetZIndex(TvDdPage));
    }

    // ---------- open / close ----------

    private void OpenGsDetailsForCard(GsCard c, FrameworkElement? from, string how) =>
        OpenGsDetails(new GdSubject { Id = c.Id, Hit = c.Hit, Card = c, EntryId = GameEntryForHit(c.Id, c.Hit)?.Id }, from, how); // v1.47 any id, or title + year

    private void OpenGsDetailsForEntry(EntryViewModel vm, FrameworkElement? from, string how, Action? back = null) =>
        OpenGsDetails(new GdSubject { EntryId = vm.Id, Id = FindMeta(vm.Id)?.CatalogId }, from, how, back);

    private void OpenGsDetails(GdSubject s, FrameworkElement? from, string how, Action? back = null)
    {
        EnsureGsDetails();
        bool wasOpen = GsDetailsOpen;
        _gd = s; _gdInfo = null; _gdBack = back;
        if (!wasOpen) _gdAnchor = from;
        _gdFocusKey = null;
        _gdRoot!.Visibility = Visibility.Visible;
        CloseGdBig(null);
        RenderGsDetails();
        if (!wasOpen && Animate) PageEntrance(_gdRoot, dir: 0);
        CueAction(UiCue.Confirm, "Game Details opened", () => { });
        Log.Info($"Game Details: {s.Id ?? "(no catalog id)"} {(s.EntryId is Guid g ? $"entry {g} " : "")}'{GdTitle()}' ({how})");
        _ = FillGsDetailsAsync(++_gdVer);
    }

    private void CloseGsDetails(string how, bool refocus = true)
    {
        if (!GsDetailsOpen) return;
        _gdRoot!.Visibility = Visibility.Collapsed;
        _gdGlow!.Source = null; _gdCover!.Source = null; _gdShots!.Children.Clear();
        ++_gdVer;
        Log.Info($"Game Details closed ({how})");
        var back = _gdBack; var anchor = _gdAnchor;
        _gdBack = null; _gdAnchor = null; _gd = null;
        if (!refocus) return;
        CueAction(UiCue.Back, "Game Details closed", () => { });
        if (back is not null) { back(); QueueTvHints(); return; }
        Dispatcher.BeginInvoke(() =>
        {
            if (GsPageShown) { RebuildGsKeepFocus(); return; }
            if (anchor is { IsVisible: true }) { PadNavigator.SetFocus(anchor); QueueTvHints(); return; }
            EnsureTvFocus();
        }, DispatcherPriority.Loaded);
    }

    // ---------- the page's data ----------

    private EntryViewModel? GdEntry() => _gd?.EntryId is Guid g ? GameVms.FirstOrDefault(v => v.Id == g) : null;
    private string? GdId() => GameIds.Normalize(_gd?.Id ?? (_gd?.EntryId is Guid g ? FindMeta(g)?.CatalogId : null));
    private string GdTitle() => GdEntry()?.Title ?? _gdInfo?.Title ?? GameWant(GdId())?.Title ?? _gd?.Hit?.Title ?? _gd?.Card?.Title ?? "Game";

    private async Task FillGsDetailsAsync(int ver)
    {
        var id = GdId();
        if (id is null) return;
        var info = await GameInfoAsync(id);
        if (ver != _gdVer || !GsDetailsOpen) return;
        _gdInfo = info;
        RenderGsDetails();
        if (info is null && !GameIds.IsManual(id)) _gdSource!.Text += " · The catalog couldn't be reached; showing what is saved on this PC.";
    }

    private void RenderGsDetails()
    {
        if (_gd is null) return;
        var keep = PadNavigator.FocusOf(this) is FrameworkElement { Tag: string t } f && _gdRoot!.IsAncestorOf(f) ? t : _gdFocusKey;
        var entry = GdEntry();
        var id = GdId();
        var info = _gdInfo;
        var want = GameWant(id);
        var meta = entry is not null ? FindMeta(entry.Id) : null;
        _gdTitle!.Text = GdTitle();
        int? year = meta?.Year ?? info?.Year ?? want?.Year ?? _gd.Hit?.Year ?? _gd.Card?.Year;
        var sub = new List<string>();
        if (entry is not null && !EditionLabels.IsGeneric(entry.Edition)) sub.Add(entry.Edition);
        var kindText = info?.Kind ?? want?.Note ?? _gd.Hit?.Note;
        if (year is int y && !(kindText?.StartsWith(y.ToString()) ?? false)) sub.Add(y.ToString()); // "2001 survival horror video game…" already says it
        if (kindText is { Length: > 0 } kind) sub.Add(kind);
        if (info?.Developer is { Length: > 0 } dev && !sub.Any(x => x.Contains(dev, StringComparison.OrdinalIgnoreCase))) sub.Add(dev);
        if (info?.Platforms is { Count: > 0 } plats) sub.Add(string.Join(", ", plats.Take(6))); // v1.47 IGDB's platforms
        _gdSub!.Text = string.Join("  ·  ", sub);
        _gdSource!.Text = id is null ? "Not matched to the catalog yet: Match to catalog finds its details."
            : GameIds.IsManual(id) ? "Details entered by you."
            : $"Details from {GameIds.SourceName(id)}{(info?.SourceUrl is { } su ? $" ({su.Replace("https://www.", "")})" : "")}{(info?.SteamAppId is int app && !id.StartsWith("steam:") ? $" (Steam store page {app})" : "")}{(info is not null ? $", saved on this PC {info.FetchedUtc.ToLocalTime():d MMM yyyy}" : "")}."
              + (meta is not null && (meta.CoverManual || meta.DescriptionManual || meta.TitleManual) ? " Your own " + string.Join(", ", new[] { meta.TitleManual ? "title" : null, meta.DescriptionManual ? "description" : null, meta.CoverManual ? "cover" : null }.OfType<string>()) + " stays." : "");
        _gdLaunch!.Text = entry is null ? (want is not null ? "On Want to play · not installed" : "")
            : entry.Model.Source == EntrySource.Steam ? $"Launch: Steam (app {entry.Model.SteamAppId})"
            : $"Launch: {entry.Model.ExePath}{(string.IsNullOrWhiteSpace(entry.Model.Arguments) ? "" : $"  {entry.Model.Arguments}")}";
        var desc = entry is not null && !string.IsNullOrWhiteSpace(entry.Model.Description) ? entry.Model.Description : info?.Description;
        _gdText!.Text = string.IsNullOrWhiteSpace(desc) ? (id is null ? "No description yet. Match the game to the catalog, or write one in Game settings." : "No description saved for this game.") : desc;
        _gdTextScroll!.ScrollToVerticalOffset(0);
        // cover: the library game's own, else the cached catalog cover, else the poster's
        if (entry?.Model.EffectiveCoverFile is { } ecf) { if (entry.Cover is { } ec) SetGdCover(ec); LoadGdPicture(ecf, 700, bmp => { if (bmp is not null) SetGdCover(bmp); }); } // the file itself: a new cover may still be decoding in the view model
        else if (_gd.Card?.Cover is { } cc && info?.CoverFile is null) SetGdCover(cc);
        else LoadGdPicture(info?.CoverFile ?? want?.CoverFile ?? (id is not null ? CachedCoverFile(id) : null), 700, bmp => SetGdCover(bmp));
        BuildGdActions(entry, id, want);
        BuildGdShots(info);
        Dispatcher.BeginInvoke(() => FocusGdAction(keep), DispatcherPriority.Loaded);
        QueueTvHints();
    }

    private void SetGdCover(ImageSource? bmp)
    {
        _gdCover!.Source = bmp;
        _gdGlow!.Source = bmp is BitmapSource b ? TinyCover.Of(b) : null;
    }

    private void LoadGdPicture(string? rel, int width, Action<ImageSource?> done)
    {
        var path = S.Paths.ResolveArt(rel);
        if (path is null || !File.Exists(path)) { done(null); return; }
        int ver = _gdVer;
        _ = Task.Run(() => (ImageSource?)Art.Load(path, width)).ContinueWith(t =>
        {
            if (ver == _gdVer && GsDetailsOpen) done(t.IsCompletedSuccessfully ? t.Result : null);
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private void BuildGdActions(EntryViewModel? entry, string? id, GameWantItem? want)
    {
        _gdActions!.Children.Clear();
        void Add(string text, string glyph, string key, Action run, bool primary = false)
        {
            var b = GsBarButton(text, glyph, "gda-" + key, run, primary);
            b.Margin = new Thickness(0, 0, 14, 14);
            _gdActions.Children.Add(b);
        }
        if (entry is not null)
        {
            Add("Play", MenuGlyphs.Play, "play", () => Launch(entry, "Game Details"), primary: true);
            int q = _queue.IndexOf(entry.Id);
            Add(q >= 0 ? $"In Play Next (#{q + 1})" : "Add to Play Next", MenuGlyphs.Queue, "queue", () => { TogglePlayNext(entry, "Game Details"); RenderGsDetails(); });
            Add(entry.IsFavorite ? "Favorite" : "Add to favorites", entry.IsFavorite ? "" : "", "fav", () => { ToggleFavorite(entry); RenderGsDetails(); });
            Add(id is null ? "Match to catalog…" : "Change catalog match…", MenuGlyphs.Search, "match", () => StartGsMatch(entry, "Game Details"), primary: id is null);
            if (id is not null && !GameIds.IsManual(id)) Add("Refresh details", "\uE72C", "refresh", () => _ = RefreshGd(id)); // v1.47 for library games too
            if (_gdInfo?.SourceUrl is { } eu) Add("Open on IGDB", MenuGlyphs.Open, "igdb", () => WantOpenUrl(eu, "www.igdb.com"));
            Add("Game settings…", "", "settings", () => EditGame(entry, EditSection.Details, () => { if (GsDetailsOpen) RenderGsDetails(); }));
            Add("Artwork…", MenuGlyphs.Picture, "art", () => EditGame(entry, EditSection.Artwork, () => { if (GsDetailsOpen) RenderGsDetails(); }));
            if (want is not null) Add("Remove from Want to play", MenuGlyphs.Remove, "save", () => { RemoveWantGame(want.Id, "Game Details"); RenderGsDetails(); });
            else if (id is not null) Add("Save to Want to play", MenuGlyphs.Save, "save", () => { SaveWantGame(null, _gdInfo ?? S.Games.ReadInfo(id), "Game Details"); RenderGsDetails(); });
            return;
        }
        if (id is null) return;
        if (want is null) Add("Save to Want to play", MenuGlyphs.Save, "save", () => { SaveWantGame(_gd?.Hit, _gdInfo, "Game Details"); RenderGsDetails(); }, primary: true);
        Add("Link a local copy…", MenuGlyphs.LinkLocal, "link", () => _ = GsLinkExecutable(id, _gd?.Hit, "Game Details"), primary: want is not null);
        if (GameVms.Count > 0) Add("Link a game in your library…", "", "linkentry", () => OpenGdLinkEntrySheet(id));
        if (want is not null) Add("Remove from Want to play", MenuGlyphs.Remove, "save", () => { RemoveWantGame(want.Id, "Game Details"); RenderGsDetails(); });
        if (GameIds.IsManual(id) || _gdInfo?.CoverFile is null) Add("Choose a cover…", MenuGlyphs.Picture, "cover", () => ChooseWantCover(id));
        if (!GameIds.IsManual(id)) Add("Refresh details", "", "refresh", () => _ = RefreshGd(id));
        if (_gdInfo?.SourceUrl is { } u) Add("Open on IGDB", MenuGlyphs.Open, "igdb", () => WantOpenUrl(u, "www.igdb.com")); // v1.47 the visible source link
    }

    private void BuildGdShots(GameInfo? info)
    {
        _gdShots!.Children.Clear();
        if (info is null) return;
        int n = 0;
        foreach (var shot in info.Shots.Where(s => s.File is not null))
        {
            int i = n++;
            var img = new Image { Stretch = Stretch.UniformToFill };
            var face = new Border { Width = 288, Height = 162, CornerRadius = new CornerRadius(8), ClipToBounds = true, Background = DiscoverFaceBrush, Child = img };
            var b = new Button { Style = (Style)FindResource("TvRailCard"), Tag = "gdshot", Width = 288, Height = 162, Margin = new Thickness(0, 0, 18, 0), Content = face, DataContext = shot.File };
            AutomationProperties.SetName(b, $"Screenshot {i + 1} of {info.Shots.Count(s => s.File is not null)}");
            b.Click += (_, _) => OpenGdBig(shot.File!);
            b.GotFocus += (_, _) => QueueTvHints();
            _gdShots.Children.Add(b);
            LoadGdPicture(shot.File, 420, bmp => img.Source = bmp);
        }
        if (n > 0) Log.Info($"Game Details: {n} screenshot(s) for {info.Id}");
    }

    private void OpenGdBig(string rel)
    {
        LoadGdPicture(rel, 1920, bmp => _gdBig!.Source = bmp);
        _gdBigHost!.Visibility = Visibility.Visible;
        QueueTvHints();
    }

    private bool CloseGdBig(string? how)
    {
        if (_gdBigHost is not { Visibility: Visibility.Visible }) return false;
        _gdBigHost.Visibility = Visibility.Collapsed;
        _gdBig!.Source = null;
        if (how is not null) QueueTvHints();
        return true;
    }

    private void FocusGdAction(string? tag)
    {
        if (!GsDetailsOpen || TvSheetOpen || OskOpen || OwnedWindows.OfType<Window>().Any(w => w.IsVisible)) return;
        var all = PadNavigator.Collect(_gdRoot!, null).Where(x => x.IsVisible).ToList();
        var target = all.FirstOrDefault(x => x.Tag as string == tag) ?? _gdActions!.Children.OfType<Button>().FirstOrDefault();
        if (target is null) return;
        PadNavigator.SetFocus(target);
        QueueTvHints();
    }

    private async Task RefreshGd(string id)
    {
        _vm.SetStatus("Updating the game's details…");
        var entry = GdEntry();
        var info = await GameInfoAsync(id, refresh: true);
        _gdInfo = info ?? _gdInfo;
        if (info is not null && entry is not null)
        {
            // v1.47 a library game takes the fresh details the same way as a match: launch, controller, play history and your own art stay
            try { ApplyGameMatch(entry, info, "Refresh details"); }
            catch (InvalidOperationException ex) { Log.Error("Game Shelf: refresh refused", ex); }
        }
        else _vm.SetStatus(info is null ? "The catalog couldn't be reached. The saved details stay." : $"Updated \"{info.Title}\".");
        if (GsDetailsOpen) RenderGsDetails();
    }

    private void ChooseWantCover(string id)
    {
        string? picked;
        if (DebugEnv("VNLIBRARY_DEBUG_PICK_IMAGE") is { Length: > 0 } dbg) picked = dbg == "cancel" ? null : dbg; // verification only
        else if (DebugHooks) { Log.Info("Debug: cover picker cancelled (no real dialog in a test window)"); picked = null; }
        else { var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Choose a cover", Filter = "Pictures|*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif" }; picked = dlg.ShowDialog(this) == true ? dlg.FileName : null; }
        if (picked is null) return;
        try
        {
            var dir = S.Games.CacheDir(id);
            Directory.CreateDirectory(dir);
            foreach (var old in Directory.EnumerateFiles(dir, "cover.*")) File.Delete(old);
            var dest = Path.Combine(dir, "cover" + Path.GetExtension(picked).ToLowerInvariant());
            File.Copy(picked, dest, true);
            var rel = Path.GetRelativePath(S.Paths.Root, dest);
            if (GameWant(id) is { } w) w.CoverFile = rel;
            if (S.Games.ReadInfo(id) is { } info) { info.CoverFile = rel; S.Games.WriteInfo(info); _gdInfo = info; }
            SaveGameShelf("cover chosen");
            Log.Info($"Game Shelf: cover for {id} chosen by hand");
            if (GsDetailsOpen) RenderGsDetails();
        }
        catch (Exception ex) { Log.Error("Game Shelf: cover copy failed", ex); _vm.SetStatus($"Couldn't use that picture: {ex.Message}", error: true); }
    }

    // ---------- link / match ----------

    private async Task GsLinkExecutable(string id, GameHit? hit, string how)
    {
        if (GameWant(id) is null && !GameIds.IsManual(id))
        {
            // linking keeps the game on Want to play too, so it shows as installed there
            var info0 = await GameInfoAsync(id);
            SaveWantGame(hit, info0, $"{how}: link");
        }
        var vm = await LinkWantToExecutable(id, how);
        if (vm is null) return;
        if (GsDetailsOpen) { _gd = new GdSubject { Id = id, EntryId = vm.Id }; RenderGsDetails(); FocusGdAction("gda-play"); }
        else RebuildGsKeepFocus();
    }

    private void OpenGdLinkEntrySheet(string id)
    {
        var anchor = PadNavigator.FocusOf(this) as FrameworkElement ?? _gdActions!;
        var rows = new List<SheetRow>();
        foreach (var vm in GameVms.OrderBy(v => FindMeta(v.Id)?.CatalogId is null ? 0 : 1).ThenBy(v => v.Title, StringComparer.CurrentCultureIgnoreCase))
        {
            var target = vm;
            var cat = FindMeta(vm.Id)?.CatalogId;
            rows.Add(new SheetRow(null, false, vm.Title, false, $"Link to {vm.Title}", () => { _ = LinkWantToEntry(id, target, "Details › Link a game in your library").ContinueWith(_ => { if (GsDetailsOpen) { _gd = new GdSubject { Id = id, EntryId = target.Id }; RenderGsDetails(); } }, TaskScheduler.FromCurrentSynchronizationContext()); })
                { Glyph = "", Sub = cat is null ? (EditionLabels.IsGeneric(vm.Edition) ? "Not matched" : vm.Edition) : $"Has {GameIds.SourceName(cat)} details", Key = vm.Id.ToString() });
        }
        OpenTvSheet("Link a game in your library", "The saved game and the library game become one; nothing is added", rows, anchor, "game link entry", width: TvMenuWidth + 120); // v1.46 wider: long titles wrap less
    }

    /// <summary>Match a library game: search with its title (edition left out), pick a result, or enter details by hand.</summary>
    private void StartGsMatch(EntryViewModel vm, string how, string? query = null)
    {
        var q = query ?? GameTitles.SplitEdition(vm.Title).Base;
        AskName("Find in the game catalog", q, "Search", text => _ = ShowGsMatchResults(vm, text, how), () => { if (GsDetailsOpen) FocusGdAction("gda-match"); }, maxLength: 120, freeText: true);
    }

    private async Task ShowGsMatchResults(EntryViewModel vm, string query, string how)
    {
        _vm.SetStatus($"Searching the catalog for “{query}”…");
        var hits = await S.Catalog.SearchAsync(query);
        _vm.SetStatus(hits.Count == 0 ? $"Nothing found for “{query}”." : $"{hits.Count} result(s) for “{query}”.");
        Log.Info($"Game Shelf: match '{vm}' — '{query}' → {string.Join(" | ", hits.Take(8).Select(h => $"{h.Id} {h.Label}"))}");
        var anchor = (GsDetailsOpen ? _gdActions!.Children.OfType<FrameworkElement>().FirstOrDefault(x => x.Tag is "gda-match") : null) ?? (PadNavigator.FocusOf(this) as FrameworkElement) ?? TvRoot;
        var rows = new List<SheetRow>();
        foreach (var h in hits.Take(12))
        {
            var hit = h;
            rows.Add(new SheetRow(null, false, h.Label, false, $"Use {h.Label}", () => _ = ApplyGsMatchFromHit(vm, hit, how))
                { Glyph = MenuGlyphs.Details, Note = Trim(h.Note, 46), Key = h.Id });
        }
        rows.Add(new SheetRow(null, false, "Search again…", false, "Search again", () => StartGsMatch(vm, how, query)) { Glyph = MenuGlyphs.Search, Key = "again" });
        rows.Add(new SheetRow(null, false, "Enter details by hand", false, "Enter details by hand", () => EditGame(vm, EditSection.Details, () => { if (GsDetailsOpen) RenderGsDetails(); })) { Glyph = MenuGlyphs.Edit, Key = "manual", Note = "Title, year, description, cover" });
        OpenTvSheet($"Match “{vm.Title}”", "The executable and launch settings stay as they are", rows, anchor, "game match", width: TvMenuWidth);

        static string Trim(string? s, int n) => s is null ? "" : s.Length <= n ? s : s[..(n - 1)] + "…";
    }

    private async Task ApplyGsMatchFromHit(EntryViewModel vm, GameHit hit, string how)
    {
        _vm.SetStatus($"Getting the details of {hit.Label}…");
        var info = await GameInfoAsync(hit.Id);
        if (info is null) { _vm.SetStatus($"The catalog didn't answer for {hit.Label}. Try again later, or enter the details by hand.", error: true); return; }
        try { ApplyGameMatch(vm, info, how); }
        catch (InvalidOperationException ex) { Log.Error("Game Shelf: match refused", ex); return; }
        if (GsDetailsOpen) { _gd = new GdSubject { Id = info.Id, EntryId = vm.Id }; _gdInfo = info; RenderGsDetails(); }
        else if (GsPageShown) RebuildGsKeepFocus();
    }

    // ---------- input ----------

    private void HandleGsDetailsPad(NavCommand cmd)
    {
        var f = PadNavigator.FocusOf(this) as FrameworkElement;
        bool inside = f is not null && _gdRoot!.IsAncestorOf(f) && f.IsVisible;
        if (_gdBigHost is { Visibility: Visibility.Visible })
        {
            if (cmd is NavCommand.Back or NavCommand.Accept) CloseGdBig(cmd.ToString());
            else if (cmd is NavCommand.Left or NavCommand.Right && f?.Tag is "gdshot")
            {
                var shots = _gdShots!.Children.OfType<Button>().ToList();
                int i = shots.IndexOf((Button)f) + (cmd == NavCommand.Right ? 1 : -1);
                if (i >= 0 && i < shots.Count) { PadNavigator.SetFocus(shots[i]); OpenGdBig((string)shots[i].DataContext); }
            }
            QueueTvHints();
            return;
        }
        switch (cmd)
        {
            case NavCommand.Back: CloseGsDetails("B"); return;
            case NavCommand.PrevTab or NavCommand.NextTab:
                CloseGsDetails("page changed", refocus: false);
                StepTvTab(cmd == NavCommand.NextTab ? 1 : -1, cmd == NavCommand.NextTab ? "RB" : "LB");
                return;
            case NavCommand.Menu when GdEntry() is { } e:
                OpenTvGameSheet(e, inside ? f! : _gdActions!, "gdetails", null);
                return;
            case NavCommand.Details:
                _gdTextScroll!.ScrollToVerticalOffset(_gdTextScroll.VerticalOffset + 200 >= _gdTextScroll.ScrollableHeight + 1 ? 0 : _gdTextScroll.VerticalOffset + 200);
                return;
            case NavCommand.Accept:
                if (inside) PadNavigator.Activate(f!); else FocusGdAction(null);
                return;
        }
        if (!inside) { FocusGdAction(null); return; }
        var moved = PadNavigator.Move(_gdRoot!, cmd, null, (_, _) => { }, rowFirst: true);
        if (moved?.Tag is "gdshot") moved.BringIntoView();
        QueueTvHints();
    }

    private bool GsDetailsKey(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        switch (key)
        {
            case Key.Escape or Key.Back: HandleGsDetailsPad(NavCommand.Back); return true;
            case Key.PageDown: _gdTextScroll!.ScrollToVerticalOffset(_gdTextScroll.VerticalOffset + 240); return true;
            case Key.PageUp: _gdTextScroll!.ScrollToVerticalOffset(Math.Max(0, _gdTextScroll.VerticalOffset - 240)); return true;
            default: return false;
        }
    }

    private IEnumerable<(string Pad, string Key, string Text, Action Run)> GsDetailsHints()
    {
        Action Cmd(NavCommand c) => () => HandleGsDetailsPad(c);
        if (_gdBigHost is { Visibility: Visibility.Visible }) { yield return ("B", "Esc", "Close picture", Cmd(NavCommand.Back)); yield break; }
        yield return ("A", "Enter", "Choose", Cmd(NavCommand.Accept));
        if (GdEntry() is not null) yield return ("X", "Menu", "More", Cmd(NavCommand.Menu));
        yield return ("Y", "", "Scroll text", Cmd(NavCommand.Details));
        yield return ("B", "Esc", _gdBack is not null ? "My Profile" : "Back", Cmd(NavCommand.Back));
    }
}
