using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Saves;
using VNLibrary.Core.Steam;
using VNLibrary.Services;
using VNLibrary.ViewModels;

namespace VNLibrary;

/// <summary>
/// v1.23 Phase 5A: a compact, read-only save section in Details (Desktop and TV Mode) for the one verified edition
/// (<see cref="SaveDetection"/>: Wonderful Everyday, Steam AppID 658620). It is refreshed when Details shows a game (selection
/// on Desktop, opening TV Details) and after a confirmed game exit. Scanning and thumbnail decoding run off the UI thread;
/// a newer request always wins, and a missing, unreadable or changing file only changes the text (Details keeps working).
/// The "Where I left off" note stays the place for the user's own words.
/// </summary>
public partial class MainWindow
{
    /// <summary>Verification hook (VNLIBRARY_DEBUG_WINDOW only): WM_APP+0x59, wParam 1 = refresh the selected game's saves,
    /// 2 = act as if the selected game exited (confirmed), 3 = show / hide the save thumbnail, 4 = Want to read via Discover's
    /// "Open list" for the most recently saved work.</summary>
    private const int WM_APP_DEBUG_V123 = 0x8000 + 0x59;

    /// <summary>Verification only (debug-window launches): a fixture folder used instead of the game's real save folder.</summary>
    private static readonly string? DebugSaveDir = DebugHooks ? Environment.GetEnvironmentVariable("VNLIBRARY_DEBUG_SAVE_DIR") is { Length: > 0 } d ? d : null : null;

    private int _saveVersion;
    private CancellationTokenSource? _saveCts;
    private (Guid Id, SaveSummary Summary)? _saves;
    private bool _saveThumbShown;
    private (DateTime At, Dictionary<int, string> Dirs)? _steamDirs;

    private void InitSaves()
    {
        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.Selected) && !_tv) RefreshSaves(_vm.Selected, "Details shown");
            else if (e.PropertyName == nameof(MainViewModel.Page) && !_tv && _vm.Page != LibraryPage.WantToRead) RefreshSaves(_vm.Selected, "page shown");
        };
        Loaded += (_, _) => RefreshSaves(_vm.Selected, "start");
        if (DebugSaveDir is not null) Log.Info($"Debug: save fixtures from {DebugSaveDir} (VNLIBRARY_DEBUG_SAVE_DIR)");
        if (DebugHooks)
            SourceInitialized += (_, _) => (PresentationSource.FromVisual(this) as System.Windows.Interop.HwndSource)?.AddHook(V123Hook);
    }

    private IntPtr V123Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WM_APP_DEBUG_V123) return IntPtr.Zero;
        handled = true;
        int what = (int)wParam;
        Dispatcher.BeginInvoke(() =>
        {
            Log.Info($"Debug: v1.23 hook {what}");
            switch (what)
            {
                case 1: RefreshSaves(_tv && TvDetails.DataContext is EntryViewModel t ? t : _vm.Selected, "debug hook"); break;
                case 2: if (_vm.Selected is { } s) OnGameEnded(s.Id, Core.Launch.GameExitKind.Confirmed, "debug hook (simulated exit)"); break;
                case 3: SaveThumb_Click(this, new RoutedEventArgs()); break;
                case 4: if (Wishlist.Items().FirstOrDefault() is { } first) OpenWishlist(null, "Discover: Open list (debug hook)", first.VnId); break;
            }
        }, DispatcherPriority.Input);
        return IntPtr.Zero;
    }

    private void OnConfirmedExitForSaves(Guid entryId, string how)
    {
        if (_vm.Entries.FirstOrDefault(x => x.Id == entryId) is not { } vm) return;
        bool shown = ReferenceEquals(_vm.Selected, vm) || (TvDetailsOpen && ReferenceEquals(TvDetails.DataContext, vm));
        if (shown) RefreshSaves(vm, $"game exit confirmed ({how})");
        else if (_saves?.Id == entryId) _saves = null; // read again next time its Details show
    }

    /// <summary>Show the save section for this game (hidden for every other edition) and read the saves in the background.</summary>
    private void RefreshSaves(EntryViewModel? vm, string why)
    {
        _saveCts?.Cancel();
        int v = ++_saveVersion;
        var location = vm is null ? null : SaveDetection.LocationFor(vm.Model, SteamInstallDirCached, DebugSaveDir);
        if (vm is null || location is null)
        {
            SaveSection.Visibility = TvSaveSection.Visibility = Visibility.Collapsed;
            _saves = null;
            HideSaveThumb();
            return;
        }
        // (The install folder itself is resolved off the UI thread below: a Steam library scan.)
        SaveSection.Visibility = TvSaveSection.Visibility = Visibility.Visible;
        if (_tv && TvDetailsOpen) Dispatcher.BeginInvoke(FitTvAbout, DispatcherPriority.Loaded); // v1.29: Read more also opens the newest save
        bool sameGame = _saves?.Id == vm.Id;
        if (!sameGame) { FillSaves(null, checking: true); HideSaveThumb(); }
        else SaveBusyText.Visibility = Visibility.Visible;
        var cts = _saveCts = new CancellationTokenSource();
        var entry = vm.Model;
        var id = vm.Id;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Task.Run(() =>
        {
            // Resolve the folder here (never on the UI thread), then list and read only that folder.
            var loc = SaveDetection.LocationFor(entry, SteamInstallDir, DebugSaveDir) ?? location;
            return SaveDetection.Scan(loc, cts.Token);
        }, cts.Token).ContinueWith(t =>
        {
            if (v != _saveVersion || t.IsCanceled) return;
            SaveBusyText.Visibility = Visibility.Collapsed;
            if (t.IsFaulted)
            {
                Log.Warn($"Saves for '{vm}' not read ({why}): {t.Exception?.GetBaseException().Message}");
                FillSaves(new SaveSummary(location, SaveState.Unreadable, null, 0, 0, t.Exception?.GetBaseException().Message), checking: false);
                return;
            }
            var s = t.Result;
            var before = _saves is { } old && old.Id == id ? old.Summary.Newest : null;
            _saves = (id, s);
            if (before is not null && (s.Newest is null || s.Newest.Path != before.Path || s.Newest.ModifiedUtc != before.ModifiedUtc)) HideSaveThumb();
            FillSaves(s, checking: false);
            Log.Info($"Saves for '{vm}' ({why}): {s.State}, {s.Count} save(s){(s.Skipped > 0 ? $", {s.Skipped} skipped" : "")}, newest {(s.Newest is { } n ? $"{n.Name} saved {n.SavedLocal:yyyy-MM-dd HH:mm:ss} (file {n.ModifiedUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss})" : "none")} in {s.Location.Folder ?? "(not installed)"}; {sw.ElapsedMilliseconds} ms off the UI thread");
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private void FillSaves(SaveSummary? s, bool checking)
    {
        if (checking || s is null)
        {
            SaveHeading.Text = "SAVES";
            TvSaveHeading.Text = "Saves";
            SaveWhenText.Text = TvSaveWhen.Text = "Checking…";
            SaveLabelText.Visibility = TvSaveLabel.Visibility = Visibility.Collapsed;
            SaveMetaText.Text = TvSaveMeta.Text = "";
            SaveThumbButton.Visibility = TvSaveThumbButton.Visibility = Visibility.Collapsed;
            SaveBusyText.Visibility = Visibility.Collapsed;
            return;
        }
        if (s.Newest is { } n)
        {
            string heading = SaveDetection.Heading(s);
            SaveHeading.Text = heading.ToUpperInvariant();
            TvSaveHeading.Text = heading;
            string when = SaveDetection.WhenText(n, DateTime.Now);
            SaveWhenText.Text = TvSaveWhen.Text = when;
            SaveWhenText.ToolTip = n.SavedLocal is { } at ? $"The time stored in the save: {at:yyyy-MM-dd HH:mm:ss}. Newest of all saves by that time; not necessarily the save you loaded last." : null;
            string label = SaveDetection.LabelText(n);
            SaveLabelText.Text = TvSaveLabel.Text = label.Length > 0 ? $"Label in the save: {label}" : "";
            SaveLabelText.Visibility = TvSaveLabel.Visibility = label.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            string meta = $"{SaveDetection.StateText(s)} · read-only";
            SaveMetaText.Text = TvSaveMeta.Text = meta;
            SaveMetaText.ToolTip = s.Location.Folder;
            bool thumb = n.HasThumbnail;
            SaveThumbButton.Visibility = TvSaveThumbButton.Visibility = thumb ? Visibility.Visible : Visibility.Collapsed;
        }
        else
        {
            SaveHeading.Text = "SAVES";
            TvSaveHeading.Text = "Saves";
            SaveWhenText.Text = TvSaveWhen.Text = SaveDetection.StateText(s);
            SaveLabelText.Visibility = TvSaveLabel.Visibility = Visibility.Collapsed;
            SaveMetaText.Text = TvSaveMeta.Text = s.State == SaveState.Unreadable && s.Problem is { } p ? $"Details stay as they are. ({p})" : "";
            SaveThumbButton.Visibility = TvSaveThumbButton.Visibility = Visibility.Collapsed;
            HideSaveThumb();
        }
        System.Windows.Automation.AutomationProperties.SetName(SaveSection, $"Saves: {SaveWhenText.Text}");
        if (_tv) Dispatcher.BeginInvoke(FocusTvSaveSection, DispatcherPriority.Loaded); // v1.24 launch menu → Newest save
    }

    private void HideSaveThumb()
    {
        _saveThumbShown = false;
        SaveThumbHost.Visibility = TvSaveThumbHost.Visibility = Visibility.Collapsed;
        SaveThumbImage.Source = TvSaveThumbImage.Source = null;
        SaveThumbButtonText.Text = TvSaveThumbButtonText.Text = "Show thumbnail";
    }

    /// <summary>Only on request: the picture stored in the newest save, decoded off the UI thread from the file as it is now.</summary>
    private void SaveThumb_Click(object sender, RoutedEventArgs e)
    {
        if (_saveThumbShown) { HideSaveThumb(); Log.Info("Saves: thumbnail hidden"); return; }
        if (_saves is not { Summary: { Newest: { HasThumbnail: true } n } s }) return;
        int v = _saveVersion;
        SaveThumbButtonText.Text = TvSaveThumbButtonText.Text = "Loading…";
        Task.Run(() =>
        {
            var t = SaveDetection.ReadThumbnail(s.Location, n);
            if (t is null) return null;
            var bmp = BitmapSource.Create(t.Width, t.Height, 96, 96, PixelFormats.Bgr24, null, t.Bgr24, t.Width * 3);
            bmp.Freeze();
            return bmp;
        }).ContinueWith(t =>
        {
            if (v != _saveVersion) return;
            if (t.IsFaulted || t.Result is null)
            {
                Log.Info($"Saves: thumbnail of {n.Name} not shown (the file changed or couldn't be read); reading the saves again");
                HideSaveThumb();
                var vm = _vm.Entries.FirstOrDefault(x => x.Id == _saves?.Id);
                RefreshSaves(vm, "thumbnail: file changed");
                return;
            }
            SaveThumbImage.Source = TvSaveThumbImage.Source = t.Result;
            SaveThumbHost.Visibility = TvSaveThumbHost.Visibility = Visibility.Visible;
            SaveThumbButtonText.Text = TvSaveThumbButtonText.Text = "Hide thumbnail";
            _saveThumbShown = true;
            Log.Info($"Saves: thumbnail of {n.Name} shown ({t.Result.PixelWidth}x{t.Result.PixelHeight})");
            if (_tv && TvDetailsOpen) TvDetailsReveal(TvSaveThumbButton);
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    /// <summary>UI-thread check only: the cached Steam install folders (no scan here; null until the background scan ran).</summary>
    private string? SteamInstallDirCached(int appId) => _steamDirs is { } c && c.Dirs.TryGetValue(appId, out var d) ? d : null;

    /// <summary>Background: the Steam install folder of an AppID (library folders scanned at most every two minutes).</summary>
    private string? SteamInstallDir(int appId)
    {
        if (_steamDirs is { } c && DateTime.UtcNow - c.At < TimeSpan.FromMinutes(2)) return c.Dirs.TryGetValue(appId, out var hit) ? hit : null;
        var dirs = new Dictionary<int, string>();
        try
        {
            if (App.Services.DetectSteamRoot() is { } root)
                foreach (var app in SteamLibraryScanner.Scan(root).Apps.Where(a => a.InstallFolderExists)) dirs[app.AppId] = app.InstallPath;
        }
        catch (Exception ex) { Log.Warn($"Saves: Steam libraries not scanned: {ex.Message}"); }
        _steamDirs = (DateTime.UtcNow, dirs);
        return dirs.TryGetValue(appId, out var d) ? d : null;
    }
}
