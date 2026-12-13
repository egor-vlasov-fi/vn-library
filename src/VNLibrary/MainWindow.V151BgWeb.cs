using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using VNLibrary.Core;
using VNLibrary.Core.Input;
using VNLibrary.Core.Models;
using VNLibrary.Services;

namespace VNLibrary;

/// <summary>
/// v1.51 broader search inside the launcher (v1.52: Google Images only, its text made from the title and size and editable here; Pinterest
/// was removed): the regular Google Images site for the picker's search text, in an embedded
/// WebView2 panel (its own profile folder under cache\webview2; sign-in and the sites' own rules apply as in any browser; nothing is
/// scraped). The user picks an image by clicking it (or right-click → "Use as VN Library background"); the toolbar then shows what was
/// picked, and "Use selected image" opens the same full-screen preview and Apply. New windows open in the same panel. When the panel
/// can't run, or a site blocks it, "Open in browser" plus "Paste image link" / "Choose image file" bring the image back.
/// Controller: B = back to the picker, Up/Down scroll the page, Left/Right move over the toolbar, A presses it, Y uses the selected image.
/// Choosing an image on the page itself needs the mouse (or touch).
/// </summary>
public partial class MainWindow
{
    private Grid? _bgWeb;
    private Border? _bgWebHost;
    private WebView2? _bgWebView;
    private StackPanel? _bgWebBar;
    private TextBlock? _bgWebTitle, _bgWebPicked;
    private Button? _bgWebUse, _bgWebBack;
    private bool _bgWebReady;

    private bool BgWebOpen => _bgWeb is { Visibility: Visibility.Visible };

    private const string BgWebScript = """
        (() => { if (window.__vnlBg) return; window.__vnlBg = 1;
          const send = (img, how) => { try {
            const src = img.currentSrc || img.src; if (!src || src.startsWith('blob:')) return;
            const a = img.closest('a');
            window.chrome.webview.postMessage(JSON.stringify({ kind: 'img', how, src, w: img.naturalWidth || 0, h: img.naturalHeight || 0, page: location.href, link: a ? a.href : '' }));
          } catch (e) {} };
          // after a click, the page's own viewer usually opens a larger copy of that image: report the largest one it shows
          const viewer = () => { try {
            let best = null, area = 0;
            for (const im of document.querySelectorAll('img')) {
              const r = im.getBoundingClientRect(), s = im.currentSrc || im.src || '';
              if (r.width < 280 || r.bottom < 0 || r.top > innerHeight || !/^https?:/.test(s) || /encrypted-tbn|gstatic\.com/.test(s)) continue;
              const a = r.width * r.height; if (a > area) { area = a; best = im; }
            }
            if (best) send(best, 'viewer');
          } catch (e) {} };
          const pick = e => { const t = e.target; const img = t && t.closest ? t.closest('img') : null; if (img) { send(img, e.type); if (e.type === 'click') { setTimeout(viewer, 1500); setTimeout(viewer, 4000); } } };
          document.addEventListener('click', pick, true);
          document.addEventListener('contextmenu', pick, true);
        })();
        """;

    private void EnsureBgWeb()
    {
        if (_bgWeb is not null) return;
        _bgWeb = new Grid { Visibility = Visibility.Collapsed, Background = new SolidColorBrush(Color.FromRgb(0x0B, 0x08, 0x09)) };
        AutomationProperties.SetName(_bgWeb, "Background web search");
        _bgWeb.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _bgWeb.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Button Btn(string text, string tag, Action run, bool accent = false)
        {
            var b = new Button { Style = (Style)FindResource(accent ? "TvAccentButton" : "TvButton"), Tag = tag, Height = 50, FontSize = 18, Padding = new Thickness(18, 0, 18, 0), Margin = new Thickness(0, 0, 12, 0), Content = text };
            AutomationProperties.SetName(b, text);
            b.Click += (_, _) => run();
            return b;
        }
        _bgWebBack = Btn("Back", "bgwebback", () => { if (_bgFind is { } f) LeaveBgWeb(f); });
        // v1.52 edits the Google text itself (a custom text is used as typed); the picker's own search text is unchanged
        var edit = Btn("Edit search", "bgwebedit", () =>
        {
            if (_bgFind is not { } f) return;
            HideBgWeb();
            AskName("Google Images search", BgGoogleQuery(f), "Search", t =>
            {
                var q = t.Trim();
                f.WebQuery = q.Length == 0 || q == BackgroundSearchRules.GoogleQuery(f.Query, f.Size) ? null : q;
                Log.Info($"Find a background: Google text '{BgGoogleQuery(f)}'{(f.WebQuery is null ? " (made from the title and size)" : " (custom)")}");
                ShowBgWebAgain(f); NavigateBgWeb(f, "google");
            }, () => ShowBgWebAgain(f), maxLength: 160, freeText: true);
        });
        _bgWebUse = Btn("Use selected image", "bgwebuse", () => { if (_bgFind is { WebPick: { } p } f) StartBgPreview(f, p, "web"); }, accent: true);
        var paste = Btn("Paste image link", "bgwebpaste", () => { if (_bgFind is { } f) { HideBgWeb(); PasteBgLinkFromWeb(f); } });
        var file = Btn("Choose file", "bgwebfile", () => { if (_bgFind is { } f) { f.ReturnTo = "web"; HideBgWeb(); ChooseBgFileFromWeb(f); } });
        var browser = Btn("Open in browser", "bgwebbrowser", () => { if (_bgFind is { } f) OpenExternal(BgWebUrl(f, f.WebSite), "web search"); });
        _bgWebTitle = new TextBlock { FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, Margin = new Thickness(4, 0, 18, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 460 };
        _bgWebPicked = new TextBlock { FontSize = 16, Margin = new Thickness(4, 8, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        _bgWebPicked.SetResourceReference(TextBlock.ForegroundProperty, "T_FFEADFD9");
        _bgWebBar = new StackPanel { Orientation = Orientation.Horizontal, Children = { _bgWebBack, _bgWebTitle, edit, _bgWebUse, paste, file, browser } };
        var top = new StackPanel { Margin = new Thickness(36, 18, 36, 14), Children = { _bgWebBar, _bgWebPicked }, LayoutTransform = TvScale };
        _bgWeb.Children.Add(top);
        _bgWebHost = new Border { Margin = new Thickness(0) };
        Grid.SetRow(_bgWebHost, 1);
        _bgWeb.Children.Add(_bgWebHost);
        Panel.SetZIndex(_bgWeb, 880);
        TvRoot.Children.Add(_bgWeb);
    }

    private static string BgWebUrl(BgFind f, string site) => BackgroundSearchRules.GoogleImagesUrl(BgGoogleQuery(f), f.Size);

    /// <summary>v1.52 Google Images from the results page: the results stay as they are (scroll, focus) and Back returns to them.</summary>
    private void OpenBgWebFromResults(BgFind f)
    {
        if (BgResultsOpen)
        {
            f.ResultsOffset = _bgScroll!.VerticalOffset;
            f.ResultsFocus = PadNavigator.FocusOf(this) as Button;
            _bgRoot!.Visibility = Visibility.Collapsed;
        }
        f.WebFrom = "results";
        OpenBgWeb(f, "google");
    }

    /// <summary>Opens the web panel on Google Images for the current search text.</summary>
    private void OpenBgWeb(BgFind f, string site)
    {
        EnsureBgWeb();
        if (TvSheetOpen) CloseTvSheet("web search", null);
        f.WebPick = null;
        _bgWeb!.Visibility = Visibility.Visible;
        UpdateBgWebBar(f);
        PadNavigator.SetFocus(_bgWebBack!);
        _ = InitAndNavigateBgWeb(f, site);
        QueueTvHints();
    }

    private async Task InitAndNavigateBgWeb(BgFind f, string site)
    {
        if (_bgWebView is null)
        {
            try
            {
                var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(S.Paths.Root, "cache", "webview2"));
                _bgWebView = new WebView2 { DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, 11, 8, 9), Tag = "bgwebview" };
                AutomationProperties.SetName(_bgWebView, "Web image search");
                _bgWebHost!.Child = _bgWebView;
                await _bgWebView.EnsureCoreWebView2Async(env);
                var core = _bgWebView.CoreWebView2;
                await core.AddScriptToExecuteOnDocumentCreatedAsync(BgWebScript);
                core.WebMessageReceived += (_, e) => OnBgWebMessage(e);
                core.NewWindowRequested += (_, e) => { e.Handled = true; if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var u) && u.Scheme is "https" or "http") core.Navigate(u.AbsoluteUri); };
                core.ContextMenuRequested += (_, e) => AddBgWebMenuItem(core, e);
                core.NavigationCompleted += (_, e) => OnBgWebNavigated(core, e);
                core.Settings.AreDevToolsEnabled = false;
                _bgWebReady = true;
                Log.Info($"Find a background: web panel ready (WebView2 {core.Environment.BrowserVersionString})");
            }
            catch (Exception ex) when (ex is WebView2RuntimeNotFoundException or InvalidOperationException or System.Runtime.InteropServices.COMException or IOException or UnauthorizedAccessException or ArgumentException)
            {
                _bgWebReady = false;
                Log.Warn($"Find a background: web panel unavailable ({ex.GetType().Name}: {ex.Message})");
                _bgWebHost!.Child = new TextBlock
                {
                    Text = "The embedded browser (Microsoft Edge WebView2) isn't available here. Use “Open in browser”, then bring the image back with “Paste image link” or “Choose file”.",
                    Foreground = Brushes.White, FontSize = 24, TextWrapping = TextWrapping.Wrap, MaxWidth = 900, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                };
                return;
            }
        }
        NavigateBgWeb(f, site);
    }

    private void NavigateBgWeb(BgFind f, string site)
    {
        f.WebSite = site; f.WebPick = null;
        UpdateBgWebBar(f);
        if (!_bgWebReady || _bgWebView?.CoreWebView2 is not { } core) return;
        var url = BgWebUrl(f, site);
        Log.Info($"Find a background: web search on Google Images for '{BgGoogleQuery(f)}' ({BackgroundSearchRules.SizeName(f.Size)}{(f.Size == BgSize.Any ? "" : ", Large filter")})");
        core.Navigate(url);
    }

    private void UpdateBgWebBar(BgFind f)
    {
        if (_bgWeb is null) return;
        _bgWebTitle!.Text = $"Google Images · “{BgGoogleQuery(f)}”";
        _bgWebBack!.Content = f.WebFrom == "results" ? "Back to results" : "Back to picker";
        AutomationProperties.SetName(_bgWebBack, (string)_bgWebBack.Content);
        _bgWebUse!.IsEnabled = f.WebPick is not null;
        _bgWebPicked!.Text = f.WebPick is { } p
            ? $"Selected: {p.SourceName}{(p.Width > 0 ? $" · shown at {p.Width}×{p.Height} on the page" : "")}{(p.OriginalUrl.StartsWith("data:", StringComparison.Ordinal) || p.Width is > 0 and < 800 ? " · probably a thumbnail: open the image or its page for the original" : "")} · the real size is checked before Apply"
            : $"Click an image to select it (or right-click it → Use as VN Library background), then “Use selected image”. For {f.Vm.Title}.";
    }

    private void OnBgWebMessage(CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (_bgFind is not { } f || !BgWebOpen) return;
        try
        {
            using var doc = JsonDocument.Parse(e.TryGetWebMessageAsString());
            var r = doc.RootElement;
            if (r.GetProperty("kind").GetString() != "img") return;
            string src = r.GetProperty("src").GetString() ?? "", page = r.GetProperty("page").GetString() ?? "", link = r.TryGetProperty("link", out var l) ? l.GetString() ?? "" : "";
            int w = r.TryGetProperty("w", out var wv) ? wv.GetInt32() : 0, h = r.TryGetProperty("h", out var hv) ? hv.GetInt32() : 0;
            if (BackgroundSearchRules.ImageLink(src) is not { } url) return;
            // the viewer's larger copy replaces the clicked thumbnail; a viewer copy never replaces a larger pick
            string how = r.GetProperty("how").GetString() ?? "";
            if (how == "viewer" && f.WebPick is { } cur && (long)cur.Width * cur.Height >= (long)w * h && !cur.OriginalUrl.StartsWith("data:", StringComparison.Ordinal)) return;
            f.WebPick = new BgHit(BgSource.Web, Math.Abs(url.GetHashCode()).ToString(), url, url, page, w, h, link.Length > 0 ? link : page);
            Log.Info($"Find a background: web image selected by {how} ({f.WebPick.SourceName}, {w}x{h} on the page{(url.StartsWith("data:", StringComparison.Ordinal) ? ", inline thumbnail" : "")})");
            UpdateBgWebBar(f);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or FormatException) { }
    }

    private void AddBgWebMenuItem(CoreWebView2 core, CoreWebView2ContextMenuRequestedEventArgs e)
    {
        var t = e.ContextMenuTarget;
        if (t.Kind != CoreWebView2ContextMenuTargetKind.Image || !t.HasSourceUri) return;
        var item = core.Environment.CreateContextMenuItem("Use as VN Library background", null, CoreWebView2ContextMenuItemKind.Command);
        string src = t.SourceUri, page = t.PageUri;
        item.CustomItemSelected += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            if (_bgFind is not { } f || BackgroundSearchRules.ImageLink(src) is not { } url) return;
            Log.Info("Find a background: web image chosen from its context menu");
            StartBgPreview(f, new BgHit(BgSource.Web, Math.Abs(url.GetHashCode()).ToString(), url, url, page, 0, 0, page), "web");
        });
        e.MenuItems.Insert(0, item);
    }

    /// <summary>A page that is itself an image (the user opened the original): it becomes the selection.</summary>
    private void OnBgWebNavigated(CoreWebView2 core, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (_bgFind is not { } f) return;
        if (!e.IsSuccess) { Log.Info($"Find a background: web page didn't load ({e.WebErrorStatus})"); _bgWebPicked!.Text = $"The page didn't load ({e.WebErrorStatus}). Try “Open in browser”, then Paste image link or Choose file."; return; }
        var url = core.Source;
        if (Uri.TryCreate(url, UriKind.Absolute, out var u) && Path.GetExtension(u.AbsolutePath).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png" or ".webp" or ".gif" or ".bmp" or ".avif")
        {
            f.WebPick = new BgHit(BgSource.Web, Math.Abs(url.GetHashCode()).ToString(), url, url, url, 0, 0, url);
            UpdateBgWebBar(f);
        }
    }

    private void HideBgWeb() { if (_bgWeb is not null) _bgWeb.Visibility = Visibility.Collapsed; }

    private void ShowBgWebAgain(BgFind f)
    {
        if (_bgWeb is null) { RenderBgFind("google"); return; }
        _bgWeb.Visibility = Visibility.Visible;
        UpdateBgWebBar(f);
        PadNavigator.SetFocus(f.WebPick is not null ? _bgWebUse! : _bgWebBack!);
        QueueTvHints();
    }

    private void LeaveBgWeb(BgFind f)
    {
        HideBgWeb();
        Log.Info($"Find a background: web panel closed (back to {f.WebFrom})");
        if (f.WebFrom == "results") ResumeBgResults(f); else RenderBgFind("google");
    }

    /// <summary>The picker closed: the page is left (the browser view stays alive for the next search, hidden).</summary>
    private void CloseBgWeb() => HideBgWeb();

    private void PasteBgLinkFromWeb(BgFind f)
    {
        var clip = Services.ClipboardSink.GetText(S.Paths.Root);
        if (BackgroundSearchRules.ImageLink(clip) is { } direct) { StartBgPreview(f, LinkHit(direct), "web"); return; }
        AskName("Paste image link", "", "Preview", t =>
        {
            if (BackgroundSearchRules.ImageLink(t) is { } link) StartBgPreview(f, LinkHit(link), "web");
            else { _vm.SetStatus("That isn't a web link to an image (https://…).", error: true); ShowBgWebAgain(f); }
        }, () => ShowBgWebAgain(f), maxLength: 4000, freeText: true, note: "Right-click the image → Copy image address, then paste it here.");
    }

    private void ChooseBgFileFromWeb(BgFind f)
    {
        string? file;
        if (DebugPickImage is { Length: > 0 } dbg) { file = dbg == "cancel" ? null : dbg; DebugPickImage = null; }
        else if (DebugHooks) file = null;
        else
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = $"Choose a background for {f.Vm.Title}", Filter = "Images|*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif;*.tif;*.tiff|All files|*.*", CheckFileExists = true };
            file = dlg.ShowDialog(this) == true ? dlg.FileName : null;
        }
        if (file is null) { ShowBgWebAgain(f); return; }
        StartBgPreview(f, new BgHit(BgSource.File, Sanitize(Path.GetFileNameWithoutExtension(file)), file, file, "", 0, 0, null), "web");
    }

    /// <summary>Controller on the web panel (the page itself takes the mouse and keyboard).</summary>
    private bool HandleBgWebPad(NavCommand cmd)
    {
        if (!BgWebOpen || _bgFind is not { } f) return false;
        switch (cmd)
        {
            case NavCommand.Back: LeaveBgWeb(f); break;
            case NavCommand.Details: if (f.WebPick is { } p) StartBgPreview(f, p, "web"); break;
            case NavCommand.Up or NavCommand.Down:
                if (_bgWebReady && _bgWebView?.CoreWebView2 is { } core) _ = core.ExecuteScriptAsync($"window.scrollBy({{top: {(cmd == NavCommand.Down ? "" : "-")}Math.round(innerHeight * 0.7), behavior: 'smooth'}})");
                break;
            case NavCommand.Left or NavCommand.Right:
                if (PadNavigator.FocusOf(this) is not FrameworkElement cur || !_bgWebBar!.IsAncestorOf(cur)) PadNavigator.SetFocus(_bgWebBack!);
                else PadNavigator.Move(_bgWebBar, cmd, null);
                break;
            case NavCommand.Accept: if (PadNavigator.FocusOf(this) is Button b && _bgWebBar!.IsAncestorOf(b)) PadNavigator.Activate(b); else PadNavigator.SetFocus(_bgWebBack!); break;
        }
        QueueTvHints();
        return true;
    }
}

public partial class MainWindow
{
    /// <summary>Test hook (debug windows only): a click on the n-th sizeable image of the page, as the user's mouse click would send it.</summary>
    private void DebugBgWebClick(string n)
    {
        if (!DebugHooks || _bgWebView?.CoreWebView2 is not { } core || !int.TryParse(n, out int i)) return;
        _ = core.ExecuteScriptAsync($"(() => {{ const imgs = [...document.querySelectorAll('img')].filter(x => x.getBoundingClientRect().width >= 80); const t = imgs[{i}]; if (t) t.dispatchEvent(new MouseEvent('click', {{ bubbles: true, cancelable: true, view: window }})); return imgs.length; }})()")
            .ContinueWith(t => Log.Info($"Debug: web image click #{i} ({(t.IsCompletedSuccessfully ? t.Result : "failed")} sizeable images on the page)"), TaskScheduler.FromCurrentSynchronizationContext());
    }
}
