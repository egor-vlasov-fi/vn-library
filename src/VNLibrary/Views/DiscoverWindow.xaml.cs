using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VNLibrary.Core;
using VNLibrary.Core.Models;
using VNLibrary.Core.Vndb;
using VNLibrary.Services;

namespace VNLibrary.Views;

/// <summary>A library game that can serve as a reference (VNDB-linked).</summary>
public sealed record DiscoverGame(string Title, string VnId);

/// <summary>One suggestion row.</summary>
public sealed class DiscoverRow : ViewModels.ObservableObject
{
    public required DiscoverResult Result { get; init; }

    // v1.21 Want to read
    private bool _isSaved;
    public bool IsSaved { get => _isSaved; set { if (Set(ref _isSaved, value)) { Raise(nameof(SaveText)); Raise(nameof(SaveGlyph)); Raise(nameof(SaveName)); Raise(nameof(SaveTip)); } } }
    public string SaveText => IsSaved ? "Saved · Remove" : "Save to Want to read";
    public string SaveGlyph => IsSaved ? "" : "";
    public string SaveName => IsSaved ? $"{Title} is in Want to read. Remove it" : $"Save {Title} to Want to read";
    public string SaveTip => IsSaved ? "Saved to Want to read. Press again to remove it." : "Keep this work in Want to read (browse it offline; nothing is imported or launched)";
    public string Title => Result.Vn.Title;
    public string Reason => Result.Reason;
    public bool Owned => Result.Owned;
    private ImageSource? _cover;
    /// <summary>The cover once loaded (v1.31: arrives asynchronously from the app's cache; bind to it).</summary>
    public ImageSource? Cover { get => _cover; set => Set(ref _cover, value); }
    private ImageSource? _wide;
    /// <summary>v1.34 a wide picture for the compact rail card (this work's own permitted screenshot); the cover is used until then.</summary>
    public ImageSource? Wide { get => _wide; set => Set(ref _wide, value); }
    /// <summary>v1.31 the permitted cover's address (null when there is none or the content filter hides it).</summary>
    public string? CoverUrl { get; init; }
    /// <summary>A cover is shown (loaded or still loading).</summary>
    public bool HasCover => CoverUrl is not null || Cover is not null;
    public string CoverNote { get; init; } = "";
    public string Facts
    {
        get
        {
            var v = Result.Vn;
            var parts = new List<string>();
            var langs = LanguageOrder.Order(v.Languages).Select(LanguageNames.Display).ToList();
            parts.Add(langs.Count == 0 ? "Languages unknown" : $"Available in {string.Join(", ", langs.Take(4))}{(langs.Count > 4 ? $" +{langs.Count - 4}" : "")}");
            parts.Add(v.LengthMinutes is int m && v.LengthVotes > 0
                ? $"{VndbDiscovery.LengthName(v.LengthCategory ?? VndbDiscovery.LengthFromMinutes(m))} (about {PlayTimeText.Duration(TimeSpan.FromMinutes(m))}, estimated)"
                : VndbDiscovery.LengthName(v.LengthCategory));
            if (v.Rating is double r) parts.Add($"Rated {r / 10:0.0} ({v.VoteCount} votes)");
            if (v.Released is { Length: >= 4 } rel) parts.Add(rel[..4]);
            return string.Join("  ·  ", parts);
        }
    }
    public string AccessibleName => $"{Title}. {Reason}. {Facts}{(Owned ? ". In your library" : "")}";
    /// <summary>v1.24 languages, release, platforms and estimated length as short chips.</summary>
    public IReadOnlyList<FactChip> Chips => FactChips.For(Result.Vn.Languages, Result.Vn.Released, Result.Vn.Platforms, Result.Vn.LengthMinutes is int m && Result.Vn.LengthVotes > 0 ? m : null, Result.Vn.LengthCategory);
    public string? RatingText => Result.Vn.Rating is double r ? $"Rated {r / 10:0.0} on VNDB ({Result.Vn.VoteCount} votes)" : null;
    public bool HasRating => RatingText is not null;
}

/// <summary>
/// v1.19 Phase 4B: Discover on VNDB and More like this. User-initiated only, cancellable, with loading, empty, offline,
/// rate-limit and retry states. The local picker keeps working whatever happens here.
/// </summary>
public partial class DiscoverWindow : Window, IPadDialog
{
    private readonly List<DiscoverGame> _games;
    private readonly List<string> _favorites;
    private readonly HashSet<string> _owned;
    private CancellationTokenSource? _cts;
    private static readonly VndbDiscoveryService Service = new(App.Services.Vndb);

    public DiscoverWindow(IReadOnlyList<DiscoverGame> games, IReadOnlyList<string> favoriteVnIds, IReadOnlySet<string> ownedVnIds, string? referenceVnId, double scale = 1)
    {
        InitializeComponent();
        DarkWindow.Apply(this);
        _games = games.ToList();
        _favorites = favoriteVnIds.ToList();
        _owned = ownedVnIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
        GameBox.ItemsSource = _games;
        LangBox.SelectedIndex = 0;
        LengthBox.SelectedIndex = 0;
        if (scale > 1)
        {
            Root.LayoutTransform = new ScaleTransform(scale, scale);
            Width = Math.Min(SystemParameters.WorkArea.Width - 40, Width * scale);
            Height = Math.Min(SystemParameters.WorkArea.Height - 40, Height * scale);
        }
        ModeFavorites.IsEnabled = _favorites.Count > 0;
        if (_favorites.Count == 0) ModeFavorites.ToolTip = "Mark games as favorites (game menu) to use them here.";
        ModeGame.IsEnabled = _games.Count > 0;
        if (referenceVnId is not null && _games.FirstOrDefault(g => string.Equals(g.VnId, referenceVnId, StringComparison.OrdinalIgnoreCase)) is { } g0)
        {
            GameBox.SelectedItem = g0;
            ModeGame.IsChecked = true;
            Title = $"More like {g0.Title}";
        }
        else ModeFilters.IsChecked = true; // v1.34 No starting game unless a choice was saved (ApplySavedSource): never a game picked silently
        Closed += (_, _) => _cts?.Cancel();
        BuildTagPicker();
        UpdateWishlistButton();
        Loaded += (_, _) =>
        {
            PadNavigator.SetFocus(SearchButton);
            if (referenceVnId is not null) Search_Click(this, new RoutedEventArgs()); // More like this: the user asked already
        };
    }

    // ---------- v1.24: shown as a page of the main window ----------

    public bool Embedded { get; private set; }
    private bool _finished;
    /// <summary>Embedded: Close, Want to read or Open list was chosen (see <see cref="WishlistRequested"/>).</summary>
    public event Action? Finished;
    /// <summary>Where controller focus lives: the main window when embedded.</summary>
    private DependencyObject Scope => Embedded ? Application.Current.MainWindow : this;

    /// <summary>Takes the page out of this (never shown) window so the main window can host it, keeping its state between visits.</summary>
    public FrameworkElement Detach()
    {
        Embedded = true;
        Content = null;
        Root.Resources.MergedDictionaries.Add(Resources);
        return Root;
    }

    /// <summary>Shown again (back from Want to read or reopened): ready for another visit; the search, filters and results stay.</summary>
    public void Resume()
    {
        _finished = false;
        WishlistRequested = false;
        WishlistSelect = null;
        UpdateWishlistButton();
        if (Results.ItemsSource is IEnumerable<DiscoverRow> rows)
        {
            var saved = Wishlist.Items().Select(i => i.VnId).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var r in rows) r.IsSaved = saved.Contains(r.Result.Vn.Id);
        }
    }

    /// <summary>More like this for another game: the reference changes and the search runs (the user asked already).</summary>
    public void StartMoreLike(string vnId)
    {
        if (_games.FirstOrDefault(g => string.Equals(g.VnId, vnId, StringComparison.OrdinalIgnoreCase)) is not { } g) return;
        GameBox.SelectedItem = g;
        ModeGame.IsChecked = true;
        Search_Click(this, new RoutedEventArgs());
    }

    public void Cancel() => _cts?.Cancel();

    /// <summary>v1.24 the results of the last search (a pool for Pick something).</summary>
    public IReadOnlyList<DiscoverRow> CurrentRows => Results.ItemsSource as IReadOnlyList<DiscoverRow> ?? [];

    /// <summary>v1.27 the results list changed (a search started, finished or failed): the TV poster strip follows it.</summary>
    public event Action? ResultsChanged;

    /// <summary>v1.27 TV strip: Save to / Remove from Want to read, exactly as the row's button does.</summary>
    public void ToggleSave(DiscoverRow row) => Save_Click(new FrameworkElement { DataContext = row }, new RoutedEventArgs());

    /// <summary>v1.27 TV strip: open the work's VNDB page (explicit; vndb.org only).</summary>
    public void OpenOnVndb(DiscoverRow row) => Open_Click(new FrameworkElement { DataContext = row }, new RoutedEventArgs());

    /// <summary>v1.27 a result's Save button (TV: Show in results).</summary>
    public FrameworkElement? ResultButton(DiscoverRow row)
    {
        Results.UpdateLayout();
        return Results.ItemContainerGenerator.ContainerFromItem(row) is DependencyObject c ? PadNavigator.Collect(c, null).FirstOrDefault(b => b.Tag as string == "save") : null;
    }

    /// <summary>v1.27 Find suggestions (the main window can't look names up once the form is detached).</summary>
    public FrameworkElement FindButton => SearchButton;

    /// <summary>v1.27 TV tab: no Close button (it is a tab, not a window).</summary>
    private bool _tabMode;
    public void SetTabMode(bool tab)
    {
        _tabMode = tab;
        CloseButton.Visibility = tab ? Visibility.Collapsed : Visibility.Visible;
        // v1.29 TV tab: the page has its own headings (Suggestions, Refine suggestions); the form's title would repeat them
        TitlePanel.Visibility = tab ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>v1.27 verification without VNDB (debug builds and VNLIBRARY_DEBUG_DISCOVER_FAKE only): show these rows as results.</summary>
    public void DebugShow(List<DiscoverRow> rows, string status)
    {
        Results.ItemsSource = rows;
        EmptyPanel.Visibility = rows.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
        StatusText.Text = status;
        ResultsChanged?.Invoke();
    }

    private void Finish()
    {
        if (!Embedded) { Close(); return; }
        _finished = true;
        HideSavedToast();
        Finished?.Invoke();
    }

    // ---------- v1.24 tag picker ----------

    private readonly List<DiscoverTag> _tags = new();
    private System.Windows.Threading.DispatcherTimer? _tagSearchTimer;
    private CancellationTokenSource? _tagCts;

    private void BuildTagPicker()
    {
        TagChips.Children.Clear();
        foreach (var t in _tags)
        {
            var tag = t;
            var b = new Button { Style = (Style)FindResource("SecondaryButton"), Tag = "tagchip", Padding = new Thickness(10, 3, 8, 3), Margin = new Thickness(0, 0, 6, 6),
                BorderBrush = (Brush)FindResource("AccentBrush"),
                Content = new StackPanel { Orientation = Orientation.Horizontal, Children =
                {
                    new TextBlock { Text = t.Name, VerticalAlignment = VerticalAlignment.Center },
                    new TextBlock { Text = "\uE711", FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 10, Margin = new Thickness(8, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center },
                } },
                ToolTip = $"Remove the tag {t.Name}" };
            System.Windows.Automation.AutomationProperties.SetName(b, $"Remove tag {t.Name}");
            b.Click += (_, _) => RemoveTag(tag);
            TagChips.Children.Add(b);
        }
        TagNoneText.Visibility = _tags.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ClearTagsButton.Visibility = _tags.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        FillTagButtons(TagSuggestions, DiscoverTagCatalog.Suggested, "tagsugg");
    }

    private void FillTagButtons(Panel panel, IEnumerable<DiscoverTag> tags, string kind)
    {
        panel.Children.Clear();
        bool full = _tags.Count >= DiscoverTagCatalog.MaxSelected;
        foreach (var t in tags.Where(t => !_tags.Any(x => x.Id == t.Id)))
        {
            var tag = t;
            var b = new Button { Style = (Style)FindResource("SecondaryButton"), Tag = kind, Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 6, 6), IsEnabled = !full,
                Content = $"+ {t.Name}", ToolTip = full ? "Up to 5 tags; remove one first" : $"Add the tag {t.Name}" };
            System.Windows.Automation.AutomationProperties.SetName(b, $"Add tag {t.Name}");
            b.Click += (_, _) => AddTag(tag);
            panel.Children.Add(b);
        }
    }

    private void AddTag(DiscoverTag t)
    {
        if (_tags.Count >= DiscoverTagCatalog.MaxSelected || _tags.Any(x => x.Id == t.Id)) return;
        int index = FocusIndexIn(TagSuggestions) ?? FocusIndexIn(TagMatches) ?? 0;
        var from = PadNavigator.FocusOf(Scope) is FrameworkElement f && TagMatches.IsAncestorOf(f) ? TagMatches : TagSuggestions;
        _tags.Add(t);
        Log.Info($"Discover: tag added {t.Id} '{t.Name}' ({_tags.Count} chosen)");
        BuildTagPicker();
        FillTagButtons(TagMatches, _lastMatches, "tagmatch");
        FocusNear(from, index);
    }

    private void RemoveTag(DiscoverTag t)
    {
        int index = FocusIndexIn(TagChips) ?? 0;
        _tags.RemoveAll(x => x.Id == t.Id);
        Log.Info($"Discover: tag removed {t.Id} '{t.Name}' ({_tags.Count} chosen)");
        BuildTagPicker();
        FillTagButtons(TagMatches, _lastMatches, "tagmatch");
        if (TagChips.Children.Count > 0) FocusNear(TagChips, index);
        else FocusNear(TagSuggestions, 0);
    }

    private void ClearTags_Click(object sender, RoutedEventArgs e)
    {
        _tags.Clear();
        Log.Info("Discover: tags cleared");
        BuildTagPicker();
        FillTagButtons(TagMatches, _lastMatches, "tagmatch");
        FocusNear(TagSuggestions, 0);
    }

    private int? FocusIndexIn(Panel p) => PadNavigator.FocusOf(Scope) is UIElement f && p.Children.IndexOf(f) is int i and >= 0 ? i : null;

    private void FocusNear(Panel p, int index) => Dispatcher.BeginInvoke(() =>
    {
        var items = p.Children.OfType<Button>().Where(b => b.IsEnabled).ToList();
        if (items.Count > 0) PadNavigator.SetFocus(items[Math.Clamp(index, 0, items.Count - 1)]);
        else PadNavigator.SetFocus(SearchButton);
    }, System.Windows.Threading.DispatcherPriority.Loaded);

    private List<DiscoverTag> _lastMatches = new();

    /// <summary>Find a tag by name: VNDB's tag search after a short pause in typing (2+ characters).</summary>
    private void TagSearch_Changed(object sender, TextChangedEventArgs e)
    {
        _tagSearchTimer?.Stop();
        _tagSearchTimer ??= new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _tagSearchTimer.Tick -= TagSearchTick;
        _tagSearchTimer.Tick += TagSearchTick;
        _tagSearchTimer.Start();
    }

    private async void TagSearchTick(object? sender, EventArgs e)
    {
        _tagSearchTimer?.Stop();
        string q = TagSearchBox.Text.Trim();
        _tagCts?.Cancel();
        if (q.Length < 2) { _lastMatches = new(); TagMatches.Children.Clear(); return; }
        var cts = _tagCts = new CancellationTokenSource();
        try
        {
            var found = await App.Services.Vndb.SearchTagsAsync(q, cts.Token);
            if (cts.IsCancellationRequested) return;
            _lastMatches = found.Take(6).ToList();
            FillTagButtons(TagMatches, _lastMatches, "tagmatch");
            if (_lastMatches.Count == 0) TagMatches.Children.Add(new TextBlock { Text = $"No VNDB tag matches “{q}”.", Style = (Style)FindResource("Hint"), VerticalAlignment = VerticalAlignment.Center });
            Log.Info($"Discover: tag search '{q}': {_lastMatches.Count} match(es)");
            TagMatchesChanged?.Invoke();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            TagMatches.Children.Clear();
            TagMatches.Children.Add(new TextBlock { Text = "VNDB can't be reached for tag names right now; the tags above still work.", Style = (Style)FindResource("Hint"), VerticalAlignment = VerticalAlignment.Center });
            Log.Warn($"Discover: tag search failed: {ex.Message}");
            TagMatchesChanged?.Invoke();
        }
    }

    private void Mode_Changed(object sender, RoutedEventArgs e) { if (GameBox is not null) GameBox.IsEnabled = ModeGame.IsChecked == true; }
    private void Game_Changed(object sender, SelectionChangedEventArgs e) { if (ModeGame is not null && GameBox.SelectedItem is not null) ModeGame.IsChecked = true; }

    private void CancelSearch_Click(object sender, RoutedEventArgs e)
    {
        _cts?.Cancel();
        StatusText.Text = "Cancelled.";
    }

    private async void Search_Click(object sender, RoutedEventArgs e)
    {
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        var ct = cts.Token;
        int seq = ++_searchSeq; // v1.31: only the newest search may change the results or the status
        bool Current() => seq == _searchSeq && !ct.IsCancellationRequested;
        string? lang = (LangBox.SelectedItem as ComboBoxItem)?.Tag as string is { Length: > 0 } l ? l : null;
        int? length = (LengthBox.SelectedItem as ComboBoxItem)?.Tag is string lt && int.TryParse(lt, out var ln) && ln > 0 ? ln : null;
        var refs = ModeGame.IsChecked == true && GameBox.SelectedItem is DiscoverGame g ? new List<string> { g.VnId }
            : ModeFavorites.IsChecked == true ? _favorites.Take(10).ToList() : new List<string>();
        if (FindBlocker is { } blocker)
        {
            // v1.34 only an unfinished source blocks (a game mode without a game); No starting game always searches
            ShowEmpty("Choose a starting game", blocker, retry: false);
            return;
        }
        // v1.30: the last successful results stay listed while searching and when the request fails (Retry is offered).
        bool hadRows = CurrentRows.Count > 0;
        LastError = null;
        LastWasEmpty = false;
        var state = GetState();
        string summary = FilterSummary;
        Requested = (state, summary);
        SetBusy(true);
        if (!hadRows) ShowEmpty("Searching VNDB…", "This takes a few seconds.", retry: false);
        else StatusText.Text = "Searching VNDB…";
        var notes = new List<string>();
        try
        {
            var tags = _tags.ToList(); // v1.24: chosen from the picker, ids already known
            var saved = Wishlist.Items().Select(i => i.VnId).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var req = new DiscoverRequest
            {
                ReferenceIds = refs, Language = lang, Length = length, Tags = tags, TagMode = TagMode,
                IncludeOwned = OwnedCheck.IsChecked == true, OwnedIds = _owned,
                HiddenIds = HideWanted ? saved : new HashSet<string>(),
            };
            Log.Info($"Discover #{seq}: {(refs.Count == 0 ? "filters only" : $"{refs.Count} reference(s) {string.Join(",", refs)}")}, language {lang ?? "any"}, length {length?.ToString() ?? "any"}, tags {string.Join(",", tags.Select(t => t.Id))} ({TagMode}), owned {req.IncludeOwned}, hide saved {HideWanted} ({req.HiddenIds.Count}); key {req.Key}");
            var plan = DebugPlanStep();
            if (plan.StartsWith("delay", StringComparison.Ordinal) && int.TryParse(plan[5..], out int ms)) { Log.Info($"Discover #{seq}: debug delay {ms} ms (not cancellable: a late answer must be dropped, not shown)"); await Task.Delay(ms); }
            if (plan == "fail") throw new VndbException(VndbErrorKind.Offline, "VNDB couldn't be reached (simulated for testing).");
            var (refVns, results, cached) = plan == "empty" ? (new List<DiscoverVn>(), new List<DiscoverResult>(), false)
                : await Service.RunAsync(req, ct, p => Dispatcher.Invoke(() => { if (Current()) StatusText.Text = p; }));
            if (!Current()) { Log.Info($"Discover #{seq}: finished after a newer search started; its {results.Count} result(s) were dropped"); return; }
            var rows = results.Select(r => MakeRow(r)).ToList();
            foreach (var row in rows) row.IsSaved = saved.Contains(row.Result.Vn.Id);
            Results.ItemsSource = rows;
            LastError = null;
            LastWasEmpty = rows.Count == 0;
            Applied = (state, summary, rows.Count, req.Key);
            ResultsChanged?.Invoke();
            string basis = refs.Count == 0 ? (tags.Count > 0 ? "your tags" : "VNDB ratings (no starting game)") : refs.Count == 1 ? (refVns.FirstOrDefault()?.Title ?? "the game") : $"{refVns.Count} favorites";
            StatusText.Text = $"{rows.Count} suggestion{(rows.Count == 1 ? "" : "s")} based on {basis}{(cached ? " (from the last few minutes)" : "")}{(notes.Count > 0 ? $"; {string.Join(", ", notes)}" : "")}.";
            if (rows.Count == 0)
                ShowEmpty("No matches", "Nothing on VNDB matches all of these filters. Try Match any, fewer tags, another language or length, or include games you own.", retry: false);
            else EmptyPanel.Visibility = Visibility.Collapsed;
            Log.Info($"Discover #{seq}: {rows.Count} result(s){(cached ? " (cached)" : "")}: {string.Join(",", rows.Select(r => r.Result.Vn.Id))}; applied: {summary}");
            // v1.29 TV tab: the page puts focus on the first suggested poster (one place to land); elsewhere the first result row.
            if (rows.Count > 0) Dispatcher.BeginInvoke(() => { ResultsScroll.ScrollToTop(); if (!_tabMode && ResultButton(0) is { } first) PadNavigator.SetFocus(first); }, System.Windows.Threading.DispatcherPriority.Loaded);
            Log.Info($"Discover: {rows.Count(r => r.IsSaved)} of the results already in Want to read");
        }
        catch (OperationCanceledException)
        {
            if (seq != _searchSeq) { Log.Info($"Discover #{seq}: superseded by #{_searchSeq}; nothing shown"); return; } // the newer search owns the status
            Requested = null;
            if (CurrentRows.Count == 0) ShowEmpty("Search cancelled", "Nothing was changed.", retry: true);
            else StatusText.Text = "Search cancelled; the previous suggestions are still here.";
        }
        catch (VndbException ex)
        {
            Log.Warn($"Discover #{seq} failed ({ex.Kind}): {ex.Message}");
            if (seq != _searchSeq) return;
            string title = ex.Kind switch
            {
                VndbErrorKind.Offline => "VNDB can't be reached",
                VndbErrorKind.RateLimited => "VNDB asked to slow down",
                VndbErrorKind.Timeout => "VNDB didn't answer in time",
                _ => "VNDB couldn't answer",
            };
            LastError = $"{title}. {ex.Message}";
            LastErrorTitle = title;
            if (CurrentRows.Count == 0) { ShowEmpty(title, ex.Message + " Pick from my library still works offline.", retry: true); StatusText.Text = ""; }
            else StatusText.Text = $"{title}; the previous suggestions are still here. Try again in a moment.";
        }
        finally { if (seq == _searchSeq) SetBusy(false); SearchStateChanged?.Invoke(); }
    }

    private int _searchSeq;

    /// <summary>v1.31 the short reason of the last failure ("VNDB can't be reached").</summary>
    public string? LastErrorTitle { get; private set; }

    /// <summary>v1.31 the filters behind the results on screen (null before the first search), their summary and count.</summary>
    public (RefineState State, string Summary, int Count, string Key)? Applied { get; private set; }

    /// <summary>v1.31 the filters of the running (or last failed) search, until it succeeds.</summary>
    public (RefineState State, string Summary)? Requested { get; private set; }

    /// <summary>v1.31 the last search finished with no matches (nothing was relaxed).</summary>
    public bool LastWasEmpty { get; private set; }

    /// <summary>
    /// v1.31 verification only (debug-window launches): VNLIBRARY_DEBUG_DISCOVER_PLAN="ok,fail,delay3000,empty" decides each search
    /// in turn (fail: as if VNDB were unreachable; delayN: waits N ms first; empty: no matches); past the list, searches run normally.
    /// </summary>
    private string DebugPlanStep()
    {
        if (Environment.GetEnvironmentVariable("VNLIBRARY_DEBUG_WINDOW") is not { Length: > 0 } || Environment.GetEnvironmentVariable("VNLIBRARY_DEBUG_DISCOVER_PLAN") is not { Length: > 0 } plan) return "";
        var steps = plan.Split(',', StringSplitOptions.TrimEntries);
        return _planAt < steps.Length ? steps[_planAt++] : "";
    }
    private int _planAt;

    internal static DiscoverRow MakeRow(DiscoverResult r)
    {
        var v = r.Vn;
        // The app's image rule: a flagged cover is hidden only with Hide NSFW artwork on (v1.39, Settings → Appearance).
        bool hidden = ArtFilter.Hides(v.ImageSexual, v.ImageViolence);
        string? url = (v.ImageUrl ?? v.ThumbnailUrl) is string u0 && Uri.TryCreate(u0, UriKind.Absolute, out var u) && u.Scheme == "https" && u.Host.EndsWith("vndb.org") ? u0 : null;
        string note = hidden ? "Cover hidden (content filter)" : url is null ? "No cover" : "";
        var row = new DiscoverRow { Result = r, CoverNote = note, CoverUrl = hidden ? null : url };
        // v1.31 one cover per title, through the app's cache (see RemoteImages); the form and the TV posters share it.
        if (row.CoverUrl is { } cu)
            _ = RemoteImages.LoadAsync(cu, 460).ContinueWith(t => { if (t.IsCompletedSuccessfully && t.Result is { } img) row.Cover = img; },
                System.Threading.Tasks.TaskScheduler.FromCurrentSynchronizationContext());
        return row;
    }

    private void ShowEmpty(string title, string text, bool retry)
    {
        EmptyPanel.Visibility = Visibility.Visible;
        EmptyTitle.Text = title;
        EmptyText.Text = text;
        RetryButton.Visibility = retry ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SetBusy(bool busy)
    {
        SearchButton.IsEnabled = !busy;
        CancelSearchButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        SearchStateChanged?.Invoke();
        if (_tabMode) return; // v1.30 TV: the Discover tab owns focus (the form is hidden)
        if (busy) PadNavigator.SetFocus(CancelSearchButton);
        else if (Results.Items.Count == 0) PadNavigator.SetFocus(RetryButton.IsVisible ? RetryButton : SearchButton);
    }

    /// <summary>Opening a page is always an explicit action (vndb.org only).</summary>
    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not DiscoverRow row) return;
        var url = row.Result.Vn.Url;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != "https" || u.Host != "vndb.org") return;
        Log.Info($"Discover: opening {u.AbsoluteUri}");
        try { Process.Start(new ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true })?.Dispose(); } catch (Exception ex) { Log.Warn(ex.Message); }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Finish();

    /// <summary>v1.21: the user asked to open Want to read (the main window opens it once Discover has closed).</summary>
    public bool WishlistRequested { get; private set; }

    private void Wishlist_Click(object sender, RoutedEventArgs e)
    {
        WishlistRequested = true;
        Finish();
    }

    private void UpdateWishlistButton()
    {
        int n = Wishlist.Items().Count;
        WishlistButtonText.Text = n == 0 ? "Want to read" : $"Want to read ({n})";
    }

    /// <summary>v1.21: Save to Want to read / remove it again. Saving only stores information; details are fetched in the background.</summary>
    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not DiscoverRow row) return;
        var vn = row.Result.Vn;
        if (row.IsSaved || Wishlist.Contains(vn.Id))
        {
            Wishlist.Remove(vn.Id, "Discover");
            row.IsSaved = false;
            StatusText.Text = $"Removed “{vn.Title}” from Want to read.";
        }
        else
        {
            Wishlist.Save(WantToRead.FromDiscover(vn, row.Reason));
            row.IsSaved = true;
            StatusText.Text = $"Saved “{vn.Title}” to Want to read. Getting its synopsis and releases from VNDB…";
            ShowSavedToast(vn.Title, vn.Id);
            _ = FetchAsync(vn.Id, vn.Title);
        }
        if (!row.IsSaved) HideSavedToast();
        UpdateWishlistButton();
    }

    // ---------- v1.22 "Saved to Want to read" confirmation ----------

    private System.Windows.Threading.DispatcherTimer? _toastTimer;
    private string? _toastTitle;
    private FrameworkElement? _toastOrigin;

    private void ShowSavedToast(string title, string vnId)
    {
        _toastTitle = title; _toastVnId = vnId; _toastOrigin = PadNavigator.FocusOf(Scope) as FrameworkElement;
        SavedToastText.Text = $"Saved “{title}” to Want to read";
        SavedToast.Visibility = Visibility.Visible;
        FooterText.Visibility = Visibility.Collapsed;
        // The Y badge only while the controller is in use (with a mouse, the button is enough).
        OpenListGlyph.Visibility = PadFocus.GetActive(Scope) ? Visibility.Visible : Visibility.Collapsed;
        _toastTimer?.Stop();
        _toastTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(12) };
        _toastTimer.Tick += (_, _) =>
        {
            // Kept while the controller is on Open list; otherwise it goes after a few seconds.
            if (ReferenceEquals(PadNavigator.FocusOf(Scope), OpenListButton)) return;
            HideSavedToast();
        };
        _toastTimer.Start();
        Log.Info($"Discover: saved confirmation shown for '{title}' (focus stays on {PadNavigator.DescribeFocus(this)})");
    }

    private void HideSavedToast()
    {
        _toastTimer?.Stop();
        _toastTimer = null;
        if (SavedToast.Visibility != Visibility.Visible) return;
        bool hadFocus = ReferenceEquals(PadNavigator.FocusOf(Scope), OpenListButton);
        SavedToast.Visibility = Visibility.Collapsed;
        FooterText.Visibility = Visibility.Visible;
        if (hadFocus) PadNavigator.SetFocus(_toastOrigin is { IsVisible: true } o ? o : WishlistButton);
    }

    private bool SavedToastShown => SavedToast.Visibility == Visibility.Visible;

    private void OpenList_Click(object sender, RoutedEventArgs e)
    {
        Log.Info($"Discover: Open list from the saved confirmation ('{_toastTitle}')");
        WishlistRequested = true;
        WishlistSelect = WantToRead.NormalizeId(_toastVnId);
        Finish();
    }

    private string? _toastVnId;

    /// <summary>v1.22: the work to select when Want to read opens from the confirmation.</summary>
    public string? WishlistSelect { get; private set; }

    private async Task FetchAsync(string id, string title)
    {
        var item = await Wishlist.RefreshDetailsAsync(id); // also returned when already up to date
        if (item is not null) _ = Wishlist.PrefetchMediaAsync(item); // v1.30: cover, backdrop and thumbnails without Update from VNDB
        if (_finished && !Embedded) return;
        StatusText.Text = item is null ? $"Saved “{title}”. Its details couldn't be fetched now; Want to read can try again." : $"Saved “{title}” to Want to read (available offline).";
    }

    private Button? ResultButton(int index) =>
        Results.ItemContainerGenerator.ContainerFromIndex(index) is DependencyObject c ? PadNavigator.Collect(c, null).OfType<Button>().FirstOrDefault() : null;

    /// <summary>
    /// v1.20 controller rules. B: from a result, a filter or the tags field back to Find suggestions (a running search is
    /// cancelled first); from Find suggestions or Close, the window closes. Moving between results keeps the whole row in view.
    /// </summary>
    public bool HandlePad(Core.Input.NavCommand cmd)
    {
        var f = PadNavigator.FocusOf(Scope) as FrameworkElement;
        switch (cmd)
        {
            case Core.Input.NavCommand.Details when SavedToastShown: // v1.22: Y = Open list while the saved confirmation shows
                OpenList_Click(this, new RoutedEventArgs());
                return true;
            case Core.Input.NavCommand.Back when ReferenceEquals(f, OpenListButton): // v1.22: back to where you were in the results
                HideSavedToast();
                return true;
            case Core.Input.NavCommand.Back when f is { Tag: "save" or "result" } && Results.IsAncestorOf(f):
                // v1.21: from a result's Open on VNDB, back to its Save button first; from Save, to Find suggestions.
                if (f.Tag is "result" && FindRow(f) is { } r0 && PadNavigator.Collect(r0, null).FirstOrDefault(b => b.Tag as string == "save") is { } save) { PadNavigator.SetFocus(save); return true; }
                PadNavigator.SetFocus(SearchButton);
                return true;
            case Core.Input.NavCommand.Back:
                if (CancelSearchButton.IsVisible)
                {
                    CancelSearch_Click(this, new RoutedEventArgs());
                    PadNavigator.SetFocus(SearchButton.IsEnabled ? SearchButton : CloseButton);
                    return true;
                }
                if (f is null || ReferenceEquals(f, SearchButton) || ReferenceEquals(f, CloseButton)) return false; // generic: Close
                PadNavigator.SetFocus(SearchButton);
                Log.Info("Discover: B → Find suggestions");
                return true;
            case Core.Input.NavCommand.Up or Core.Input.NavCommand.Down or Core.Input.NavCommand.Left or Core.Input.NavCommand.Right:
                var moved = PadNavigator.Move(Root, cmd, null, (sv, d) => { if (d == Core.Input.NavCommand.Up) sv.LineUp(); else sv.LineDown(); }, rowFirst: true);
                if (moved is not null && Results.IsAncestorOf(moved) && FindRow(moved) is { } row)
                    row.BringIntoView(new Rect(-10, -14, row.ActualWidth + 20, row.ActualHeight + 28));
                return true;
        }
        return false;

        static FrameworkElement? FindRow(DependencyObject? d)
        {
            while (d is not null and not ContentPresenter) { if (d is Border { Name: "Row" } b) return b; d = VisualTreeHelper.GetParent(d); }
            return null;
        }
    }
}
