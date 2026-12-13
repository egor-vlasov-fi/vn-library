using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using Microsoft.Win32;
using VNLibrary.Core;
using VNLibrary.Core.Models;
using VNLibrary.Core.Steam;
using VNLibrary.Core.Storage;
using VNLibrary.Services;
using VNLibrary.ViewModels;

namespace VNLibrary.Views;

public sealed class ImportItem : ObservableObject
{
    public SteamApp App { get; }
    public bool AlreadyInLibrary { get; }
    public ImportItem(SteamApp app, bool already) { App = app; AlreadyInLibrary = already; }

    private bool _isChecked;
    /// <summary>v1.19: an edition already in the library can't be ticked (no active checkbox; never counted).</summary>
    public bool IsChecked { get => _isChecked; set => Set(ref _isChecked, value && !AlreadyInLibrary); }
    public bool CanImport => !AlreadyInLibrary;
    public string Name => App.Name;
    public string Detail => $"AppID {App.AppId} · {App.LibraryPath}";
    public string Status =>
        AlreadyInLibrary ? "In library" :
        !App.InstallFolderExists ? "Folder missing" :
        !App.FullyInstalled ? "Update pending" :
        App.IsTool ? "Tool" : "";
    public bool HasStatus => Status.Length > 0;
    public Brush StatusBrush => (Brush)Application.Current.FindResource(AlreadyInLibrary ? "AccentHoverBrush" : App.IsTool ? "MutedBrush" : "WarnBrush");
}

public partial class SteamImportWindow : Window
{
    private readonly HashSet<int> _existing;
    private readonly ObservableCollection<ImportItem> _items = new();
    private readonly ICollectionView _view;
    private string? _steamRoot;

    public List<LibraryEntry> Imported { get; } = new();

    private readonly int? _preselect;

    /// <param name="preselect">v1.21 (Want to read): this AppID is ticked and searched for; the user still confirms with Import.</param>
    public SteamImportWindow(HashSet<int> existingAppIds, int? preselect = null)
    {
        _preselect = preselect;
        InitializeComponent();
        DarkWindow.Apply(this);
        _existing = existingAppIds;
        _view = CollectionViewSource.GetDefaultView(_items);
        _view.Filter = o => o is ImportItem i && (ShowToolsCheck.IsChecked == true || !i.App.IsTool)
            && (string.IsNullOrWhiteSpace(SearchBox.Text) || i.Name.Contains(SearchBox.Text.Trim(), StringComparison.CurrentCultureIgnoreCase) || i.App.AppId.ToString() == SearchBox.Text.Trim());
        AppList.ItemsSource = _view;
        _items.CollectionChanged += (_, _) => UpdateButtons();
        Loaded += async (_, _) => await ScanAsync(App.Services.DetectSteamRoot());
    }

    private async Task ScanAsync(string? root)
    {
        _steamRoot = root;
        _items.Clear();
        WarningsExpander.Visibility = Visibility.Collapsed;
        EmptyText.Visibility = Visibility.Collapsed;
        if (root is null)
        {
            SteamPathText.Text = "Steam installation: not found";
            NotFoundPanel.Visibility = Visibility.Visible;
            AppList.Visibility = Visibility.Collapsed;
            LibrariesText.Text = "";
            return;
        }
        NotFoundPanel.Visibility = Visibility.Collapsed;
        AppList.Visibility = Visibility.Visible;
        SteamPathText.Text = $"Steam installation: {root}";
        ScanningText.Visibility = Visibility.Visible;

        SteamScanResult result;
        try { result = await Task.Run(() => SteamLibraryScanner.Scan(root)); }
        catch (Exception ex)
        {
            Log.Error("Steam scan failed", ex);
            result = new SteamScanResult { SteamRoot = root };
            result.Warnings.Add($"Scanning failed: {ex.Message}");
        }
        ScanningText.Visibility = Visibility.Collapsed;

        foreach (var app in result.Apps)
            _items.Add(new ImportItem(app, _existing.Contains(app.AppId)) { IsChecked = app.AppId == _preselect });
        if (_preselect is int pre && _items.Any(i => i.App.AppId == pre))
        {
            SearchBox.Text = pre.ToString(); // only that title is listed; clearing the search shows the rest
            Log.Info($"Steam import: AppID {pre} pre-selected from Want to read (confirm with Import)");
        }
        foreach (var i in _items) i.PropertyChanged += (_, _) => UpdateButtons();

        LibrariesText.Text = $"{result.Libraries.Count} {(result.Libraries.Count == 1 ? "library" : "libraries")} scanned";
        if (result.Warnings.Count > 0)
        {
            WarningsList.ItemsSource = result.Warnings;
            WarningsHeader.Text = $"{result.Warnings.Count} {(result.Warnings.Count == 1 ? "item" : "items")} couldn't be read";
            WarningsExpander.Visibility = Visibility.Visible;
            foreach (var w in result.Warnings) Log.Warn("Steam scan: " + w);
        }
        Log.Info($"Steam scan of {root}: {result.Libraries.Count} libraries, {result.Apps.Count} apps, {result.Warnings.Count} warnings");
        UpdateEmpty();
        UpdateButtons();
    }

    private void UpdateEmpty()
    {
        bool none = _view.IsEmpty && _steamRoot is not null;
        EmptyText.Text = _items.Count == 0 ? "No installed Steam titles were found." : "No titles match.";
        EmptyText.Visibility = none ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateButtons()
    {
        int n = _items.Count(i => i.IsChecked && i.CanImport);
        ImportButton.Content = n == 0 ? "Import" : $"Import {n}";
        ImportButton.IsEnabled = n > 0;
    }

    private void Search_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) { _view.Refresh(); UpdateEmpty(); }
    private void Filter_Changed(object sender, RoutedEventArgs e) { _view?.Refresh(); UpdateEmpty(); }

    private void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (ImportItem i in _view) if (i.CanImport) i.IsChecked = true;
    }

    private void SelectNone_Click(object sender, RoutedEventArgs e)
    {
        foreach (var i in _items) i.IsChecked = false;
    }

    private async void ChooseFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Choose your Steam folder (contains steam.exe and steamapps)" };
        if (_steamRoot is not null) dlg.InitialDirectory = _steamRoot;
        if (dlg.ShowDialog(this) != true) return;
        if (!SteamLocator.IsSteamRoot(dlg.FolderName))
        {
            MessageBox.Show(this, "That folder doesn't look like a Steam installation. It should contain steam.exe or steamapps\\libraryfolders.vdf.",
                "Not a Steam folder", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        App.Services.Settings.SteamPathOverride = dlg.FolderName;
        App.Services.SaveSettings();
        await ScanAsync(SteamLocator.Normalize(dlg.FolderName));
    }

    private void Import_Click(object sender, RoutedEventArgs e)
    {
        Imported.AddRange(BuildEntries(_items.Where(i => i.IsChecked && i.CanImport).Select(i => i.App), _steamRoot, _existing));
        DialogResult = true;
    }

    /// <summary>
    /// v1.50 (shared with TV Mode's in-app picker) one Steam edition per chosen app not already in the library: Steam's cached cover
    /// and banner copied into the profile (Steam's files aren't modified).
    /// </summary>
    public static List<LibraryEntry> BuildEntries(IEnumerable<SteamApp> apps, string? steamRoot, HashSet<int> existing)
    {
        var store = App.Services.Store;
        var list = new List<LibraryEntry>();
        foreach (var app in apps.Where(a => !existing.Contains(a.AppId)).DistinctBy(a => a.AppId))
        {
            var entry = new LibraryEntry
            {
                Title = app.Name,
                Edition = "Steam",
                Source = EntrySource.Steam,
                SteamAppId = app.AppId,
                SteamInstallDir = app.InstallPath,
                SteamLibraryPath = app.LibraryPath,
                RemapperEnabled = false,
            };
            // Use the artwork Steam already cached locally, if any (copied; Steam's files aren't modified).
            if (steamRoot is not null)
            {
                var (cover, banner) = SteamArtwork.FindCached(steamRoot, app.AppId);
                try
                {
                    if (cover is not null) entry.CoverFile = store.ImportArt(entry.Id, cover, ArtKind.Cover);
                    if (banner is not null) { entry.BannerFile = store.ImportArt(entry.Id, banner, ArtKind.Banner); entry.BannerOrigin = BannerOrigin.Steam; }
                }
                catch (Exception ex) { Log.Warn($"Copying Steam art for {app.AppId} failed: {ex.Message}"); }
            }
            list.Add(entry);
        }
        return list;
    }
}
