using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using VNLibrary.Core.Models;
using VNLibrary.Core.Vndb;
using VNLibrary.Services;

namespace VNLibrary.ViewModels;

public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Raise([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Raise(name);
        return true;
    }
}

public sealed record DetailRow(string Label, string Value);

public sealed class EntryViewModel : ObservableObject
{
    public LibraryEntry Model { get; private set; }

    public EntryViewModel(LibraryEntry model)
    {
        Model = model;
        LoadArt();
    }

    public override string ToString() => HasEdition ? $"{Title} ({Edition})" : Title;
    public Guid Id => Model.Id;
    public string Title => string.IsNullOrWhiteSpace(Model.Title) ? "Untitled" : Model.Title;
    public string Edition => Model.Edition;
    public bool HasEdition => !string.IsNullOrWhiteSpace(Model.Edition);
    public string Description => Model.EffectiveDescription;
    public bool HasDescription => !string.IsNullOrWhiteSpace(Description);
    /// <summary>Roughly more than six lines in the detail panel: shown collapsed with "Show more".</summary>
    public bool IsLongDescription => Description.Length > 330 || Description.Count(c => c == '\n') >= 4;
    public bool DescriptionFromVndb => string.IsNullOrWhiteSpace(Model.Description) && HasDescription;
    public string? OriginalTitle => Model.Vndb?.OriginalTitle is { Length: > 0 } o && o != Title ? o : null;
    public bool HasOriginalTitle => OriginalTitle is not null;
    public string? Released => Model.Vndb?.Released;

    /// <summary>Language chips: the per-edition override when set, otherwise VNDB's (release or work level).</summary>
    public IReadOnlyList<string> Languages =>
        Model.LanguageOverride is { Count: > 0 } o ? o.Select(LanguageNames.Display).ToList()
        : Model.Vndb?.Languages.Select(l => LanguageNames.Display(l.Code) + (l.Mtl ? " (MTL)" : "")).ToList() ?? new List<string>();
    public bool HasLanguages => Languages.Count > 0 || HasLanguageNote;
    public string LanguagesCaption =>
        Model.LanguageOverride is { Count: > 0 } ? "Set for this edition"
        : Model.Vndb is { LanguagesFromRelease: true } ? $"From VNDB release {Model.VndbReleaseId}"
        : Model.Vndb is { Languages.Count: > 0 } ? "Work-level availability on VNDB (not specific to this edition)"
        : "";
    public bool HasLanguagesCaption => LanguagesCaption.Length > 0;
    public string? LanguageNote => Model.LanguageNote;
    public bool HasLanguageNote => !string.IsNullOrWhiteSpace(Model.LanguageNote);
    public string? VndbUrl => Model.VndbReleaseId is { } r ? VndbUrls.Page(r) : Model.VndbId is { } v ? VndbUrls.Page(v) : null;
    public string VndbLinkText => Model.VndbId is null ? "" : $"vndb.org/{Model.VndbId}{(Model.VndbReleaseId is null ? "" : $" · {Model.VndbReleaseId}")}";
    public bool HasVndb => Model.VndbId is not null;
    public DateTime? LastPlayedUtc => Model.LastPlayedUtc;
    /// <summary>Sort key for Continue Playing (most recent first); never-played sorts last.</summary>
    public DateTime LastPlayedSort => Model.LastPlayedUtc ?? DateTime.MinValue;
    public bool HasBeenPlayed => Model.LastPlayedUtc is not null;
    public string LastPlayedText => Model.LastPlayedUtc is DateTime lp ? $"Played {RelativeTime.Format(lp, DateTime.UtcNow)}" : "Not played yet";
    /// <summary>Edition and source, without repeating "Steam · Steam".</summary>
    public string EditionSourceText => HasEdition && !string.Equals(Edition, SourceLabel, StringComparison.OrdinalIgnoreCase) ? $"{Edition} · {SourceLabel}" : SourceLabel;
    /// <summary>Second line under a poster: edition, plus when it was last played.</summary>
    public string CardMeta
    {
        get
        {
            string ed = HasEdition ? Edition : SourceLabel;
            return Model.LastPlayedUtc is DateTime lp ? $"{ed} · {RelativeTime.Format(lp, DateTime.UtcNow)}" : ed;
        }
    }
    public string ControllerShort => IsSteam
        ? (Model.SteamControllerMode == SteamControllerMode.VnLibrary ? "VN Library mapping" : "Steam Input")
        : Model.RemapperEnabled ? "VN Library mapping" : "Remapper off";

    /// <summary>Called every minute so "5 min ago" labels stay current.</summary>
    public void RefreshTimes() { Raise(nameof(LastPlayedText)); Raise(nameof(CardMeta)); }

    public bool IsSteam => Model.Source == EntrySource.Steam;
    public bool IsLocal => Model.Source == EntrySource.Local;
    public string SourceLabel => IsSteam ? "Steam" : "Local";
    public string? AppIdLabel => IsSteam && Model.SteamAppId is int id ? $"AppID {id}" : null;
    /// <summary>Controller mode shown on the detail card.</summary>
    public string RemapperLabel => IsSteam
        ? (Model.SteamControllerMode == SteamControllerMode.VnLibrary ? "Controller: VN Library" : "Controller: Steam Input")
        : Model.RemapperEnabled ? "Controller: VN Library" : "Controller: remapper off";

    /// <summary>VNDB card: the linked work's title (shown even when the library title differs).</summary>
    public string? VndbTitle => Model.Vndb?.Title is { Length: > 0 } t ? t : Model.VndbId;
    public string? VndbOriginalTitle => Model.Vndb?.OriginalTitle is { Length: > 0 } o && o != VndbTitle ? o : null;
    public IReadOnlyList<DetailRow> VndbFacts
    {
        get
        {
            var rows = new List<DetailRow>();
            if (Model.Vndb is not { } d) return rows;
            if (d.Released is { Length: > 0 } r) rows.Add(new("Released", r));
            rows.Add(new("Release", Model.VndbReleaseId is { } rid ? (d.ReleaseTitle is { Length: > 0 } rt && rt != d.Title ? $"{rt} ({rid})" : rid) : "Work only (no release chosen)"));
            rows.Add(new("Entry", Model.VndbId ?? ""));
            if (d.FetchedUtc != default) rows.Add(new("Cached", d.FetchedUtc.ToLocalTime().ToString("d")));
            return rows;
        }
    }

    /// <summary>Banner framing as shown: the edition's Fit/Fill and focus, or plain centred fill for a cover-derived banner.</summary>
    public ArtFraming? BannerDisplayFraming => BannerFromCover ? null : Model.BannerFraming;
    public bool BannerIsFit => !BannerFromCover && Model.BannerFraming?.Fit == ArtFit.Fit;

    private ImageSource? _cover;
    public ImageSource? Cover { get => _cover; private set => Set(ref _cover, value); }
    private ImageSource? _banner;
    public ImageSource? Banner { get => _banner; private set => Set(ref _banner, value); }
    /// <summary>True when the banner is derived from the cover (shown blurred).</summary>
    private bool _bannerFromCover;
    public bool BannerFromCover
    {
        get => _bannerFromCover;
        private set { if (Set(ref _bannerFromCover, value)) { Raise(nameof(BannerDisplayFraming)); Raise(nameof(BannerIsFit)); } }
    }

    private bool _isRunning;
    public bool IsRunning { get => _isRunning; set => Set(ref _isRunning, value); }
    private bool _remapperRunning;
    public bool RemapperRunning { get => _remapperRunning; set => Set(ref _remapperRunning, value); }
    private string _sessionText = "";
    public string SessionText { get => _sessionText; set => Set(ref _sessionText, value); }

    public IReadOnlyList<DetailRow> Details
    {
        get
        {
            var rows = new List<DetailRow>();
            if (IsSteam)
            {
                if (Model.SteamAppId is int appId) rows.Add(new("AppID", appId.ToString()));
                rows.Add(new("Launch", Model.SteamAppId is int id ? $"Through Steam (steam://run/{id})" : "Through Steam"));
                if (!string.IsNullOrWhiteSpace(Model.SteamInstallDir)) rows.Add(new("Install folder", Model.SteamInstallDir!));
                rows.Add(new("Controller", Model.SteamControllerMode == SteamControllerMode.VnLibrary
                    ? $"VN Library remapper{(Model.SteamInputDisabledConfirmed ? " (Steam Input disabled for this game: confirmed)" : " (asks you to disable Steam Input on first launch)")}"
                    : "Steam Input"));
                if (!string.IsNullOrWhiteSpace(Model.TrackedExeOverride)) rows.Add(new("Game executable", Model.TrackedExeOverride!));
            }
            else
            {
                rows.Add(new("Executable", Model.ExePath ?? "—"));
                rows.Add(new("Working folder", string.IsNullOrWhiteSpace(Model.WorkingDirectory) ? $"{Model.EffectiveWorkingDirectory} (default)" : Model.WorkingDirectory!));
                if (!string.IsNullOrWhiteSpace(Model.Arguments)) rows.Add(new("Arguments", Model.Arguments!));
                if (!string.IsNullOrWhiteSpace(Model.TrackedExeOverride)) rows.Add(new("Also tracks", Model.TrackedExeOverride!));
            }
            if (Released is not null) rows.Add(new("Released", Released));
            if (Model.VndbId is not null) rows.Add(new("VNDB", $"{Model.VndbId}{(Model.VndbReleaseId is null ? " (work only)" : $" · release {Model.VndbReleaseId}")}{(Model.Vndb is { } d && d.FetchedUtc != default ? $" · cached {d.FetchedUtc.ToLocalTime():d}" : "")}"));
            rows.Add(new("Last played", Model.LastPlayedUtc is DateTime lp ? lp.ToLocalTime().ToString("g") : "Never"));
            rows.Add(new("Added", Model.AddedUtc.ToLocalTime().ToString("d")));
            return rows;
        }
    }

    public void Update(LibraryEntry model)
    {
        Model = model;
        Refresh();
    }

    public void Refresh()
    {
        Raise(nameof(Title)); Raise(nameof(Edition)); Raise(nameof(HasEdition)); Raise(nameof(Description)); Raise(nameof(HasDescription)); Raise(nameof(IsLongDescription));
        Raise(nameof(IsSteam)); Raise(nameof(IsLocal)); Raise(nameof(SourceLabel)); Raise(nameof(AppIdLabel)); Raise(nameof(RemapperLabel));
        Raise(nameof(Details));
        foreach (var n in new[] { nameof(DescriptionFromVndb), nameof(OriginalTitle), nameof(HasOriginalTitle), nameof(Released), nameof(Languages), nameof(HasLanguages),
                                  nameof(LanguagesCaption), nameof(HasLanguagesCaption), nameof(LanguageNote), nameof(HasLanguageNote), nameof(VndbUrl), nameof(VndbLinkText), nameof(HasVndb),
                                  nameof(VndbTitle), nameof(VndbOriginalTitle), nameof(VndbFacts), nameof(BannerDisplayFraming), nameof(BannerIsFit),
                                  nameof(LastPlayedUtc), nameof(LastPlayedSort), nameof(HasBeenPlayed), nameof(LastPlayedText), nameof(EditionSourceText), nameof(CardMeta), nameof(ControllerShort) })
            Raise(n);
        LoadArt();
    }

    private int _artVersion;

    private void LoadArt()
    {
        var paths = App.Services.Paths;
        var coverPath = paths.ResolveArt(Model.EffectiveCoverFile);
        var bannerPath = paths.ResolveArt(Model.BannerFile);
        var title = Title; var edition = Edition;
        var coverPh = Art.CoverPlaceholder(title, edition);
        var bannerPh = Art.BannerPlaceholder(title, edition);
        int version = ++_artVersion;

        // Placeholders appear at once; real artwork decodes off the UI thread.
        if (Cover is null || coverPath is null) Cover = coverPh;
        if (Banner is null || (bannerPath is null && coverPath is null)) { Banner = bannerPh; BannerFromCover = false; }
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null) return; // shutting down
        Task.Run(() =>
        {
            var cover = Art.Load(coverPath, 600);
            var banner = Art.Load(bannerPath, 1600);
            dispatcher.BeginInvoke(() =>
            {
                if (version != _artVersion) return;
                Cover = cover ?? coverPh;
                if (banner is not null) { Banner = banner; BannerFromCover = false; }
                else if (cover is not null) { Banner = cover; BannerFromCover = true; }
                else { Banner = bannerPh; BannerFromCover = false; }
            });
        });
    }
}

/// <summary>Rail destinations that change the center column. Settings opens its own window.</summary>
public enum LibraryPage { Library, Continue }

/// <summary>Grid placeholder at the end of the library: opens the Add menu.</summary>
public sealed class AddTileItem
{
    public override string ToString() => "Add a novel";
}

public sealed class MainViewModel : ObservableObject
{
    public ObservableCollection<EntryViewModel> Entries { get; } = new();
    public ICollectionView View { get; }
    public AddTileItem AddTile { get; } = new();

    public MainViewModel()
    {
        View = CollectionViewSource.GetDefaultView(Entries);
        View.Filter = o => o is EntryViewModel e && Matches(e);
        if (View is ICollectionViewLiveShaping live)
        {
            if (live.CanChangeLiveSorting)
            {
                live.LiveSortingProperties.Add(nameof(EntryViewModel.Title));
                live.LiveSortingProperties.Add(nameof(EntryViewModel.Edition));
                live.LiveSortingProperties.Add(nameof(EntryViewModel.LastPlayedSort));
                live.IsLiveSorting = true;
            }
            if (live.CanChangeLiveFiltering)
            {
                live.LiveFilteringProperties.Add(nameof(EntryViewModel.HasBeenPlayed));
                live.IsLiveFiltering = true;
            }
        }
        ApplySort();
        Entries.CollectionChanged += (_, _) => { Raise(nameof(IsEmpty)); UpdateFeatured(); };
    }

    private bool Matches(EntryViewModel e)
    {
        if (Page == LibraryPage.Continue && !e.HasBeenPlayed) return false;
        if (string.IsNullOrWhiteSpace(SearchText)) return true;
        var terms = SearchText.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var hay = $"{e.Title} {e.Edition} {e.SourceLabel} {e.Model.SteamAppId} {e.OriginalTitle} {e.Model.Vndb?.Title} {e.Model.VndbId}";
        return terms.All(t => hay.Contains(t, StringComparison.CurrentCultureIgnoreCase));
    }

    private void ApplySort()
    {
        using (View.DeferRefresh())
        {
            View.SortDescriptions.Clear();
            if (Page == LibraryPage.Continue)
                View.SortDescriptions.Add(new SortDescription(nameof(EntryViewModel.LastPlayedSort), ListSortDirection.Descending));
            View.SortDescriptions.Add(new SortDescription(nameof(EntryViewModel.Title), ListSortDirection.Ascending));
            View.SortDescriptions.Add(new SortDescription(nameof(EntryViewModel.Edition), ListSortDirection.Ascending));
        }
    }

    private LibraryPage _page = LibraryPage.Library;
    public LibraryPage Page
    {
        get => _page;
        set
        {
            if (!Set(ref _page, value)) return;
            ApplySort();
            Raise(nameof(IsLibraryPage)); Raise(nameof(IsContinuePage)); Raise(nameof(PageTitle)); Raise(nameof(SectionTitle));
            RaiseCounts();
        }
    }
    /// <summary>Two-way targets for the rail's radio buttons.</summary>
    public bool IsLibraryPage { get => Page == LibraryPage.Library; set { if (value) Page = LibraryPage.Library; } }
    public bool IsContinuePage { get => Page == LibraryPage.Continue; set { if (value) Page = LibraryPage.Continue; } }
    public string PageTitle => Page == LibraryPage.Continue ? "Continue Playing" : "Library";
    public string SectionTitle => Page == LibraryPage.Continue ? "Recently played" : "All novels";

    private string _searchText = "";
    public string SearchText
    {
        get => _searchText;
        set { if (Set(ref _searchText, value)) { View.Refresh(); RaiseCounts(); Raise(nameof(ShowFeature)); } }
    }

    private EntryViewModel? _featured;
    /// <summary>The Continue Playing edition (last successful launch). Independent of the selection.</summary>
    public EntryViewModel? Featured
    {
        get => _featured;
        private set { if (Set(ref _featured, value)) { Raise(nameof(HasFeatured)); Raise(nameof(ShowFeature)); } }
    }
    public bool HasFeatured => _featured is not null;
    /// <summary>The feature is hidden without launch history and while searching (results come first).</summary>
    public bool ShowFeature => _featured is not null && string.IsNullOrWhiteSpace(SearchText);

    public void UpdateFeatured()
    {
        var pick = ContinuePlaying.Pick(Entries.Select(e => e.Model));
        Featured = pick is null ? null : Entries.FirstOrDefault(e => e.Id == pick.Id);
        RaiseCounts();
    }

    /// <summary>Call after an edition's data changed (played, edited) so filters, sorting and counts follow.</summary>
    public void OnEntryChanged()
    {
        View.Refresh();
        UpdateFeatured();
    }

    private void RaiseCounts()
    {
        Raise(nameof(CountText)); Raise(nameof(NoResults)); Raise(nameof(ShowAddTile)); Raise(nameof(PlayedCount)); Raise(nameof(ContinueEmpty));
        Raise(nameof(LibraryCountBadge)); Raise(nameof(ContinueCountBadge));
    }

    public bool IsEmpty => Entries.Count == 0;
    public bool NoResults => !IsEmpty && View.IsEmpty && !ContinueEmpty;
    public int PlayedCount => Entries.Count(e => e.HasBeenPlayed);
    public string LibraryCountBadge => Entries.Count.ToString();
    public string ContinueCountBadge => PlayedCount.ToString();
    /// <summary>Continue Playing page with nothing launched yet.</summary>
    public bool ContinueEmpty => Page == LibraryPage.Continue && !IsEmpty && PlayedCount == 0;
    /// <summary>The Add tile closes the library grid (not on Continue Playing, not in search results).</summary>
    public bool ShowAddTile => Page == LibraryPage.Library && !IsEmpty && string.IsNullOrWhiteSpace(SearchText);
    public string CountText
    {
        get
        {
            int shown = View.Cast<object>().Count();
            int total = Page == LibraryPage.Continue ? PlayedCount : Entries.Count;
            string noun = Page == LibraryPage.Continue ? "played" : total == 1 ? "edition" : "editions";
            return shown == total ? $"{total} {noun}" : $"{shown} of {total}";
        }
    }

    private EntryViewModel? _selected;
    public EntryViewModel? Selected
    {
        get => _selected;
        set { if (Set(ref _selected, value)) Raise(nameof(HasSelection)); }
    }
    public bool HasSelection => _selected is not null;

    private double _posterWidth = AppSettings.DefaultPosterWidth;
    /// <summary>Poster width in the grid (saved in settings).</summary>
    public double PosterWidth
    {
        get => _posterWidth;
        set => Set(ref _posterWidth, Math.Clamp(Math.Round(value), AppSettings.MinPosterWidth, AppSettings.MaxPosterWidth));
    }

    private bool _tiltEnabled = true;
    public bool TiltEnabled { get => _tiltEnabled; set => Set(ref _tiltEnabled, value); }

    private string _status = "";
    public string Status { get => _status; set => Set(ref _status, value); }
    private bool _statusIsError;
    public bool StatusIsError { get => _statusIsError; set => Set(ref _statusIsError, value); }

    public void SetStatus(string text, bool error = false) { Status = text; StatusIsError = error; }
}
