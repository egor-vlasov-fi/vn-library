using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using VNLibrary.Core;
using VNLibrary.Core.Input;
using VNLibrary.Core.Models;
using VNLibrary.Services;
using VNLibrary.ViewModels;

namespace VNLibrary.Views;

/// <summary>What Want to read needs from the main window: the library, and the normal import flows.</summary>
public interface IWishlistHost
{
    IReadOnlyList<LibraryEntry> LibraryEntries { get; }
    /// <summary>Steam AppIDs installed on this PC (scanned once, then cached).</summary>
    IReadOnlyCollection<int> InstalledSteamAppIds();
    /// <summary>Show this library edition (the window closes first).</summary>
    void OpenLibraryEntry(Guid id, string how);
    /// <summary>The normal Steam import, with this AppID ticked for confirmation. Returns the ids of the matching Steam editions afterwards.</summary>
    IReadOnlyList<Guid> ImportFromSteam(int appId, Window owner);
    /// <summary>The normal local import (choose the game executable), prefilled with the work's title and VNDB link. Returns the new edition's id.</summary>
    Guid? AddLocalEdition(WantToReadItem item, Window owner);
}

public sealed class WantRow : ObservableObject
{
    public required WantToReadItem Item { get; set; }
    public ImageSource? Thumb { get; set; }
    public string Title => Item.Title;
    private bool _isCurrent;
    public bool IsCurrent { get => _isCurrent; set => Set(ref _isCurrent, value); }
    private string _stateText = "";
    public string StateText { get => _stateText; set => Set(ref _stateText, value); }
    private Brush? _stateBrush;
    public Brush? StateBrush { get => _stateBrush; set => Set(ref _stateBrush, value); }
    public string AccessibleName => $"{Title}. {StateText}";
}

/// <summary>
/// v1.21 Want to read: browse saved works offline, open them on Steam or VNDB (explicit), and connect them to the playable
/// library: open an edition that is already there, import an installed Steam copy through the normal import (confirmed there),
/// or add a local edition by choosing its executable. Editions stay separate; a Steam AppID is never imported twice.
/// Controller: Up / Down move through the list (or the details), Right goes to the details, Left / B back to the list, B on
/// the list closes; the right stick scrolls the details.
/// </summary>
public partial class WantToReadWindow : Window, IPadDialog, IPadScrollDialog
{
    private readonly IWishlistHost _host;
    private readonly List<WantRow> _rows = new();
    private WantRow? _current;
    private IReadOnlyCollection<int>? _installed;

    public WantToReadWindow(IWishlistHost host, double scale = 1, string? select = null)
    {
        InitializeComponent();
        DarkWindow.Apply(this);
        _host = host;
        if (scale > 1.01)
        {
            Root.LayoutTransform = new ScaleTransform(scale, scale);
            Width = Math.Min(SystemParameters.WorkArea.Width - 80, Width * scale);
            Height = Math.Min(SystemParameters.WorkArea.Height - 60, Height * scale);
            Title = "Want to read · TV Mode";
        }
        Wishlist.Changed += OnChanged;
        Closed += (_, _) => Wishlist.Changed -= OnChanged;
        Reload(select);
        Loaded += (_, _) =>
        {
            if (_current is not null && ItemButton(_current) is { } b) PadNavigator.SetFocus(b);
            else PadNavigator.SetFocus(_rows.Count == 0 ? EmptyDiscoverButton : CloseButton);
        };
    }

    /// <summary>The user asked to open Discover from the empty list.</summary>
    public bool DiscoverRequested { get; private set; }

    /// <summary>v1.22: opened as the Want to read tab (TV Mode, or RB from Continue): LB closes it and shows Continue.</summary>
    public bool TabMode { get => _tabMode; set { _tabMode = value; TabHint.Visibility = value ? Visibility.Visible : Visibility.Collapsed; } }
    private bool _tabMode;

    /// <summary>v1.22: closed with LB (the main window then shows the Continue tab).</summary>
    public bool ClosedByPrevTab { get; private set; }

    private bool _reloading, _keepScroll;
    private void OnChanged()
    {
        if (_reloading) return;
        Dispatcher.BeginInvoke(() =>
        {
            // v1.22: the same work again (e.g. its details were updated): keep the scroll position and the controller focus.
            var focus = PadNavigator.FocusOf(this) as FrameworkElement;
            string? keep = _current?.Item.VnId;
            _keepScroll = keep is not null;
            try { Reload(keep); }
            finally { _keepScroll = false; }
            if (keep is not null && _current?.Item.VnId == keep && focus is { } f && !f.IsVisible && ItemButton(_current) is { } b) PadNavigator.SetFocus(b);
        });
    }

    private void Reload(string? select)
    {
        _reloading = true;
        try
        {
            var items = Wishlist.Items();
            _rows.Clear();
            foreach (var i in items) _rows.Add(new WantRow { Item = i, Thumb = Wishlist.Cover(i, 96) });
            foreach (var r in _rows) UpdateState(r);
            ItemsList.ItemsSource = null;
            ItemsList.ItemsSource = _rows;
            CountText.Text = items.Count == 0 ? "" : $"{items.Count} saved";
            EmptyPanel.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            ListScroll.Visibility = DetailScroll.Visibility = items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            Show(_rows.FirstOrDefault(r => r.Item.VnId == WantToRead.NormalizeId(select)) ?? _rows.FirstOrDefault());
        }
        finally { _reloading = false; }
    }

    private IReadOnlyCollection<int> Installed() => _installed ??= _host.InstalledSteamAppIds();

    private void UpdateState(WantRow r)
    {
        var matches = WantToRead.Match(r.Item, _host.LibraryEntries);
        var importable = r.Item.SteamAppIds.Count > 0 ? WantToRead.InstalledNotImported(r.Item, Installed(), _host.LibraryEntries) : new List<int>();
        r.StateText = matches.Count > 0 ? $"In your library ({matches.Count} edition{(matches.Count == 1 ? "" : "s")})"
            : importable.Count > 0 ? "Installed on Steam · not imported"
            : r.Item.SteamAppIds.Count > 0 ? "Steam page listed on VNDB"
            : r.Item.DetailsUtc is null ? "Saved · details not fetched yet" : "Saved";
        r.StateBrush = (Brush)FindResource(matches.Count > 0 ? "AccentHoverBrush" : "MutedBrush");
    }

    private void Item_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is WantRow r) Show(r);
    }

    private void Show(WantRow? r)
    {
        if (_current is not null) _current.IsCurrent = false;
        _current = r;
        if (r is null) return;
        r.IsCurrent = true;
        var i = r.Item;
        TitleText.Text = i.Title;
        AltTitleText.Text = i.AltTitle ?? "";
        AltTitleText.Visibility = string.IsNullOrEmpty(i.AltTitle) || i.AltTitle == i.Title ? Visibility.Collapsed : Visibility.Visible;
        var facts = WantToRead.ReleaseSummary(i);
        if (i.Rating is double rating) facts += $"{(facts.Length > 0 ? "  ·  " : "")}Rated {rating / 10:0.0} on VNDB ({i.VoteCount} votes)";
        if (i.Developers.Count > 0) facts += $"\n{string.Join(", ", i.Developers.Take(3))}";
        FactsText.Text = facts;
        ReasonText.Text = i.Reason is { Length: > 0 } reason ? $"Suggested because: {reason}" : "";
        ReasonText.Visibility = ReasonText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        CoverImage.Source = Wishlist.Cover(i);
        CoverNote.Text = i.CoverHidden ? "Cover hidden (content filter)" : CoverImage.Source is null ? (i.DetailsUtc is null ? "Cover not downloaded yet" : "No cover") : "";
        DescriptionText.Text = i.Description is { Length: > 0 } d ? d : i.DetailsUtc is null ? "The synopsis hasn't been fetched yet. Use Update from VNDB when you're online." : "VNDB has no synopsis for this work.";
        ReleasesText.Text = i.Releases.Count == 0 ? (i.DetailsUtc is null ? "Not fetched yet." : "No releases listed on VNDB.")
            : string.Join("\n", i.Releases.Where(x => !x.Patch).OrderBy(x => x.Released ?? "9999").Take(12).Select(x =>
                $"{(x.Released is { Length: > 0 } rd ? rd : "TBA")}  ·  {x.Title}  ·  {string.Join(", ", x.Languages.Select(LangName).Take(4))}{(x.SteamAppIds.Count > 0 ? "  ·  Steam" : "")}{(x.Official ? "" : "  ·  unofficial")}"));
        var apps = i.SteamAppIds;
        SteamButton.Visibility = apps.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        SteamNote.Text = apps.Count > 0
            ? $"Steam store page from VNDB's release data (AppID {string.Join(", ", apps)}). VN Library doesn't check price or availability."
            : i.DetailsUtc is null ? "" : "VNDB lists no Steam release for this work.";
        SteamNote.Visibility = SteamNote.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        BuildLibrarySection(r);
        PaintRefresh(); // v1.22: this work's update state (another work's request may still be running)
        // v1.22: a reload after this work's own update keeps the reading position (and the focused button in view).
        if (!_keepScroll) DetailScroll.ScrollToTop();
        Log.Info($"Want to read: showing {i.VnId} '{i.Title}' ({r.StateText})");
        if (i.DetailsUtc is null) _ = Fetch(r, auto: true);
    }

    private static string LangName(string code) => Core.Vndb.LanguageNames.Display(code);

    private void BuildLibrarySection(WantRow r)
    {
        var i = r.Item;
        LibraryActions.Children.Clear();
        var matches = WantToRead.Match(i, _host.LibraryEntries);
        var importable = i.SteamAppIds.Count > 0 ? WantToRead.InstalledNotImported(i, Installed(), _host.LibraryEntries) : new List<int>();
        var lines = new List<string>();
        foreach (var m in matches)
        {
            string how = m.Kind switch { WantLinkKind.VndbLink => "linked to this VNDB work", WantLinkKind.SteamAppId => "the Steam release VNDB lists", _ => "you connected it" };
            lines.Add($"{m.Title}{(m.Edition is { Length: > 0 } ed ? $" ({ed})" : "")}: {how}.");
            var id = m.EntryId;
            LibraryActions.Children.Add(ActionButton($"Open {m.Title}{(m.Edition is { Length: > 0 } e2 ? $" ({e2})" : "")}", "", "open", () => { Close(); _host.OpenLibraryEntry(id, "Want to read"); }, accent: true));
        }
        foreach (var app in importable)
        {
            lines.Add($"Installed on Steam (AppID {app}) but not in VN Library yet.");
            LibraryActions.Children.Add(ActionButton($"Import from Steam (AppID {app})…", "", "import", () => ImportSteam(app), accent: matches.Count == 0));
        }
        if (matches.Count == 0 && importable.Count == 0)
            lines.Add(i.SteamAppIds.Count > 0 ? "Not in your library, and no installed Steam copy was found." : "Not in your library.");
        LibraryActions.Children.Add(ActionButton("Choose game executable…", "", "local", () => AddLocal(), accent: false,
            tip: "For a copy you have outside Steam: the normal Add local edition flow, with this title and VNDB link filled in"));
        if (matches.Count > 0) lines.Add("It's in your library now. Keep it here, or remove it from Want to read.");
        LibraryText.Text = string.Join("\n", lines);
    }

    private Button ActionButton(string text, string glyph, string tag, Action run, bool accent, string? tip = null)
    {
        var b = new Button
        {
            Style = (Style)FindResource(accent ? "AccentButton" : "SecondaryButton"), Tag = tag, Margin = new Thickness(0, 0, 8, 8), ToolTip = tip,
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children =
                {
                    new TextBlock { Style = (Style)FindResource("Icon"), Text = glyph, FontSize = 13, Margin = new Thickness(0, 1, 8, 0) },
                    new TextBlock { Text = text },
                },
            },
        };
        b.Click += (_, _) => run();
        System.Windows.Automation.AutomationProperties.SetName(b, text);
        return b;
    }

    private void ImportSteam(int appId)
    {
        if (_current is not { } r) return;
        var vnId = r.Item.VnId;
        Log.Info($"Want to read: import from Steam requested for {vnId} (AppID {appId})");
        var ids = _host.ImportFromSteam(appId, this);
        foreach (var id in ids) Wishlist.Link(vnId, id);
        _installed = null;
        Reload(vnId);
        StatusText.Text = ids.Count > 0 ? $"“{r.Item.Title}” is in your library. Keep it in Want to read or remove it." : "Nothing was imported.";
        FocusFirstLibraryAction();
    }

    private void AddLocal()
    {
        if (_current is not { } r) return;
        var vnId = r.Item.VnId;
        var id = _host.AddLocalEdition(r.Item, this);
        if (id is Guid g) Wishlist.Link(vnId, g);
        Reload(vnId);
        StatusText.Text = id is null ? "No edition was added." : $"Added a local edition of “{r.Item.Title}”. Keep it in Want to read or remove it.";
        FocusFirstLibraryAction();
    }

    private void FocusFirstLibraryAction() =>
        Dispatcher.BeginInvoke(() => { if (LibraryActions.Children.OfType<Button>().FirstOrDefault() is { } b) PadNavigator.SetFocus(b); }, System.Windows.Threading.DispatcherPriority.Loaded);

    // ---------- v1.22 Update from VNDB: visible progress and result, one request per work ----------

    /// <summary>The last result per work (busy while its request runs). The button shows the current work's state.</summary>
    private readonly Dictionary<string, (WantRefreshOutcome Outcome, string? Error)> _refresh = new();
    private System.Windows.Media.Animation.DoubleAnimation? _spin;

    private async Task Fetch(WantRow r, bool auto)
    {
        string id = r.Item.VnId, title = r.Item.Title;
        if (_refresh.TryGetValue(id, out var st) && st.Outcome == WantRefreshOutcome.Busy)
        {
            Log.Info($"Want to read: update for {id} already running; press ignored");
            return; // the spinner is already showing; focus stays on the button
        }
        if (Wishlist.IsFetching(id))
        {
            // Started elsewhere (Discover fetches details right after Save): show it as running here too, until it ends.
            Log.Info($"Want to read: details for {id} are being fetched (started elsewhere); showing progress");
            _refresh[id] = (WantRefreshOutcome.Busy, null);
            PaintRefresh();
            StatusText.Text = WantRefresh.StatusText(WantRefreshOutcome.Busy, title, null);
            while (Wishlist.IsFetching(id) && IsLoaded) await Task.Delay(250);
            _refresh.Remove(id);
            if (!IsLoaded) return;
            bool got = Wishlist.Get(id)?.DetailsUtc is not null;
            StatusText.Text = got ? $"Details for “{title}” saved for offline browsing." : "Offline or VNDB unavailable: showing what was saved. Use Update from VNDB to try again.";
            PaintRefresh();
            return;
        }
        _refresh[id] = (WantRefreshOutcome.Busy, null);
        PaintRefresh();
        StatusText.Text = WantRefresh.StatusText(WantRefreshOutcome.Busy, title, null);
        Log.Info($"Want to read: update from VNDB for {id} started ({(auto ? "first view" : "button")})");
        var (outcome, item, error) = await Wishlist.RefreshAsync(id);
        if (outcome == WantRefreshOutcome.Busy) outcome = WantRefreshOutcome.Failed; // started elsewhere meanwhile; treat as not done here
        _refresh[id] = (outcome, error);
        Log.Info($"Want to read: update for {id} finished: {outcome}{(error is null ? "" : $" ({error})")}");
        if (!IsLoaded) return;
        // A fresh first view that failed offline is not an error the user asked for: say so quietly.
        StatusText.Text = auto && outcome == WantRefreshOutcome.Failed ? "Offline or VNDB unavailable: showing what was saved. Use Update from VNDB to try again."
            : WantRefresh.StatusText(outcome, item?.Title ?? title, error);
        if (auto && outcome == WantRefreshOutcome.Failed) _refresh.Remove(id);
        PaintRefresh();
        // "Updated" / "Already up to date" return to the normal label after a moment; a failure keeps "Retry update".
        if (outcome is WantRefreshOutcome.Updated or WantRefreshOutcome.AlreadyUpToDate)
        {
            var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            t.Tick += (_, _) =>
            {
                t.Stop();
                if (_refresh.TryGetValue(id, out var now) && now.Outcome == outcome) { _refresh.Remove(id); if (IsLoaded) PaintRefresh(); }
            };
            t.Start();
        }
    }

    /// <summary>The button for the shown work: spinner + "Updating…", then "Updated" / "Already up to date" / "Retry update".
    /// Its size and focus never change (it stays enabled; a press while busy is ignored).</summary>
    private void PaintRefresh()
    {
        WantRefreshOutcome? o = _current is { } r && _refresh.TryGetValue(r.Item.VnId, out var st) ? st.Outcome : null;
        bool busy = o == WantRefreshOutcome.Busy;
        RefreshText.Text = WantRefresh.ButtonText(o);
        RefreshIcon.Text = o switch { WantRefreshOutcome.Updated or WantRefreshOutcome.AlreadyUpToDate => "", WantRefreshOutcome.Failed => "", _ => "" };
        RefreshIcon.Foreground = o switch
        {
            WantRefreshOutcome.Updated or WantRefreshOutcome.AlreadyUpToDate => (Brush)FindResource("OkBrush"),
            WantRefreshOutcome.Failed => (Brush)FindResource("WarnBrush"),
            _ => (Brush)FindResource("TextBrush"),
        };
        RefreshIcon.Visibility = busy ? Visibility.Collapsed : Visibility.Visible;
        RefreshSpinner.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        System.Windows.Automation.AutomationProperties.SetName(RefreshButton, busy ? "Updating from VNDB" : o == WantRefreshOutcome.Failed ? "Retry update from VNDB" : "Update details from VNDB");
        RefreshButton.ToolTip = busy ? "Updating… (already running for this work)" : o == WantRefreshOutcome.Failed ? "The last update failed. Press to try again." : null;
        if (busy && _spin is null)
        {
            _spin = new System.Windows.Media.Animation.DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(900)) { RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever };
            RefreshSpin.BeginAnimation(RotateTransform.AngleProperty, _spin);
        }
        else if (!busy && _spin is not null)
        {
            _spin = null;
            RefreshSpin.BeginAnimation(RotateTransform.AngleProperty, null);
        }
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) { if (_current is { } r) await Fetch(r, auto: false); }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (_current is not { } r) return;
        int index = _rows.IndexOf(r);
        Wishlist.Remove(r.Item.VnId, "Want to read");
        var next = _rows.Where(x => x != r).ElementAtOrDefault(Math.Max(0, Math.Min(index, _rows.Count - 2)));
        Reload(next?.Item.VnId);
        StatusText.Text = $"Removed “{r.Item.Title}” from Want to read.";
        Dispatcher.BeginInvoke(() => { if (_current is not null && ItemButton(_current) is { } b) PadNavigator.SetFocus(b); else PadNavigator.SetFocus(_rows.Count == 0 ? EmptyDiscoverButton : CloseButton); },
            System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>Opening a page is always an explicit action: only store.steampowered.com and vndb.org.</summary>
    private void Steam_Click(object sender, RoutedEventArgs e)
    {
        if (_current?.Item.SteamAppIds.FirstOrDefault() is int app and > 0) OpenUrl(WantToRead.SteamStoreUrl(app), "store.steampowered.com");
    }

    private void Vndb_Click(object sender, RoutedEventArgs e)
    {
        if (_current is { } r) OpenUrl(r.Item.VndbUrl, "vndb.org");
    }

    private static void OpenUrl(string url, string host)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != "https" || u.Host != host) return;
        Log.Info($"Want to read: opening {u.AbsoluteUri}");
        try { Process.Start(new ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true })?.Dispose(); } catch (Exception ex) { Log.Warn(ex.Message); }
    }

    private void Discover_Click(object sender, RoutedEventArgs e) { DiscoverRequested = true; Close(); }
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private Button? ItemButton(WantRow r) =>
        ItemsList.ItemContainerGenerator.ContainerFromItem(r) is DependencyObject c ? PadNavigator.Collect(c, null).OfType<Button>().FirstOrDefault() : null;

    public ScrollViewer? PadScrollTarget() => DetailScroll.Visibility == Visibility.Visible ? DetailScroll : null;

    /// <summary>Controller rules (see the class summary).</summary>
    public bool HandlePad(NavCommand cmd)
    {
        var f = PadNavigator.FocusOf(this) as FrameworkElement;
        bool inList = f is not null && ItemsList.IsAncestorOf(f);
        bool inDetail = f is not null && DetailScroll.IsAncestorOf(f);
        switch (cmd)
        {
            case NavCommand.PrevTab when TabMode:
                Log.Info("Want to read: LB → Continue");
                ClosedByPrevTab = true;
                Close();
                return true;
            case NavCommand.NextTab when TabMode:
                return true; // the last tab
            case NavCommand.Back when inDetail:
                if (_current is not null && ItemButton(_current) is { } back) { PadNavigator.SetFocus(back); return true; }
                return false;
            case NavCommand.Accept when inList:
                if (f!.DataContext is WantRow r) Show(r);
                return true;
            case NavCommand.Right when inList:
                if (FirstDetailControl() is { } first) { PadNavigator.SetFocus(first); DetailScroll.ScrollToTop(); }
                return true;
            case NavCommand.Up or NavCommand.Down when inList:
            {
                var moved = PadNavigator.Move(this, cmd, fe => !ItemsList.IsAncestorOf(fe), (sv, d) => { if (d == NavCommand.Up) sv.LineUp(); else sv.LineDown(); });
                if (moved?.DataContext is WantRow mr) { Show(mr); moved.BringIntoView(); }
                return true;
            }
            case NavCommand.Up or NavCommand.Down or NavCommand.Left or NavCommand.Right when inDetail:
            {
                var moved = PadNavigator.Move(DetailScroll, cmd, null, (sv, d) => { if (d == NavCommand.Up) sv.LineUp(); else sv.LineDown(); }, rowFirst: true);
                if (moved is null && cmd == NavCommand.Left && _current is not null && ItemButton(_current) is { } li) PadNavigator.SetFocus(li);
                else if (moved is null && cmd == NavCommand.Down) PadNavigator.SetFocus(CloseButton);
                else moved?.BringIntoView(new Rect(-12, -16, moved.ActualWidth + 24, moved.ActualHeight + 32));
                return true;
            }
        }
        return false;
    }

    private FrameworkElement? FirstDetailControl() =>
        PadNavigator.Collect(Detail, null).FirstOrDefault(c => c.IsVisible);
}
