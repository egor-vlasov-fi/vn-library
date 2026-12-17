using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Vndb;
using VNLibrary.Services;
using VNLibrary.ViewModels;

namespace VNLibrary;

/// <summary>
/// v1.43 Discover › Refine › Like a game in my library › "Which game should they be like?": the empty space right of the list shows
/// the focused title (poster, title, a short synopsis, up to two screenshots). Everything already in memory — the library's own
/// poster, the cached VNDB synopsis — is shown at once on every move; screenshots wait until focus rests (~220 ms) and are decoded
/// off the UI thread through the app's image cache (<see cref="RemoteImages"/>, already-loaded ones at once). Every result is
/// tagged with the move it was for, so a late picture never lands on another title. Hidden NSFW screenshots follow the content filter.
/// </summary>
public partial class MainWindow
{
    private Border? _rpRoot;
    private Image? _rpPoster;
    private Border? _rpPosterBox, _rpPosterBlank;
    private TextBlock? _rpPosterBlankText, _rpTitle, _rpMeta, _rpSynopsis, _rpShotsNote;
    private Grid? _rpShots;
    private readonly Image[] _rpShotImg = new Image[2];
    private readonly Border[] _rpShotBox = new Border[2];
    private int _rpVer, _rpIndex = -1;
    private DispatcherTimer? _rpSettle;
    private const double RefRowsWide = 1240;

    private void EnsureRefPreview()
    {
        if (_rpRoot is not null) return;
        var host = (Grid)TvRefRowsScroll.Parent;
        Brush Res(string k) => (Brush)FindResource(k);
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        // poster and title side by side
        var top = new Grid();
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _rpPoster = new Image { Stretch = Stretch.UniformToFill };
        RenderOptions.SetBitmapScalingMode(_rpPoster, BitmapScalingMode.HighQuality);
        _rpPosterBlankText = new TextBlock { TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, FontSize = 20, Margin = new Thickness(12), VerticalAlignment = VerticalAlignment.Center };
        _rpPosterBlankText.SetResourceReference(TextBlock.ForegroundProperty, "T_FFEADFD9");
        _rpPosterBlank = new Border { Background = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)), Child = _rpPosterBlankText, Visibility = Visibility.Collapsed };
        var posterGrid = new Grid();
        posterGrid.Children.Add(_rpPosterBlank); posterGrid.Children.Add(_rpPoster);
        _rpPosterBox = new Border { CornerRadius = new CornerRadius(12), ClipToBounds = true, Child = posterGrid, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 22, 0) };
        _rpPosterBox.Clip = null;
        top.Children.Add(_rpPosterBox);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
        _rpTitle = new TextBlock { FontFamily = (FontFamily)FindResource("DisplayFont"), FontSize = 34, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis };
        _rpTitle.SetResourceReference(TextBlock.ForegroundProperty, "T_FFF8F1EC");
        _rpMeta = new TextBlock { FontSize = 19, Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap };
        _rpMeta.SetResourceReference(TextBlock.ForegroundProperty, "AccentHoverBrush");
        text.Children.Add(_rpTitle); text.Children.Add(_rpMeta);
        Grid.SetColumn(text, 1); top.Children.Add(text);
        grid.Children.Add(top);
        _rpSynopsis = new TextBlock { FontSize = 20, LineHeight = 29, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.WordEllipsis, Margin = new Thickness(0, 20, 0, 0) };
        _rpSynopsis.SetResourceReference(TextBlock.ForegroundProperty, "T_FFF8F1EC");
        Grid.SetRow(_rpSynopsis, 1); grid.Children.Add(_rpSynopsis);
        var shotsArea = new StackPanel { Margin = new Thickness(0, 20, 0, 0) };
        _rpShots = new Grid();
        _rpShots.ColumnDefinitions.Add(new ColumnDefinition());
        _rpShots.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
        _rpShots.ColumnDefinitions.Add(new ColumnDefinition());
        for (int i = 0; i < 2; i++)
        {
            _rpShotImg[i] = new Image { Stretch = Stretch.UniformToFill };
            RenderOptions.SetBitmapScalingMode(_rpShotImg[i], BitmapScalingMode.HighQuality);
            _rpShotBox[i] = new Border { CornerRadius = new CornerRadius(10), Background = new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF)), Child = _rpShotImg[i] };
            Grid.SetColumn(_rpShotBox[i], i * 2);
            _rpShots.Children.Add(_rpShotBox[i]);
        }
        _rpShotsNote = new TextBlock { FontSize = 18, Margin = new Thickness(0, 10, 0, 0), Visibility = Visibility.Collapsed };
        _rpShotsNote.SetResourceReference(TextBlock.ForegroundProperty, "T_FFEADFD9");
        shotsArea.Children.Add(_rpShots); shotsArea.Children.Add(_rpShotsNote);
        Grid.SetRow(shotsArea, 2); grid.Children.Add(shotsArea);
        _rpRoot = new Border
        {
            Child = grid, Padding = new Thickness(28, 26, 28, 26), CornerRadius = new CornerRadius(18), BorderThickness = new Thickness(1.5),
            Background = new SolidColorBrush(Color.FromArgb(0xB3, 0x15, 0x0F, 0x11)), BorderBrush = Res("T_40F4ECE7"),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 6, 0, 0),
            Visibility = Visibility.Collapsed, IsHitTestVisible = false, Focusable = false,
        };
        AutomationProperties.SetName(_rpRoot, "Game preview");
        host.Children.Add(_rpRoot);
        host.SizeChanged += (_, _) => { if (_rpRoot.Visibility == Visibility.Visible) LayoutRefPreview(); };
    }

    /// <summary>The list and the preview share the width: the list keeps its usual width when there is room, the preview gets the rest.</summary>
    private void LayoutRefPreview()
    {
        if (_rpRoot is null) return;
        double avail = ((FrameworkElement)TvRefRowsScroll.Parent).ActualWidth;
        if (avail <= 0) return;
        double preview = Math.Clamp(avail * 0.38, 380, 640);
        double rows = Math.Min(RefRowsWide, avail - preview - 48);
        if (rows < 520) { rows = Math.Max(420, avail * 0.52); preview = avail - rows - 40; }
        TvRefRows.Width = rows;
        TvRefRowsScroll.MaxWidth = rows + 40;
        _rpRoot.Width = preview;
        double inner = preview - 56;
        double avH = ((FrameworkElement)TvRefRowsScroll.Parent).ActualHeight;
        double shotH = Math.Round((inner - 14) / 2 * 9 / 16);
        foreach (var b in _rpShotBox) b.Height = shotH;
        // the panel never runs under the footer: padding, border and gaps are fixed, the screenshots keep 16:9, the poster gives way
        // first (down to a small one), and the synopsis takes whole lines of what is left
        const double fixedH = 26 + 26 + 3 + 6 + 20 + 20, line = 29;
        double posterW = Math.Round(inner * 0.38);
        double posterH = Math.Min(posterW * 1.5, avH - fixedH - shotH - line * 2);
        posterW = Math.Max(90, Math.Round(posterH / 1.5));
        _rpPosterBox!.Width = posterW;
        _rpPosterBox.Height = Math.Round(posterW * 1.5);
        double left = avH - fixedH - _rpPosterBox.Height - shotH;
        _rpSynopsis!.MaxHeight = Math.Max(0, Math.Floor(left / line) * line);
        _rpSynopsis.Visibility = _rpSynopsis.MaxHeight >= line ? Visibility.Visible : Visibility.Collapsed;
        _rpTitle!.MaxHeight = 41 * 3;
    }

    private void OpenRefPreview(List<Button> items)
    {
        if (_discover is not { } d) return;
        EnsureRefPreview();
        _rpRoot!.Visibility = Visibility.Visible;
        _rpIndex = -1;
        for (int i = 0; i < items.Count; i++)
        {
            int idx = i;
            items[i].GotFocus += (_, _) => ShowRefPreview(idx, "focus"); // logical focus (the D-pad moves it even while the window is inactive)
            items[i].MouseEnter += (_, _) => ShowRefPreview(idx, "pointer");
        }
        Dispatcher.BeginInvoke(LayoutRefPreview, DispatcherPriority.Loaded);
        ShowRefPreview(Math.Max(0, d.GameIndex), "opened");
    }

    private void HideRefPreview()
    {
        if (_rpRoot is null || _rpRoot.Visibility != Visibility.Visible) return;
        _rpVer++;
        _rpSettle?.Stop();
        _rpRoot.Visibility = Visibility.Collapsed;
        _rpPoster!.Source = null; foreach (var im in _rpShotImg) im.Source = null;
        TvRefRows.Width = RefRowsWide;
        TvRefRowsScroll.MaxWidth = 1280;
    }

    /// <summary>The editions of a starting game in the library (the first full edition first).</summary>
    private List<EntryViewModel> RefEditions(string vnId) =>
        LibraryEditionsOf(vnId).OrderBy(e => e.Model.IsDemo).ThenByDescending(e => e.Model.LastPlayedUtc ?? DateTime.MinValue).ToList();

    private void ShowRefPreview(int index, string how)
    {
        if (_discover is not { } d || _rpRoot is null || index < 0 || index >= d.Games.Count) return;
        if (index == _rpIndex && how != "opened") return;
        _rpIndex = index;
        int v = ++_rpVer;
        var g = d.Games[index];
        var eds = RefEditions(g.VnId);
        var main = eds.FirstOrDefault();
        // at once: what is already in memory
        _rpTitle!.Text = g.Title;
        var cover = eds.Select(e => e.Cover).FirstOrDefault(c => c is not null);
        bool placeholder = cover is null || (main?.CoverIsPlaceholder ?? false);
        _rpPoster!.Source = placeholder ? null : cover;
        _rpPosterBlank!.Visibility = placeholder ? Visibility.Visible : Visibility.Collapsed;
        _rpPosterBlankText!.Text = placeholder ? "No poster" : "";
        TintRefPreview(placeholder ? null : cover, g.Title); // v1.61.2 the card in the title's own colour
        var vndb = eds.Select(e => e.Model.Vndb).FirstOrDefault(x => x is not null);
        string year = (vndb?.Released ?? "") is { Length: >= 4 } r && char.IsDigit(r[0]) ? r[..4] : "";
        int full = eds.Count(e => !e.Model.IsDemo), demos = eds.Count - full;
        var meta = new List<string>();
        if (year.Length > 0) meta.Add(year);
        meta.Add(full == 0 ? (demos == 1 ? "Demo in your library" : $"{demos} demos in your library") : full == 1 ? "In your library" : $"In your library · {full} editions");
        if (main?.HasStatus == true) meta.Add(main.StatusText);
        _rpMeta!.Text = string.Join("  ·  ", meta);
        string syn = main is { Model.Description: { Length: > 0 } own } ? own : Core.Vndb.VndbText.Clean(vndb?.Description);
        _rpSynopsis!.Text = syn.Length > 0 ? Shorten(syn, 520) : "No synopsis saved for this title. Update it from VNDB in its Details.";
        _rpSynopsis.FontStyle = syn.Length > 0 ? FontStyles.Normal : FontStyles.Italic;
        // screenshots: the ones already decoded at once, the rest once focus rests
        var shots = eds.SelectMany(e => e.Model.Vndb?.Screenshots ?? []).Where(s => !s.IsHidden).DistinctBy(s => s.Url).Take(2).ToList();
        int hidden = eds.SelectMany(e => e.Model.Vndb?.Screenshots ?? []).Count(s => s.IsHidden);
        for (int i = 0; i < 2; i++)
        {
            var s = shots.ElementAtOrDefault(i);
            _rpShotBox[i].Visibility = s is null && shots.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            _rpShotImg[i].Source = s is not null && RemoteImages.LoadAsync(s.Url, RefShotDecode) is { IsCompletedSuccessfully: true } t ? t.Result : null;
        }
        _rpShotsNote!.Visibility = shots.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _rpShotsNote.Text = shots.Count > 0 ? "" : hidden > 0 ? "Screenshots hidden (Hide NSFW artwork is on)." : "No screenshots saved for this title.";
        AutomationProperties.SetHelpText(_rpRoot, $"{g.Title}. {_rpMeta.Text}");
        if (shots.Any(s => _rpShotImg[shots.IndexOf(s)].Source is null))
        {
            _rpSettle ??= new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(220) };
            _rpSettle.Stop();
            _rpSettle.Tag = (v, shots);
            _rpSettle.Tick -= RefPreviewSettled;
            _rpSettle.Tick += RefPreviewSettled;
            _rpSettle.Start();
        }
        else _rpSettle?.Stop();
    }

    private const int RefShotDecode = 640;

    private void RefPreviewSettled(object? sender, EventArgs e)
    {
        _rpSettle!.Stop();
        if (_rpSettle.Tag is not (int v, List<VndbImage> shots) || v != _rpVer) return;
        string title = _rpTitle?.Text ?? "";
        for (int i = 0; i < shots.Count; i++)
        {
            int slot = i;
            if (_rpShotImg[slot].Source is not null) continue;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            _ = RemoteImages.LoadAsync(shots[slot].Url, RefShotDecode).ContinueWith(t =>
            {
                if (v != _rpVer) { Log.Info($"TV Refine preview: screenshot {slot + 1} of '{title}' arrived after focus moved on ({sw.ElapsedMilliseconds} ms); dropped"); return; }
                if (t.IsCompletedSuccessfully && t.Result is { } img) _rpShotImg[slot].Source = img;
                else Log.Info($"TV Refine preview: screenshot {slot + 1} of '{title}' not available");
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }
    }

    private static string Shorten(string s, int max)
    {
        s = s.Replace("\r", "").Trim();
        int para = s.IndexOf("\n\n", StringComparison.Ordinal);
        if (para > 160) s = s[..para];
        if (s.Length <= max) return s;
        int cut = s.LastIndexOf(' ', max);
        return s[..(cut > max / 2 ? cut : max)].TrimEnd(',', ';', ' ') + "…";
    }
}
