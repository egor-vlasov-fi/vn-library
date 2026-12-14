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
    private (EntryViewModel Vm, FrameworkElement Anchor)? _hubFrom;
    private readonly List<List<Button>> _hubRows = new();
    private static readonly Regex SteamAppUrl = new(@"^https?://(?:store\.steampowered\.com|steamcommunity\.com)/app/(\d{1,9})(?:[/?#]|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The page (replaces v1.59's sheet). <paramref name="focusKey"/>: the row to focus when coming back from the player or reader.</summary>
    private void OpenStoreHub(EntryViewModel vm, FrameworkElement anchor, string? focusKey)
    {
        if (vm.Store is not { } s) return;
        if (TvSheetOpen) CloseTvSheet("trailer & news", null);
        int page = s.BaseAppId ?? s.AppId;
        bool fromFull = s.BaseAppId is int b && b != s.AppId;
        _hubFrom = (vm, anchor); _mediaFrom = null; _mTrailer = null; _mNews = null; _mStorePage = page;
        ShowMedia("hub");
        _mTitle!.Text = "Trailer & news";
        _mSub!.Text = $"{vm.Title}{(fromFull ? " · from the full game" : "")} · on Steam";
        _mSteam!.Content = "Open in Steam ↗"; AutomationProperties.SetName(_mSteam, "Open in Steam");
        _mSteam.Style = (Style)FindResource("TvButton");
        _hubRows.Clear();
        var col = new StackPanel { MaxWidth = 1500, Margin = new Thickness(48, 4, 48, 30), HorizontalAlignment = HorizontalAlignment.Center };
        Button? focus = null;
        if (s.Trailer is { } t)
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
            preview.Click += (_, _) => PlayFromHub(vm, t, anchor, page, fullscreen: false);
            col.Children.Add(preview);
            _hubRows.Add([preview]);
            var acts = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 16, 0, 8) };
            var play = MediaButton("▶  Play", "hubplay", () => PlayFromHub(vm, t, anchor, page, fullscreen: false), accent: true);
            var full = MediaButton("⛶  Play fullscreen", "hubfull", () => PlayFromHub(vm, t, anchor, page, fullscreen: true));
            var watch = MediaButton("Watch on Steam ↗", "hubwatch", () => OpenSteamUrl(t.StoreUrl, "trailer on the store page"));
            AutomationProperties.SetName(play, "Play trailer"); AutomationProperties.SetName(full, "Play fullscreen"); AutomationProperties.SetName(watch, "Watch on Steam");
            play.IsEnabled = full.IsEnabled = playable;
            acts.Children.Add(play); acts.Children.Add(full); acts.Children.Add(watch);
            col.Children.Add(acts);
            _hubRows.Add(new List<Button> { play, full, watch }.Where(x => x.IsEnabled).ToList());
            focus = focusKey is null or "trailer" ? (playable ? play : watch) : null;
        }
        if (s.News.Count > 0)
        {
            col.Children.Add(new TextBlock { Text = "NEWS", FontSize = 19, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(Color.FromRgb(0xB0, 0xA8, 0xAC)), Margin = new Thickness(8, 22, 0, 8) });
            int i = 0;
            foreach (var n in s.News.Take(8))
            {
                var item = n; int k = i++;
                var row = new Grid { Width = 1440 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var text = new StackPanel { Margin = new Thickness(0, 0, 24, 0) };
                // long titles get two full lines (no early "…")
                text.Children.Add(new TextBlock { Text = item.Title, FontSize = 25, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, MaxHeight = 25 * 1.3 * 2 + 2, LineHeight = 25 * 1.3, TextTrimming = TextTrimming.WordEllipsis });
                text.Children.Add(new TextBlock { Text = item.DateUtc.ToLocalTime().ToString("d MMM yyyy", System.Globalization.CultureInfo.GetCultureInfo("en-GB")) + (item.Feed is { Length: > 0 } f ? $" · {f}" : ""), FontSize = 18, Margin = new Thickness(0, 4, 0, 0), Foreground = new SolidColorBrush(Color.FromRgb(0xB0, 0xA8, 0xAC)) });
                row.Children.Add(text);
                var mark = new TextBlock { Text = item.External && item.Contents is null ? "↗" : "Read  ›", FontSize = 21, VerticalAlignment = VerticalAlignment.Center, Foreground = new SolidColorBrush(Color.FromRgb(0xEA, 0xDF, 0xD9)) };
                Grid.SetColumn(mark, 1); row.Children.Add(mark);
                var nb = new Button { Style = (Style)FindResource("TvQuietButton"), Height = double.NaN, MinHeight = 56, Tag = $"hubnews{k}", Content = row, Padding = new Thickness(22, 14, 22, 14), Margin = new Thickness(0, 0, 0, 6), HorizontalContentAlignment = HorizontalAlignment.Left };
                AutomationProperties.SetName(nb, $"News: {item.Title}");
                nb.Click += (_, _) => OpenNewsReader(vm, item, anchor, k, page);
                col.Children.Add(nb);
                _hubRows.Add([nb]);
                if (focusKey == $"news{k}") focus = nb;
            }
        }
        var bar = _mBar!.Children.OfType<Button>().Where(x => x.IsVisible).ToList();
        _hubRows.Add(bar);
        var scroll = new ScrollViewer { Content = new Border { Child = col, LayoutTransform = TvScale }, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, PanningMode = PanningMode.VerticalOnly };
        _mediaHost!.Child = scroll;
        _mediaHost.Background = Brushes.Transparent;
        focus ??= _hubRows.Count > 1 ? _hubRows[0][0] : _mSteam;
        Dispatcher.BeginInvoke(() => { if (MediaOpen && _mediaKind == "hub" && focus is not null) { PadNavigator.SetFocus(focus); focus.BringIntoView(); } }, DispatcherPriority.Loaded);
        Log.Info($"Steam store: Trailer & news page for '{vm.Title}' (trailer {(s.Trailer is null ? "none" : SteamStoreTrailer.PlayableUrl(s.Trailer.Hls) ? "playable" : "Steam only")}, {s.News.Count} news, page {page}){(focusKey is null ? "" : $", back on {focusKey}")}");
    }

    private async Task DebugMediaAudio(Microsoft.Web.WebView2.Core.CoreWebView2 core)
    {
        try { Log.Info($"Debug mediaaudio: {await core.ExecuteScriptAsync("JSON.stringify(Object.assign(vnl.audio(), {idle: vnl.idle()}))")} (settings volume {S.Settings.TrailerVolume:0.00}, muted {S.Settings.TrailerMuted}; launcher pointer hidden {_mPointerHidden})"); }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException) { Log.Warn($"Debug mediaaudio failed: {ex.Message}"); }
    }

    private void PlayFromHub(EntryViewModel vm, SteamStoreTrailer t, FrameworkElement anchor, int page, bool fullscreen)
    {
        OpenTrailer(vm, t, anchor, page);
        if (fullscreen && !_mFailed) SetMediaFullscreen(true, "Play fullscreen");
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
        var title = new TextBlock { Text = textIsUrl ? $"Steam app {app}" : text, FontSize = 23, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, MaxHeight = 64, TextTrimming = TextTrimming.WordEllipsis, VerticalAlignment = VerticalAlignment.Center };
        var banner = new Image { Width = 230, Height = 107.5, Stretch = Stretch.UniformToFill, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 20, 0) };
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(banner);
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(title);
        words.Children.Add(new TextBlock { Text = "On Steam", FontSize = 17, Foreground = new SolidColorBrush(Color.FromRgb(0xB0, 0xA8, 0xAC)) });
        Grid.SetColumn(words, 1); g.Children.Add(words);
        var ext = new TextBlock { Text = "↗", FontSize = 26, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 4, 0) };
        Grid.SetColumn(ext, 2); g.Children.Add(ext);
        var b = new Button { Style = (Style)FindResource("TvQuietButton"), Height = double.NaN, MinHeight = 56, Tag = $"newsapp{app}", Content = g, Padding = new Thickness(14, 10, 18, 10), Margin = new Thickness(0, 4, 0, 14), HorizontalContentAlignment = HorizontalAlignment.Stretch, MaxWidth = 820, HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(b, $"Steam page: {title.Text} (opens outside VN Library)");
        b.ToolTip = url;
        b.Click += (_, _) => OpenSteamUrl($"https://store.steampowered.com/app/{app}/", "linked game in a news post");
        _ = FillSteamCard(app, banner, title, textIsUrl);
        return b;
    }

    private async Task FillSteamCard(int app, Image banner, TextBlock title, bool needName)
    {
        var url = $"https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/{app}/header.jpg";
        try
        {
            if (needName)
            {
                var info = await Task.Run(() => S.SteamStore.Cached(app));
                if (info is null) { using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8)); try { info = await S.SteamStore.GetAsync(app, null, ct: cts.Token); } catch (Exception ex) when (ex is OperationCanceledException or HttpRequestException) { info = null; } }
                if (info?.Name is { Length: > 0 } name && MediaOpen) title.Text = name;
            }
            var path = await S.Screenshots.GetAsync(url);
            if (path is null || !MediaOpen) return; // no banner: the title alone
            var bmp = await Task.Run(() => { var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.UriSource = new Uri(path); b.DecodePixelWidth = 460; b.EndInit(); b.Freeze(); return b; });
            banner.Source = bmp; banner.Visibility = Visibility.Visible;
        }
        catch (Exception ex) when (ex is System.IO.IOException or NotSupportedException or InvalidOperationException or UriFormatException) { Log.Info($"News: Steam card {app} without a banner ({ex.GetType().Name})"); }
    }
}
