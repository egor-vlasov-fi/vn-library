using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Games;
using VNLibrary.Core.Input;
using VNLibrary.Core.Models;
using VNLibrary.Services;

namespace VNLibrary;

/// <summary>
/// v1.49 Game Shelf Series. Game Details offers "Series · N titles" when the catalog has verified series data for the game: IGDB's
/// collection(s) and its explicit remake / remaster / port / expanded-edition links, through the phone inbox service
/// (<see cref="GameCatalog.SeriesAsync"/>; nothing is guessed from titles). The Series layer covers the Details page: the titles in
/// release order as posters, each with its year and what it is ("2024 · Remake"), the current game marked, library and Want to play
/// games badged. A (Enter, click) opens a title's own Details (artwork, screenshots, actions), installed or not; B there returns to
/// Series on the same poster, and B on Series returns to the Details it was opened from, on the Series button.
/// <para>Cached in <c>cache\games\&lt;id&gt;\series.json</c> (fresh for 7 days, used offline after that); no cache and no service
/// (or a service before 1.49) = no Series button. Covers go through the same per-game cache as Discover's.</para>
/// </summary>
public partial class MainWindow
{
    private sealed class GdSeriesContext
    {
        public required GdSubject Origin;
        public GameInfo? Info;
        public Action? Back;
        public required GameSeries Series;
        public string? FocusId;
        /// <summary>A title opened from Series is showing (its Details replace the origin's until B).</summary>
        public bool MemberOpen;
    }

    private Grid? _gdSeriesHost;
    private WrapPanel? _gdSeriesGrid;
    private ScrollViewer? _gdSeriesScroll;
    private TextBlock? _gdSeriesTitle, _gdSeriesNote;
    private Button? _gdSeriesBackButton;
    private GdSeriesContext? _gdSeriesCtx;
    /// <summary>Series known per game id (from the cache file or the service); null = none known.</summary>
    private readonly Dictionary<string, GameSeries?> _gdSeriesKnown = new(StringComparer.Ordinal);

    private bool GdSeriesOpen => _gdSeriesHost is { Visibility: Visibility.Visible };
    private bool GdInSeriesMember => _gdSeriesCtx is { MemberOpen: true } && !GdSeriesOpen;

    /// <summary>The series to offer on this Details page: in a title opened from Series, that same Series; else the game's own.</summary>
    private GameSeries? GdSeriesOffered(string? id)
    {
        if (GdInSeriesMember) return _gdSeriesCtx!.Series;
        if (GameIds.Split(id) is not { Kind: GameIds.Igdb }) return null;
        return GdSeriesCached(id!) is { HasOthers: true } s ? s : null;
    }

    private GameSeries? GdSeriesCached(string id)
    {
        if (!_gdSeriesKnown.TryGetValue(id, out var s)) _gdSeriesKnown[id] = s = S.Games.ReadSeries(id);
        return s;
    }

    /// <summary>The cache first (the button shows at once); the service when the cache is missing or older than 7 days.</summary>
    private async Task LoadGdSeriesAsync(int ver, string? id)
    {
        if (id is null || GameIds.Split(id) is not { Kind: GameIds.Igdb }) return;
        var cached = GdSeriesCached(id);
        if (GameSeriesRules.IsFresh(cached, DateTime.UtcNow)) return;
        var store = S.Games; var catalog = S.Catalog;
        var (fresh, state) = await Task.Run(async () =>
        {
            var r = await catalog.SeriesAsync(id).ConfigureAwait(false);
            if (r.Series is { } s)
                try { store.WriteSeries(s); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn($"Game Shelf: series cache for {id} not written ({ex.Message})"); }
            return r;
        }).ConfigureAwait(true);
        if (fresh is not null) _gdSeriesKnown[id] = fresh;
        var now = fresh ?? cached;
        Log.Info($"Game Shelf: series of {id}: {state}{(fresh is not null ? $", {fresh.Games.Count} title(s){(fresh.Name is { } n ? $" in '{n}'" : "")}" : cached is not null ? $" (cached copy from {cached.FetchedUtc:yyyy-MM-dd} kept, {cached.Games.Count} title(s))" : ", nothing cached")}");
        if (ver != _gdVer || !GsDetailsOpen || GdInSeriesMember || GdSeriesId() != id) return;
        if ((cached?.HasOthers ?? false) == (now?.HasOthers ?? false) && (cached?.Games.Count ?? 0) == (now?.Games.Count ?? 0)) return;
        // the button appears (or its count changes): rebuild the actions without moving focus away from them
        var keep = PadNavigator.FocusOf(this) is FrameworkElement { Tag: string t } f && _gdActions!.IsAncestorOf(f) ? t : null;
        BuildGdActions(GdEntry(), id, GameWant(id));
        if (keep is not null) Dispatcher.BeginInvoke(() => FocusGdAction(keep), DispatcherPriority.Loaded);
        QueueTvHints();
    }

    private void EnsureGdSeries()
    {
        if (_gdSeriesHost is not null) return;
        _gdSeriesHost = new Grid { Visibility = Visibility.Collapsed, Background = new SolidColorBrush(Color.FromRgb(0x0B, 0x08, 0x09)) }; // opaque: the Details page under it never shows through
        AutomationProperties.SetName(_gdSeriesHost, "Game Series");
        // v1.50 the focused title's art behind the posters, under a readability shade
        _gdSeriesHost.Children.Add(_gdSeriesBackdrop = NewSeriesBackdrop("Game Shelf Series"));
        _gdSeriesHost.Children.Add(SeriesShade());
        var page = new Grid { Margin = new Thickness(64, 34, 64, 198) };
        page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        page.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var crumbRow = new Grid { Margin = new Thickness(0, 0, 0, 18) };
        var crumb = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var bar = new Border { Width = 5, Height = 30, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 0, 18, 0) };
        bar.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
        crumb.Children.Add(bar);
        var crumbText = new TextBlock { Text = "GAME SHELF  /  SERIES", FontSize = 21, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        crumbText.SetResourceReference(TextBlock.ForegroundProperty, "T_FFF8F1EC");
        crumb.Children.Add(crumbText);
        crumbRow.Children.Add(crumb);
        // the mouse's way back (B / Esc for the controller and the keyboard)
        _gdSeriesBackButton = GsBarButton("Back to Details", MenuGlyphs.Back, "gdseries-back", () => CloseGdSeries("Back button"), quiet: true);
        _gdSeriesBackButton.HorizontalAlignment = HorizontalAlignment.Right; _gdSeriesBackButton.Margin = new Thickness(0); _gdSeriesBackButton.Height = 52;
        crumbRow.Children.Add(_gdSeriesBackButton);
        page.Children.Add(crumbRow);
        var head = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        _gdSeriesTitle = new TextBlock { FontFamily = (FontFamily)FindResource("SerifDisplayFont"), FontWeight = FontWeights.SemiBold, FontSize = 50, TextTrimming = TextTrimming.CharacterEllipsis };
        _gdSeriesTitle.SetResourceReference(TextBlock.ForegroundProperty, "T_FFF8F1EC");
        _gdSeriesNote = new TextBlock { FontSize = 21, Margin = new Thickness(2, 6, 0, 0), TextWrapping = TextWrapping.Wrap, MaxHeight = 64, TextTrimming = TextTrimming.WordEllipsis };
        _gdSeriesNote.SetResourceReference(TextBlock.ForegroundProperty, "T_FFEADFD9");
        head.Children.Add(_gdSeriesTitle); head.Children.Add(_gdSeriesNote);
        Grid.SetRow(head, 1); page.Children.Add(head);
        _gdSeriesScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Margin = new Thickness(-40, 6, -40, 0) };
        _gdSeriesGrid = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(48, 16, 40, 40) }; // v1.50 room left of the first card for its whole ring
        _gdSeriesScroll.Content = _gdSeriesGrid;
        Grid.SetRow(_gdSeriesScroll, 2); page.Children.Add(_gdSeriesScroll);
        _gdSeriesHost.Children.Add(page);
        // above the Details page, under Read more and the screenshot viewer (which can't open from here)
        _gdRoot!.Children.Insert(_gdRoot.Children.IndexOf(_gdPage!) + 1, _gdSeriesHost);
    }

    private void OpenGdSeries(string how)
    {
        if (GdInSeriesMember) { ReturnToGdSeries(how); return; }
        if (_gd is null || GdSeriesOffered(GdSeriesId()) is not { } s) return;
        _gdSeriesCtx = new GdSeriesContext { Origin = _gd, Info = _gdInfo, Back = _gdBack, Series = s, FocusId = s.Games.FirstOrDefault(g => g.Current)?.Id };
        ShowGdSeries(how, animate: true);
        CueAction(UiCue.Confirm, "Series opened", () => { });
    }

    private void ShowGdSeries(string how, bool animate)
    {
        var ctx = _gdSeriesCtx!;
        EnsureGdSeries();
        var s = ctx.Series;
        var current = s.Games.FirstOrDefault(g => g.Current);
        _gdSeriesTitle!.Text = s.Name ?? current?.Title ?? "Series";
        int remakes = s.Games.Count(g => g.Label is not null && g.Label != "Original");
        _gdSeriesNote!.Text = $"{s.Games.Count} titles from IGDB, in release order"
            + (remakes > 0 ? ". Remakes, remasters, ports and other versions say which game they are of" : "")
            + (current is not null ? $". This game: {current.Title}{(current.Year is int cy ? $" ({cy})" : "")}" : "")
            + (GameSeriesRules.IsFresh(s, DateTime.UtcNow) ? "." : $". Saved on this PC {s.FetchedUtc.ToLocalTime():d MMM yyyy}.");
        _gdSeriesGrid!.Children.Clear();
        foreach (var m in s.Games)
        {
            var member = m;
            var hit = new GameHit(m.Id, m.Title, m.Year, GameSeriesRules.Relation(m) ?? m.Label, m.CoverUrl, m.OnPc) { AlsoIds = m.AlsoIds };
            var entry = GameEntryForHit(m.Id, hit);
            var want = GameWant(m.Id) ?? GameShelfRules.WantFor(m.Id, m.AlsoIds, m.Title, m.Year, _gdoc.Want);
            var card = new GsCard
            {
                Id = m.Id, Title = m.Title, Year = m.Year, Note = hit.Note, CoverUrl = m.CoverUrl, Hit = hit,
                LineText = GameSeriesRules.CardLine(m), Spoken = GameSeriesRules.Relation(m) ?? (m.Status != "released" ? m.Status : null),
                Badge = m.Current ? "This game" : entry is not null ? "In library" : want is not null ? "Saved" : null,
            };
            LoadGsCover(card, CachedCoverFile(m.Id));
            _gdSeriesGrid.Children.Add(BuildGsCard(card, "gdseries", open: (c, b) => OpenGdSeriesMember(member, c, b),
                focused: (c, b) => { if (_gdSeriesCtx is { } x) x.FocusId = c.Id; RevealGdSeriesCard(b); _gdSeriesBackdrop?.Request(c.Id, GsFocusArt(c.Id, c.Cover)); }));
        }
        _gdSeriesHost!.Visibility = Visibility.Visible;
        if (animate && Animate) PanelEntrance(_gdSeriesHost, 160, 12);
        Log.Info($"Game Shelf: Series '{_gdSeriesTitle.Text}' ({how}): {s.Games.Count} title(s) for {s.Id}; "
            + string.Join(" | ", s.Games.Select(g => $"{g.Id} {g.Title} {GameSeriesRules.CardLine(g)}{(g.Current ? " [this]" : "")}")));
        Dispatcher.BeginInvoke(() => FocusGdSeriesCard(ctx.FocusId), DispatcherPriority.Loaded);
        QueueTvHints();
    }

    private List<Button> GdSeriesButtons() =>
        _gdSeriesGrid?.Children.OfType<StackPanel>().Select(p => p.Children.OfType<Button>().FirstOrDefault()).OfType<Button>().ToList() ?? new();

    private void FocusGdSeriesCard(string? id)
    {
        if (!GdSeriesOpen || TvSheetOpen) return;
        _gdSeriesHost!.UpdateLayout();
        var cards = GdSeriesButtons();
        var target = cards.FirstOrDefault(b => (b.DataContext as GsCard)?.Id == id) ?? cards.FirstOrDefault();
        if (target is null) { if (_gdSeriesBackButton is not null) PadNavigator.SetFocus(_gdSeriesBackButton); return; }
        PadNavigator.SetFocus(target);
        RevealGdSeriesCard(target);
        QueueTvHints();
    }

    private void RevealGdSeriesCard(FrameworkElement b)
    {
        if (_gdSeriesScroll is null) return;
        try
        {
            var top = b.TranslatePoint(new Point(0, 0), _gdSeriesGrid!).Y;
            double pad = 40, view = _gdSeriesScroll.ViewportHeight, at = _gdSeriesScroll.VerticalOffset;
            double bottom = top + b.ActualHeight + 70;
            if (top - pad < at) _gdSeriesScroll.ScrollToVerticalOffset(Math.Max(0, top - pad));
            else if (bottom + pad > at + view) _gdSeriesScroll.ScrollToVerticalOffset(bottom + pad - view);
        }
        catch (InvalidOperationException) { }
    }

    /// <summary>A opens the title's own Details (any title, installed or not); the current game's card goes back to its Details.</summary>
    private void OpenGdSeriesMember(GameSeriesMember m, GsCard c, Button from)
    {
        if (_gdSeriesCtx is not { } ctx) return;
        ctx.FocusId = m.Id;
        if (m.Current && !ctx.MemberOpen) { CloseGdSeries("this game"); return; }
        _gdSeriesHost!.Visibility = Visibility.Collapsed;
        ctx.MemberOpen = true;
        var subject = new GdSubject { Id = m.Id, Hit = c.Hit, EntryId = GameEntryForHit(m.Id, c.Hit)?.Id, Relation = GameSeriesRules.Relation(m) };
        Log.Info($"Game Shelf: Series › {m.Id} '{m.Title}' ({GameSeriesRules.CardLine(m)})");
        OpenGsDetails(subject, from, "Series");
        if (Animate) PanelEntrance(_gdPage!, 150, 10);
    }

    /// <summary>B in a title opened from Series: the origin's Details underneath again, Series on top, focus on the same poster.</summary>
    private void ReturnToGdSeries(string how)
    {
        if (_gdSeriesCtx is not { } ctx) return;
        Log.Info($"Game Shelf: back to Series from {GdId()} ({how})");
        ctx.MemberOpen = false;
        CloseGdBig(null); CloseGdRead(null);
        _gd = ctx.Origin; _gdInfo = ctx.Info; _gdBack = ctx.Back;
        _gdShotIdx = -1; _gdFocusKey = "gda-series";
        int ver = ++_gdVer;
        RenderGsDetails();
        if (ctx.Info is null) _ = FillGsDetailsAsync(ver);
        ShowGdSeries(how, animate: false);
        CueAction(UiCue.Back, "Series", () => { });
    }

    /// <summary>B on Series: the Details it was opened from, on the Series button.</summary>
    private void CloseGdSeries(string how)
    {
        if (!GdSeriesOpen) return;
        _gdSeriesHost!.Visibility = Visibility.Collapsed;
        _gdSeriesGrid!.Children.Clear();
        _gdSeriesCtx = null;
        Log.Info($"Game Shelf: Series closed ({how})");
        CueAction(UiCue.Back, "Series closed", () => { });
        Dispatcher.BeginInvoke(() => FocusGdAction("gda-series"), DispatcherPriority.Loaded);
        QueueTvHints();
    }

    /// <summary>Details closed (B, a page change, a removal): Series goes with it.</summary>
    private void EndGdSeries()
    {
        _gdSeriesCtx = null;
        if (_gdSeriesHost is null) return;
        _gdSeriesHost.Visibility = Visibility.Collapsed;
        _gdSeriesGrid!.Children.Clear();
    }

    private void HandleGdSeriesPad(NavCommand cmd)
    {
        var f = PadNavigator.FocusOf(this) as FrameworkElement;
        bool inside = f is not null && _gdSeriesHost!.IsAncestorOf(f) && f.IsVisible;
        switch (cmd)
        {
            case NavCommand.Back: CloseGdSeries("B"); return;
            case NavCommand.PrevTab or NavCommand.NextTab:
                CloseGsDetails("page changed", refocus: false);
                StepTvTab(cmd == NavCommand.NextTab ? 1 : -1, cmd == NavCommand.NextTab ? "RB" : "LB");
                return;
            case NavCommand.Accept or NavCommand.Details:
                if (inside) PadNavigator.Activate(f!); else FocusGdSeriesCard(_gdSeriesCtx?.FocusId);
                return;
            case NavCommand.Up or NavCommand.Down or NavCommand.Left or NavCommand.Right:
                if (!inside) { FocusGdSeriesCard(_gdSeriesCtx?.FocusId); return; }
                var moved = PadNavigator.Move(_gdSeriesHost!, cmd, null, (_, _) => { }, rowFirst: true);
                if (moved is { Tag: "gdseries" }) RevealGdSeriesCard(moved);
                else if (moved is null && cmd == NavCommand.Up && _gdSeriesBackButton is { IsVisible: true }) PadNavigator.SetFocus(_gdSeriesBackButton);
                break;
        }
        QueueTvHints();
    }
}
