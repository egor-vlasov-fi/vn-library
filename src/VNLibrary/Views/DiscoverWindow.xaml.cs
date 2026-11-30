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
public sealed class DiscoverRow
{
    public required DiscoverResult Result { get; init; }
    public string Title => Result.Vn.Title;
    public string Reason => Result.Reason;
    public bool Owned => Result.Owned;
    public ImageSource? Cover { get; init; }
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
}

/// <summary>
/// v1.19 Phase 4B: Discover on VNDB and More like this. User-initiated only, cancellable, with loading, empty, offline,
/// rate-limit and retry states. The local picker keeps working whatever happens here.
/// </summary>
public partial class DiscoverWindow : Window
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
        else if (_games.Count > 0) { GameBox.SelectedIndex = 0; ModeGame.IsChecked = true; }
        else ModeFilters.IsChecked = true;
        Closed += (_, _) => _cts?.Cancel();
        Loaded += (_, _) =>
        {
            PadNavigator.SetFocus(SearchButton);
            if (referenceVnId is not null) Search_Click(this, new RoutedEventArgs()); // More like this: the user asked already
        };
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
        string? lang = (LangBox.SelectedItem as ComboBoxItem)?.Tag as string is { Length: > 0 } l ? l : null;
        int? length = (LengthBox.SelectedItem as ComboBoxItem)?.Tag is string lt && int.TryParse(lt, out var ln) && ln > 0 ? ln : null;
        var refs = ModeGame.IsChecked == true && GameBox.SelectedItem is DiscoverGame g ? new List<string> { g.VnId }
            : ModeFavorites.IsChecked == true ? _favorites.Take(10).ToList() : new List<string>();
        var tagNames = TagBox.Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).Take(5).ToList();
        if (refs.Count == 0 && tagNames.Count == 0 && lang is null && length is null)
        {
            ShowEmpty("Choose something to go on", "Pick a game or your favorites, or set a language, length or tags.", retry: false);
            return;
        }
        SetBusy(true);
        Results.ItemsSource = null;
        ShowEmpty("Searching VNDB…", "This takes a few seconds.", retry: false);
        var notes = new List<string>();
        try
        {
            var tags = new List<DiscoverTag>();
            foreach (var name in tagNames)
            {
                StatusText.Text = $"Looking up the tag “{name}”…";
                var found = await App.Services.Vndb.SearchTagsAsync(name, ct);
                if (found.FirstOrDefault() is { } t) tags.Add(t); else notes.Add($"no VNDB tag called “{name}”");
            }
            var req = new DiscoverRequest { ReferenceIds = refs, Language = lang, Length = length, Tags = tags, IncludeOwned = OwnedCheck.IsChecked == true, OwnedIds = _owned };
            Log.Info($"Discover: {(refs.Count == 0 ? "filters only" : $"{refs.Count} reference(s) {string.Join(",", refs)}")}, language {lang ?? "any"}, length {length?.ToString() ?? "any"}, tags {string.Join(",", tags.Select(t => t.Id))}, owned {req.IncludeOwned}");
            var (refVns, results, cached) = await Service.RunAsync(req, ct, p => Dispatcher.Invoke(() => StatusText.Text = p));
            if (ct.IsCancellationRequested) return;
            var rows = results.Select(r => MakeRow(r)).ToList();
            Results.ItemsSource = rows;
            string basis = refs.Count == 0 ? "your filters" : refs.Count == 1 ? (refVns.FirstOrDefault()?.Title ?? "the game") : $"{refVns.Count} favorites";
            StatusText.Text = $"{rows.Count} suggestion{(rows.Count == 1 ? "" : "s")} based on {basis}{(cached ? " (from the last few minutes)" : "")}{(notes.Count > 0 ? $"; {string.Join(", ", notes)}" : "")}.";
            if (rows.Count == 0)
                ShowEmpty("No suggestions", "Nothing matched. Try another language or length, fewer tags, or include games you own.", retry: false);
            else EmptyPanel.Visibility = Visibility.Collapsed;
            Log.Info($"Discover: {rows.Count} result(s){(cached ? " (cached)" : "")}");
            if (rows.Count > 0) Dispatcher.BeginInvoke(() => { if (Results.ItemContainerGenerator.ContainerFromIndex(0) is ListBoxItem first) PadNavigator.SetFocus(first); }, System.Windows.Threading.DispatcherPriority.Loaded);
        }
        catch (OperationCanceledException) { ShowEmpty("Search cancelled", "Nothing was changed.", retry: true); }
        catch (VndbException ex)
        {
            Log.Warn($"Discover failed ({ex.Kind}): {ex.Message}");
            string title = ex.Kind switch
            {
                VndbErrorKind.Offline => "VNDB can't be reached",
                VndbErrorKind.RateLimited => "VNDB asked to slow down",
                VndbErrorKind.Timeout => "VNDB didn't answer in time",
                _ => "VNDB couldn't answer",
            };
            ShowEmpty(title, ex.Message + " Pick from my library still works offline.", retry: true);
            StatusText.Text = "";
        }
        finally { if (ReferenceEquals(_cts, cts)) SetBusy(false); }
    }

    private static DiscoverRow MakeRow(DiscoverResult r)
    {
        var v = r.Vn;
        // The app's image rule (VndbImage.IsSensitive): flagged covers are not shown.
        bool hidden = v.ImageSexual >= 1 || v.ImageViolence >= 1.5;
        ImageSource? cover = null;
        string note = (v.ThumbnailUrl ?? v.ImageUrl) is null ? "No cover" : "";
        if (hidden) note = "Cover hidden (content filter)";
        else if ((v.ThumbnailUrl ?? v.ImageUrl) is string url && Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == "https" && u.Host.EndsWith("vndb.org"))
        {
            try
            {
                var bi = new BitmapImage();
                bi.BeginInit(); bi.UriSource = u; bi.DecodePixelWidth = 144; bi.CacheOption = BitmapCacheOption.OnLoad; bi.EndInit();
                cover = bi;
            }
            catch { note = "No cover"; }
        }
        return new DiscoverRow { Result = r, Cover = cover, CoverNote = note };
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

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
