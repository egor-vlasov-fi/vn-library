using System.Windows;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Models;
using VNLibrary.Core.Steam;
using VNLibrary.Services;
using VNLibrary.ViewModels;
using VNLibrary.Views;

namespace VNLibrary;

/// <summary>
/// v1.21 glue: Want to read (open the list from Desktop, TV Mode and Discover; connect saved works to the library through the
/// normal Steam and local import flows) and the verification hook for the new screens.
/// </summary>
public partial class MainWindow : IWishlistHost
{
    /// <summary>Verification hook (VNLIBRARY_DEBUG_WINDOW only): WM_APP+0x58, wParam 1 = Settings (as from the TV header),
    /// 2 = Want to read, 3 = save the selected game's VNDB work to Want to read (offline, from cached data), 4 = status picker
    /// for the focused / selected game.</summary>
    private const int WM_APP_DEBUG_V121 = 0x8000 + 0x58;

    private void InitV121()
    {
        Wishlist.Changed += UpdateWishlistButtons;
        Loaded += (_, _) => UpdateWishlistButtons();
        if (DebugHooks)
            SourceInitialized += (_, _) => (PresentationSource.FromVisual(this) as System.Windows.Interop.HwndSource)?.AddHook(V121Hook);
    }

    private IntPtr V121Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WM_APP_DEBUG_V121) return IntPtr.Zero;
        handled = true;
        int what = (int)wParam;
        Dispatcher.BeginInvoke(() =>
        {
            Log.Info($"Debug: v1.21 hook {what}");
            switch (what)
            {
                case 1: OpenSettings(PadNavigator.FocusOf(this) as FrameworkElement, "debug hook"); break;
                case 2: OpenWishlist(null, "debug hook"); break;
                case 3: DebugSaveSelectedToWishlist(); break;
                case 4:
                    var f = PadNavigator.FocusOf(this) as FrameworkElement;
                    var vm = _tv ? TvGameOf(f) ?? _vm.Selected : _vm.Selected;
                    if (vm is not null) OpenStatusMenu(vm, f is not null && (TvRoot.IsAncestorOf(f) || !_tv) ? f : TvRoot);
                    break;
            }
        }, DispatcherPriority.Input);
        return IntPtr.Zero;
    }

    /// <summary>Offline verification: a saved work built from the selected game's cached VNDB data (as Discover + details would).</summary>
    private void DebugSaveSelectedToWishlist()
    {
        if (_vm.Selected?.Model is not { Vndb: { } d } e || WantToRead.NormalizeId(e.VndbId) is not { } id) { Log.Info("Debug: selected game has no cached VNDB data"); return; }
        var item = new WantToReadItem
        {
            VnId = id, Title = d.Title, AltTitle = d.OriginalTitle, Released = d.Released, Description = Core.Vndb.VndbText.Clean(d.Description),
            Languages = d.Languages.Select(l => l.Code).ToList(), Reason = "Debug: saved from the selected game's cached data", AddedUtc = DateTime.UtcNow, DetailsUtc = DateTime.UtcNow,
            Releases = e.SteamAppId is int app ? new() { new WantRelease { Id = "r0", Title = d.Title, Released = d.Released, SteamAppIds = new() { app }, Platforms = new() { "win" } } } : new(),
            CoverFile = e.Vndb.CoverFile, ImageSexual = d.CoverSensitive ? 2 : 0,
        };
        Wishlist.Save(item);
    }

    private void UpdateWishlistButtons()
    {
        int n = Wishlist.Items().Count;
        string text = n == 0 ? "Want to read" : $"Want to read ({n})";
        WishlistButtonText.Text = text;
        TvWishlistButtonText.Text = text;
        TvTabWishlistText.Text = text;   // v1.22 TV tab
        NavWishlistText.Text = text;     // v1.22 Desktop top bar
    }

    private void Wishlist_Click(object sender, RoutedEventArgs e) => OpenWishlist(sender as FrameworkElement, (sender as FrameworkElement)?.Name ?? "button");

    /// <summary>Open Want to read over the launcher (couch-sized in TV Mode); focus returns to where it was opened from.</summary>
    public void OpenWishlist(FrameworkElement? origin, string how, string? select = null, bool tab = false)
    {
        origin ??= PadNavigator.FocusOf(this) as FrameworkElement;
        Log.Info($"Want to read opened ({how}){(_tv ? " in TV Mode" : "")}{(tab ? " as a tab" : "")}: {Wishlist.Items().Count} saved");
        var dlg = new WantToReadWindow(this, _tv ? Math.Max(1, TvScale.ScaleX * 1.3) : 1, select) { Owner = this, TabMode = tab || _tv };
        SetWishlistTabActive(true); // v1.22: the header shows Want to read as the current tab while it is open
        try { dlg.ShowDialog(); }
        finally { SetWishlistTabActive(false); }
        if (_openAfterWishlist is { } open) { _openAfterWishlist = null; open(); return; }
        if (dlg.DiscoverRequested) { Discover_Click(this, new RoutedEventArgs()); return; }
        if (dlg.ClosedByPrevTab) { ShowContinueAfterWishlist(); return; } // v1.22: LB from Want to read = the Continue tab
        Dispatcher.BeginInvoke(() =>
        {
            if (origin is { IsVisible: true } && IsAncestorOf(origin)) PadNavigator.SetFocus(origin);
            else if (_tv) EnsureTvFocus();
            else FocusCover(null);
            if (_tv) QueueTvHints();
        }, DispatcherPriority.Loaded);
    }

    private Action? _openAfterWishlist;

    /// <summary>A dialog opened from TV Mode: the same window, couch-sized (scaled as a whole, kept inside the screen).</summary>
    private void ScaleForTv(Window dlg)
    {
        if (!_tv || dlg.Content is not FrameworkElement root) return;
        double k = Math.Max(1, TvScale.ScaleX * 1.3);
        if (k <= 1.01) return;
        root.LayoutTransform = new System.Windows.Media.ScaleTransform(k, k);
        if (!double.IsNaN(dlg.Width)) dlg.Width = Math.Min(SystemParameters.WorkArea.Width - 80, dlg.Width * k);
        if (!double.IsNaN(dlg.Height)) dlg.Height = Math.Min(SystemParameters.WorkArea.Height - 60, dlg.Height * k);
    }

    // ---------- IWishlistHost ----------

    public IReadOnlyList<LibraryEntry> LibraryEntries => _vm.Entries.Select(x => x.Model).ToList();

    private (DateTime At, HashSet<int> Ids)? _installedCache;

    public IReadOnlyCollection<int> InstalledSteamAppIds()
    {
        if (_installedCache is { } c && DateTime.UtcNow - c.At < TimeSpan.FromMinutes(2)) return c.Ids;
        var ids = new HashSet<int>();
        try
        {
            if (S.DetectSteamRoot() is { } root)
                foreach (var app in SteamLibraryScanner.Scan(root).Apps.Where(a => a.InstallFolderExists)) ids.Add(app.AppId);
        }
        catch (Exception ex) { Log.Warn($"Want to read: Steam scan failed: {ex.Message}"); }
        _installedCache = (DateTime.UtcNow, ids);
        return ids;
    }

    /// <summary>Show the edition: Desktop selects it on the shelf; TV Mode focuses its cover. Runs after the window closed.</summary>
    public void OpenLibraryEntry(Guid id, string how)
    {
        _openAfterWishlist = () =>
        {
            if (_vm.Entries.FirstOrDefault(x => x.Id == id) is not { } vm) return;
            Log.Info($"Want to read: showing library edition '{vm}' ({how})");
            if (_tv)
            {
                if (!_vm.View.Contains(vm)) { _vm.SearchText = ""; _vm.Filter = _vm.Filter.WithStatus(StatusChoice.All); }
                ShowTvPage(LibraryPage.Library);
                Dispatcher.BeginInvoke(() => { RefreshTvLists(null); FocusTvGame(vm, "cover"); }, DispatcherPriority.Loaded);
            }
            else
            {
                ShowInLibrary(vm);
                Dispatcher.BeginInvoke(() => FocusCover(vm), DispatcherPriority.Loaded);
            }
        };
    }

    /// <summary>The normal Steam import with the AppID pre-ticked (the user confirms with Import). Duplicate AppIDs are refused as always.</summary>
    public IReadOnlyList<Guid> ImportFromSteam(int appId, Window owner)
    {
        var existing = SteamImportRules.SteamAppIds(_vm.Entries.Select(x => x.Model));
        if (!existing.Contains(appId))
        {
            var dlg = new SteamImportWindow(existing, preselect: appId) { Owner = owner };
            ScaleForTv(dlg);
            if (dlg.ShowDialog() == true && dlg.Imported.Count > 0)
            {
                var imports = SteamImportRules.WithoutDuplicates(_vm.Entries.Select(x => x.Model), dlg.Imported, out var skipped);
                foreach (var d in skipped) Log.Info($"Steam import: AppID {d.SteamAppId} ('{d.Title}') is already in the library; skipped");
                foreach (var entry in imports)
                {
                    entry.ImportedTitle ??= entry.Title;
                    _vm.Entries.Add(new EntryViewModel(entry));
                }
                if (imports.Count > 0 && SaveLibrary()) _vm.SetStatus($"Imported {imports.Count} Steam {(imports.Count == 1 ? "title" : "titles")} from Want to read.");
            }
        }
        else Log.Info($"Want to read: AppID {appId} is already a Steam edition in the library; not imported again");
        return _vm.Entries.Where(x => x.Model.Source == EntrySource.Steam && x.Model.SteamAppId == appId).Select(x => x.Id).ToList();
    }

    /// <summary>The normal Add local edition flow (choose the executable), prefilled with the work's title and VNDB link.</summary>
    public Guid? AddLocalEdition(WantToReadItem item, Window owner)
    {
        var entry = new LibraryEntry { Source = EntrySource.Local, Edition = "Standalone", Title = item.Title, VndbId = item.VnId };
        var dlg = new EditEntryWindow(entry, isNew: true) { Owner = owner };
        ScaleForTv(dlg);
        if (dlg.ShowDialog() != true || dlg.Result is null) return null;
        // Same executable already in the library: that edition is the match (a second entry for one file would be a duplicate).
        if (dlg.Result.ExePath is { Length: > 0 } exe && _vm.Entries.FirstOrDefault(x => x.Model.Source == EntrySource.Local && string.Equals(x.Model.ExePath, exe, StringComparison.OrdinalIgnoreCase)) is { } same)
        {
            Log.Info($"Want to read: '{exe}' is already the edition '{same}'; linked instead of adding a duplicate");
            _vm.SetStatus($"That executable is already in your library as \"{same.Title}\"; it was linked instead of added again.");
            return same.Id;
        }
        var vm = new EntryViewModel(dlg.Result);
        _vm.Entries.Add(vm);
        if (SaveLibrary()) _vm.SetStatus($"Added \"{vm.Title}\" ({vm.Edition}) from Want to read.");
        Log.Info($"Want to read: local edition '{vm}' added for {item.VnId}");
        return vm.Id;
    }
}
