using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using VNLibrary.Controls;
using VNLibrary.Core;
using VNLibrary.Core.Input;
using VNLibrary.Core.Models;
using VNLibrary.Core.Storage;
using VNLibrary.Services;

namespace VNLibrary;

/// <summary>
/// v1.51 the background preview, a full-screen page of its own (it replaces v1.50's "Use this background?" sheet over the Details page,
/// where the gallery and the dialog covered the picture and a 4500×3500 original counted as a portrait cover and wasn't drawn at all).
/// The selected original fills the window with exactly the framing the launcher uses after Apply (Fill, the scene's focus point, no
/// extra dimming). A compact translucent bar at the bottom: Apply background (only once a verified image is ready), Show with interface
/// (the real Library page with this wallpaper behind it, same framing), Back to results, Open source, and the source and real pixel size.
/// Loading and failure are explicit (Retry / Back); nothing else stands in while it loads. Every download has a version and its own
/// cancellation, so a late answer for an earlier candidate (or after Back) is dropped and its file deleted.
/// </summary>
public partial class MainWindow
{
    private Grid? _bgPv, _bgPvBar;
    private Border? _bgPvShade, _bgPvBarBox;
    private FramedImage? _bgPvImg;
    private Border? _bgPvStateBox;
    private TextBlock? _bgPvStateText, _bgPvTitle, _bgPvInfo;
    private Button? _bgPvApply, _bgPvUi, _bgPvBack, _bgPvSource, _bgPvRetry;

    private List<FrameworkElement> _bgPvUnhidden = new();
    private bool BgPreviewOpen => _bgPv is { Visibility: Visibility.Visible };

    private void EnsureBgPreview()
    {
        if (_bgPv is not null) return;
        _bgPv = new Grid { Visibility = Visibility.Collapsed };
        AutomationProperties.SetName(_bgPv, "Background preview");
        _bgPvShade = new Border { Background = new SolidColorBrush(Color.FromRgb(0x0B, 0x08, 0x09)) };
        _bgPvImg = new FramedImage { ForceFit = ArtFit.Fill, MaxUpscale = 0, IsHitTestVisible = false };
        AutomationProperties.SetName(_bgPvImg, "Background preview image");
        _bgPvStateText = new TextBlock { FontSize = 26, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, MaxWidth = 900 };
        _bgPvStateBox = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(34, 22, 34, 22), CornerRadius = new CornerRadius(18),
            Background = new SolidColorBrush(Color.FromArgb(0xCC, 0x15, 0x0F, 0x11)), Child = _bgPvStateText, LayoutTransform = TvScale,
        };
        Button Btn(string text, string tag, string glyph, Action run, bool accent = false)
        {
            var b = new Button
            {
                Style = (Style)FindResource(accent ? "TvAccentButton" : "TvButton"), Tag = tag, Height = 58, FontSize = 21, Padding = new Thickness(22, 0, 22, 0), Margin = new Thickness(14, 0, 0, 0),
                Content = new StackPanel { Orientation = Orientation.Horizontal, Children =
                {
                    new TextBlock { Text = glyph, FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 18, Margin = new Thickness(0, 1, 12, 0), VerticalAlignment = VerticalAlignment.Center },
                    new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center },
                } },
            };
            AutomationProperties.SetName(b, text);
            b.Click += (_, _) => run();
            return b;
        }
        _bgPvApply = Btn("Apply background", "bgpvapply", MenuGlyphs.Save, () => { if (_bgFind is { } f) ApplyBg(f); }, accent: true);
        _bgPvRetry = Btn("Retry", "bgpvretry", "", () => { if (_bgFind is { Previewing: { } h } f) LoadBgPreview(f, h); });
        _bgPvUi = Btn("Show with interface", "bgpvui", "", () => { if (_bgFind is { } f) SetBgPreviewUi(f, !f.WithUi); });
        _bgPvBack = Btn("Back to results", "bgpvback", MenuGlyphs.Back, () => { if (_bgFind is { } f) EndBgPreview(f, "Back", resume: true); });
        _bgPvSource = Btn("Open source", "bgpvsource", MenuGlyphs.Open, () => { if (_bgFind is { Previewing: { } h }) OpenBgSourcePage(h); });
        _bgPvTitle = new TextBlock { FontSize = 21, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 560 };
        _bgPvInfo = new TextBlock { FontSize = 17, Foreground = new SolidColorBrush(Color.FromRgb(0xEA, 0xDF, 0xD9)), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 560, Margin = new Thickness(0, 3, 0, 0) };
        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 10, 0), Children = { _bgPvTitle, _bgPvInfo } };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { _bgPvApply, _bgPvRetry, _bgPvUi, _bgPvBack, _bgPvSource } };
        _bgPvBar = new Grid { ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition { Width = GridLength.Auto } } };
        Grid.SetColumn(buttons, 1);
        _bgPvBar.Children.Add(info); _bgPvBar.Children.Add(buttons);
        var bar = _bgPvBarBox = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 28), Padding = new Thickness(18, 12, 14, 12), CornerRadius = new CornerRadius(20),
            Background = new SolidColorBrush(Color.FromArgb(0xB8, 0x12, 0x0D, 0x0F)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1),
            Child = _bgPvBar, LayoutTransform = TvScale,
        };
        AutomationProperties.SetName(bar, "Background preview controls");
        _bgPv.Children.Add(_bgPvShade); _bgPv.Children.Add(_bgPvImg); _bgPv.Children.Add(_bgPvStateBox); _bgPv.Children.Add(bar);
        Panel.SetZIndex(_bgPv, 900);
        Grid.SetRowSpan(_bgPv, 2);
        TvRoot.Children.Add(_bgPv); // unscaled: the picture covers the real window pixels, as TvArt does
    }

    /// <summary>A result (grid, web panel, pasted link or file) was chosen: the preview page opens at once, then the original loads.</summary>
    private void StartBgPreview(BgFind f, BgHit h, string from)
    {
        if (_bgFind != f) return;
        EnsureBgPreview();
        if (from == "results" && BgResultsOpen)
        {
            f.ResultsOffset = _bgScroll!.VerticalOffset;
            f.ResultsFocus = PadNavigator.FocusOf(this) as Button;
            _bgRoot!.Visibility = Visibility.Collapsed; // kept as it is (thumbnails, scroll) for Back
        }
        if (TvSheetOpen) CloseTvSheet("background preview", null);
        HideBgWeb();
        f.ReturnTo = from;
        f.WithUi = false;
        HideDetailsForBgPreview(f);
        _bgPv!.Visibility = Visibility.Visible;
        Log.Info($"Find a background: preview page for {h.Source} {h.Id} ({h.Dimensions} claimed) from {from}");
        LoadBgPreview(f, h);
    }

    private void LoadBgPreview(BgFind f, BgHit h)
    {
        int ver = ++f.PvVersion;
        f.PvCts?.Cancel();
        var cts = f.PvCts = new CancellationTokenSource();
        ClearBgPreviewFile(f);
        f.Previewing = h; f.PvState = "loading"; f.PvError = null; f.PvSize = null;
        _bgPvImg!.Source = null;
        UpdateBgPreviewChrome(f);
        PadNavigator.SetFocus(_bgPvBack!);
        QueueTvHints();
        var dir = BgCacheDir; var client = BgClient;
        int decodeW = (int)Math.Min(3840, Math.Max(1920, TvRoot.ActualWidth * VisualTreeHelperDpi()));
        var sw = System.Diagnostics.Stopwatch.StartNew();
        _ = Task.Run(async () =>
        {
            byte[]? bytes; string? error = null;
            if (h.Source == BgSource.File)
            {
                try { bytes = new FileInfo(h.OriginalUrl).Length > 80_000_000 ? null : await File.ReadAllBytesAsync(h.OriginalUrl, cts.Token).ConfigureAwait(false); error = bytes is null ? "too large" : null; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { bytes = null; error = "the file couldn't be read"; }
            }
            else
            {
                var r = await client.FetchAsync(h.OriginalUrl, 80_000_000, h.PageUrl.Length > 0 ? h.PageUrl : null, cts.Token).ConfigureAwait(false);
                bytes = r.Bytes; error = r.Error;
            }
            if (bytes is null) return (Path: (string?)null, Bmp: (BitmapSource?)null, Size: ((int, int)?)null, Error: error ?? "no data");
            Directory.CreateDirectory(dir);
            if (ImageExtension(bytes) is not { } ext) return (null, null, null, "the download isn't an image (it may be a web page)");
            var path = Path.Combine(dir, $"preview-{ver}-{h.Source.ToString().ToLowerInvariant()}-{Sanitize(h.Id)}{ext}");
            await File.WriteAllBytesAsync(path, bytes, cts.Token).ConfigureAwait(false);
            // the bytes decide: a real image with a real size, or nothing (a page, a broken file)
            if (Art.PixelSize(path) is not { } px || Art.LoadUpTo(path, decodeW) is not { } bmp) { TryDelete(path); return (null, null, null, "the download isn't an image this app can read (it may be a web page)"); }
            bmp.Freeze();
            return (Path: path, Bmp: bmp, Size: ((int, int)?)px, Error: (string?)null);
        }, cts.Token).ContinueWith(t =>
        {
            var stale = ver != f.PvVersion || _bgFind != f || !BgPreviewOpen;
            if (t.IsCanceled || (t.IsFaulted && t.Exception?.GetBaseException() is OperationCanceledException)) { Log.Info($"Find a background: download of {h.Source} {h.Id} cancelled"); return; }
            if (t.IsFaulted)
            {
                if (stale) return;
                f.PvState = "error"; f.PvError = t.Exception?.GetBaseException() is IOException io ? $"it couldn't be cached ({io.Message})" : "it couldn't be loaded";
                UpdateBgPreviewChrome(f);
                return;
            }
            var (path, bmp, size, error) = t.Result;
            if (stale)
            {
                if (path is not null) TryDelete(path);
                Log.Info($"Find a background: late answer for {h.Source} {h.Id} ignored (version {ver}, now {f.PvVersion}{(_bgFind != f ? ", picker closed" : "")})");
                return;
            }
            if (path is null || bmp is null || size is not { } px)
            {
                f.PvState = "error"; f.PvError = error;
                Log.Info($"Find a background: original of {h.Source} {h.Id} not available: {error} ({sw.ElapsedMilliseconds} ms)");
                UpdateBgPreviewChrome(f);
                PadNavigator.SetFocus(_bgPvRetry!);
                QueueTvHints();
                return;
            }
            f.PreviewFile = path; f.PvSize = px; f.PvState = "ready";
            BgPreview[f.Vm.Id] = path;
            CleanBgPreviews(path);
            _bgPvImg!.Source = bmp;
            Log.Info($"Find a background: previewing {h.Source} {h.Id}: verified {px.Item1}x{px.Item2} ({new FileInfo(path).Length / 1024} KB, {sw.ElapsedMilliseconds} ms){(h.Width > 0 && (h.Width != px.Item1 || h.Height != px.Item2) ? $", source claimed {h.Width}x{h.Height}" : "")}");
            UpdateBgPreviewChrome(f);
            if (f.WithUi) ShowBgSceneBehind(f);
            PadNavigator.SetFocus(_bgPvApply!);
            QueueTvHints();
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    /// <summary>The file type from the bytes themselves (never from the URL): PNG, JPEG, WebP, GIF, BMP, TIFF; null = not an image we keep.</summary>
    private static string? ImageExtension(byte[] b)
    {
        if (b.Length < 12) return null;
        if (b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) return ".png";
        if (b[0] == 0xFF && b[1] == 0xD8) return ".jpg";
        if (b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F' && b[8] == 'W' && b[9] == 'E' && b[10] == 'B' && b[11] == 'P') return ".webp";
        if (b[0] == 'G' && b[1] == 'I' && b[2] == 'F') return ".gif";
        if (b[0] == 'B' && b[1] == 'M') return ".bmp";
        if ((b[0] == 'I' && b[1] == 'I' && b[2] == 42) || (b[0] == 'M' && b[1] == 'M' && b[3] == 42)) return ".tif";
        return null;
    }

    private void UpdateBgPreviewChrome(BgFind f)
    {
        if (_bgPv is null || f.Previewing is not { } h) return;
        bool ready = f.PvState == "ready", err = f.PvState == "error";
        _bgPvApply!.Visibility = err ? Visibility.Collapsed : Visibility.Visible;
        _bgPvApply.IsEnabled = ready;
        _bgPvRetry!.Visibility = err ? Visibility.Visible : Visibility.Collapsed;
        _bgPvUi!.IsEnabled = ready;
        _bgPvSource!.Visibility = h.Source == BgSource.File ? Visibility.Collapsed : Visibility.Visible;
        ((TextBlock)((StackPanel)_bgPvUi.Content).Children[1]).Text = f.WithUi ? "Hide interface" : "Show with interface";
        AutomationProperties.SetName(_bgPvUi, f.WithUi ? "Hide interface" : "Show with interface");
        ((TextBlock)((StackPanel)_bgPvBack!.Content).Children[1]).Text = f.ReturnTo switch { "web" => "Back to web search", "sheet" => "Back", _ => "Back to results" };
        AutomationProperties.SetName(_bgPvBack, ((TextBlock)((StackPanel)_bgPvBack.Content).Children[1]).Text);
        _bgPvTitle!.Text = $"Background for {f.Vm.Title}";
        string size = f.PvSize is { } px ? $"{px.W}×{px.H}" : h.Width > 0 ? $"{h.Dimensions} (source)" : "size after download";
        string? warn = f.PvSize is { } p2 ? BackgroundSearchRules.ThumbnailWarning(p2.W, p2.H, h.Width, h.Height) : null;
        _bgPvInfo!.Text = $"{h.SourceName} · {size}{(ready ? " · nothing is saved until Apply" : "")}";
        _bgPvStateBox!.Visibility = ready && warn is null || f.WithUi && ready ? Visibility.Collapsed : Visibility.Visible;
        _bgPvStateText!.Text = f.PvState switch
        {
            "loading" => $"Loading the original from {h.SourceName}…",
            "error" => $"The original couldn't be loaded: {f.PvError}.\nRetry, go back, or open the source page and use Paste image link or Choose image file.",
            _ => warn ?? "",
        };
        // ready without a warning: only the picture and the bar; a warning stays readable at the top instead of the centre
        _bgPvStateBox.VerticalAlignment = ready ? VerticalAlignment.Top : VerticalAlignment.Center;
        _bgPvStateBox.Margin = ready ? new Thickness(0, 40, 0, 0) : new Thickness(0);
        bool showPicture = !f.WithUi;
        _bgPvBarBox!.Margin = new Thickness(0, 0, 0, f.WithUi ? 104 : 28); // above the launcher's own footer while it is shown
        _bgPvShade!.Visibility = showPicture ? Visibility.Visible : Visibility.Collapsed;
        _bgPvImg!.Visibility = showPicture ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Show with interface: the real Library page (the title selected) with this wallpaper as the scene, same Fill framing.</summary>
    private void SetBgPreviewUi(BgFind f, bool on)
    {
        if (f.PvState != "ready" && on) return;
        f.WithUi = on;
        Log.Info($"Find a background: preview {(on ? "with" : "without")} the interface");
        if (on) ShowBgSceneBehind(f);
        UpdateBgPreviewChrome(f);
        PadNavigator.SetFocus(_bgPvUi!);
        QueueTvHints();
    }

    private void ShowBgSceneBehind(BgFind f)
    {
        if (!GamesActive || GameVms.Contains(f.Vm)) _vm.Selected = f.Vm;
        _heroKey = null;
        UpdateTvArt();
    }

    /// <summary>The Details page the picker came from is kept (state, focus) but hidden while the preview is open.</summary>
    private void HideDetailsForBgPreview(BgFind f)
    {
        if (f.HidDetails) return;
        if (!GamesActive && TvDetailsOpen)
        {
            TvDetails.Visibility = Visibility.Hidden; TvDetailsBackdrop.Visibility = Visibility.Hidden; f.HidDetails = true;
            // the page under Details (hidden while Details is open) is the "interface" the wallpaper is judged with
            _bgPvUnhidden = TvDetailsUnderlay(_tvPage).Where(u => u.Visibility == Visibility.Hidden).ToList();
            foreach (var u in _bgPvUnhidden) u.Visibility = Visibility.Visible;
        }
        else if (GamesActive && GsDetailsOpen) { _gdRoot!.Visibility = Visibility.Hidden; f.HidDetails = true; }
    }

    private void RestoreDetailsAfterBgPreview(BgFind f, bool refresh)
    {
        if (!f.HidDetails) return;
        f.HidDetails = false;
        foreach (var u in _bgPvUnhidden) if (u.Visibility == Visibility.Visible) u.Visibility = Visibility.Hidden;
        _bgPvUnhidden.Clear();
        if (!GamesActive && TvDetails.Visibility == Visibility.Hidden)
        {
            TvDetails.Visibility = Visibility.Visible; TvDetailsBackdrop.Visibility = Visibility.Visible;
            if (refresh) { _vm.Selected = f.Vm; OpenTvDetails(f.Vm, "cover", "background applied"); }
        }
        else if (GamesActive && _gdRoot is { Visibility: Visibility.Hidden })
        {
            _gdRoot.Visibility = Visibility.Visible;
            if (refresh) { _gdBackFor = null; ShowGdBackdrop(); }
        }
    }

    private void ClearBgPreviewFile(BgFind f)
    {
        BgPreview.TryRemove(f.Vm.Id, out _);
        if (f.PreviewFile is { } pf) TryDelete(pf);
        f.PreviewFile = null;
    }

    /// <summary>Back / B / Esc: the saved wallpaper stays; back where the candidate was chosen (results, web panel or the sheet).</summary>
    private void EndBgPreview(BgFind f, string how, bool resume)
    {
        if (_bgFind != f || _bgPv is null) return;
        f.PvVersion++;
        f.PvCts?.Cancel();
        ClearBgPreviewFile(f);
        f.Previewing = null; f.PvState = ""; f.WithUi = false;
        _bgPvImg!.Source = null;
        _bgPv.Visibility = Visibility.Collapsed;
        RestoreDetailsAfterBgPreview(f, refresh: false);
        _heroKey = null; UpdateTvArt();
        Log.Info($"Find a background: preview ended ({how}); background unchanged");
        if (!resume) { CloseBgFind(f); return; }
        switch (f.ReturnTo)
        {
            case "web": ShowBgWebAgain(f); break;
            case "sheet": RenderBgFind("paste"); break;
            default: ResumeBgResults(f); break;
        }
    }

    private void CloseBgFind(BgFind f)
    {
        f.Cts?.Cancel(); f.PvCts?.Cancel();
        _bgFind = null;
        if (_bgRoot is not null) _bgRoot.Visibility = Visibility.Collapsed;
        CloseBgWeb();
        if (f.Anchor.IsVisible) PadNavigator.SetFocus(f.Anchor); else EnsureTvFocus();
    }

    /// <summary>Apply: the verified file becomes the custom background of the title that opened the picker, shown at once.</summary>
    private void ApplyBg(BgFind f)
    {
        if (f.PvState != "ready" || f.Previewing is not { } h || f.PreviewFile is not { } file || !File.Exists(file)) return;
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
        var size = f.PvSize;
        BgPreview.TryRemove(e.Id, out _);
        TryDelete(file);
        f.PreviewFile = null; f.Previewing = null; f.PvState = "";
        SaveBgSource(e.Id, h, size);
        f.Vm.Refresh();
        SaveLibrary();
        Log.Info($"Find a background: '{f.Vm}' ({f.Vm.Id}) background set from {h.Source} {h.Id} ({(size is { } s ? $"{s.W}x{s.H}" : h.Dimensions)}) → {e.BackgroundFile}; cover, screenshots and other artwork unchanged");
        _vm.SetStatus($"Background set from {h.SourceName}{(size is { } s2 ? $" ({s2.W}×{s2.H})" : "")}.");
        _bgPv!.Visibility = Visibility.Collapsed;
        _bgPvImg!.Source = null;
        f.Cts?.Cancel();
        _bgFind = null;
        if (_bgRoot is not null) _bgRoot.Visibility = Visibility.Collapsed;
        CloseBgWeb();
        _heroKey = null;
        RestoreDetailsAfterBgPreview(f, refresh: true);
        UpdateTvArt();
        if (f.Anchor.IsVisible) PadNavigator.SetFocus(f.Anchor); else EnsureTvFocus();
    }

    private void OpenBgSourcePage(BgHit h)
    {
        var url = h.PageUrl is { Length: > 0 } p ? p : h.OriginalUrl;
        if (url.StartsWith("data:", StringComparison.Ordinal)) return;
        OpenExternal(url, "source page");
    }

    /// <summary>A web page in the default browser (http/https only; never in a test run).</summary>
    private static void OpenExternal(string url, string what)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme is not ("https" or "http")) return;
        Log.Info($"Find a background: opening the {what} in the browser ({u.Host})");
        if (Environment.GetEnvironmentVariable("VNLIBRARY_DEBUG_NO_LAUNCH") == "1") { Log.Info("Debug: page not opened (VNLIBRARY_DEBUG_NO_LAUNCH)"); return; }
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true })?.Dispose(); } catch (Exception ex) { Log.Warn(ex.Message); }
    }

    /// <summary>Controller and keyboard on the preview: B = back, Left/Right over the bar, A = the focused button, Y = interface on/off.</summary>
    private bool HandleBgPreviewPad(NavCommand cmd)
    {
        if (!BgPreviewOpen || _bgFind is not { } f) return false;
        switch (cmd)
        {
            case NavCommand.Back: EndBgPreview(f, "B", resume: true); break;
            case NavCommand.Details: if (f.PvState == "ready") SetBgPreviewUi(f, !f.WithUi); break;
            case NavCommand.Accept: if (PadNavigator.FocusOf(this) is Button b && _bgPvBar!.IsAncestorOf(b)) PadNavigator.Activate(b); else PadNavigator.SetFocus(_bgPvBack!); break;
            case NavCommand.Left or NavCommand.Right:
                if (PadNavigator.FocusOf(this) is not FrameworkElement cur || !_bgPvBar!.IsAncestorOf(cur)) PadNavigator.SetFocus(_bgPvBack!);
                else PadNavigator.Move(_bgPvBar, cmd, null);
                break;
        }
        QueueTvHints();
        return true;
    }

    // ---------- the import fallback: a pasted link or a local file, into the same preview ----------

    private void PasteBgLink(BgFind f)
    {
        var clip = ClipboardSink.GetText(S.Paths.Root);
        if (BackgroundSearchRules.ImageLink(clip) is { } direct)
        {
            Log.Info("Find a background: image link pasted from the clipboard");
            StartBgPreview(f, LinkHit(direct), "sheet");
            return;
        }
        AskName("Paste image link", "", "Preview", t =>
        {
            if (BackgroundSearchRules.ImageLink(t) is { } link) StartBgPreview(f, LinkHit(link), "sheet");
            else { _vm.SetStatus("That isn't a web link to an image (https://…).", error: true); RenderBgFind("paste"); }
        }, () => RenderBgFind("paste"), maxLength: 4000, freeText: true, note: "Right-click the image in a browser → Copy image address, then paste it here.");
    }

    private static BgHit LinkHit(string url) =>
        new(BgSource.Link, Math.Abs(url.GetHashCode()).ToString(), url, url, url.StartsWith("data:", StringComparison.Ordinal) ? "" : url, 0, 0, url.StartsWith("data:", StringComparison.Ordinal) ? null : url);

    internal static string? DebugPickImage;

    private void ChooseBgFile(BgFind f)
    {
        string? file;
        if (DebugPickImage is { Length: > 0 } dbg) { file = dbg == "cancel" ? null : dbg; DebugPickImage = null; Log.Info($"Debug: image file picker → {file ?? "cancelled"}"); }
        else if (DebugHooks) { Log.Info("Debug: image file picker cancelled (no real dialog in a test window)"); file = null; }
        else
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = $"Choose a background for {f.Vm.Title}", Filter = "Images|*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif;*.tif;*.tiff;*.jxr|All files|*.*", CheckFileExists = true };
            file = dlg.ShowDialog(this) == true ? dlg.FileName : null;
        }
        if (file is null) { RenderBgFind("file"); return; }
        StartBgPreview(f, new BgHit(BgSource.File, Sanitize(Path.GetFileNameWithoutExtension(file)), file, file, "", 0, 0, null), "sheet");
    }
}
