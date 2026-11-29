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

/// <summary>What the user chose. <see cref="CoverDownload"/> is a temporary file the Edit window imports on Save.</summary>
public sealed record VndbLinkResult(string VnId, string? ReleaseId, VndbDetails Details, string? CoverDownload, bool ApplyTitle, bool ApplyCover);

public sealed class VnItem
{
    public required VndbVn Vn { get; init; }
    public string Title => Vn.Title;
    public string? AltTitle => Vn.AltTitle;
    public string Meta => $"{Vn.Id}{(string.IsNullOrEmpty(Vn.Released) ? "" : " · " + Vn.Released)}{(Vn.Languages.Count > 0 ? " · " + string.Join(", ", Vn.Languages.Take(6)) : "")}";
    public ImageSource? Thumb { get; init; }
}

public sealed class ReleaseItem
{
    public VndbRelease? Release { get; init; }
    public bool SteamMatch { get; init; }
    public string Title => Release?.Title ?? "Work only (no specific release)";
    public string Meta => Release is null
        ? "Link just the work. Languages are shown as the work's known availability, not this edition's."
        : $"{Release.Id} · {(string.IsNullOrEmpty(Release.Released) ? "date unknown" : Release.Released)} · " +
          $"{string.Join(", ", Release.Languages.Select(l => l.Code + (l.Mtl ? " (MTL)" : "")))}" +
          (Release.Platforms.Count > 0 ? $" · {string.Join(", ", Release.Platforms)}" : "");
}

public partial class VndbWindow : Window
{
    private readonly LibraryEntry _entry;
    private CancellationTokenSource _cts = new();
    private readonly Dictionary<string, VndbVn> _full = new();
    private Func<Task>? _retry;
    private int _previewVersion;
    private bool _programmatic; // selection set from code: don't start another lookup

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
                        "Your description, banner and background are never replaced; refreshing later updates only VNDB's cached details.";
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
        finally { if (!ct.IsCancellationRequested) SearchButton.IsEnabled = true; }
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
                await LoadReleasesAsync(vn, ct, preselect: _entry.VndbReleaseId);
                SetBanner($"Currently linked to {vn.Id}{(_entry.VndbReleaseId is null ? " (work only)" : $" · {_entry.VndbReleaseId}")}. Pick another work or release, or search.");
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

    private async Task MatchSteamAsync(int appId, CancellationToken ct)
    {
        var releases = await Api.ReleasesBySteamAppIdAsync(appId, ct);
        var m = VndbMatcher.ClassifySteam(appId, releases);
        if (m.Status == SteamMatchStatus.None)
        {
            await SearchCoreAsync(QueryBox.Text, ct, $"No VNDB release links to Steam AppID {appId}, so this is a title search. ");
            return;
        }
        var vnIds = m.Candidates.Select(c => c.VnId).Distinct().ToList();
        var vns = new List<VndbVn>();
        foreach (var id in vnIds)
            if (await Api.GetVnAsync(id, ct) is { } vn) { _full[vn.Id] = vn; vns.Add(vn); }
        ShowVns(vns);
        var first = m.Candidates[0];
        // Unique: preselect the matched release. Ambiguous: start on "Work only" so the user picks deliberately.
        bool unique = m.Status == SteamMatchStatus.Unique;
        if (vns.FirstOrDefault(v => v.Id == first.VnId) is { } fv) await LoadReleasesAsync(fv, ct, preselect: unique ? first.Release.Id : null, autoPickSteam: unique);
        SetBanner(m.Status == SteamMatchStatus.Unique
            ? $"Matched by Steam AppID {appId}: release {first.Release.Id} of {first.VnId}. Check the preview, then Link."
            : $"{m.Candidates.Count} VNDB entries link to Steam AppID {appId} ({string.Join(", ", m.Candidates.Select(c => $"{c.VnId}/{c.Release.Id}"))}). Choose the right work and release.");
    }

    private async Task SearchAsync() =>
        await Guard(ct => SearchCoreAsync(QueryBox.Text, ct), $"Searching VNDB for “{QueryBox.Text.Trim()}”…");

    private async Task SearchCoreAsync(string query, CancellationToken ct, string prefix = "")
    {
        var vns = await Api.SearchVnsAsync(query, ct);
        ShowVns(vns);
        ReleaseList.ItemsSource = null;
        ShowPreview();
        if (vns.Count > 0) await LoadReleasesAsync(vns[0], ct, preselect: null);
        SetBanner(prefix + (vns.Count == 0 ? $"Nothing on VNDB matches “{query.Trim()}”. Try the original or romanized title, or a VNDB id (v1234)." :
                  $"{vns.Count} result{(vns.Count == 1 ? "" : "s")}. Choose the work, then the release that matches this edition."));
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

    private async void VnList_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_programmatic || VnList.SelectedItem is not VnItem item) return;
        await Guard(async ct =>
        {
            await LoadReleasesAsync(item.Vn, ct, preselect: null);
            SetBanner($"Choose the release for this edition, or “Work only”.");
        }, $"Loading releases of {item.Vn.Id}…");
    }

    private async Task LoadReleasesAsync(VndbVn vn, CancellationToken ct, string? preselect, bool autoPickSteam = true)
    {
        if (!_full.ContainsKey(vn.Id) && await Api.GetVnAsync(vn.Id, ct) is { } full) _full[vn.Id] = full;
        var releases = await Api.ReleasesForVnAsync(vn.Id, ct);
        int? appId = _entry.SteamAppId;
        var items = new List<ReleaseItem> { new() };
        items.AddRange(releases
            .OrderByDescending(r => appId is int a && r.SteamAppIds.Contains(a))
            .ThenBy(r => r.Released ?? "9999")
            .Select(r => new ReleaseItem { Release = r, SteamMatch = appId is int a && r.SteamAppIds.Contains(a) }));
        if (VnList.ItemsSource is IEnumerable<VnItem> list && list.FirstOrDefault(i => i.Vn.Id == vn.Id) is { } sel && VnList.SelectedItem != sel)
        {
            _programmatic = true;
            try { VnList.SelectedItem = sel; } finally { _programmatic = false; }
        }
        ReleaseList.ItemsSource = items;
        var pick = items.FirstOrDefault(i => preselect is not null && i.Release?.Id == preselect)
                   ?? (autoPickSteam ? items.FirstOrDefault(i => i.SteamMatch) : null)
                   ?? items[0]; // no automatic guess: "Work only" until the user picks a release
        ReleaseList.SelectedItem = pick;
        ShowPreview();
    }

    private void ReleaseList_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e) => ShowPreview();

    private VndbVn? SelectedVn => VnList.SelectedItem is VnItem i ? (_full.TryGetValue(i.Vn.Id, out var f) ? f : i.Vn) : null;
    private ReleaseItem? SelectedRelease => ReleaseList.SelectedItem as ReleaseItem;

    private void ShowPreview()
    {
        int v = ++_previewVersion;
        var vn = SelectedVn;
        var rel = SelectedRelease;
        bool ready = vn is not null && rel is not null && _full.ContainsKey(vn.Id);
        LinkButton.IsEnabled = ready;
        LinkButton.Content = rel?.Release is null ? "Link work" : "Link work + release";
        Preview.Visibility = vn is null ? Visibility.Collapsed : Visibility.Visible;
        if (vn is null) return;
        PreviewTitle.Text = vn.Title;
        PreviewAlt.Text = vn.AltTitle ?? "";
        PreviewRelease.Text = rel?.Release is { } r ? $"Release: {r.Title} ({r.Id})" : "Work only: no specific release";
        PreviewDate.Text = (rel?.Release?.Released ?? vn.Released) is { Length: > 0 } d && d != "tba" ? $"Released {d}" : "";
        PreviewLangs.Text = rel?.Release is { } rr
            ? "Text languages of this release: " + string.Join(", ", rr.Languages.Select(l => LanguageNames.Display(l.Code) + (l.Mtl ? " (machine translation)" : "")))
            : "Known languages for the work (work-level availability, not specific to this edition): " + string.Join(", ", vn.Languages.Select(LanguageNames.Display));
        var desc = VndbText.Clean(vn.Description);
        PreviewDesc.Text = desc.Length == 0 ? (ready ? "VNDB has no description for this work." : "Loading…") : desc;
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

    private async void Link_Click(object sender, RoutedEventArgs e)
    {
        var vn = SelectedVn;
        var rel = SelectedRelease;
        if (vn is null || rel is null) return;
        LinkButton.IsEnabled = false;
        bool ok = await Guard(async ct =>
        {
            string? cover = null;
            if (UseCoverCheck.IsChecked == true || _entry.CoverFile is null)
            {
                // Cache the cover locally (used when the edition has no cover of its own). Skipped for flagged covers.
                if (vn.Image is { IsSensitive: false } img)
                {
                    var dl = Path.Combine(App.Services.Store.DownloadsDir, $"vndbcover-{Guid.NewGuid():N}{Path.GetExtension(new Uri(img.Url).AbsolutePath)}");
                    await Api.DownloadAsync(img.Url, dl, ct);
                    cover = dl;
                }
            }
            var details = VndbMatcher.BuildDetails(vn, rel.Release, coverFile: null, DateTime.UtcNow);
            Result = new VndbLinkResult(vn.Id, rel.Release?.Id, details, cover, UseTitleCheck.IsChecked == true, UseCoverCheck.IsChecked == true && cover is not null);
            Log.Info($"VNDB link chosen for '{_entry.Title}': {vn.Id} / {rel.Release?.Id ?? "work only"}");
        }, "Downloading details from VNDB…");
        if (ok && Result is not null) DialogResult = true;
        else LinkButton.IsEnabled = true;
    }
}
