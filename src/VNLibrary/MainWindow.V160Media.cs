using System.Net.Http;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Input;
using VNLibrary.Core.Models;
using VNLibrary.Core.Steam;
using VNLibrary.Services;
using VNLibrary.ViewModels;

namespace VNLibrary;

/// <summary>
/// v1.60 Trailer &amp; news as a page of its own: a large trailer preview (Play, Play fullscreen, Watch on Steam ↗), then the news as a
/// compact list whose titles get two full lines, each row saying whether it opens here (Read) or on another site (↗). The article
/// reader keeps Open in Steam and Close in their own action area under the text, and turns links to Steam store pages into compact
/// title cards (the game's Steam banner when there is one, else the title alone) with an external-link mark.
/// </summary>
public partial class MainWindow
{
    private (SteamMediaSubject Subj, FrameworkElement Anchor)? _hubFrom;
    private readonly List<List<Button>> _hubRows = new();
    private static readonly Regex SteamAppUrl = new(@"^https?://(?:store\.steampowered\.com|steamcommunity\.com)/app/(\d{1,9})(?:[/?#]|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Library Details' entry point (the edition's own AppID; a demo's full game from Steam's appinfo).</summary>
    private void OpenStoreSheet(EntryViewModel vm, FrameworkElement anchor, string? focusKey = null)
    {
        if (vm.StoreAppId is not int app) return;
        var subj = new SteamMediaSubject(vm.Title, app, vm.Model.Demo?.FullSteamAppId, "library");
        OpenStoreHub(subj, anchor, focusKey);
    }

    /// <summary>The page (replaces v1.59's sheet). <paramref name="focusKey"/>: the control to focus first. v1.62: for any confirmed Steam
    /// edition (library, Want to read / Want to play, Game Shelf), with the store answer or an honest "couldn't reach Steam".</summary>
    private void OpenStoreHub(SteamMediaSubject subj, FrameworkElement anchor, string? focusKey)
    {
        var (s, failed) = MediaFor(subj);
        if (TvSheetOpen) CloseTvSheet("trailer & news", null);
        if (_newsDetour is not null) { Log.Info("News: Trailer & news opened from the linked Details; the waiting article is left"); _newsDetour = null; } // v1.63
        _hubFrom = (subj, anchor); _hubStash = null; _mTrailer = null; _mNews = null; _mStorePage = subj.AppId;
        ShowMedia("hub");
        _mContent!.Background = Brushes.Transparent;
        _mTitle!.Text = s is { Trailer: not null, News.Count: 0 } ? "Trailer" : s is { Trailer: null, News.Count: > 0 } ? "Steam news" : "Trailer & news";
        _mSub!.Text = $"{subj.Title} · on Steam{(s is { Type: "demo" } ? " · demo" : "")}";
        _mSteam!.Content = "Open in Steam ↗"; AutomationProperties.SetName(_mSteam, "Open in Steam");
        AutomationProperties.SetHelpText(_mSteam, $"The store page of this edition (AppID {subj.AppId})");
        _mSteam.Style = (Style)FindResource("TvButton");
        _hubRows.Clear();
        var col = new StackPanel { MaxWidth = 1500, Margin = new Thickness(48, 4, 48, 30), HorizontalAlignment = HorizontalAlignment.Center };
        Button? focus = null;
        TextBlock Note(string text, double top = 22) => new() { Text = text, FontSize = 22, TextWrapping = TextWrapping.Wrap, MaxWidth = 1100, Margin = new Thickness(8, top, 8, 8), Foreground = new SolidColorBrush(Color.FromRgb(0xEA, 0xDF, 0xD9)) };
        Button Retry()
        {
            var r = MediaButton("Try again", "hubretry", () => RetrySteamMedia(subj, anchor));
            r.HorizontalAlignment = HorizontalAlignment.Left; r.Margin = new Thickness(8, 6, 0, 10);
            return r;
        }
        if (s is null)
        {
            // never "no trailer": the store couldn't be asked
            col.Children.Add(Note(failed ? "Steam couldn't be reached, so the trailer and news can't be shown right now. Nothing is wrong with this title." : "Asking Steam…", 40));
            if (failed) { var r = Retry(); col.Children.Add(r); _hubRows.Add([r]); focus = r; }
        }
        if (s?.Trailer is { } t)
        {
            bool playable = SteamStoreTrailer.PlayableUrl(t.Hls);
            // the preview: a 16:9 picture with a play mark, the trailer's name over its lower edge
            var pic = new Image { Stretch = Stretch.UniformToFill };
            if (t.Thumb is { } th && ImageHosts.Allowed(th)) _ = LoadNewsImage(pic, th);
            var grid = new Grid { Width = 1120, Height = 630, ClipToBounds = true, Background = new SolidColorBrush(Color.FromRgb(0x14, 0x10, 0x12)) };
            grid.Children.Add(pic);
            grid.Children.Add(new Border { VerticalAlignment = VerticalAlignment.Bottom, Height = 200,
                Background = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(0xD0, 0, 0, 0), 90) });
            grid.Children.Add(new Border { Width = 116, Height = 116, CornerRadius = new CornerRadius(58), Background = new SolidColorBrush(Color.FromArgb(0xB0, 0x10, 0x0C, 0x0E)),
                BorderBrush = Brushes.White, BorderThickness = new Thickness(3), Child = new TextBlock { Text = "▶", FontSize = 46, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 4) } });
            var cap = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(28, 0, 28, 22) };
            cap.Children.Add(new TextBlock { Text = t.Name, FontSize = 30, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis });
            cap.Children.Add(new TextBlock { Text = (t.FromFullGame ? "From the full game · " : "") + (playable ? "Trailer · plays here" : "Trailer · plays on Steam"), FontSize = 19, Foreground = new SolidColorBrush(Color.FromRgb(0xEA, 0xDF, 0xD9)) });
            grid.Children.Add(cap);
            var preview = new Button { Style = (Style)FindResource("TvQuietButton"), Height = double.NaN, MinHeight = 56, Tag = "hubtrailer", Content = grid, Padding = new Thickness(6), HorizontalAlignment = HorizontalAlignment.Center };
            AutomationProperties.SetName(preview, $"Play trailer: {t.Name}");
            preview.Click += (_, _) => PlayFromHub(subj, t, "hubtrailer", fullscreen: false);
            col.Children.Add(preview);
            _hubRows.Add([preview]);
            var acts = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 16, 0, 8) };
            var play = MediaButton("▶  Play", "hubplay", () => PlayFromHub(subj, t, "hubplay", fullscreen: false), accent: true);
            var full = MediaButton("⛶  Play fullscreen", "hubfull", () => PlayFromHub(subj, t, "hubfull", fullscreen: true));
            var watch = MediaButton("Watch on Steam ↗", "hubwatch", () => OpenSteamUrl(t.StoreUrl, "trailer on the store page"));
            AutomationProperties.SetName(play, "Play trailer"); AutomationProperties.SetName(full, "Play fullscreen"); AutomationProperties.SetName(watch, "Watch on Steam");
            AutomationProperties.SetHelpText(watch, t.FromFullGame ? "The full game's store page (the trailer's source)" : "This edition's store page");
            play.IsEnabled = full.IsEnabled = playable;
            acts.Children.Add(play); acts.Children.Add(full); acts.Children.Add(watch);
            col.Children.Add(acts);
            _hubRows.Add(new List<Button> { play, full, watch }.Where(x => x.IsEnabled).ToList());
            focus = focusKey is null or "trailer" ? (playable ? play : watch) : null;
        }
        if (s is { News.Count: > 0 })
        {
            var newsHead = new TextBlock { Text = s.NewsFromBase ? "NEWS  ·  FROM THE FULL GAME" : "NEWS", FontSize = 19, FontWeight = FontWeights.SemiBold, Margin = new Thickness(8, 22, 0, 8) };
            newsHead.SetResourceReference(TextBlock.ForegroundProperty, "T_FFC8B9B2");
            col.Children.Add(newsHead);
            int i = 0;
            int newsApp = s.NewsAppId ?? subj.AppId;
            foreach (var n in s.News.Take(8))
            {
                var item = n; int k = i++;
                var row = new Grid { Width = 1440 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var text = new StackPanel { Margin = new Thickness(0, 0, 24, 0) };
                // long titles get two full lines (no early "…")
                var head = new TextBlock { Text = item.Title, FontSize = 25, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, MaxHeight = 25 * 1.3 * 2 + 2, LineHeight = 25 * 1.3, TextTrimming = TextTrimming.WordEllipsis };
                head.SetResourceReference(TextBlock.ForegroundProperty, "T_FFF8F1EC");
                text.Children.Add(head);
                // v1.63 the publication date first, readable from the sofa (shared theme colour; was a fixed dim grey at 18)
                var meta = new TextBlock { Text = NewsListLine(item), FontSize = 20, Margin = new Thickness(0, 6, 0, 0) };
                meta.SetResourceReference(TextBlock.ForegroundProperty, "T_FFE2D6D0");
                AutomationProperties.SetName(meta, "News date");
                text.Children.Add(meta);
                row.Children.Add(text);
                var mark = new TextBlock { Text = item.External && item.Contents is null ? "↗" : "Read  ›", FontSize = 21, VerticalAlignment = VerticalAlignment.Center };
                mark.SetResourceReference(TextBlock.ForegroundProperty, "T_FFEADFD9");
                Grid.SetColumn(mark, 1); row.Children.Add(mark);
                var nb = new Button { Style = (Style)FindResource("TvQuietButton"), Height = double.NaN, MinHeight = 56, Tag = $"hubnews{k}", Content = row, Padding = new Thickness(22, 14, 22, 14), Margin = new Thickness(0, 0, 0, 6), HorizontalContentAlignment = HorizontalAlignment.Left };
                AutomationProperties.SetName(nb, $"News: {item.Title}, {NewsDate(item.DateUtc)}");
                nb.Click += (_, _) => OpenNewsReader(subj, item, k, newsApp);
                col.Children.Add(nb);
                _hubRows.Add([nb]);
                if (focusKey == $"news{k}" || focusKey == $"hubnews{k}") focus = nb;
            }
        }
        else if (s is { NewsFailed: false, Trailer: null })
            col.Children.Add(Note("Steam has no trailer or news for this edition.", 40));
        else if (s is { NewsFailed: true })
        {
            col.Children.Add(Note("Steam's news couldn't be loaded just now."));
            var r = Retry(); col.Children.Add(r); _hubRows.Add([r]);
        }
        var bar = _mBar!.Children.OfType<Button>().Where(x => x.IsVisible).ToList();
        _hubRows.Add(bar);
        var scroll = new ScrollViewer { Content = new Border { Child = col, LayoutTransform = TvScale }, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, PanningMode = PanningMode.VerticalOnly };
        _mContent!.Child = scroll;
        focus ??= _hubRows.Count > 1 ? _hubRows[0][0] : _mSteam;
        _media!.UpdateLayout(); // the page is in the tree and measured before it takes focus (same pass: no extra frame)
        PadNavigator.SetFocus(focus);
        Dispatcher.BeginInvoke(() => { if (MediaOpen && _mediaKind == "hub" && focus is { IsVisible: true }) focus.BringIntoView(); }, DispatcherPriority.Loaded);
        Log.Info($"Steam store: Trailer & news page for '{subj.Title}' (AppID {subj.AppId}, {subj.Where}; {(s is null ? (failed ? "store unreachable" : "not asked yet") : $"trailer {(s.Trailer is null ? "none" : (s.Trailer.FromFullGame ? "from the full game, " : "") + (SteamStoreTrailer.PlayableUrl(s.Trailer.Hls) ? "playable" : "Steam only"))}, {s.News.Count} news{(s.NewsFromBase ? $" from the full game {s.NewsAppId}" : "")}{(s.NewsFailed ? ", news request failed" : "")}")}){(focusKey is null ? "" : $", focus {focusKey}")}");
    }

    /// <summary>v1.62 the page goes behind the trailer or an article whole (nothing rebuilt on the way back).</summary>
    private void StashHub(string opener)
    {
        if (_mediaKind != "hub" || _mContent?.Child is not ScrollViewer sc) { _hubStash = null; return; }
        _hubStash = new HubStash(sc, _hubRows.Select(r => r.ToList()).ToList(), _mTitle!.Text, _mSub!.Text, opener);
        _mContent.Child = null;
    }

    /// <summary>v1.62 B from the trailer / article: the same page, its scroll position and the control that opened the child, in one pass.</summary>
    private void RestoreHub(HubStash hs, (SteamMediaSubject Subj, FrameworkElement Anchor) hf, string how, string what)
    {
        _hubStash = null;
        ShowMedia("hub");
        _mContent!.Background = Brushes.Transparent;
        _mContent.Child = hs.Scroll;
        _mTitle!.Text = hs.Title; _mSub!.Text = hs.Sub;
        _mSteam!.Content = "Open in Steam ↗"; AutomationProperties.SetName(_mSteam, "Open in Steam");
        _mSteam.Style = (Style)FindResource("TvButton");
        _hubRows.Clear(); _hubRows.AddRange(hs.Rows);
        _hubRows[^1] = _mBar!.Children.OfType<Button>().Where(x => x.IsVisible).ToList();
        var target = _hubRows.SelectMany(r => r).FirstOrDefault(b => b.Tag as string == hs.Opener && b.IsEnabled)
            ?? (hs.Opener == "hubfull" ? _hubRows.SelectMany(r => r).FirstOrDefault(b => b.Tag is "hubplay" && b.IsEnabled) : null)
            ?? _hubRows.FirstOrDefault()?.FirstOrDefault() ?? _mSteam;
        _media!.UpdateLayout();
        PadNavigator.SetFocus(target);
        Log.Info($"Trailer & news: {what} ({how}); back on Trailer & news, focus {hs.Opener}, scroll {hs.Scroll.VerticalOffset:0}");
        QueueTvHints();
    }

    /// <summary>The app the trailer came from (the full game for a demo's borrowed trailer).</summary>
    private static int TrailerApp(SteamStoreTrailer t, SteamMediaSubject subj) =>
        System.Text.RegularExpressions.Regex.Match(t.StoreUrl, @"/app/(\d+)") is { Success: true } m && int.TryParse(m.Groups[1].Value, out int a) ? a : subj.AppId;

    private async Task DebugMediaAudio(Microsoft.Web.WebView2.Core.CoreWebView2 core)
    {
        try { Log.Info($"Debug mediaaudio: {await core.ExecuteScriptAsync("JSON.stringify(Object.assign(vnl.audio(), {idle: vnl.idle()}))")} (settings volume {S.Settings.TrailerVolume:0.00}, muted {S.Settings.TrailerMuted}; launcher pointer hidden {_mPointerHidden})"); }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException) { Log.Warn($"Debug mediaaudio failed: {ex.Message}"); }
    }

    private void PlayFromHub(SteamMediaSubject subj, SteamStoreTrailer t, string opener, bool fullscreen)
    {
        OpenTrailer(subj, t, opener);
        if (fullscreen && !_mFailed) { SetMediaFullscreen(true, "Play fullscreen"); _mFullFromHub = true; }
    }

    /// <summary>Controller on the page: Up / Down between the preview, its actions, each news row and the bottom bar; Left / Right in a row.</summary>
    private bool HandleHubPad(NavCommand cmd)
    {
        var f = PadNavigator.FocusOf(this) as Button;
        int r = _hubRows.FindIndex(x => f is not null && x.Contains(f));
        if (r < 0) { if (_hubRows.Count > 0 && _hubRows[0].Count > 0) PadNavigator.SetFocus(_hubRows[0][0]); return true; }
        int c = _hubRows[r].IndexOf(f!);
        Button? next = null;
        switch (cmd)
        {
            case NavCommand.Up when r > 0: var up = _hubRows[r - 1]; next = up[Math.Min(c, up.Count - 1)]; break;
            case NavCommand.Down when r < _hubRows.Count - 1: var dn = _hubRows[r + 1]; next = dn[Math.Min(c, dn.Count - 1)]; break;
            case NavCommand.Left when c > 0: next = _hubRows[r][c - 1]; break;
            case NavCommand.Right when c < _hubRows[r].Count - 1: next = _hubRows[r][c + 1]; break;
        }
        if (next is not null) { PadNavigator.SetFocus(next); next.BringIntoView(); }
        return true;
    }

    // ---------- the reader: Steam store links as title cards ----------

    /// <summary>A link to a Steam store page as a compact card (banner when available, else the title) that opens it; null for other links.</summary>
    private Button? SteamLinkCard(string text, string url)
    {
        var m = SteamAppUrl.Match(url.Trim());
        if (!m.Success || !int.TryParse(m.Groups[1].Value, out int app)) return null;
        bool textIsUrl = string.IsNullOrWhiteSpace(text) || text.StartsWith("http", StringComparison.OrdinalIgnoreCase) || text.Contains("steampowered.com", StringComparison.OrdinalIgnoreCase)
            || text.Contains("steamcommunity.com", StringComparison.OrdinalIgnoreCase); // a bare address (SteamNewsText shortens it): the store's name instead
        var target = NewsLinkFor(app); // v1.63 an entry of the active library by its exact AppID: its Details open inside VN Library
        var title = new TextBlock { Text = textIsUrl ? (target.Title ?? $"Steam app {app}") : text, FontSize = 23, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, MaxHeight = 64, TextTrimming = TextTrimming.WordEllipsis, VerticalAlignment = VerticalAlignment.Center };
        title.SetResourceReference(TextBlock.ForegroundProperty, "T_FFF8F1EC");
        var banner = new Image { Width = 230, Height = 107.5, Stretch = Stretch.UniformToFill, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 20, 0) };
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(banner);
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(title);
        // v1.63 what it does, in words: View Details (accent) inside the launcher, or Opens in Steam with the ↗ mark
        var what = new TextBlock { Text = NewsCardLabel(target), FontSize = 19, FontWeight = target.Internal ? FontWeights.SemiBold : FontWeights.Normal, Margin = new Thickness(0, 4, 0, 0) };
        what.SetResourceReference(TextBlock.ForegroundProperty, target.Internal ? "AccentBrush" : "T_FFC8B9B2");
        words.Children.Add(what);
        Grid.SetColumn(words, 1); g.Children.Add(words);
        var ext = new TextBlock { Text = target.Internal ? "›" : "↗", FontSize = target.Internal ? 34 : 26, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 4, target.Internal ? 4 : 0) };
        ext.SetResourceReference(TextBlock.ForegroundProperty, "T_FFF8F1EC");
        Grid.SetColumn(ext, 2); g.Children.Add(ext);
        var b = new Button { Style = (Style)FindResource("TvQuietButton"), Height = double.NaN, MinHeight = 56, Tag = $"newsapp{app}", Content = g, Padding = new Thickness(14, 10, 18, 10), Margin = new Thickness(0, 4, 0, 14), HorizontalContentAlignment = HorizontalAlignment.Stretch, MaxWidth = 820, HorizontalAlignment = HorizontalAlignment.Left };
        b.SetResourceReference(Control.BackgroundProperty, "T_99221A1D"); // v1.63 the shared card surface (focus: the quiet button's own ring and fill)
        string Spoken() => target.Kind == NewsLinkKind.Preview ? $"View Details in VN Library: {title.Text} (not saved yet, AppID {app})"
            : target.Internal ? $"View Details: {title.Text} ({target.Kind switch { NewsLinkKind.WantToRead => "Want to read", NewsLinkKind.WantToPlay => "Want to play", _ => (GamesActive ^ target.OtherShelf) ? "Game Shelf" : "VN Library" }}{(target.OtherShelf ? ", other shelf" : "")}, AppID {app})"
            : $"Steam page: {title.Text} (opens outside VN Library, AppID {app})";
        AutomationProperties.SetName(b, Spoken());
        b.ToolTip = target.Internal ? $"{NewsCardLabel(target)} (inside VN Library)" : url;
        b.Click += (_, _) =>
        {
            if (target.Internal) OpenNewsLinkDetails(target, b);
            else OpenSteamUrl($"https://store.steampowered.com/app/{app}/", "linked game in a news post");
        };
        _ = FillSteamCard(app, banner, title, textIsUrl, () => // v1.63 the store's name, once known, is also the card's spoken name
            AutomationProperties.SetName(b, Spoken()));
        return b;
    }

    private async Task FillSteamCard(int app, Image banner, TextBlock title, bool needName, Action? named = null)
    {
        var url = $"https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/{app}/header.jpg";
        try
        {
            if (needName)
            {
                var info = await Task.Run(() => S.SteamStore.Cached(app));
                if (info is null) { using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8)); try { info = await S.SteamStore.GetAsync(app, null, ct: cts.Token); } catch (Exception ex) when (ex is OperationCanceledException or HttpRequestException) { info = null; } }
                if (info?.Name is { Length: > 0 } name && MediaOpen) { title.Text = name; named?.Invoke(); }
            }
            var path = await S.Screenshots.GetAsync(url);
            if (path is null || !MediaOpen) return; // no banner: the title alone
            var bmp = await Task.Run(() => { var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.UriSource = new Uri(path); b.DecodePixelWidth = 460; b.EndInit(); b.Freeze(); return b; });
            banner.Source = bmp; banner.Visibility = Visibility.Visible;
        }
        catch (Exception ex) when (ex is System.IO.IOException or NotSupportedException or InvalidOperationException or UriFormatException) { Log.Info($"News: Steam card {app} without a banner ({ex.GetType().Name})"); }
    }
}
