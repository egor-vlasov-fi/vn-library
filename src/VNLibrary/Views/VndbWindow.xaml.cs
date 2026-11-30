using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VNLibrary.Core;
using VNLibrary.Core.Models;
using VNLibrary.Core.Vndb;
using VNLibrary.Services;

namespace VNLibrary.Views;

public sealed class VnItem
{
    public required VndbVn Vn { get; init; }
    public string Title => Vn.Title;
    public string? AltTitle => Vn.AltTitle;
    public string Meta => $"{Vn.Id}{(string.IsNullOrEmpty(Vn.Released) ? "" : " · " + ReleaseInfo.FormatDate(Vn.Released))}" +
                          (Vn.Languages.Count > 0 ? " · " + string.Join(", ", LanguageOrder.Order(Vn.Languages).Take(5)) + (Vn.Languages.Count > 5 ? "…" : "") : "");
    public ImageSource? Thumb { get; init; }
}

public sealed class ReleaseItem
{
    public required VndbRelease Release { get; init; }
    public bool SteamMatch { get; init; }
    public string Id => Release.Id;
    public string Title => string.IsNullOrWhiteSpace(Release.AltTitle) || Release.AltTitle == Release.Title ? Release.Title : $"{Release.Title}  ·  {Release.AltTitle}";
    /// <summary>Platform, languages, date and flags, so similarly named releases can be told apart.</summary>
    public string Facts => ReleaseInfo.Describe(Release);
}

/// <summary>
/// Link an edition to VNDB. The default is the visual novel itself: search, pick the work, Link. Choosing a specific
/// release is an optional advanced step. Only VNDB fields change (see <see cref="VndbLink"/>).
/// </summary>
public partial class VndbWindow : Window
{
    private readonly LibraryEntry _entry;
    private CancellationTokenSource _cts = new();
    private readonly Dictionary<string, VndbVn> _full = new();
    private readonly Dictionary<string, List<VndbRelease>> _releases = new();
    private Func<Task>? _retry;
    private bool _programmatic; // selection set from code: don't start another lookup
    private string? _preselectRelease;

    public VndbLinkResult? Result { get; private set; }

    public VndbWindow(LibraryEntry entry)
    {
        InitializeComponent();
        DarkWindow.Apply(this);
        _entry = entry;
        SubHeading.Text = string.IsNullOrWhiteSpace(entry.Edition) ? entry.Title : $"{entry.Title} · {entry.Edition}";
        QueryBox.Text = entry.Title;
        bool hasCover = entry.CoverFile is not null;
        UseCoverCheck.IsChecked = !hasCover;
        KeepHint.Text = (hasCover ? "Your own cover is kept unless you tick “Use the VNDB cover”. " : "") +
                        "Your description, banner, background and launch settings are never replaced.";
        if (entry.VndbId is not null)
        {
            CurrentLinkBar.Visibility = Visibility.Visible;
            CurrentLinkText.Text = entry.VndbReleaseId is null
                ? $"Currently linked to the visual novel itself ({entry.VndbId}{(entry.Vndb?.Title is { Length: > 0 } t ? $", {t}" : "")})."
                : $"Currently linked to one specific release: {VndbLink.Describe(entry)} of {entry.VndbId}{(entry.Vndb?.ReleaseTitle is { Length: > 0 } rt ? $" (“{rt}”)" : "")}.";
            WorkOnlyButton.Visibility = entry.VndbReleaseId is null ? Visibility.Collapsed : Visibility.Visible;
        }
        Loaded += async (_, _) => await StartAsync();
        Closed += (_, _) => _cts.Cancel();
    }

    private VndbClient Api => App.Services.Vndb;

    private void SetBanner(string text, bool error = false, Func<Task>? retry = null)
    {
        BannerText.Text = text;
        BannerText.Foreground = (Brush)FindResource(error ? "DangerBrush" : "TextBrush");
        _retry = retry;
        RetryButton.Visibility = retry is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private CancellationToken NewToken()
    {
        _cts.Cancel();
        _cts = new CancellationTokenSource();
        return _cts.Token;
    }

    /// <summary>Run a VNDB call; errors (offline, timeout, rate limit) go to the banner with Retry. Nothing blocks the UI.</summary>
    private async Task<bool> Guard(Func<CancellationToken, Task> work, string busy)
    {
        var ct = NewToken();
        SetBanner(busy);
        SearchButton.IsEnabled = false;
        try { await work(ct); return true; }
        catch (OperationCanceledException) { return false; }
        catch (VndbException ex) { SetBanner(ex.Message, error: true, retry: () => Guard(work, busy)); return false; }
        finally { if (!ct.IsCancellationRequested) SearchButton.IsEnabled = true; UpdateLinkButton(); }
    }

    private async Task StartAsync()
    {
        if (!string.IsNullOrEmpty(_entry.VndbId))
        {
            await Guard(async ct =>
            {
                var vn = await Api.GetVnAsync(_entry.VndbId!, ct);
                if (vn is null) { SetBanner($"{_entry.VndbId} wasn't found on VNDB any more. Search below."); return; }
                _full[vn.Id] = vn;
                ShowVns([vn]);
                if (_entry.VndbReleaseId is not null)
                {
                    // Keep the existing choice visible: the release picker opens with it selected.
                    _preselectRelease = _entry.VndbReleaseId;
                    _programmatic = true;
                    try { AdvancedToggle.IsChecked = true; } finally { _programmatic = false; }
                    await LoadReleasesAsync(vn, ct);
                }
                ShowPreview();
                SetBanner(_entry.VndbReleaseId is null
                    ? "Linked to this visual novel. Search to pick a different one, or press Link to refresh its details."
                    : "This edition is linked to one release. “Link the work itself instead” switches to the visual novel and keeps everything else.");
            }, "Loading the current VNDB link…");
            return;
        }
        if (_entry.Source == EntrySource.Steam && _entry.SteamAppId is int appId)
        {
            await Guard(ct => MatchSteamAsync(appId, ct), $"Looking up Steam AppID {appId} on VNDB…");
            return;
        }
        await SearchAsync();
    }

    /// <summary>Steam editions: the AppID identifies the work. The work itself stays the default link.</summary>
    private async Task MatchSteamAsync(int appId, CancellationToken ct)
    {
        var releases = await Api.ReleasesBySteamAppIdAsync(appId, ct);
        var m = VndbMatcher.ClassifySteam(appId, releases);
        if (m.Status == SteamMatchStatus.None)
        {
            await SearchCoreAsync(QueryBox.Text, ct, $"No VNDB release links to Steam AppID {appId}, so this is a title search. ");
            return;
        }
        var vns = new List<VndbVn>();
        foreach (var id in m.Candidates.Select(c => c.VnId).Distinct())
            if (await Api.GetVnAsync(id, ct) is { } vn) { _full[vn.Id] = vn; vns.Add(vn); }
        ShowVns(vns);
        ShowPreview();
        SetBanner(vns.Count == 1
            ? $"Found by Steam AppID {appId}: {vns[0].Title} ({vns[0].Id}). Press “Link this visual novel”. The Steam release is available under the advanced option."
            : $"{vns.Count} visual novels link to Steam AppID {appId} (a bundle?). Choose the right one, then Link.");
    }

    private async Task SearchAsync() =>
        await Guard(ct => SearchCoreAsync(QueryBox.Text, ct), $"Searching VNDB for “{QueryBox.Text.Trim()}”…");

    private async Task SearchCoreAsync(string query, CancellationToken ct, string prefix = "")
    {
        var vns = await Api.SearchVnsAsync(query, ct);
        _programmatic = true;
        try { VnList.SelectedIndex = -1; } finally { _programmatic = false; }
        ShowVns(vns);
        if (vns.Count > 0) await EnsureFullAsync(vns[0], ct);
        ShowPreview();
        SetBanner(prefix + (vns.Count == 0 ? $"Nothing on VNDB matches “{query.Trim()}”. Try the original or romanized title, or a VNDB id (v1234)." :
                  $"{vns.Count} result{(vns.Count == 1 ? "" : "s")}. Select the visual novel, then press “Link this visual novel”."));
    }

    private void ShowVns(IEnumerable<VndbVn> vns)
    {
        _programmatic = true;
        try
        {
            VnList.ItemsSource = vns.Select(v => new VnItem { Vn = v, Thumb = Thumb(v.Image) }).ToList();
            if (VnList.Items.Count > 0 && VnList.SelectedIndex < 0) VnList.SelectedIndex = 0;
        }
        finally { _programmatic = false; }
    }

    private static ImageSource? Thumb(VndbImage? img, int width = 80)
    {
        if (img is null || img.IsSensitive) return null;
        try
        {
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.UriSource = new Uri(img.Url);
            bi.DecodePixelWidth = width;
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.EndInit(); // downloads asynchronously
            return bi;
        }
        catch { return null; }
    }

    private async Task EnsureFullAsync(VndbVn vn, CancellationToken ct)
    {
        if (!_full.ContainsKey(vn.Id) && await Api.GetVnAsync(vn.Id, ct) is { } full) _full[vn.Id] = full;
    }

    private async void VnList_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_programmatic || VnList.SelectedItem is not VnItem item) return;
        ReleaseList.ItemsSource = null;
        ShowPreview();
        await Guard(async ct =>
        {
            await EnsureFullAsync(item.Vn, ct);
            if (AdvancedToggle.IsChecked == true) await LoadReleasesAsync(item.Vn, ct);
            ShowPreview();
            SetBanner(AdvancedToggle.IsChecked == true ? "Pick the release that matches this edition." : "Press “Link this visual novel” to link it.");
        }, $"Loading {item.Vn.Id}…");
    }

    private async void VnList_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (LinkButton.IsEnabled && AdvancedToggle.IsChecked != true) await LinkAsync();
    }

    private async void Advanced_Changed(object sender, RoutedEventArgs e)
    {
        bool on = AdvancedToggle.IsChecked == true;
        ReleasePanel.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        DescScroll.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        UpdateLinkButton();
        if (_programmatic || !on || SelectedVn is not { } vn) return;
        await Guard(ct => LoadReleasesAsync(vn, ct), $"Loading releases of {vn.Id}…");
        SetBanner("Pick the release that matches this edition. Windows releases in English or Russian are listed first.");
    }

    private async Task LoadReleasesAsync(VndbVn vn, CancellationToken ct)
    {
        if (!_releases.TryGetValue(vn.Id, out var list))
        {
            list = await Api.ReleasesForVnAsync(vn.Id, ct);
            _releases[vn.Id] = list;
        }
        int? appId = _entry.SteamAppId;
        var items = ReleaseInfo.Rank(list, appId)
            .Select(r => new ReleaseItem { Release = r, SteamMatch = appId is int a && r.SteamAppIds.Contains(a) })
            .ToList();
        ReleaseList.ItemsSource = items;
        ReleaseList.SelectedItem = items.FirstOrDefault(i => i.Release.Id == _preselectRelease);
        ReleaseHint.Text = items.Count == 0
            ? "VNDB lists no releases for this work. Turn this off to link the work itself."
            : $"{items.Count} release{(items.Count == 1 ? "" : "s")}. Windows releases in English or Russian are listed first.";
        _preselectRelease = null;
        UpdateLinkButton();
    }

    private void ReleaseList_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e) => UpdateLinkButton();

    private VndbVn? SelectedVn => VnList.SelectedItem is VnItem i ? (_full.TryGetValue(i.Vn.Id, out var f) ? f : i.Vn) : null;
    private VndbRelease? SelectedRelease => AdvancedToggle.IsChecked == true ? (ReleaseList.SelectedItem as ReleaseItem)?.Release : null;

    private void UpdateLinkButton()
    {
        var vn = SelectedVn;
        bool advanced = AdvancedToggle.IsChecked == true;
        bool ready = vn is not null && _full.ContainsKey(vn.Id) && (!advanced || SelectedRelease is not null);
        LinkButton.IsEnabled = ready;
        LinkButton.Content = advanced ? "Link this release" : "Link this visual novel";
        FooterHint.Text = advanced
            ? "Advanced: the edition is linked to one release; languages then come from that release."
            : "Links the visual novel itself. Languages shown are those available for the work. Details are cached for offline use.";
    }

    private void ShowPreview()
    {
        var vn = SelectedVn;
        Preview.Visibility = vn is null ? Visibility.Collapsed : Visibility.Visible;
        UpdateLinkButton();
        if (vn is null) return;
        bool loaded = _full.ContainsKey(vn.Id);
        PreviewTitle.Text = vn.Title;
        PreviewAlt.Text = vn.AltTitle ?? "";
        PreviewDate.Text = vn.Released is { Length: > 0 } d && d != "tba" ? $"First released {ReleaseInfo.FormatDate(d)} · {vn.Id}" : vn.Id;
        var langs = LanguageOrder.DisplayNames(vn.Languages);
        PreviewLangs.Text = langs.Count == 0 ? "VNDB lists no languages for this work." : string.Join("  ·  ", langs);
        var desc = VndbText.Clean(vn.Description);
        PreviewDesc.Text = desc.Length == 0 ? (loaded ? "VNDB has no description for this work." : "Loading…") : desc;
        PreviewCoverHidden.Visibility = vn.Image?.IsSensitive == true ? Visibility.Visible : Visibility.Collapsed;
        PreviewCover.Source = Thumb(vn.Image, 300);
        if (vn.Image?.IsSensitive == true) UseCoverCheck.IsChecked = false;
    }

    private async void Search_Click(object sender, RoutedEventArgs e) => await SearchAsync();

    private async void QueryBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { e.Handled = true; await SearchAsync(); }
    }

    private async void Retry_Click(object sender, RoutedEventArgs e) { if (_retry is not null) await _retry(); }

    /// <summary>Switch a mistaken release link to the work itself (same visual novel), in one step.</summary>
    private async void WorkOnly_Click(object sender, RoutedEventArgs e)
    {
        if (_entry.VndbId is null) return;
        if (SelectedVn?.Id != _entry.VndbId)
        {
            ShowVns(_full.TryGetValue(_entry.VndbId, out var cur) ? [cur] : []);
            if (SelectedVn is null) return;
        }
        AdvancedToggle.IsChecked = false;
        await LinkAsync();
    }

    private async void Link_Click(object sender, RoutedEventArgs e) => await LinkAsync();

    private async Task LinkAsync()
    {
        var vn = SelectedVn;
        var rel = SelectedRelease;
        if (vn is null || (AdvancedToggle.IsChecked == true && rel is null)) return;
        LinkButton.IsEnabled = false;
        bool ok = await Guard(async ct =>
        {
            await EnsureFullAsync(vn, ct);
            vn = _full.TryGetValue(vn.Id, out var f) ? f : vn;
            string? cover = null;
            if (UseCoverCheck.IsChecked == true || _entry.CoverFile is null)
            {
                // Cache the cover locally (used when the edition has no cover of its own). Skipped for flagged covers,
                // and when the same work's cover is already cached.
                // (Re-downloading is only needed when the cached cover must replace the user's own cover.)
                bool cached = vn.Id == _entry.VndbId && _entry.Vndb?.CoverFile is not null && !(UseCoverCheck.IsChecked == true && _entry.CoverFile is not null);
                if (vn.Image is { IsSensitive: false } img && !cached)
                {
                    var dl = Path.Combine(App.Services.Store.DownloadsDir, $"vndbcover-{Guid.NewGuid():N}{Path.GetExtension(new Uri(img.Url).AbsolutePath)}");
                    await Api.DownloadAsync(img.Url, dl, ct);
                    cover = dl;
                }
            }
            var details = VndbMatcher.BuildDetails(vn, rel, coverFile: null, DateTime.UtcNow);
            Result = new VndbLinkResult(vn.Id, rel?.Id, details, cover, UseTitleCheck.IsChecked == true, UseCoverCheck.IsChecked == true && cover is not null,
                VndbMatcher.BuildExtras(vn, DateTime.UtcNow));
            Log.Info($"VNDB link chosen for '{_entry.Title}': {vn.Id} / {rel?.Id ?? "work itself"}");
        }, "Downloading details from VNDB…");
        if (ok && Result is not null) DialogResult = true;
        else UpdateLinkButton();
    }
}
