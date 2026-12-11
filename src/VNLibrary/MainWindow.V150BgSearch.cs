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
/// v1.50 Artwork › "Find a background…" (VN Library and Game Shelf, TV Mode): an opt-in search for a large custom background when the
/// title's own art is small or badly framed. Wallhaven (SFW, landscape, 1440p+ or 4K+ by the original's size) for both shelves;
/// Danbooru (rating General, the same size rule) as a second source for visual novels; Pinterest only as "Open search in browser"
/// (never fetched). The grid shows thumbnails with the original's real size and where it comes from; the original is downloaded only
/// to preview it (behind the real Details page) or to apply it. Apply makes it the title's custom background (the cover, screenshots
/// and other artwork stay), with its source kept in <c>background-sources.json</c>; Cancel / Back restore the previous background;
/// "Use automatic" removes the custom background. Previews live in <c>cache\bgsearch</c> (one at a time, removed when done).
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
        public BgSize Size = BgSize.P1440;
        public BgSource Source = BgSource.Wallhaven;
        public int Page = 1;
        public string? Tag;
        public List<BgHit> Hits = new();
        public bool More;
        public string State = "";
        public CancellationTokenSource? Cts;
        public BgHit? Previewing;
        public string? PreviewFile;
        public bool DetailsByUs;
    }

    private BgFind? _bgFind;
    private BackgroundSearchClient? _bgClient;
    private Grid? _bgRoot;
    private WrapPanel? _bgGrid;
    private ScrollViewer? _bgScroll;
    private TextBlock? _bgTitle, _bgNote;
    private readonly SemaphoreSlim _bgThumbGate = new(4);

    private bool BgResultsOpen => _bgRoot is { Visibility: Visibility.Visible };
    private BackgroundSearchClient BgClient => _bgClient ??= new BackgroundSearchClient(DebugEnv("VNLIBRARY_DEBUG_WALLHAVEN_API") is { Length: > 0 } w ? w : null, DebugEnv("VNLIBRARY_DEBUG_DANBOORU_API") is { Length: > 0 } d ? d : null);
    private string BgCacheDir => Path.Combine(S.Paths.Root, "cache", "bgsearch");

    /// <summary>Opens Find a background… for a library title (VN edition or Game Shelf card).</summary>
    private void OpenBgFind(EntryViewModel vm, FrameworkElement anchor, Action back)
    {
        CleanBgPreviews(null);
        _bgFind = new BgFind { Vm = vm, Anchor = anchor, Back = back, Vn = !GamesActive, Query = ImageSearch.ShortTitle(vm.Title) is { Length: > 0 } st ? st : vm.Title };
        Log.Info($"Find a background: opened for '{vm}' ({vm.Id}), query '{_bgFind.Query}'");
        RenderBgFind("go");
    }

    private void RenderBgFind(string? focusKey)
    {
        if (_bgFind is not { } f) return;
        void Again(string k) => RenderBgFind(k);
        bool custom = !string.IsNullOrEmpty(f.Vm.Model.BackgroundFile);
        var rows = new List<SheetRow>
        {
            new(null, false, $"Search for: “{f.Query}”", false, "Search text", () => AskName("Search for a background", f.Query, "Done", t => { f.Query = t.Trim(); f.Tag = null; Again("go"); }, () => Again("q"), maxLength: 80, freeText: true))
                { Glyph = MenuGlyphs.Edit, Key = "q", Note = "Edit" },
            new(null, false, $"Size: {BackgroundSearchRules.SizeName(f.Size)}", false, "Size", () => { f.Size = f.Size == BgSize.P1440 ? BgSize.P2160 : BgSize.P1440; Again("size"); })
                { Glyph = "", Key = "size", Stay = true, Note = f.Size == BgSize.P1440 ? "At least 2560×1440 · A: 4K" : "At least 3840×2160 · A: 1440p" },
        };
        if (f.Vn)
            rows.Add(new(null, false, $"Source: {(f.Source == BgSource.Wallhaven ? "Wallhaven" : "Danbooru")}", false, "Source", () => { f.Source = f.Source == BgSource.Wallhaven ? BgSource.Danbooru : BgSource.Wallhaven; f.Tag = null; Again("src"); })
                { Glyph = "", Key = "src", Stay = true, Note = f.Source == BgSource.Wallhaven ? "Wallpapers, safe for work · A: Danbooru" : "Fan art, rating General · A: Wallhaven" });
        rows.Add(new(null, false, "Search", false, "Search for backgrounds", () => _ = RunBgSearch(append: false)) { Glyph = MenuGlyphs.Search, Primary = true, Key = "go", Note = "Thumbnails only; originals on preview" });
        rows.Add(new(null, false, "Open search in browser (Pinterest)", false, "Open search in browser", () => WantOpenUrl(BackgroundSearchRules.PinterestUrl(f.Query), "www.pinterest.com")) { Glyph = MenuGlyphs.Open, Key = "web" });
        rows.Add(new(null, false, "Import from a file…", false, "Import a background from a file", () => { _bgFind = null; if (GamesActive) EditGame(f.Vm, Views.EditSection.Artwork, f.Back); else { EditEntry(f.Vm, Views.EditSection.Artwork); f.Back(); } }) { Glyph = MenuGlyphs.Picture, Key = "file" });
        if (custom) rows.Add(new(null, false, "Use automatic background", false, "Use automatic background", () => ResetBgToAutomatic(f.Vm)) { Glyph = "", Key = "reset", Note = "Removes the custom background" });
        OpenTvSheet("Find a background", f.Vm.Title, rows, f.Anchor, "find background", focusKey: focusKey, onCancel: () => { _bgFind = null; f.Back(); },
            width: Math.Clamp(TvLayoutWidth() - 240, 640, 1000), hintColumn: true);
    }

    private string BgSourceName(BgFind f) => f.Source == BgSource.Wallhaven ? "Wallhaven" : "Danbooru";

    /// <summary>Asks the source (off the UI thread); the grid shows at once and fills in. Never blocks navigation.</summary>
    private async Task RunBgSearch(bool append)
    {
        if (_bgFind is not { } f) return;
        f.Cts?.Cancel();
        var cts = f.Cts = new CancellationTokenSource();
        if (!append) { f.Page = 1; f.Hits.Clear(); f.More = false; }
        else f.Page++;
        f.State = "searching";
        ShowBgResults(focusIndex: append ? f.Hits.Count : 0);
        var client = BgClient; var src = f.Source; var q = f.Query; var size = f.Size; var page = f.Page; var tag = f.Tag;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        BgSearchResult r;
        try { r = await Task.Run(() => client.SearchAsync(src, q, size, page, tag, cts.Token)); }
        catch (OperationCanceledException) { return; }
        if (_bgFind != f || cts.IsCancellationRequested) return;
        f.State = r.State; f.More = r.More; f.Tag = r.Tag ?? f.Tag;
        int before = f.Hits.Count;
        f.Hits.AddRange(r.Hits.Where(h => !f.Hits.Any(x => x.Source == h.Source && x.Id == h.Id)));
        if (append && r.State == "none") f.State = "ok";
        Log.Info($"Find a background: {src} '{q}' {BackgroundSearchRules.SizeName(size)} page {page}{(f.Tag is null ? "" : $" (tag {f.Tag})")}: {r.State}, {f.Hits.Count - before} new result(s), more {r.More}, {sw.ElapsedMilliseconds} ms");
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
        var page = new Grid { Margin = new Thickness(72, 40, 72, 110) };
        page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        page.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        page.Children.Add(_bgTitle);
        Grid.SetRow(_bgNote, 1); page.Children.Add(_bgNote);
        Grid.SetRow(_bgScroll, 2); page.Children.Add(_bgScroll);
        _bgRoot = new Grid { Visibility = Visibility.Collapsed, Background = new SolidColorBrush(Color.FromArgb(0xF2, 0x0B, 0x08, 0x09)) };
        AutomationProperties.SetName(_bgRoot, "Background search results");
        _bgRoot.Children.Add(page);
        Panel.SetZIndex(_bgRoot, 150);
        var host = (Grid)TvDdPage.Parent;
        Grid.SetRowSpan(_bgRoot, 2);
        host.Children.Add(_bgRoot);
    }

    /// <summary>The results grid (also its searching / empty / offline states, each with a way back).</summary>
    private void ShowBgResults(int focusIndex)
    {
        if (_bgFind is not { } f) return;
        EnsureBgResults();
        if (TvSheetOpen) CloseTvSheet("results", null);
        _bgRoot!.Visibility = Visibility.Visible;
        _bgTitle!.Text = $"Backgrounds for “{f.Query}”";
        string src = BgSourceName(f);
        _bgNote!.Text = f.State switch
        {
            "searching" when f.Hits.Count == 0 => $"Searching {src} ({BackgroundSearchRules.SizeName(f.Size)})…",
            "none" => $"{src} has no {BackgroundSearchRules.SizeName(f.Size)} landscape backgrounds for “{f.Query}”{(f.Source == BgSource.Danbooru && f.Tag is null ? " (no matching title tag)" : "")}. Try a shorter title, 1440p, or the other source.",
            "offline" => $"{src} couldn't be reached. Check the connection, then search again. Your background is unchanged.",
            "rate_limited" => $"{src} asked to slow down (too many searches). Wait a minute, then search again.",
            "error" => $"{src} sent an answer that couldn't be read. Try again later.",
            _ => $"{f.Hits.Count} result{(f.Hits.Count == 1 ? "" : "s")} · {BackgroundSearchRules.SizeName(f.Size)} · {src}{(f.Source == BgSource.Wallhaven ? " (safe for work)" : $" (rating General{(f.Tag is null ? "" : $", tag {f.Tag}")})")} · sizes are the originals'. A previews it behind Details.",
        };
        _bgGrid!.Children.Clear();
        int ver = f.GetHashCode() ^ f.Hits.Count ^ f.Page;
        for (int i = 0; i < f.Hits.Count; i++) _bgGrid.Children.Add(BgCard(f, f.Hits[i], i));
        if (f.More && f.State != "searching") _bgGrid.Children.Add(BgTextCard("More results", "bgmore", () => _ = RunBgSearch(append: true)));
        if (f.State == "searching" && f.Hits.Count > 0) _bgGrid.Children.Add(BgTextCard("Loading…", "bgwait", () => { }));
        _bgGrid.Children.Add(BgTextCard("Back to search", "bgback", () => CloseBgResults("Back button")));
        var buttons = _bgGrid.Children.OfType<FrameworkElement>().Select(x => x as Button ?? (x as Panel)?.Children.OfType<Button>().FirstOrDefault()).OfType<Button>().ToList();
        var target = buttons.ElementAtOrDefault(Math.Clamp(focusIndex, 0, Math.Max(0, buttons.Count - 1)));
        Dispatcher.BeginInvoke(() => { if (BgResultsOpen && target is not null) { PadNavigator.SetFocus(target); target.BringIntoView(); } QueueTvHints(); }, DispatcherPriority.Loaded);
    }

    private FrameworkElement BgCard(BgFind f, BgHit h, int i)
    {
        const double W = 336, H = 189;
        var img = new Image { Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        var face = new Grid { Background = DiscoverFaceBrush, ClipToBounds = true, Children = { img } };
        var b = new Button { Style = (Style)FindResource("TvRailCard"), Width = W, Height = H, Tag = "bghit", Content = face };
        AutomationProperties.SetName(b, $"Background {i + 1} of {f.Hits.Count}, {h.Dimensions}, from {h.SourceName}");
        b.Click += (_, _) => _ = PreviewBg(h);
        var cap = new TextBlock { Text = $"{h.Dimensions}  ·  {h.SourceName}", FontSize = 17, Margin = new Thickness(2, 8, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, IsHitTestVisible = false };
        cap.SetResourceReference(TextBlock.ForegroundProperty, "T_FFEADFD9");
        var client = BgClient; var cts = f.Cts;
        double dpi = VisualTreeHelperDpi() * (_tv ? TvScale.ScaleX : 1);
        _ = Task.Run(async () =>
        {
            await _bgThumbGate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (cts?.IsCancellationRequested == true) return null;
                var bytes = await client.BytesAsync(h.ThumbUrl, 3_000_000, cts?.Token ?? default).ConfigureAwait(false);
                if (bytes is null) return null;
                var bi = new BitmapImage();
                bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.DecodePixelWidth = (int)(W * dpi); bi.StreamSource = new MemoryStream(bytes); bi.EndInit();
                bi.Freeze();
                return (ImageSource?)bi;
            }
            catch (Exception ex) when (ex is NotSupportedException or IOException or OperationCanceledException or FileFormatException) { return null; }
            finally { _bgThumbGate.Release(); }
        }).ContinueWith(t => { if (t.IsCompletedSuccessfully && t.Result is { } s) img.Source = s; }, TaskScheduler.FromCurrentSynchronizationContext());
        return new StackPanel { Width = W, Margin = new Thickness(0, 0, 28, 26), Children = { b, cap } };
    }

    private FrameworkElement BgTextCard(string text, string tag, Action run)
    {
        var b = new Button { Style = (Style)FindResource("TvButton"), Tag = tag, Height = 72, Padding = new Thickness(26, 0, 26, 0), Content = text, FontSize = 22, Margin = new Thickness(0, 58, 28, 26), VerticalAlignment = VerticalAlignment.Top };
        AutomationProperties.SetName(b, text);
        b.Click += (_, _) => run();
        return b;
    }

    private void CloseBgResults(string how, bool reopenSheet = true)
    {
        if (_bgRoot is null || _bgRoot.Visibility != Visibility.Visible) return;
        _bgRoot.Visibility = Visibility.Collapsed;
        _bgFind?.Cts?.Cancel();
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
                if (PadNavigator.FocusOf(this) is not FrameworkElement cur || !_bgRoot!.IsAncestorOf(cur)) { if (_bgGrid!.Children.OfType<StackPanel>().FirstOrDefault()?.Children[0] is Button first) PadNavigator.SetFocus(first); break; }
                if (PadNavigator.Move(_bgRoot!, cmd, null) is FrameworkElement moved) moved.BringIntoView(new Rect(0, -30, moved.ActualWidth, moved.ActualHeight + 80));
                break;
        }
        QueueTvHints();
        return true;
    }

    // ---------- preview, apply, cancel ----------

    /// <summary>Downloads the original (only now), then shows it behind the title's real Details page with Use / Back / Cancel.</summary>
    private async Task PreviewBg(BgHit h)
    {
        if (_bgFind is not { } f) return;
        _vm.SetStatus($"Downloading the {h.Dimensions} original from {h.SourceName}…");
        var dir = BgCacheDir; var client = BgClient;
        var file = await Task.Run(async () =>
        {
            var bytes = await client.BytesAsync(h.OriginalUrl, 60_000_000, default).ConfigureAwait(false);
            if (bytes is null) return null;
            Directory.CreateDirectory(dir);
            string ext = Path.GetExtension(new Uri(h.OriginalUrl).AbsolutePath).ToLowerInvariant(); if (ext is not (".png" or ".jpg" or ".jpeg" or ".webp")) ext = ".jpg";
            var path = Path.Combine(dir, $"preview-{h.Source.ToString().ToLowerInvariant()}-{Sanitize(h.Id)}{ext}");
            await File.WriteAllBytesAsync(path, bytes).ConfigureAwait(false);
            if (Art.PixelSize(path) is not { } px) { TryDelete(path); return null; }
            Log.Info($"Find a background: original {px.Width}x{px.Height} ({bytes.Length / 1024} KB) for preview");
            return path;
        });
        if (_bgFind != f) { if (file is not null) TryDelete(file); return; }
        if (file is null) { _vm.SetStatus($"The original couldn't be downloaded from {h.SourceName}. Try another one.", error: true); Log.Info($"Find a background: original of {h.Source} {h.Id} not downloaded"); return; }
        _vm.SetStatus("");
        CleanBgPreviews(file);
        f.Previewing = h; f.PreviewFile = file;
        BgPreview[f.Vm.Id] = file;
        CloseBgResults("preview", reopenSheet: false);
        Log.Info($"Find a background: previewing {h.Source} {h.Id} {h.Dimensions} behind '{f.Vm}' Details");
        ShowBgDetails(f, open: true);
        Dispatcher.BeginInvoke(() => OpenBgPreviewSheet(f), DispatcherPriority.ApplicationIdle);
    }

    /// <summary>The title's Details page with whatever background is current (the preview while one is set).</summary>
    private void ShowBgDetails(BgFind f, bool open)
    {
        _heroKey = null;
        if (GamesActive)
        {
            if (open && !GsDetailsOpen) { f.DetailsByUs = true; OpenGsDetailsForEntry(f.Vm, f.Anchor, "background preview"); }
            else if (GsDetailsOpen) { _gdBackFor = null; ShowGdBackdrop(); }
        }
        else
        {
            if (open && !TvDetailsOpen) f.DetailsByUs = true;
            if (open || TvDetailsOpen) { _vm.Selected = f.Vm; OpenTvDetails(f.Vm, "cover", "background preview"); }
        }
        UpdateTvArt();
    }

    private void OpenBgPreviewSheet(BgFind f)
    {
        if (_bgFind != f || f.Previewing is not { } h) return;
        var anchor = PadNavigator.FocusOf(this) as FrameworkElement ?? TvRoot;
        var rows = new List<SheetRow>
        {
            new(null, false, "Use this background", false, "Use this background", () => ApplyBg(f)) { Glyph = MenuGlyphs.Save, Primary = true, Key = "use", Note = $"{h.Dimensions} · {h.SourceName}" },
            new(null, false, "Back to results", false, "Back to results", () => EndBgPreview(f, "Back to results", toResults: true)) { Glyph = MenuGlyphs.Back, Key = "back" },
            new(null, false, "Open source page", false, "Open source page", () => { WantOpenUrl(h.PageUrl, new Uri(h.PageUrl).Host); OpenBgPreviewSheet(f); }) { Glyph = MenuGlyphs.Open, Key = "page", Note = h.Credit is null ? h.SourceName : "Has the artist's link" },
            new(null, false, "Cancel", false, "Cancel", () => EndBgPreview(f, "Cancel", toResults: false)) { Glyph = MenuGlyphs.Remove, Key = "cancel", Note = "Keeps the current background" },
        };
        OpenTvSheet("Use this background?", $"{f.Vm.Title} · preview (nothing is saved yet)", rows, anchor, "background preview", onCancel: () => EndBgPreview(f, "B", toResults: true),
            width: Math.Clamp(TvLayoutWidth() - 400, 640, 900), previewPage: true, hintColumn: true);
    }

    private void EndBgPreview(BgFind f, string how, bool toResults)
    {
        BgPreview.TryRemove(f.Vm.Id, out _);
        if (f.PreviewFile is { } pf) TryDelete(pf);
        f.Previewing = null; f.PreviewFile = null;
        Log.Info($"Find a background: preview ended ({how}); background unchanged");
        RestoreBgDetails(f);
        if (toResults && _bgFind == f) ShowBgResults(0);
        else { _bgFind = null; if (f.Anchor.IsVisible) PadNavigator.SetFocus(f.Anchor); else EnsureTvFocus(); }
    }

    private void RestoreBgDetails(BgFind f)
    {
        if (f.DetailsByUs)
        {
            f.DetailsByUs = false;
            if (GamesActive && GsDetailsOpen) CloseGsDetails("background preview ended", refocus: false);
            else if (!GamesActive && TvDetailsOpen) CloseTvDetails("background preview ended", refocus: false, animate: false);
            _heroKey = null; UpdateTvArt();
        }
        else ShowBgDetails(f, open: false);
    }

    private void ApplyBg(BgFind f)
    {
        if (f.Previewing is not { } h || f.PreviewFile is not { } file || !File.Exists(file)) return;
        var e = f.Vm.Model;
        try
        {
            if (!string.IsNullOrEmpty(e.BackgroundFile)) S.Store.RemoveArt(e.Id, ArtKind.Background);
            e.BackgroundFile = S.Store.ImportArt(e.Id, file, ArtKind.Background);
            e.BackgroundFraming = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Find a background: apply failed", ex);
            _vm.SetStatus($"The background couldn't be saved: {ex.Message}", error: true);
            return;
        }
        BgPreview.TryRemove(e.Id, out _);
        TryDelete(file);
        f.Previewing = null; f.PreviewFile = null;
        SaveBgSource(e.Id, h);
        f.Vm.Refresh();
        SaveLibrary();
        Log.Info($"Find a background: '{f.Vm}' background set from {h.Source} {h.Id} ({h.Dimensions}); cover, screenshots and other artwork unchanged");
        _vm.SetStatus($"Background set from {h.SourceName} ({h.Dimensions}).");
        f.DetailsByUs = false; // the Details page stays open on the new background
        _bgFind = null;
        ShowBgDetails(f, open: false);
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
    private void SaveBgSource(Guid id, BgHit? h)
    {
        var path = Path.Combine(S.Paths.Root, "background-sources.json");
        try
        {
            var d = File.Exists(path) ? JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(File.ReadAllText(path)) ?? new() : new();
            if (h is null) d.Remove(id.ToString());
            else d[id.ToString()] = JsonSerializer.SerializeToElement(new { source = h.SourceName, page = h.PageUrl, original = h.OriginalUrl, credit = h.Credit, width = h.Width, height = h.Height, appliedUtc = DateTime.UtcNow });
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
