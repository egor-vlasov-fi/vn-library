using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Input;
using VNLibrary.Core.Models;
using VNLibrary.Core.Vndb;
using VNLibrary.Services;

namespace VNLibrary;

/// <summary>
/// v1.30 Discover Refine (reference: _work\v1.30\refs\refine-tags-midnight-train.jpeg): a full-screen TV screen in place of the
/// form under the posters. Source, Tags and Options are visited in any order with LB / RB; the Tags section shows large
/// illustrated cards for common VNDB tags (the verified ids of <see cref="DiscoverTagCatalog"/>) with the full catalog by name
/// below. Find suggestions is reachable from every section (Down at the end, or X). B closes a picker first, then leaves
/// Refine with the filters as they were (the search and results stay), back on the control that opened it.
/// </summary>
public partial class MainWindow
{
    private static readonly string[] RefSectionNames = ["Source", "Tags", "Options"];
    private static readonly string[] RefTitles = ["Where should suggestions start?", "What are you in the mood for?", "Anything else?"];
    private bool TvRefineOpen => TvRefinePage.Visibility == Visibility.Visible;
    private int _refSection = 1;
    private Views.DiscoverWindow.RefineState? _refSnapshot;
    private FrameworkElement? _refFrom;
    private readonly List<Button> _refCards = [];
    private int _refCard;
    private List<SetRow> _refRows = [];
    private (string Title, SetRow From, List<Button> Items)? _refPicker;
    private bool _refInit;

    private void TvDiscoverRefine_Click(object sender, RoutedEventArgs e) => OpenTvRefine(sender as FrameworkElement, "Refine button");
    private void TvDiscoverRetry_Click(object sender, RoutedEventArgs e) { Log.Info("TV Discover: Retry"); _discover?.Find(); }
    private void TvRefFind_Click(object sender, RoutedEventArgs e) => ApplyTvRefine("Find suggestions");

    private void OpenTvRefine(FrameworkElement? from, string how, int? section = null)
    {
        if (_discover is not { } d || TvRefineOpen) return;
        if (!_refInit)
        {
            _refInit = true;
            TvRefSearch.TextChanged += (_, _) => { TvRefSearchHint.Visibility = TvRefSearch.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; _discover?.SearchTagNames(TvRefSearch.Text); };
            TvRefCardsScroll.SizeChanged += (_, _) => SizeRefCards();
        }
        _refSnapshot = d.GetState();
        _refFrom = from ?? PadNavigator.FocusOf(this) as FrameworkElement;
        _refPicker = null;
        TvRefinePage.Visibility = Visibility.Visible;
        ShowRefSection(section ?? _refSection, focus: true);
        Cue(UiCue.Confirm, "Refine opened");
        if (Animate) PanelEntrance(TvRefineCard, 170, 14);
        Log.Info($"TV Discover: Refine opened ({how}); filters: {d.FilterSummary}");
    }

    /// <summary>B: the filters go back to how they were; the search and the posters are untouched.</summary>
    private void CloseTvRefine(string how)
    {
        if (!TvRefineOpen) return;
        if (_refSnapshot is { } snap) _discover?.SetState(snap);
        HideTvRefine();
        Cue(UiCue.Back, "Refine closed");
        Log.Info($"TV Discover: Refine closed ({how}); filters unchanged: {_discover?.FilterSummary}");
        UpdateTvDiscoverStatus();
        Dispatcher.BeginInvoke(() =>
        {
            if (_refFrom is { IsVisible: true } f) PadNavigator.SetFocus(f); else FocusTvDiscoverStrip();
            QueueTvHints();
        }, DispatcherPriority.Loaded);
    }

    private void ApplyTvRefine(string how)
    {
        if (_discover is not { } d || !TvRefineOpen) return;
        if (d.FindBlocker is { } why)
        {
            // Nothing to search with: say so here (Refine stays open, nothing else changes).
            TvRefSelected.Text = why; TvRefCheck.Visibility = Visibility.Collapsed;
            Cue(UiCue.Back, "Find blocked");
            Log.Info($"TV Discover: {how} from Refine not run: {why}");
            return;
        }
        HideTvRefine();
        Log.Info($"TV Discover: {how} from Refine: {d.FilterSummary}");
        Cue(UiCue.Confirm, "Find suggestions");
        PadNavigator.SetFocus(TvDiscoverRefine); // the new posters take focus when they arrive (SyncTvDiscoverStrip)
        d.Find();
        UpdateTvDiscoverStatus();
        QueueTvHints();
    }

    private void HideTvRefine()
    {
        TvRefinePage.Visibility = Visibility.Collapsed;
        _refPicker = null;
        if (OskOpen) CloseOsk(keep: true, "Refine closed");
    }

    // ---------- Sections ----------

    private void ShowRefSection(int section, bool focus)
    {
        if (_discover is not { } d) return;
        _refSection = Math.Clamp(section, 0, 2);
        _refPicker = null;
        TvRefTitle.Text = RefTitles[_refSection];
        TvRefTabRow.Children.Clear();
        for (int i = 0; i < 3; i++)
        {
            var t = new TextBlock { Text = RefSectionNames[i], FontSize = 26, Margin = new Thickness(0, 0, 0, 6), HorizontalAlignment = HorizontalAlignment.Center };
            if (i == _refSection) { t.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush"); t.FontWeight = FontWeights.SemiBold; }
            else t.Foreground = (Brush)FindResource("T_FFF8F1EC");
            var bar = new Border { Height = 3, CornerRadius = new CornerRadius(1.5), Opacity = i == _refSection ? 1 : 0 };
            bar.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
            var sp = new StackPanel { Margin = new Thickness(0, 0, 30, 0), Children = { t, bar } };
            int idx = i;
            sp.MouseLeftButtonUp += (_, _) => ShowRefSection(idx, focus: true);
            TvRefTabRow.Children.Add(sp);
        }
        bool tags = _refSection == 1;
        TvRefTagsView.Visibility = tags ? Visibility.Visible : Visibility.Collapsed;
        TvRefRowsScroll.Visibility = tags ? Visibility.Collapsed : Visibility.Visible;
        if (tags) { BuildRefCards(); BuildRefMatches(); }
        else BuildRefRows();
        UpdateRefSelected();
        if (focus)
            Dispatcher.BeginInvoke(() =>
            {
                if (tags && _refCards.Count > 0) FocusRefCard(Math.Clamp(_refCard, 0, _refCards.Count - 1));
                else if (_refRows.FirstOrDefault(r => r.Ui is { IsVisible: true, IsEnabled: true }) is { Ui: { } u }) PadNavigator.SetFocus(u);
                else PadNavigator.SetFocus(TvRefFind);
                QueueTvHints();
            }, DispatcherPriority.Loaded);
    }

    private void UpdateRefSelected()
    {
        if (_discover is not { } d) return;
        var tags = d.Tags;
        TvRefSelected.Text = _refSection == 1
            ? (tags.Count == 0 ? "No tags chosen: any mood" : $"Selected:  {string.Join(", ", tags.Select(t => t.Name))}{(d.TagsFull ? "   (5 is the most)" : "")}")
            : d.FilterSummary;
        TvRefCheck.Visibility = _refSection == 1 && tags.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    // ---------- Tags: illustrated cards ----------

    /// <summary>Real artwork from the library for the cards (banners and backdrops first), the same for a tag on every visit.</summary>
    private List<ImageSource> RefArt() =>
        _vm.Entries.Where(e => !e.CoverIsPlaceholder).Select(e => !e.BannerFromCover && e.Banner is { } b ? b : e.Cover).OfType<ImageSource>().Distinct().ToList();

    private void BuildRefCards()
    {
        if (_discover is not { } d) return;
        var keepId = _refCards.ElementAtOrDefault(_refCard)?.DataContext is DiscoverTag kt ? kt.Id : null;
        TvRefCards.Children.Clear(); _refCards.Clear();
        var tags = DiscoverTagCatalog.Suggested.Concat(d.Tags.Where(t => DiscoverTagCatalog.Suggested.All(s => s.Id != t.Id))).ToList();
        var art = RefArt();
        for (int i = 0; i < tags.Count; i++)
        {
            var tag = tags[i];
            var face = new Grid();
            if (art.Count > 0) face.Children.Add(new Image { Source = art[(i * 7 + 3) % art.Count], Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            face.Children.Add(new Border
            {
                Background = new LinearGradientBrush(new GradientStopCollection
                {
                    new GradientStop(Color.FromArgb(0x33, 0, 0, 0), 0), new GradientStop(Color.FromArgb(0x55, 0, 0, 0), 0.45), new GradientStop(Color.FromArgb(0xF0, 0x08, 0x05, 0x06), 1),
                }, 90),
            });
            var name = new TextBlock { Text = tag.Name, FontFamily = (FontFamily)FindResource("DisplayFont"), FontSize = 56, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(20, 0, 20, 34) };
            face.Children.Add(name);
            var check = new Border { Width = 54, Height = 54, CornerRadius = new CornerRadius(27), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 18, 18, 0), Child = new TextBlock { Text = "✔", FontSize = 26, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)FindResource("OnAccentBrush") } };
            check.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
            face.Children.Add(check);
            var b = new Button { Style = (Style)FindResource("TvRefCard"), Content = face, DataContext = tag };
            b.Click += (_, _) => ToggleRefTag(tag);
            b.GotFocus += (_, _) => { _refCard = _refCards.IndexOf(b); b.BringIntoView(new Rect(-40, 0, b.ActualWidth + 80, b.ActualHeight)); QueueTvHints(); };
            _refCards.Add(b);
            TvRefCards.Children.Add(b);
            UpdateRefCard(b);
        }
        if (keepId is not null) _refCard = Math.Max(0, _refCards.FindIndex(c => c.DataContext is DiscoverTag t && t.Id == keepId));
        SizeRefCards();
    }

    private void UpdateRefCard(Button b)
    {
        if (b.DataContext is not DiscoverTag t || _discover is not { } d || b.Content is not Grid g) return;
        bool on = d.Tags.Any(x => x.Id == t.Id);
        b.Tag = on ? "selected" : null;
        var name = g.Children.OfType<TextBlock>().First();
        if (on) name.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush"); else name.Foreground = (Brush)FindResource("T_FFF8F1EC");
        g.Children.OfType<Border>().Last().Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        System.Windows.Automation.AutomationProperties.SetName(b, $"Tag {t.Name}{(on ? ", selected" : "")}");
        System.Windows.Automation.AutomationProperties.SetItemStatus(b, on ? "selected" : "");
    }

    /// <summary>Cards fill the height they have (three across at Default UI; fewer at Large), never cut at the top or bottom.</summary>
    private void SizeRefCards()
    {
        double h = Math.Max(240, TvRefCardsScroll.ActualHeight - 24);
        double w = Math.Min(560, Math.Max(360, (TvRefCardsScroll.ActualWidth - 28 - 2 * 30) / 3));
        foreach (var c in _refCards) { c.Height = h; c.Width = w; }
    }

    private void FocusRefCard(int i)
    {
        if (_refCards.Count == 0) return;
        _refCard = Math.Clamp(i, 0, _refCards.Count - 1);
        PadNavigator.SetFocus(_refCards[_refCard]);
    }

    private void ToggleRefTag(DiscoverTag t)
    {
        if (_discover is not { } d) return;
        bool had = d.Tags.Any(x => x.Id == t.Id);
        if (!d.ToggleTag(t)) { _vm.SetStatus("Up to 5 tags. Remove one first."); Log.Info($"TV Refine: '{t.Name}' not added (5 tags chosen)"); return; }
        Cue(had ? UiCue.Back : UiCue.Confirm, $"tag {(had ? "removed" : "added")}");
        Log.Info($"TV Refine: tag {(had ? "removed" : "added")} '{t.Name}' → {string.Join(", ", d.Tags.Select(x => x.Name))}");
        foreach (var c in _refCards) UpdateRefCard(c);
        if (DiscoverTagCatalog.Suggested.All(s => s.Id != t.Id) && _refCards.All(c => (c.DataContext as DiscoverTag)?.Id != t.Id) != had) BuildRefCards();
        BuildRefMatches();
        UpdateRefSelected();
        QueueTvHints();
    }

    /// <summary>The full catalog: VNDB tag names matching the search box (A on the box opens the on-screen keyboard), and Clear.</summary>
    private void BuildRefMatches()
    {
        if (_discover is not { } d || !TvRefineOpen) return;
        var keep = PadNavigator.FocusOf(this) is FrameworkElement f && TvRefMatches.IsAncestorOf(f) ? TvRefMatches.Children.IndexOf(f) : -1;
        TvRefMatches.Children.Clear();
        if (d.Tags.Count > 0)
        {
            var clear = new Button { Style = (Style)FindResource("TvButton"), Tag = "refclear", Content = "Clear tags", Height = 56, FontSize = 21, Margin = new Thickness(0, 0, 14, 10) };
            System.Windows.Automation.AutomationProperties.SetName(clear, "Clear all tags");
            clear.Click += (_, _) => { d.ClearTagsQuiet(); Cue(UiCue.Back, "tags cleared"); foreach (var c in _refCards) UpdateRefCard(c); BuildRefMatches(); UpdateRefSelected(); Dispatcher.BeginInvoke(() => PadNavigator.SetFocus(TvRefSearch), DispatcherPriority.Loaded); };
            TvRefMatches.Children.Add(clear);
        }
        if (TvRefSearch.Text.Trim().Length >= 2)
        {
            foreach (var t in d.TagMatchesFound)
            {
                bool on = d.Tags.Any(x => x.Id == t.Id);
                var b = new Button { Style = (Style)FindResource("TvButton"), Tag = "refmatch", Content = (on ? "✔  " : "+  ") + t.Name, Height = 56, FontSize = 21, Margin = new Thickness(0, 0, 14, 10), DataContext = t };
                System.Windows.Automation.AutomationProperties.SetName(b, $"{(on ? "Remove" : "Add")} tag {t.Name}");
                b.Click += (_, _) => ToggleRefTag(t);
                TvRefMatches.Children.Add(b);
            }
            if (d.TagMatchesFound.Count == 0 && d.TagSearchNote is { } note)
                TvRefMatches.Children.Add(new TextBlock { Text = note, FontSize = 20, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 10), Foreground = (Brush)FindResource("T_FFEADFD9") });
        }
        if (keep >= 0) Dispatcher.BeginInvoke(() =>
        {
            var bs = TvRefMatches.Children.OfType<Button>().ToList();
            if (bs.Count > 0) PadNavigator.SetFocus(bs[Math.Min(keep, bs.Count - 1)]); else PadNavigator.SetFocus(TvRefSearch);
        }, DispatcherPriority.Loaded);
    }

    // ---------- Source and Options: rows ----------

    private void BuildRefRows()
    {
        if (_discover is not { } d) return;
        _refRows = _refSection == 0
            ?
            [
                new SetRow { Key = "mode", Label = "Start from", Kind = SetKind.Choice, Options = () => d.ModeNames, Index = () => d.Mode,
                    Choose = i => d.SetMode(i), Help = () => "" },
                new SetRow { Key = "game", Label = "Starting game", Kind = SetKind.Action, Verb = "Choose game", Visible = () => d.Mode == 0 && d.Games.Count > 0,
                    Value = () => d.GameIndex >= 0 ? d.Games[d.GameIndex].Title : "Choose…", Run = OpenRefGamePicker },
                new SetRow { Key = "favnote", Label = "Favorites", Kind = SetKind.Note, Visible = () => d.Mode == 1,
                    Value = () => d.FavoriteCount == 0 ? "none yet (game menu › Favorite)" : $"{d.FavoriteCount} game{(d.FavoriteCount == 1 ? "" : "s")}" },
            ]
            :
            [
                new SetRow { Key = "lang", Label = "Language", Kind = SetKind.Choice, Options = () => d.LanguageNames, Index = () => d.LanguageIndex, Choose = i => d.LanguageIndex = i },
                new SetRow { Key = "length", Label = "Length", Kind = SetKind.Choice, Options = () => d.LengthNames, Index = () => d.LengthIndex, Choose = i => d.LengthIndex = i },
                new SetRow { Key = "owned", Label = "Include games I own", Kind = SetKind.Toggle, Get = () => d.IncludeOwned, Set = v => d.IncludeOwned = v },
            ];
        TvRefRows.Children.Clear();
        foreach (var r in _refRows) { r.Ui = null; if (r.Visible()) TvRefRows.Children.Add(BuildSetRow(r, onFocus: _ => QueueTvHints())); }
    }

    private void AdjustRefRow(SetRow r, int dir)
    {
        if (_discover is not { } d) return;
        switch (r.Kind)
        {
            case SetKind.Choice:
                int n = r.Options!().Count, i = r.Index!(), to = i;
                do to += dir; while (r.Key == "mode" && to >= 0 && to < n && !d.ModeAvailable(to));
                if (to < 0 || to >= n || to == i) return;
                r.Choose!(to);
                break;
            case SetKind.Toggle: r.Set!(!r.Get!()); break;
            default: return;
        }
        Cue(UiCue.Navigate, $"Refine: {r.Label}");
        Log.Info($"TV Refine: {r.Label} → {(r.Kind == SetKind.Toggle ? (r.Get!() ? "on" : "off") : r.Options!()[r.Index!()])}");
        var key = r.Key;
        BuildRefRows(); // Starting game appears or goes with the mode
        UpdateRefSelected();
        Dispatcher.BeginInvoke(() => { if (_refRows.FirstOrDefault(x => x.Key == key)?.Ui is { } u) PadNavigator.SetFocus(u); QueueTvHints(); }, DispatcherPriority.Loaded);
    }

    private void OpenRefGamePicker()
    {
        if (_discover is not { } d) return;
        var from = _refRows.First(r => r.Key == "game");
        TvRefRows.Children.Clear();
        var items = new List<Button>();
        for (int i = 0; i < d.Games.Count; i++)
        {
            int idx = i;
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.Children.Add(new TextBlock { Text = d.Games[i].Title, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
            if (i == d.GameIndex)
            {
                var mark = new TextBlock { Text = "✓  Current", FontSize = 22, VerticalAlignment = VerticalAlignment.Center };
                mark.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
                Grid.SetColumn(mark, 1); g.Children.Add(mark);
            }
            var b = new Button { Style = (Style)FindResource("TvSetRow"), Content = g, Tag = "setpick" };
            System.Windows.Automation.AutomationProperties.SetName(b, $"Starting game: {d.Games[i].Title}");
            b.Click += (_, _) => { d.GameIndex = idx; Log.Info($"TV Refine: starting game → {d.Games[idx].Title}"); CloseRefPicker("chosen"); };
            items.Add(b);
            TvRefRows.Children.Add(b);
        }
        _refPicker = ("Starting game", from, items);
        TvRefTitle.Text = "Which game should they be like?";
        Cue(UiCue.Confirm, "Refine game picker");
        Dispatcher.BeginInvoke(() =>
        {
            var cur = items.ElementAtOrDefault(Math.Max(0, d.GameIndex)) ?? items.FirstOrDefault();
            if (cur is not null) { PadNavigator.SetFocus(cur); cur.BringIntoView(); }
            QueueTvHints();
        }, DispatcherPriority.Loaded);
    }

    private void CloseRefPicker(string why)
    {
        if (_refPicker is not { } p) return;
        _refPicker = null;
        TvRefTitle.Text = RefTitles[_refSection];
        BuildRefRows();
        UpdateRefSelected();
        if (why != "chosen") Cue(UiCue.Back, "Refine picker closed");
        Dispatcher.BeginInvoke(() => { if (_refRows.FirstOrDefault(x => x.Key == p.From.Key)?.Ui is { } u) PadNavigator.SetFocus(u); QueueTvHints(); }, DispatcherPriority.Loaded);
    }

    // ---------- Input ----------

    private void HandleTvRefinePad(NavCommand cmd)
    {
        var f = PadNavigator.FocusOf(this) as FrameworkElement;
        if (cmd is NavCommand.PrevTab or NavCommand.NextTab)
        {
            if (_refPicker is not null) return;
            int to = Math.Clamp(_refSection + (cmd == NavCommand.NextTab ? 1 : -1), 0, 2);
            if (to != _refSection) { ShowRefSection(to, focus: true); Cue(UiCue.Navigate, "Refine section"); Log.Info($"TV Refine: section {RefSectionNames[to]}"); }
            return;
        }
        if (cmd == NavCommand.Menu) { if (_refPicker is null) ApplyTvRefine("X"); return; }
        if (_refPicker is { } pk)
        {
            int at = pk.Items.FindIndex(b => ReferenceEquals(b, f));
            switch (cmd)
            {
                case NavCommand.Back: CloseRefPicker("B"); break;
                case NavCommand.Accept: if (at >= 0) PadNavigator.Activate(pk.Items[at]); break;
                case NavCommand.Up or NavCommand.Down:
                    int to = Math.Clamp((at < 0 ? 0 : at) + (cmd == NavCommand.Down ? 1 : -1), 0, pk.Items.Count - 1);
                    PadNavigator.SetFocus(pk.Items[to]); pk.Items[to].BringIntoView(new Rect(0, -10, pk.Items[to].ActualWidth, pk.Items[to].ActualHeight + 20));
                    break;
            }
            QueueTvHints();
            return;
        }
        if (cmd == NavCommand.Back) { CloseTvRefine("B"); return; }
        if (f is null || !TvRefinePage.IsAncestorOf(f)) { ShowRefSection(_refSection, focus: true); return; }
        bool onFind = ReferenceEquals(f, TvRefFind);
        // Tags section
        if (_refSection == 1)
        {
            int card = _refCards.IndexOf(f as Button);
            bool inSearch = TvRefSearchRow.IsAncestorOf(f);
            switch (cmd)
            {
                case NavCommand.Left or NavCommand.Right when card >= 0: FocusRefCard(card + (cmd == NavCommand.Right ? 1 : -1)); break;
                case NavCommand.Down when card >= 0: PadNavigator.SetFocus(TvRefSearch); break;
                case NavCommand.Accept when card >= 0: PadNavigator.Activate(f); break;
                case NavCommand.Left or NavCommand.Right when inSearch: PadNavigator.Move(TvRefSearchRow, cmd, null, (_, _) => { }); break;
                case NavCommand.Up when inSearch: FocusRefCard(_refCard); break;
                case NavCommand.Down when inSearch: PadNavigator.SetFocus(TvRefFind); break;
                case NavCommand.Accept when f is TextBox box: OpenOsk(box, "A on Refine's tag search"); break;
                case NavCommand.Accept when inSearch: PadNavigator.Activate(f); break;
                case NavCommand.Up when onFind: PadNavigator.SetFocus(TvRefSearch); break;
                case NavCommand.Accept when onFind: PadNavigator.Activate(f); break;
            }
            QueueTvHints();
            return;
        }
        // Source and Options
        var rows = _refRows.Where(r => r.Ui is { IsVisible: true, IsEnabled: true }).ToList();
        var row = rows.FirstOrDefault(r => ReferenceEquals(r.Ui, f));
        int i = row is null ? -1 : rows.IndexOf(row);
        switch (cmd)
        {
            case NavCommand.Up when onFind: if (rows.Count > 0) PadNavigator.SetFocus(rows[^1].Ui!); break;
            case NavCommand.Accept when onFind: PadNavigator.Activate(f); break;
            case NavCommand.Up when i > 0: PadNavigator.SetFocus(rows[i - 1].Ui!); break;
            case NavCommand.Down when i >= 0 && i < rows.Count - 1: PadNavigator.SetFocus(rows[i + 1].Ui!); break;
            case NavCommand.Down when i == rows.Count - 1: PadNavigator.SetFocus(TvRefFind); break;
            case NavCommand.Left or NavCommand.Right when row is not null: AdjustRefRow(row, cmd == NavCommand.Right ? 1 : -1); break;
            case NavCommand.Accept when row is not null:
                if (row.Kind == SetKind.Action) row.Run?.Invoke();
                else if (row.Kind == SetKind.Toggle) AdjustRefRow(row, 1);
                else if (row.Kind == SetKind.Choice) { int n = row.Options!().Count; if (row.Index!() >= n - 1) { row.Choose!(0); AdjustRefRow(row, 0); } else AdjustRefRow(row, 1); }
                break;
        }
        QueueTvHints();
    }

    private IEnumerable<(string Pad, string Key, string Text, Action Run)> TvRefineHints()
    {
        var f = PadNavigator.FocusOf(this) as FrameworkElement;
        if (_refPicker is not null)
        {
            yield return ("A", "Enter", "Choose", () => HandleTvRefinePad(NavCommand.Accept));
            yield return ("B", "Esc", "Close list", () => HandleTvRefinePad(NavCommand.Back));
            yield break;
        }
        if (f?.DataContext is DiscoverTag t && _refCards.Contains(f as Button))
        {
            yield return ("A", "Enter", _discover?.Tags.Any(x => x.Id == t.Id) == true ? "Remove tag" : "Add tag", () => HandleTvRefinePad(NavCommand.Accept));
            yield return ("", "←/→", "Browse tags", () => { });
        }
        else if (f is TextBox) yield return ("A", "Enter", "Search all tags", () => HandleTvRefinePad(NavCommand.Accept));
        else if (f?.Tag is "refmatch" or "refclear") yield return ("A", "Enter", f.Tag is "refclear" ? "Clear tags" : "Add / remove", () => HandleTvRefinePad(NavCommand.Accept));
        else if (SetRowKind(f) is SetKind.Choice or SetKind.Toggle) yield return ("", "←/→", "Change", () => { });
        else if (SetRowKind(f) is SetKind.Action) yield return ("A", "Enter", "Choose game", () => HandleTvRefinePad(NavCommand.Accept));
        if (!ReferenceEquals(f, TvRefFind)) yield return ("X", "", "Find suggestions", () => ApplyTvRefine("footer"));
        else yield return ("A", "Enter", "Find suggestions", () => ApplyTvRefine("footer"));
        yield return ("LB", "", "", () => HandleTvRefinePad(NavCommand.PrevTab));
        yield return ("RB", "", "Sections", () => HandleTvRefinePad(NavCommand.NextTab));
        yield return ("B", "Esc", "Back", () => CloseTvRefine("footer"));
    }

    private SetKind? SetRowKind(FrameworkElement? f) => _refRows.FirstOrDefault(r => ReferenceEquals(r.Ui, f))?.Kind;

    private bool TvRefineKey(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (Keyboard.FocusedElement is TextBox && key is not (Key.Escape or Key.Up or Key.Down or Key.Enter)) return false; // typing
        NavCommand? c = key switch
        {
            Key.Escape or Key.Back => NavCommand.Back, Key.Up => NavCommand.Up, Key.Down => NavCommand.Down, Key.Left => NavCommand.Left, Key.Right => NavCommand.Right,
            Key.Enter or Key.Space => NavCommand.Accept, Key.PageUp => NavCommand.PrevTab, Key.PageDown => NavCommand.NextTab, Key.F => NavCommand.Menu, _ => null,
        };
        if (c is null) return false;
        if (Keyboard.FocusedElement is TextBox && c == NavCommand.Back) { PadNavigator.SetFocus(TvRefFind); return true; }
        HandleTvRefinePad(c.Value);
        return true;
    }

    // ---------- The Discover tab: summary and a compact status line ----------

    private void UpdateTvDiscoverStatus()
    {
        if (_discover is not { } d) return;
        TvDiscoverSummary.Text = d.FilterSummary;
        bool rows = d.CurrentRows.Count > 0;
        string? text = d.Busy ? "Searching VNDB…" : d.LastError is { } err ? (rows ? $"{err} Showing your previous suggestions." : err) : null;
        TvDiscoverStatusText.Text = text ?? "";
        TvDiscoverRetry.Visibility = !d.Busy && d.LastError is not null ? Visibility.Visible : Visibility.Collapsed;
        TvDiscoverStatus.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
        if (!rows)
        {
            TvDiscoverStripEmptyTitle.Text = d.Busy ? "Looking for suggestions…" : d.LastError is not null ? "No suggestions this time" : "No suggestions yet";
            TvDiscoverStripEmptyText.Text = d.Busy ? "This takes a few seconds." : "Choose a mood, a game to start from and a few options, then Find suggestions.";
            TvDiscoverFind.Visibility = d.Busy ? Visibility.Collapsed : Visibility.Visible;
        }
        // A retry that failed leaves focus on Retry; a search that was started from Retry keeps it there until posters arrive.
        if (!TvDiscoverRetry.IsVisible && PadNavigator.FocusOf(this) is FrameworkElement { IsVisible: false } gone && ReferenceEquals(gone, TvDiscoverRetry)) FocusTvDiscoverStrip();
        QueueTvHints();
    }
}
