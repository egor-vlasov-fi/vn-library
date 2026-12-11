using System.Collections.Concurrent;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Input;
using VNLibrary.Core.Models;
using VNLibrary.Core.Storage;
using VNLibrary.Services;
using VNLibrary.ViewModels;

namespace VNLibrary;

/// <summary>
/// v1.50 Artwork › "Find a background…" (VN Library and Game Shelf, TV Mode), v1.51 expanded: one editable search text (prefilled with the
/// title) used by every source; native sources in the launcher's grid (Wallhaven SFW for both shelves, Danbooru rating General for visual
/// novels, SteamGridDB Heroes with the user's own key: by a confirmed Steam AppID, else by text with a choice when ambiguous); the regular
/// Google Images / Pinterest sites in an embedded web panel (<see cref="OpenBgWeb"/>); "Paste image link…" and "Choose image file…" as
/// the fallback. Sizes: 1440p+, 4K+ or any (where the source gives reliable dimensions). Thumbnails load as cards come into view; the
/// original is downloaded only for the full-screen preview (<see cref="StartBgPreview"/>). The title that opened the picker stays the target.
/// </summary>
public partial class MainWindow
{
    /// <summary>Entry id → the background file being previewed (read by the art resolvers instead of the saved background).</summary>
    internal static readonly ConcurrentDictionary<Guid, string> BgPreview = new();

    private sealed class BgFind
    {
        public required EntryViewModel Vm;
        public required FrameworkElement Anchor;
        public required Action Back;
        public required bool Vn;
        public string Query = "";
        public string DefaultQuery = "";
        public BgSize Size = BgSize.P1440;
        public BgSource Source = BgSource.Wallhaven;
        public int Page = 1;
        public string? Tag;
        public List<BgHit> Hits = new();
        public IReadOnlyList<SgdbGame>? Choices;
        public int? SgdbGameId;
        public string? SgdbGameName;
        public bool More;
        public string State = "";
        public CancellationTokenSource? Cts;
        public double ResultsOffset;
        public Button? ResultsFocus;
        public bool ResultsShown;
        // preview (V151BgPreview)
        public BgHit? Previewing;
        public string? PreviewFile;
        public int PvVersion;
        public CancellationTokenSource? PvCts;
        public string PvState = "";
        public string? PvError;
        public (int W, int H)? PvSize;
        public bool WithUi;
        public string ReturnTo = "results";
        public bool HidDetails;
        // web panel (V151BgWeb)
        public string WebSite = "google";
        public BgHit? WebPick;
    }

    private BgFind? _bgFind;
    private BackgroundSearchClient? _bgClient;
    private Grid? _bgRoot;
    private WrapPanel? _bgGrid;
    private ScrollViewer? _bgScroll;
    private TextBlock? _bgTitle, _bgNote;
    private readonly SemaphoreSlim _bgThumbGate = new(4);
    private readonly Dictionary<FrameworkElement, Action> _bgThumbPending = new();

    private bool BgResultsOpen => _bgRoot is { Visibility: Visibility.Visible };
    private SteamGridDbKeyStore SgdbKeys => new(S.Paths.Root);
    private BackgroundSearchClient BgClient => _bgClient ??= new BackgroundSearchClient(
        DebugEnv("VNLIBRARY_DEBUG_WALLHAVEN_API") is { Length: > 0 } w ? w : null, DebugEnv("VNLIBRARY_DEBUG_DANBOORU_API") is { Length: > 0 } d ? d : null,
        steamGridDbApi: DebugEnv("VNLIBRARY_DEBUG_STEAMGRIDDB_API") is { Length: > 0 } g ? g : null)
    {
        SteamGridDbKey = () => DebugEnv("VNLIBRARY_DEBUG_STEAMGRIDDB_KEY") is { Length: > 0 } k ? k : SgdbKeys.Read(),
    };
    private string BgCacheDir => Path.Combine(S.Paths.Root, "cache", "bgsearch");

    /// <summary>Opens Find a background… for a library title (VN edition or Game Shelf card).</summary>
    private void OpenBgFind(EntryViewModel vm, FrameworkElement anchor, Action back)
    {
        CleanBgPreviews(null);
        var q = ImageSearch.ShortTitle(vm.Title) is { Length: > 0 } st ? st : vm.Title;
        _bgFind = new BgFind { Vm = vm, Anchor = anchor, Back = back, Vn = !GamesActive, Query = q, DefaultQuery = q };
        Log.Info($"Find a background: opened for '{vm}' ({vm.Id}), query '{_bgFind.Query}'{(SteamAppOf(vm) is int a ? $", Steam AppID {a}" : "")}");
        RenderBgFind("go");
    }

    /// <summary>The title's confirmed Steam AppID (a Steam-linked card or edition), used for SteamGridDB instead of a text match.</summary>
    private static int? SteamAppOf(EntryViewModel vm) => vm.Model.SteamAppId is int a && a > 0 ? a : null;

    private static string BgSourceLabel(BgSource s) => s switch { BgSource.Wallhaven => "Wallhaven", BgSource.Danbooru => "Danbooru", BgSource.SteamGridDb => "SteamGridDB", _ => s.ToString() };

    private BgSource[] BgSources(BgFind f) => f.Vn ? [BgSource.Wallhaven, BgSource.Danbooru, BgSource.SteamGridDb] : [BgSource.Wallhaven, BgSource.SteamGridDb];

    private string BgSourceNote(BgFind f) => f.Source switch
    {
        BgSource.Wallhaven => "Wallpapers, safe for work",
        BgSource.Danbooru => "Fan art, rating General",
        _ => SgdbKeyAvailable ? (SgdbByApp(f) is int a ? $"Game heroes · Steam AppID {a}" : f.SgdbGameName is { } n ? $"Game heroes · {n}" : "Game heroes · by title") : "Game heroes · needs your API key",
    };

    private bool SgdbKeyAvailable => DebugEnv("VNLIBRARY_DEBUG_STEAMGRIDDB_KEY") is { Length: > 0 } || SgdbKeys.HasKey;

    /// <summary>The AppID is used while the search text is still the title (a typed search means the user wants something else).</summary>
    private static int? SgdbByApp(BgFind f) => f.SgdbGameId is null && f.Query == f.DefaultQuery ? SteamAppOf(f.Vm) : null;

    private void RenderBgFind(string? focusKey)
    {
        if (_bgFind is not { } f) return;
        void Again(string k) => RenderBgFind(k);
        bool custom = !string.IsNullOrEmpty(f.Vm.Model.BackgroundFile);
        var srcs = BgSources(f);
        var rows = new List<SheetRow>
        {
            new(null, false, $"Search for: “{f.Query}”", false, "Search text", () => EditBgQuery(f, () => Again("go"), () => Again("q")))
                { Glyph = MenuGlyphs.Edit, Key = "q", Note = "Edit · used by every source" },
            new(null, false, $"Source: {BgSourceLabel(f.Source)}", false, "Source", () => { f.Source = srcs[(Array.IndexOf(srcs, f.Source) + 1) % srcs.Length]; f.Tag = null; Again("src"); })
                { Glyph = "", Key = "src", Stay = true, Note = $"{BgSourceNote(f)} · A: {BgSourceLabel(srcs[(Array.IndexOf(srcs, f.Source) + 1) % srcs.Length])}" },
            new(null, false, $"Size: {BackgroundSearchRules.SizeName(f.Size)}", false, "Size", () => { f.Size = BackgroundSearchRules.NextSize(f.Size); Again("size"); })
                { Glyph = "", Key = "size", Stay = true, Note = $"{f.Size switch { BgSize.P1440 => "At least 2560×1440", BgSize.P2160 => "At least 3840×2160", _ => "Lower-resolution fan art too" }} · A: {BackgroundSearchRules.SizeName(BackgroundSearchRules.NextSize(f.Size))}" },
            new(null, false, "Search", false, "Search for backgrounds", () => _ = RunBgSearch(append: false)) { Glyph = MenuGlyphs.Search, Primary = true, Key = "go", Note = "Thumbnails only; originals on preview" },
            new(null, false, "Search Google Images", false, "Search Google Images", () => OpenBgWeb(f, "google")) { Glyph = MenuGlyphs.Open, Key = "google", Note = "In the launcher · mouse to browse" },
            new(null, false, "Search Pinterest", false, "Search Pinterest", () => OpenBgWeb(f, "pinterest")) { Glyph = MenuGlyphs.Open, Key = "pinterest", Note = "In the launcher · mouse to browse" },
            new(null, false, "Paste image link…", false, "Paste image link", () => PasteBgLink(f)) { Glyph = "", Key = "paste", Note = "From the clipboard, or type it" },
            new(null, false, "Choose image file…", false, "Choose image file", () => ChooseBgFile(f)) { Glyph = MenuGlyphs.Picture, Key = "file", Note = "PNG, JPEG, WebP…" },
        };
        if (f.Source == BgSource.SteamGridDb || !f.Vn)
            rows.Add(new(null, false, SgdbKeys.HasKey ? "SteamGridDB key…" : "Enter SteamGridDB key…", false, "SteamGridDB key", () => AskSgdbKey(f)) { Glyph = "", Key = "sgdbkey", Note = SgdbKeys.HasKey ? "Saved on this PC · change or remove" : "Optional · steamgriddb.com → Preferences → API" });
        if (custom) rows.Add(new(null, false, "Use automatic background", false, "Use automatic background", () => ResetBgToAutomatic(f.Vm)) { Glyph = "", Key = "reset", Note = "Removes the custom background" });
        OpenTvSheet("Find a background", f.Vm.Title, rows, f.Anchor, "find background", focusKey: focusKey, onCancel: () => { _bgFind = null; f.Cts?.Cancel(); f.Back(); },
            width: Math.Clamp(TvLayoutWidth() - 240, 640, 1000), hintColumn: true);
    }

    /// <summary>The one search text: prefilled with the current text (select-all on entry, so typing replaces it).</summary>
    private void EditBgQuery(BgFind f, Action done, Action cancelled) =>
        AskName("Search for a background", f.Query, "Done", t =>
        {
            var q = t.Trim();
            if (q.Length == 0) q = f.DefaultQuery;
            if (q != f.Query) { f.Query = q; f.Tag = null; f.SgdbGameId = null; f.SgdbGameName = null; }
            Log.Info($"Find a background: search text '{f.Query}'");
            done();
        }, cancelled, maxLength: 120, freeText: true);

    private void AskSgdbKey(BgFind f)
    {
        var store = SgdbKeys;
        if (store.HasKey)
        {
            OpenTvSheet("SteamGridDB key", "Saved on this PC (encrypted for your Windows account)",
            [
                new(null, false, "Change key…", false, "Change SteamGridDB key", () => { store.Forget(); AskSgdbKey(f); }) { Glyph = MenuGlyphs.Edit, Key = "change" },
                new(null, false, "Remove key", false, "Remove SteamGridDB key", () => { store.Forget(); Log.Info("Find a background: SteamGridDB key removed"); RenderBgFind("sgdbkey"); }) { Glyph = MenuGlyphs.Remove, Key = "forget" },
            ], f.Anchor, "sgdb key", onCancel: () => RenderBgFind("sgdbkey"), hintColumn: true);
            return;
        }
        AskName("SteamGridDB API key", "", "Save", k =>
        {
            try { store.Save(k); Log.Info("Find a background: SteamGridDB key saved (DPAPI)"); _vm.SetStatus("SteamGridDB key saved on this PC."); f.Source = BgSource.SteamGridDb; }
            catch (ArgumentException ex) { _vm.SetStatus(ex.Message, error: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { _vm.SetStatus($"The key couldn't be saved: {ex.Message}", error: true); }
            RenderBgFind("src");
        }, () => RenderBgFind("sgdbkey"), maxLength: 80, freeText: true, secret: true, note: "steamgriddb.com → Preferences → API. Kept only on this PC.");
    }

    private string BgSourceName(BgFind f) => BgSourceLabel(f.Source);

    /// <summary>Asks the source (off the UI thread); the grid shows at once and fills in. Never blocks navigation.</summary>
    private async Task RunBgSearch(bool append)
    {
        if (_bgFind is not { } f) return;
        f.Cts?.Cancel();
        var cts = f.Cts = new CancellationTokenSource();
        if (!append) { f.Page = 1; f.Hits.Clear(); f.More = false; f.Choices = null; }
        else f.Page++;
        f.State = "searching";
        ShowBgResults(focusIndex: append ? f.Hits.Count : 0);
        var client = BgClient; var src = f.Source; var q = f.Query; var size = f.Size; var page = f.Page; var tag = f.Tag;
        int? app = SgdbByApp(f), game = f.SgdbGameId;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        BgSearchResult r;
        try
        {
            r = await Task.Run(() => src == BgSource.SteamGridDb
                ? client.SearchSteamGridDbAsync(q, app, game, size, page, cts.Token)
                : client.SearchAsync(src, q, size, page, tag, cts.Token));
        }
        catch (OperationCanceledException) { return; }
        if (_bgFind != f || cts.IsCancellationRequested) return;
        f.State = r.State; f.More = r.More; f.Tag = r.Tag ?? f.Tag; f.Choices = r.Choices;
        int before = f.Hits.Count;
        f.Hits.AddRange(r.Hits.Where(h => !f.Hits.Any(x => x.Source == h.Source && x.Id == h.Id)));
        if (append && r.State == "none") f.State = "ok";
        Log.Info($"Find a background: {src} '{q}'{(app is int a ? $" (Steam AppID {a})" : game is int gi ? $" (SteamGridDB game {gi})" : "")} {BackgroundSearchRules.SizeName(size)} page {page}{(f.Tag is null || src == BgSource.SteamGridDb ? "" : $" (tag {f.Tag})")}: {r.State}, {f.Hits.Count - before} new result(s){(r.Choices is { } ch ? $", {ch.Count} games to choose from" : "")}, more {r.More}, {sw.ElapsedMilliseconds} ms");
        ShowBgResults(focusIndex: append ? before : 0);
    }

    private void EnsureBgResults()
    {
        if (_bgRoot is not null) return;
        _bgTitle = new TextBlock { FontSize = 40, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        _bgTitle.SetResourceReference(TextBlock.ForegroundProperty, "T_FFF8F1EC");
        _bgNote = new TextBlock { FontSize = 21, Margin = new Thickness(2, 6, 0, 16), TextWrapping = TextWrapping.Wrap };
        _bgNote.SetResourceReference(TextBlock.ForegroundProperty, "T_FFEADFD9");
        _bgGrid = new WrapPanel { Margin = new Thickness(40, 14, 40, 30) };
        _bgScroll = new ScrollViewer { Content = _bgGrid, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false, Margin = new Thickness(-40, 0, -40, 0) };
        _bgScroll.ScrollChanged += (_, _) => LoadVisibleBgThumbs(); // v1.51 thumbnails on demand
        var page = new Grid { Margin = new Thickness(72, 40, 72, 110) };
        page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        page.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        page.Children.Add(_bgTitle);
        Grid.SetRow(_bgNote, 1); page.Children.Add(_bgNote);
        Grid.SetRow(_bgScroll, 2); page.Children.Add(_bgScroll);
        _bgRoot = new Grid { Visibility = Visibility.Collapsed, Background = new SolidColorBrush(Color.FromRgb(0x0B, 0x08, 0x09)) };
        AutomationProperties.SetName(_bgRoot, "Background search results");
        _bgRoot.Children.Add(page);
        Panel.SetZIndex(_bgRoot, 150);
        var host = (Grid)TvDdPage.Parent;
        Grid.SetRowSpan(_bgRoot, 3);
        host.Children.Add(_bgRoot);
    }

    /// <summary>The results grid (also its searching / empty / offline states, each with a way back).</summary>
    private void ShowBgResults(int focusIndex)
    {
        if (_bgFind is not { } f) return;
        EnsureBgResults();
        if (TvSheetOpen) CloseTvSheet("results", null);
        _bgRoot!.Visibility = Visibility.Visible;
        f.ResultsShown = true;
        _bgTitle!.Text = $"Backgrounds for “{f.Query}”";
        string src = BgSourceName(f);
        _bgNote!.Text = f.State switch
        {
            "searching" when f.Hits.Count == 0 => $"Searching {src} ({BackgroundSearchRules.SizeName(f.Size)})…",
            "none" => $"{src} has no {BackgroundSearchRules.SizeName(f.Size)} backgrounds for “{f.Query}”{(f.Source == BgSource.Danbooru && f.Tag is null ? " (no matching title tag)" : "")}. Try other words, another size, another source, or Google Images.",
            "offline" => $"{src} couldn't be reached. Check the connection, then search again. Your background is unchanged.",
            "rate_limited" => $"{src} asked to slow down (too many searches). Wait a minute, then search again.",
            "nokey" => "SteamGridDB needs your own API key (steamgriddb.com → Preferences → API). Choose “Enter SteamGridDB key…” in Find a background. Wallhaven, Danbooru and the web search work without one.",
            "badkey" => "SteamGridDB refused the saved key. Check it on steamgriddb.com → Preferences → API, then enter it again.",
            "choose" => $"SteamGridDB knows several games called “{f.Query}”. Choose the one you mean:",
            "error" => $"{src} sent an answer that couldn't be read. Try again later.",
            _ => $"{f.Hits.Count} result{(f.Hits.Count == 1 ? "" : "s")} · {BackgroundSearchRules.SizeName(f.Size)} · {src}{f.Source switch { BgSource.Wallhaven => " (safe for work)", BgSource.Danbooru => $" (rating General{(f.Tag is null ? "" : $", tag {f.Tag}")})", _ => SgdbByApp(f) is int a ? $" (Steam AppID {a})" : f.SgdbGameName is { } n ? $" ({n})" : "" }} · sizes are the originals'. A previews it full screen.",
        };
        _bgThumbPending.Clear();
        _bgGrid!.Children.Clear();
        if (f.State == "choose" && f.Choices is { } choices)
            foreach (var g in choices.Take(30))
            {
                var game = g;
                _bgGrid.Children.Add(BgTextCard(g.Year is int y ? $"{g.Name} ({y})" : g.Name, "bgchoice", () => { f.SgdbGameId = game.Id; f.SgdbGameName = game.Name; Log.Info($"Find a background: SteamGridDB game chosen: {game.Name} ({game.Id})"); _ = RunBgSearch(append: false); }, top: 0));
            }
        for (int i = 0; i < f.Hits.Count; i++) _bgGrid.Children.Add(BgCard(f, f.Hits[i], i));
        if (f.More && f.State != "searching") _bgGrid.Children.Add(BgTextCard("More results", "bgmore", () => _ = RunBgSearch(append: true)));
        if (f.State == "searching" && f.Hits.Count > 0) _bgGrid.Children.Add(BgTextCard("Loading…", "bgwait", () => { }));
        _bgGrid.Children.Add(BgTextCard("Back to search", "bgback", () => CloseBgResults("Back button")));
        var buttons = _bgGrid.Children.OfType<FrameworkElement>().Select(x => x as Button ?? (x as Panel)?.Children.OfType<Button>().FirstOrDefault()).OfType<Button>().ToList();
        var target = buttons.ElementAtOrDefault(Math.Clamp(focusIndex, 0, Math.Max(0, buttons.Count - 1)));
        Dispatcher.BeginInvoke(() => { if (BgResultsOpen && target is not null) { PadNavigator.SetFocus(target); RevealBgCard(target); } LoadVisibleBgThumbs(); QueueTvHints(); }, DispatcherPriority.Loaded);
    }

    private FrameworkElement BgCard(BgFind f, BgHit h, int i)
    {
        const double W = 336, H = 189;
        var img = new Image { Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        var face = new Grid { Background = DiscoverFaceBrush, ClipToBounds = true, Children = { img } };
        var b = new Button { Style = (Style)FindResource("TvRailCard"), Width = W, Height = H, Tag = "bghit", Content = face };
        AutomationProperties.SetName(b, $"Background {i + 1} of {f.Hits.Count}, {h.Dimensions}, from {h.SourceName}");
        b.Click += (_, _) => StartBgPreview(f, h, "results");
        var cap = new TextBlock { Text = $"{h.Dimensions}  ·  {h.SourceName}", FontSize = 17, Margin = new Thickness(2, 8, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, IsHitTestVisible = false };
        cap.SetResourceReference(TextBlock.ForegroundProperty, "T_FFEADFD9");
        var card = new StackPanel { Width = W, Margin = new Thickness(0, 0, 28, 26), Children = { b, cap } };
        var client = BgClient; var cts = f.Cts;
        double dpi = VisualTreeHelperDpi() * (_tv ? TvScale.ScaleX : 1);
        // v1.51 on demand: the thumbnail is requested when the card comes near the visible part of the grid (LoadVisibleBgThumbs)
        _bgThumbPending[card] = () => _ = Task.Run(async () =>
        {
            await _bgThumbGate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (cts?.IsCancellationRequested == true) return null;
                var r = await client.FetchAsync(h.ThumbUrl, 3_000_000, h.PageUrl, cts?.Token ?? default).ConfigureAwait(false);
                if (r.Bytes is null) return null;
                var bi = new BitmapImage();
                bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.DecodePixelWidth = (int)(W * dpi); bi.StreamSource = new MemoryStream(r.Bytes); bi.EndInit();
                bi.Freeze();
                return (ImageSource?)bi;
            }
            catch (Exception ex) when (ex is NotSupportedException or IOException or OperationCanceledException or FileFormatException or ArgumentException) { return null; }
            finally { _bgThumbGate.Release(); }
        }).ContinueWith(t => { if (t.IsCompletedSuccessfully && t.Result is { } s) img.Source = s; }, TaskScheduler.FromCurrentSynchronizationContext());
        return card;
    }

    /// <summary>v1.51 starts the thumbnails of cards within the visible rows and one screen below (scrolling brings the rest).</summary>
    private void LoadVisibleBgThumbs()
    {
        if (_bgScroll is null || _bgThumbPending.Count == 0 || !BgResultsOpen) return;
        double vh = _bgScroll.ViewportHeight > 0 ? _bgScroll.ViewportHeight : 900;
        int started = 0;
        foreach (var (card, load) in _bgThumbPending.ToList())
        {
            if (!card.IsLoaded || !_bgScroll.IsAncestorOf(card)) continue;
            double y = card.TransformToAncestor(_bgScroll).Transform(new Point()).Y;
            if (y < -card.ActualHeight - vh * 0.5 || y > vh * 2) continue;
            _bgThumbPending.Remove(card);
            load();
            started++;
        }
        if (started > 0) Log.Info($"Find a background: {started} thumbnail(s) requested ({_bgThumbPending.Count} waiting below)");
    }

    private FrameworkElement BgTextCard(string text, string tag, Action run, double top = 58)
    {
        var b = new Button { Style = (Style)FindResource("TvButton"), Tag = tag, Height = 72, Padding = new Thickness(26, 0, 26, 0), Content = text, FontSize = 22, Margin = new Thickness(0, top, 28, 26), VerticalAlignment = VerticalAlignment.Top };
        AutomationProperties.SetName(b, text);
        b.Click += (_, _) => run();
        return b;
    }

    private void CloseBgResults(string how, bool reopenSheet = true)
    {
        if (_bgRoot is null || _bgRoot.Visibility != Visibility.Visible) return;
        _bgRoot.Visibility = Visibility.Collapsed;
        if (reopenSheet) { _bgFind?.Cts?.Cancel(); if (_bgFind is { } f) f.ResultsShown = false; }
        Log.Info($"Find a background: results closed ({how})");
        if (reopenSheet && _bgFind is not null) RenderBgFind("go");
    }

    /// <summary>B / Esc go back to the search; A opens the focused card; the D-pad moves over the grid.</summary>
    private bool HandleBgResultsPad(NavCommand cmd)
    {
        if (!BgResultsOpen) return false;
        switch (cmd)
        {
            case NavCommand.Back: CloseBgResults("B"); break;
            case NavCommand.Accept: if (PadNavigator.FocusOf(this) is Button fb && _bgRoot!.IsAncestorOf(fb)) PadNavigator.Activate(fb); break;
            case NavCommand.Up or NavCommand.Down or NavCommand.Left or NavCommand.Right:
                if (PadNavigator.FocusOf(this) is not FrameworkElement cur || !_bgRoot!.IsAncestorOf(cur)) { if (_bgGrid!.Children.OfType<FrameworkElement>().Select(x => x as Button ?? (x as Panel)?.Children.OfType<Button>().FirstOrDefault()).OfType<Button>().FirstOrDefault() is Button first) PadNavigator.SetFocus(first); break; }
                if (PadNavigator.Move(_bgRoot!, cmd, null) is FrameworkElement moved) RevealBgCard(moved);
                break;
        }
        QueueTvHints();
        return true;
    }

    private static void RevealBgCard(FrameworkElement button)
    {
        if (button.Parent is FrameworkElement card && card is StackPanel)
            card.BringIntoView(new Rect(-8, -8, card.ActualWidth + 16, card.ActualHeight + 16));
        else button.BringIntoView();
    }

    /// <summary>Back from a preview: the same grid (query, source, size, loaded thumbnails), scroll position and focused card.</summary>
    private void ResumeBgResults(BgFind f)
    {
        EnsureBgResults();
        _bgRoot!.Visibility = Visibility.Visible;
        Dispatcher.BeginInvoke(() =>
        {
            if (_bgFind != f || !BgResultsOpen) return;
            _bgScroll!.ScrollToVerticalOffset(f.ResultsOffset);
            if (f.ResultsFocus is { IsVisible: true } button) PadNavigator.SetFocus(button);
            LoadVisibleBgThumbs();
            QueueTvHints();
        }, DispatcherPriority.Loaded);
    }

    private void ResetBgToAutomatic(EntryViewModel vm)
    {
        if (string.IsNullOrEmpty(vm.Model.BackgroundFile)) return;
        S.Store.RemoveArt(vm.Id, ArtKind.Background);
        vm.Model.BackgroundFile = null; vm.Model.BackgroundFraming = null;
        SaveBgSource(vm.Id, null);
        vm.Refresh();
        SaveLibrary();
        _heroKey = null; UpdateTvArt();
        if (GsDetailsOpen) { _gdBackFor = null; ShowGdBackdrop(); }
        Log.Info($"Find a background: '{vm}' back to the automatic background");
        _vm.SetStatus($"\"{vm.Title}\" uses its automatic background again.");
        if (_bgFind is { } f) { var back = f.Back; _bgFind = null; back(); }
    }

    /// <summary>Where each applied background came from (attribution), next to the library; removed with the background.</summary>
    private void SaveBgSource(Guid id, BgHit? h, (int W, int H)? actual = null)
    {
        var path = Path.Combine(S.Paths.Root, "background-sources.json");
        try
        {
            var d = File.Exists(path) ? JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(File.ReadAllText(path)) ?? new() : new();
            if (h is null) d.Remove(id.ToString());
            else d[id.ToString()] = JsonSerializer.SerializeToElement(new
            {
                source = h.SourceName, page = h.PageUrl, original = h.Source == BgSource.File ? Path.GetFileName(h.OriginalUrl) : h.OriginalUrl.StartsWith("data:", StringComparison.Ordinal) ? "data link" : h.OriginalUrl,
                credit = h.Credit, width = actual?.W ?? h.Width, height = actual?.H ?? h.Height, appliedUtc = DateTime.UtcNow,
            });
            File.WriteAllText(path, JsonSerializer.Serialize(d, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { Log.Warn($"Find a background: source not recorded ({ex.Message})"); }
    }

    /// <summary>Previews never pile up: everything in cache\bgsearch except the one being shown is removed.</summary>
    private void CleanBgPreviews(string? keep)
    {
        try
        {
            if (!Directory.Exists(BgCacheDir)) return;
            foreach (var p in Directory.EnumerateFiles(BgCacheDir))
                if (!string.Equals(p, keep, StringComparison.OrdinalIgnoreCase) && !BgPreview.Values.Contains(p, StringComparer.OrdinalIgnoreCase)) TryDelete(p);
        }
        catch (IOException) { }
    }

    private static void TryDelete(string p) { try { File.Delete(p); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }
    private static string Sanitize(string s) => new(s.Where(char.IsLetterOrDigit).Take(40).ToArray());
}
