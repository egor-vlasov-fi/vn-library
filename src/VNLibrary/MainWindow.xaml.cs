using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Launch;
using VNLibrary.Core.Models;
using VNLibrary.Core.Steam;
using VNLibrary.Services;
using VNLibrary.ViewModels;
using VNLibrary.Views;

namespace VNLibrary;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm = new();
    private readonly DispatcherTimer _sessionTimer;
    private DispatcherTimer? _steamWatch;
    private AppServices S => App.Services;

    public MainWindow()
    {
        InitializeComponent();
        DarkWindow.Apply(this);
        DataContext = _vm;
        _vm.TiltEnabled = S.Settings.TiltEnabled;
        _vm.PosterWidth = S.Settings.EffectivePosterWidth;

        foreach (var e in S.Store.Load()) _vm.Entries.Add(new EntryViewModel(e));
        // The grid shows the filtered, sorted editions followed by the Add tile.
        Library.ItemsSource = new System.Windows.Data.CompositeCollection
        {
            new System.Windows.Data.CollectionContainer { Collection = _vm.View },
            _vm.AddTile,
        };
        _vm.SetStatus(_vm.IsEmpty ? $"Data folder: {S.Paths.Root}" : $"Loaded {_vm.CountText} from {S.Paths.Root}");
        if (S.Settings.LastSelectedEntry is Guid last)
            _vm.Selected = _vm.Entries.FirstOrDefault(x => x.Id == last);

        if (S.Settings.WindowWidth is double w && S.Settings.WindowHeight is double h && w >= MinWidth && h >= MinHeight)
        { Width = w; Height = h; }
        if (S.Settings.WindowMaximized) WindowState = WindowState.Maximized;

        _sessionTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(400), DispatcherPriority.Background, (_, _) => UpdateSessionUi(), Dispatcher);
        S.SessionChanged += () => Dispatcher.BeginInvoke(UpdateSessionUi);

        PreviewKeyDown += OnPreviewKeyDown;
        Closing += (_, _) => SaveWindowState();
        Loaded += (_, _) => { if (_vm.Selected is not null) Library.ScrollIntoView(_vm.Selected); Library.Focus(); UpdateBackground(); };
        SourceInitialized += (_, _) => ApplyTransparency();
        SizeChanged += (_, _) => UpdateDetailWidth();
        // "Played 5 min ago" labels stay current.
        _clock = new DispatcherTimer(TimeSpan.FromMinutes(1), DispatcherPriority.Background, (_, _) => { foreach (var e in _vm.Entries) e.RefreshTimes(); }, Dispatcher);
        _clock.Start();
        if (DryRunLaunch) Log.Info("VNLIBRARY_DEBUG_NO_LAUNCH is set: Play logs and records the launch without starting Steam or the game.");
        _settingsSave = new DispatcherTimer(TimeSpan.FromMilliseconds(600), DispatcherPriority.Background, (_, _) => { _settingsSave!.Stop(); S.SaveSettings(); }, Dispatcher);
        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.Selected)) { DescriptionMore.IsChecked = false; UpdateBackground(); }
            else if (e.PropertyName == nameof(MainViewModel.PosterWidth))
            {
                S.Settings.PosterWidth = _vm.PosterWidth;
                _settingsSave.Stop(); _settingsSave.Start(); // saved shortly after the slider stops moving
            }
        };
    }

    private readonly DispatcherTimer _settingsSave;
    private readonly DispatcherTimer _clock;

    /// <summary>Verification hook (like VNLIBRARY_DEBUG_ART_DELAY_MS): Play records a successful launch without starting anything.</summary>
    private static readonly bool DryRunLaunch = Environment.GetEnvironmentVariable("VNLIBRARY_DEBUG_NO_LAUNCH") == "1";

    // ---------- Layout ----------

    /// <summary>The detail panel grows with the window (340 to 440 px); its banner keeps a fixed aspect ratio.</summary>
    private void UpdateDetailWidth()
    {
        double w = Math.Round(Math.Clamp(ActualWidth * 0.28, 340, 440));
        if (Math.Abs(DetailColumn.Width.Value - w) > 0.5) DetailColumn.Width = new GridLength(w);
    }

    /// <summary>Rounded clip for the detail panel (its banner runs to the edges).</summary>
    private void DetailRoot_SizeChanged(object sender, SizeChangedEventArgs e) =>
        DetailRoot.Clip = new RectangleGeometry(new Rect(e.NewSize), 17, 17);

    /// <summary>Rounded clip for the Continue Playing card; the cover steps aside when the column is narrow.</summary>
    private void FeatureHost_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        FeatureHost.Clip = new RectangleGeometry(new Rect(e.NewSize), 18, 18);
        FeatureCover.Visibility = e.NewSize.Width < 560 ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Size of the full-window background frame, so the crop preview matches what the library shows.</summary>
    public Size BackgroundViewport => BackdropHost.ActualWidth > 0 ? new Size(BackdropHost.ActualWidth, BackdropHost.ActualHeight) : new Size(16, 9);

    // ---------- Visual effects (optional) ----------

    /// <summary>Re-apply background and transparency settings (called after Settings changes).</summary>
    public void ApplyVisualSettings()
    {
        ApplyTransparency();
        UpdateBackground();
    }

    private (bool Transparent, bool Blur)? _backdropState;
    private static readonly System.Windows.Media.Effects.DropShadowEffect TextHalo = CreateHalo();

    private static System.Windows.Media.Effects.DropShadowEffect CreateHalo()
    {
        var e = new System.Windows.Media.Effects.DropShadowEffect { Color = Colors.Black, ShadowDepth = 0, BlurRadius = 7, Opacity = 0.85, RenderingBias = System.Windows.Media.Effects.RenderingBias.Performance };
        e.Freeze();
        return e;
    }
    public BackdropMode BackdropMode { get; private set; } = BackdropMode.Solid;

    /// <summary>
    /// Window transparency: the backdrop layer (gradient, novel artwork and its shade) and the detail panel become
    /// translucent so the desktop shows through; text, controls and covers stay opaque. Cheap to call repeatedly
    /// (the live preview while dragging the slider); DWM is only reconfigured when on/off or blur changes.
    /// </summary>
    public void ApplyTransparency()
    {
        int percent = S.Settings.EffectiveTransparency;
        var state = (percent > 0, S.Settings.AcrylicEnabled);
        if (_backdropState != state)
        {
            _backdropState = state;
            BackdropMode = Backdrop.Apply(this, state.Item1, state.Item2);
            Log.Info($"Window transparency {percent}%: {BackdropMode}{(state.Item1 && BackdropMode == BackdropMode.Solid ? $" (solid fallback: {Backdrop.Unavailable ?? "DWM refused"})" : "")}");
        }
        double t = BackdropMode == BackdropMode.Solid ? 0 : percent / 100.0;
        BackdropHost.Opacity = 1 - t;
        // The panel stays more opaque than the backdrop so its text keeps contrast over bright windows.
        // At 0% the panel is a dark glass (the artwork glows faintly through); transparency thins it further.
        var panel = (Color)FindResource("PanelColor");
        var brush = new SolidColorBrush(Color.FromArgb((byte)Math.Round(255 * 0.86 * (1 - t * 0.65)), panel.R, panel.G, panel.B));
        brush.Freeze();
        DetailPanel.Background = brush;
        var rail = new SolidColorBrush(Color.FromArgb((byte)Math.Round(255 * 0.7 * (1 - t * 0.6)), 0x0A, 0x0B, 0x0F));
        rail.Freeze();
        Rail.Background = rail;
        // Text drawn straight on the backdrop gets a soft dark halo while the window is see-through.
        Resources["TextHalo"] = t > 0 ? TextHalo : null;
    }

    private int _bgVersion;
    private bool _bgFrontIsA;
    private string? _bgShownPath;
    private readonly Dictionary<string, BitmapSource> _bgCache = new();
    private readonly LinkedList<string> _bgOrder = new();

    /// <summary>
    /// Pick and fade in the selected edition's background: the user's choice, else a landscape banner of at least
    /// 1280×720, shown sharp. Otherwise its artwork (chosen image, banner, then cover) is blurred into a soft ambient wash;
    /// the dark gradient stays only when there's no artwork at all. Decoding runs off the UI thread; a newer selection
    /// always wins, so slow loads during rapid clicking can't show a stale image.
    /// </summary>
    private void UpdateBackground()
    {
        int v = ++_bgVersion;
        var entry = _vm.Selected?.Model;
        if (!S.Settings.BackgroundEnabled || entry is null) { ShowBackground(null, null, null, false); return; }
        string? chosen = S.Paths.ResolveArt(entry.BackgroundFile), banner = S.Paths.ResolveArt(entry.BannerFile), cover = S.Paths.ResolveArt(entry.EffectiveCoverFile);
        var framing = entry.BackgroundFraming;
        var dpi = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        int decodeWidth = (int)Math.Clamp(Math.Max(ActualWidth, 1280) * dpi, 1280, 3840);
        string title = entry.Title;
        Task.Run(() =>
        {
            if (Art.DebugDelayMs > 0) Thread.Sleep(Art.DebugDelayMs);
            if (v != Volatile.Read(ref _bgVersion)) return ((string?)null, (BitmapSource?)null, "superseded", false);
            var cs = Art.PixelSize(chosen);
            if (Art.IsBackgroundSize(cs)) return (chosen, LoadCached(chosen!, decodeWidth), $"chosen background {cs!.Value.Width}x{cs.Value.Height}", false);
            var bs = Art.PixelSize(banner);
            if (Art.IsBackgroundSize(bs) && bs!.Value.Width > bs.Value.Height) return (banner, LoadCached(banner!, decodeWidth), $"landscape banner {bs.Value.Width}x{bs.Value.Height}", false);
            // Too small for a sharp backdrop: blur whatever artwork there is into a soft wash.
            foreach (var (soft, label) in new[] { (chosen, "chosen image"), (banner, "banner"), (cover, "cover") })
                if (soft is not null && LoadCached(soft, 0) is { } blurred) return (soft, blurred, $"soft {label}", true);
            return (null, null, "no artwork", false);
        }).ContinueWith(t =>
        {
            if (t.IsFaulted || v != _bgVersion) return; // a newer selection is already loading
            var (path, bmp, why, soft) = t.Result;
            Log.Info($"Background for '{title}': {(bmp is null ? "dark gradient" : Path.GetFileName(path))} ({why})");
            ShowBackground(path, bmp, soft ? null : framing, soft);
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    /// <summary>Decoded backdrop images, most recent first. Width 0 = the small pre-blurred version.</summary>
    private BitmapSource? LoadCached(string path, int width)
    {
        string key = $"{path}|{width}";
        lock (_bgCache)
            if (_bgCache.TryGetValue(key, out var hit)) { _bgOrder.Remove(key); _bgOrder.AddFirst(key); return hit; }
        var bmp = width == 0 ? Art.LoadSoft(path) : Art.Load(path, width);
        if (bmp is null) return null;
        lock (_bgCache)
        {
            _bgCache[key] = bmp; _bgOrder.AddFirst(key);
            while (_bgOrder.Count > 6) { _bgCache.Remove(_bgOrder.Last!.Value); _bgOrder.RemoveLast(); }
        }
        return bmp;
    }

    private void ShowBackground(string? path, BitmapSource? bmp, ArtFraming? framing, bool soft)
    {
        string? key = bmp is null ? null : $"{path}|{soft}";
        if (bmp is not null && key == _bgShownPath) { (_bgFrontIsA ? BgA : BgB).Framing = framing; return; } // same image: just reframe
        if (bmp is null && _bgShownPath is null) return;
        _bgShownPath = key;
        var front = _bgFrontIsA ? BgA : BgB;
        var back = _bgFrontIsA ? BgB : BgA;
        var fade = new Duration(TimeSpan.FromMilliseconds(380));
        var ease = new QuadraticEase { EasingMode = EasingMode.EaseInOut };
        if (bmp is null)
        {
            front.BeginAnimation(OpacityProperty, new DoubleAnimation(0, fade) { EasingFunction = ease });
            back.BeginAnimation(OpacityProperty, new DoubleAnimation(0, fade) { EasingFunction = ease });
        }
        else
        {
            back.Source = bmp;
            back.Framing = framing;
            back.BeginAnimation(OpacityProperty, new DoubleAnimation(1, fade) { EasingFunction = ease });
            front.BeginAnimation(OpacityProperty, new DoubleAnimation(0, fade) { EasingFunction = ease });
            _bgFrontIsA = !_bgFrontIsA;
        }
        double shade = bmp is null ? 0 : 1;
        Log.Info($"Backdrop {(bmp is null ? "gradient" : soft ? "soft" : "sharp")}");
        BgShade.BeginAnimation(OpacityProperty, new DoubleAnimation(shade, fade) { EasingFunction = ease });
        BgShadeBottom.BeginAnimation(OpacityProperty, new DoubleAnimation(shade, fade) { EasingFunction = ease });
    }

    private void Link_RequestNavigate(object sender, System.Windows.Navigation.RequestNavigateEventArgs e)
    {
        if (e.Uri is { Scheme: "https" } u && u.Host.EndsWith("vndb.org"))
            try { Process.Start(new ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true })?.Dispose(); } catch (Exception ex) { Log.Warn(ex.Message); }
        e.Handled = true;
    }

    // ---------- Persistence ----------

    private bool SaveLibrary()
    {
        try
        {
            S.Store.Save(_vm.Entries.Select(e => e.Model));
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("Saving library failed", ex);
            _vm.SetStatus($"Couldn't save the library: {ex.Message}", error: true);
            return false;
        }
    }

    private void SaveWindowState()
    {
        S.Settings.LastSelectedEntry = _vm.Selected?.Id;
        S.Settings.WindowMaximized = WindowState == WindowState.Maximized;
        S.Settings.PosterWidth = _vm.PosterWidth;
        if (WindowState == WindowState.Normal) { S.Settings.WindowWidth = Width; S.Settings.WindowHeight = Height; }
        S.SaveSettings();
    }

    // ---------- Commands ----------

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) { SearchBox.Focus(); SearchBox.SelectAll(); e.Handled = true; }
        else if (e.Key == Key.Escape && SearchBox.IsKeyboardFocused) { _vm.SearchText = ""; Library.Focus(); e.Handled = true; }
        else if (e.Key == Key.F2 && _vm.Selected is not null) { Edit_Click(this, e); e.Handled = true; }
        else if (e.Key == Key.Enter && Library.IsKeyboardFocusWithin && _vm.Selected is not null) { Launch(_vm.Selected, "Enter key"); e.Handled = true; }
    }

    private void Library_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && e.OriginalSource is DependencyObject d
            && System.Windows.Controls.ItemsControl.ContainerFromElement(Library, d) is FrameworkElement { DataContext: EntryViewModel vm })
            Launch(vm, "double-click");
    }

    // ---------- Navigation ----------

    private void Nav_Click(object sender, RoutedEventArgs e)
    {
        CenterScroll.ScrollToTop();
        Log.Info($"Navigate to {_vm.Page}");
    }

    private void AddButton_Click(object sender, RoutedEventArgs e) => OpenAddMenu((FrameworkElement)sender);
    private void AddTile_Click(object sender, RoutedEventArgs e) => OpenAddMenu((FrameworkElement)sender);

    private void OpenAddMenu(FrameworkElement target)
    {
        var menu = (System.Windows.Controls.ContextMenu)FindResource("AddMenu");
        menu.PlacementTarget = target;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    /// <summary>New editions belong to the Library page; switch there so they're visible.</summary>
    private void ShowInLibrary(EntryViewModel vm)
    {
        if (_vm.Page != LibraryPage.Library) _vm.Page = LibraryPage.Library;
        _vm.Selected = vm;
        Library.ScrollIntoView(vm);
    }

    private void AddLocal_Click(object sender, RoutedEventArgs e)
    {
        var entry = new LibraryEntry { Source = EntrySource.Local, Edition = "Standalone" };
        var dlg = new EditEntryWindow(entry, isNew: true) { Owner = this };
        if (dlg.ShowDialog() != true || dlg.Result is null) return;
        var vm = new EntryViewModel(dlg.Result);
        _vm.Entries.Add(vm);
        ShowInLibrary(vm);
        if (SaveLibrary()) _vm.SetStatus($"Added \"{vm.Title}\" ({vm.Edition}).");
    }

    private void ImportSteam_Click(object sender, RoutedEventArgs e)
    {
        var existing = _vm.Entries.Where(x => x.IsSteam && x.Model.SteamAppId is not null).Select(x => x.Model.SteamAppId!.Value).ToHashSet();
        var dlg = new SteamImportWindow(existing) { Owner = this };
        if (dlg.ShowDialog() != true || dlg.Imported.Count == 0) return;
        EntryViewModel? first = null;
        foreach (var entry in dlg.Imported)
        {
            var vm = new EntryViewModel(entry);
            _vm.Entries.Add(vm);
            first ??= vm;
        }
        if (first is not null) ShowInLibrary(first);
        if (SaveLibrary()) _vm.SetStatus($"Imported {dlg.Imported.Count} Steam {(dlg.Imported.Count == 1 ? "title" : "titles")}.");
    }

    private void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Selected is { } sel) EditEntry(sel, EditSection.Details);
    }

    /// <summary>Open the editor for one edition (not necessarily the selected one) at the given section.</summary>
    private void EditEntry(EntryViewModel target, EditSection section)
    {
        // Resolve by id, never by title: two editions may share a title.
        var vm = _vm.Entries.FirstOrDefault(x => x.Id == target.Id);
        if (vm is null) return;
        Log.Info($"Edit {vm.Id} ('{vm}') at {section}{(ReferenceEquals(vm, _vm.Selected) ? "" : " (not the selected edition)")}");
        var dlg = new EditEntryWindow(vm.Model.Clone(), isNew: false, section) { Owner = this };
        var ok = dlg.ShowDialog() == true;
        if (dlg.Deleted)
        {
            if (S.ActiveSession?.Entry.Id == vm.Id) S.SetSession(null);
            bool wasSelected = ReferenceEquals(vm, _vm.Selected);
            int idx = _vm.View.Cast<EntryViewModel>().ToList().IndexOf(vm);
            _vm.Entries.Remove(vm);
            S.Store.DeleteEntryData(vm.Id);
            if (wasSelected)
            {
                var remaining = _vm.View.Cast<EntryViewModel>().ToList();
                _vm.Selected = remaining.Count == 0 ? null : remaining[Math.Clamp(idx, 0, remaining.Count - 1)];
            }
            if (SaveLibrary()) _vm.SetStatus($"Removed \"{vm.Title}\" from the library. Game files were not touched.");
            return;
        }
        if (!ok || dlg.Result is null) return;
        vm.Update(dlg.Result);
        if (ReferenceEquals(vm, _vm.Selected))
        {
            _bgShownPath = null; // the chosen background may have changed
            UpdateBackground();
        }
        _vm.OnEntryChanged();
        Library.ScrollIntoView(vm);
        if (SaveLibrary()) _vm.SetStatus($"Saved \"{vm.Title}\".");
    }

    // ---------- Poster right-click menu ----------

    /// <summary>Right-click opens the menu without changing the selection: the menu targets the poster under the cursor.</summary>
    private void Card_PreviewRightDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is System.Windows.Controls.ListBoxItem item) { item.Focus(); e.Handled = true; }
    }

    private void Card_ContextMenuOpening(object sender, System.Windows.Controls.ContextMenuEventArgs e)
    {
        if (sender is not System.Windows.Controls.ListBoxItem item) return;
        item.Tag = "menu";
        // Menu key / Shift+F10: open beside the poster instead of over it; mouse: at the cursor.
        bool keyboard = e.CursorLeft < 0 && e.CursorTop < 0;
        System.Windows.Controls.ContextMenuService.SetPlacement(item, keyboard
            ? System.Windows.Controls.Primitives.PlacementMode.Right : System.Windows.Controls.Primitives.PlacementMode.MousePoint);
        System.Windows.Controls.ContextMenuService.SetHorizontalOffset(item, keyboard ? 8 : 0);
    }

    private void Card_ContextMenuClosing(object sender, System.Windows.Controls.ContextMenuEventArgs e)
    {
        if (sender is System.Windows.Controls.ListBoxItem item) item.Tag = null;
    }

    /// <summary>The edition whose poster the menu was opened on.</summary>
    private static EntryViewModel? MenuTarget(object sender) =>
        sender is System.Windows.Controls.MenuItem { Parent: System.Windows.Controls.ContextMenu { PlacementTarget: FrameworkElement { DataContext: EntryViewModel vm } } } ? vm : null;

    private void MenuPlay_Click(object sender, RoutedEventArgs e) { if (MenuTarget(sender) is { } vm) Launch(vm, "poster menu"); }
    private void MenuEdit_Click(object sender, RoutedEventArgs e) { if (MenuTarget(sender) is { } vm) EditEntry(vm, EditSection.Details); }
    private void MenuVndb_Click(object sender, RoutedEventArgs e) { if (MenuTarget(sender) is { } vm) EditEntry(vm, EditSection.Vndb); }
    private void MenuArtwork_Click(object sender, RoutedEventArgs e) { if (MenuTarget(sender) is { } vm) EditEntry(vm, EditSection.Artwork); }
    private void MenuController_Click(object sender, RoutedEventArgs e) { if (MenuTarget(sender) is { } vm) OpenController(vm); }

    private void DetailVndb_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Selected is { } sel) EditEntry(sel, EditSection.Vndb);
    }

    private void DetailArtwork_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Selected is { } sel) EditEntry(sel, EditSection.Artwork);
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        NavSettings.IsChecked = false; // a window, not a page: the rail keeps showing the current page
        var dlg = new SettingsWindow { Owner = this };
        dlg.ShowDialog();
        _vm.TiltEnabled = S.Settings.TiltEnabled;
        _vm.PosterWidth = S.Settings.EffectivePosterWidth;
        ApplyVisualSettings();
    }

    private void Controller_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Selected is { } sel) OpenController(sel);
    }

    /// <summary>Controller settings (and, for Steam editions, the mode selector) for one edition.</summary>
    private void OpenController(EntryViewModel target)
    {
        var vm = _vm.Entries.FirstOrDefault(x => x.Id == target.Id);
        if (vm is null) return;
        Log.Info($"Controller settings for {vm.Id} ('{vm}'){(ReferenceEquals(vm, _vm.Selected) ? "" : " (not the selected edition)")}");
        var dlg = new ControllerWindow(vm.Model) { Owner = this };
        if (dlg.ShowDialog() == true && dlg.EntryChanged)
        {
            vm.Refresh();
            SaveLibrary();
        }
    }

    private void StopRemapper_Click(object sender, RoutedEventArgs e)
    {
        S.ActiveSession?.StopRemapper();
        _vm.SetStatus("Remapper stopped. All injected input was released; the game keeps running.");
        UpdateSessionUi();
    }

    // ---------- Play ----------

    /// <summary>Detail panel Play (and Enter): the selected edition.</summary>
    private void Play_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Selected is { } sel) Launch(sel, "detail panel");
    }

    /// <summary>Continue Playing: the last launched edition, whatever is selected. Launches normally (no save loading).</summary>
    private void FeaturePlay_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Featured is { } f) Launch(f, "Continue Playing");
    }

    private void FeatureDetails_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Featured is not { } f) return;
        _vm.Selected = f;
        Library.ScrollIntoView(f);
    }

    /// <summary>Start one edition, resolved by id (two editions may share a title).</summary>
    private void Launch(EntryViewModel target, string origin)
    {
        var vm = _vm.Entries.FirstOrDefault(x => x.Id == target.Id);
        if (vm is null) return;
        Log.Info($"Play {vm.Id} ('{vm}') from {origin}{(ReferenceEquals(vm, _vm.Selected) ? "" : " (not the selected edition)")}");
        if (DryRunLaunch)
        {
            MarkPlayed(vm);
            _vm.SetStatus($"Dry run: \"{vm.Title}\" ({vm.Edition}) would start {(vm.IsSteam ? $"through Steam (steam://run/{vm.Model.SteamAppId})" : "directly")}.");
            return;
        }
        if (vm.IsSteam) PlaySteam(vm); else PlayLocal(vm);
    }

    private void PlaySteam(EntryViewModel vm)
    {
        var entry = vm.Model;
        var appId = entry.SteamAppId ?? 0;
        bool remap = entry.SteamControllerMode == SteamControllerMode.VnLibrary;
        if (remap && !entry.SteamInputDisabledConfirmed && !ConfirmSteamInputDisabled(vm)) return;

        var launched = DateTime.UtcNow;
        try
        {
            // Same official flow in both modes: Steam starts the game by AppID and owns playtime and presence.
            SteamLauncher.Launch(appId, S.DetectSteamRoot());
        }
        catch (SteamUnavailableException ex)
        {
            Log.Warn(ex.Message);
            _vm.SetStatus(ex.Message, error: true);
            MessageBox.Show(this, ex.Message, "Steam unavailable", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        MarkPlayed(vm);

        if (remap)
        {
            GameSession session;
            try
            {
                session = GameSession.AttachSteam(entry, S.Store.LoadProfile(entry.Id), launched, () => SteamLauncher.GetRunningAppId() == appId);
            }
            catch (LaunchException ex)
            {
                _vm.SetStatus(ex.Message, error: true);
                MessageBox.Show(this, ex.Message, "Controller mapping unavailable", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            S.SetSession(session);
            _sessionTimer.Start();
            UpdateSessionUi();
            _vm.SetStatus($"Handed \"{vm.Title}\" to Steam (steam://run/{appId}). VN Library's remapper starts once the game window appears.");
        }
        else
        {
            bool running = SteamLauncher.IsClientRunning();
            _vm.SetStatus(running
                ? $"Handed \"{vm.Title}\" to Steam (steam://run/{appId}). Steam manages the session and controller input."
                : $"Starting Steam for \"{vm.Title}\" (steam://run/{appId})…");
        }
        WatchSteam(vm, appId, remap);
    }

    /// <summary>Asked once before the first launch in VN Library mode; the answer is saved per edition.</summary>
    private bool ConfirmSteamInputDisabled(EntryViewModel vm)
    {
        var r = MessageBox.Show(this,
            $"\"{vm.Title}\" is set to use VN Library's controller remapper.\n\n" +
            "So Steam Input and VN Library don't both translate your controller, disable Steam Input for this game only:\n\n" +
            "  1. In Steam, open your Library.\n" +
            $"  2. Right-click {vm.Title} and choose Properties…\n" +
            "  3. Open Controller and set the override to \"Disable Steam Input\".\n\n" +
            "VN Library doesn't change Steam settings. Steam still starts the game by AppID and tracks playtime and presence.\n\n" +
            "Have you disabled Steam Input for this game?\n\nYes: launch now (you won't be asked again for this edition).\nNo: don't launch yet.",
            "Disable Steam Input for this game", MessageBoxButton.YesNo, MessageBoxImage.Information, MessageBoxResult.No);
        if (r != MessageBoxResult.Yes)
        {
            _vm.SetStatus($"Not launched. Disable Steam Input for \"{vm.Title}\" in Steam, or switch it back to Steam Input under Controller.");
            return false;
        }
        vm.Model.SteamInputDisabledConfirmed = true;
        Log.Info($"User confirmed Steam Input is disabled for AppID {vm.Model.SteamAppId}");
        SaveLibrary();
        return true;
    }

    /// <summary>Report when the Steam client confirms the AppID is running (or doesn't).</summary>
    private void WatchSteam(EntryViewModel vm, int appId, bool remap)
    {
        _steamWatch?.Stop();
        var started = DateTime.UtcNow;
        bool confirmed = false;
        _steamWatch = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) =>
        {
            int running = SteamLauncher.GetRunningAppId();
            var elapsed = DateTime.UtcNow - started;
            if (!confirmed && running == appId)
            {
                confirmed = true;
                _vm.SetStatus(remap
                    ? $"Steam reports \"{vm.Title}\" (AppID {appId}) is running. Steam manages playtime and presence; VN Library maps the controller."
                    : $"Steam reports \"{vm.Title}\" (AppID {appId}) is running. Steam manages playtime, presence and Steam Input.");
                Log.Info($"Steam confirmed RunningAppID {appId}");
            }
            else if (confirmed && running != appId)
            {
                _vm.SetStatus($"\"{vm.Title}\" closed.");
                _steamWatch?.Stop();
            }
            else if (!confirmed && elapsed > TimeSpan.FromSeconds(90))
            {
                _vm.SetStatus($"Steam hasn't reported AppID {appId} as running yet. Check the Steam window for prompts (updates, launch options, sign-in).", error: true);
                _steamWatch?.Stop();
            }
        }, Dispatcher);
        _steamWatch.Start();
    }

    private void PlayLocal(EntryViewModel vm)
    {
        var entry = vm.Model;
        ControllerProfile? profile = entry.RemapperEnabled ? S.Store.LoadProfile(entry.Id) : null;
        GameSession session;
        try
        {
            session = GameSession.Start(entry, profile);
        }
        catch (LaunchException ex)
        {
            _vm.SetStatus(ex.Message.Replace("\n", " "), error: true);
            MessageBox.Show(this, ex.Message, "Couldn't start the game", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        S.SetSession(session);
        MarkPlayed(vm);
        if (session.Elevated && profile is not null && !DarkWindow.IsProcessElevated())
            _vm.SetStatus("This game runs as administrator. Windows blocks VN Library's controller input unless VN Library is also run as administrator.", error: true);
        else
            _vm.SetStatus(profile is null
                ? $"Started \"{vm.Title}\" directly (remapper off)."
                : $"Started \"{vm.Title}\" directly. Controller mapping applies while its window is in the foreground.");
        _sessionTimer.Start();
        UpdateSessionUi();
    }

    /// <summary>Records a successful launch; this is the history Continue Playing reads.</summary>
    private void MarkPlayed(EntryViewModel vm)
    {
        vm.Model.LastPlayedUtc = DateTime.UtcNow;
        vm.Refresh();
        _vm.OnEntryChanged();
        SaveLibrary();
    }

    private void UpdateSessionUi()
    {
        var session = S.ActiveSession;
        foreach (var e in _vm.Entries)
        {
            bool mine = session is not null && session.Entry.Id == e.Id && !session.HasEnded;
            e.IsRunning = mine;
            e.RemapperRunning = mine && session!.RemapperEnabled;
            if (!mine) continue;
            string text;
            if (!session!.RemapperEnabled)
                text = "Running · remapper off";
            else if (session.IsSteam && !session.GameWindowFound)
                text = "Waiting for the game window · the remapper stays idle until Steam has started the game";
            else if (session.IsSteam && session.PausedForOverlay)
                text = "Paused · Xbox button pressed (the Steam overlay may be open). Press it again to resume.";
            else if (!session.MappingActive && !session.ControllerConnected && GamepadServiceStatusRunning())
                text = "Running · no controller connected";
            else if (!session.ControllerConnected)
                text = "Running · waiting for a controller";
            else if (session.LastInjectionError == 5)
                text = "Running · Windows blocked input (game is elevated)";
            else if (session.GameInForeground)
                text = session.IsSteam ? "Running through Steam · VN Library controller mapping active" : "Running · controller mapping active";
            else
                text = "Running · mapping paused (game not in foreground)";
            e.SessionText = text;
        }
        if (session is null) _sessionTimer.Stop();
    }

    private static bool GamepadServiceStatusRunning() => Core.Input.GamepadService.Shared.Status.Running;
}
