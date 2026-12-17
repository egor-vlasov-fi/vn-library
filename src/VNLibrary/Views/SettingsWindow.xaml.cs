using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using VNLibrary.Core;
using VNLibrary.Core.Steam;
using VNLibrary.Core.Storage;
using VNLibrary.Services;

namespace VNLibrary.Views;

public partial class SettingsWindow : Window, IPadDialog, IPadScrollDialog
{
    private bool _ready;
    private readonly bool _navWasOn;
    private readonly Func<Window, bool>? _openGameProfile;
    /// <summary>v1.21: opened from TV Mode (couch-sized; the TV layout stays fullscreen behind it).</summary>
    public bool Tv { get; }

    /// <param name="scale">v1.21 TV Mode: the whole window is scaled up (text, focus ring, spacing), never beyond the screen.</param>
    /// <param name="gameTitle">The focused game, for the path to its controller profile editor.</param>
    /// <param name="openGameProfile">Opens that game's existing controller editor over Settings; true when something changed.</param>
    public SettingsWindow(double scale = 1, string? gameTitle = null, Func<Window, bool>? openGameProfile = null)
    {
        InitializeComponent();
        DarkWindow.Apply(this);
        Tv = scale > 1.01;
        _openGameProfile = openGameProfile;
        TiltCheck.IsChecked = App.Services.Settings.TiltEnabled;
        GlassCheck.IsChecked = App.Services.Settings.GlassEnabled;
        HideNsfwCheck.IsChecked = App.Services.Settings.HideNsfwArtwork; // v1.39
        TextSizeSlider.Value = Math.Round(TextScale.UserScale * 100);
        UpdateTextSizeUi();
        // v1.19: a compact categorized window; larger text sizes get a larger window, never beyond the screen (the section scrolls).
        double k = Math.Max(1, TextScale.UserScale);
        Height = Math.Min(SystemParameters.WorkArea.Height - 40, 600 * k);
        Width = Math.Min(SystemParameters.WorkArea.Width - 40, 880 * Math.Max(1, k * 0.94));
        if (Tv && Content is FrameworkElement root)
        {
            // v1.21 TV Settings: one scale for everything, sized for the TV and kept inside the screen (the page scrolls).
            root.LayoutTransform = new System.Windows.Media.ScaleTransform(scale, scale);
            Height = Math.Min(SystemParameters.WorkArea.Height - 60, 640 * scale);
            Width = Math.Min(SystemParameters.WorkArea.Width - 80, 900 * scale);
            Title = "Settings · TV Mode";
        }
        if (gameTitle is not null && openGameProfile is not null)
        {
            GameProfileButton.Visibility = Visibility.Visible;
            GameProfileButtonText.Text = $"Controller profile for {gameTitle}…";
            GameProfileText.Text = $"{gameTitle} has its own stick and button bindings (or uses Steam Input). They apply only while it runs; the launcher navigation above is unaffected.";
        }
        ShutterCheck.IsChecked = App.Services.Settings.ShutterSound;
        PadNavCheck.IsChecked = App.Services.Settings.ControllerNavigation;
        _navWasOn = App.Services.Settings.ControllerNavigation;
        ReturnCheck.IsChecked = App.Services.Settings.ReturnToLauncherOnExit;
        WindowOrderCheck.IsChecked = App.Services.Settings.KeepGameWindowsInOrder;
        (App.Services.Settings.TvUiSize switch { "Compact" => TvSizeCompact, "Large" => TvSizeLarge, _ => TvSizeDefault }).IsChecked = true;
        (Core.Models.Motion.Parse(App.Services.Settings.TvMotion) switch { Core.Models.MotionLevel.Off => TvMotionOff, Core.Models.MotionLevel.Full => TvMotionFull, _ => TvMotionSubtle }).IsChecked = true;
        if (!SystemParameters.ClientAreaAnimation) TvMotionHint.Text = "Windows animation effects are off (Settings → Accessibility → Visual effects), so TV Mode doesn't animate whatever is chosen here.";
        TvLaunchSheetCheck.IsChecked = App.Services.Settings.TvLaunchSheet;
        SyncStartMode(); // v1.40
        TvSoundsCheck.IsChecked = App.Services.Settings.TvSounds; // v1.28
        TvSoundVolumeSlider.Value = Math.Clamp(App.Services.Settings.TvSoundVolume, 0, 100);
        UpdateTvSoundUi();
        (App.Services.Settings.Theme == Core.Models.AppThemeMode.FollowArtwork ? ThemeArtwork : ThemeWarm).IsChecked = true;
        BackgroundCheck.IsChecked = App.Services.Settings.BackgroundEnabled;
        ContinueBannerCheck.IsChecked = App.Services.Settings.ShowContinueBanner;
        SeriesExpCheck.IsChecked = App.Services.Settings.TvSeriesPartExperiment; // v1.68
        OriginalTitlesCheck.IsChecked = App.Services.Settings.ShowOriginalTitles; // v1.73
        AcrylicCheck.IsChecked = App.Services.Settings.AcrylicEnabled;
        TransparencySlider.Value = App.Services.Settings.EffectiveTransparency;
        foreach (var (vk, name) in Services.CaptureHotkey.Choices)
            ShotKeyBox.Items.Add(new System.Windows.Controls.ComboBoxItem { Content = name, Tag = vk });
        int cur = App.Services.Settings.ScreenshotKey;
        ShotKeyBox.SelectedItem = ShotKeyBox.Items.Cast<System.Windows.Controls.ComboBoxItem>().FirstOrDefault(i => (int)i.Tag == cur)
                                  ?? ShotKeyBox.Items.Cast<System.Windows.Controls.ComboBoxItem>().First(i => (int)i.Tag == 0x7B);
        // v1.60.1 the in-game Friends overlay's shortcuts
        foreach (var ok in OverlayKeys.Append(App.Services.Settings.FriendsOverlayKey).Distinct(StringComparer.OrdinalIgnoreCase))
            OverlayKeyBox.Items.Add(new System.Windows.Controls.ComboBoxItem { Content = ok, Tag = ok });
        OverlayKeyBox.SelectedItem = OverlayKeyBox.Items.Cast<System.Windows.Controls.ComboBoxItem>().First(i => string.Equals((string)i.Tag, App.Services.Settings.FriendsOverlayKey, StringComparison.OrdinalIgnoreCase));
        foreach (var (val, label) in Core.Input.OverlayChord.Choices)
            OverlayPadBox.Items.Add(new System.Windows.Controls.ComboBoxItem { Content = label, Tag = val });
        OverlayPadBox.SelectedItem = OverlayPadBox.Items.Cast<System.Windows.Controls.ComboBoxItem>().FirstOrDefault(i => string.Equals((string)i.Tag, App.Services.Settings.FriendsOverlayPad, StringComparison.OrdinalIgnoreCase))
                                     ?? OverlayPadBox.Items[0];
        UpdateTransparencyUi();
        if (Backdrop.Unavailable is { } why) TransparencyHint.Text = $"{why} The setting is kept for when the effect is available.";
        if (!Backdrop.BlurSupported) { AcrylicHint.Text = "Needs Windows 11 version 22H2 or later; what shows through stays unblurred."; }
        // Settings apply live; they are written once when the window closes.
        Closed += (_, _) => App.Services.SaveSettings();
        Closing += ConfirmNavigationOff;
        DataText.Text = App.Services.Paths.Root;
        var v = typeof(App).Assembly.GetName().Version;
        AboutText.Text = $"VN Library {v?.ToString(3)} · .NET {Environment.Version} · {(Environment.Is64BitProcess ? "x64" : "x86")}";
        UpdateSteamText();
        SteamPlayText.Text = ViewModels.EntryViewModel.SteamPlay is null
            ? "Play time for Steam editions: Steam's local records weren't found for one clear account, so VN Library's own tracked time is shown."
            : $"Play time for Steam editions comes from Steam on this PC (read only){(ViewModels.EntryViewModel.SteamPlayWrittenUtc is DateTime w ? $", last written {w.ToLocalTime():g}" : "")}. VN Library doesn't add its own sessions on top.";
        InitTvLook(); // v1.26
        _ready = true;
        if (Tv && !_tvSectionShown) { _lastSection = "TV"; _tvSectionShown = true; } // v1.29: from TV Mode, the TV Mode section first (once per run)
        InitUpdates(); // v1.59
        (_lastSection switch { "Screenshots" => NavScreenshots, "Controller" => NavController, "TV" => NavTv, "Steam" => NavSteam, "Data" => NavData, "About" => NavAbout, _ => NavAppearance }).IsChecked = true;
        Loaded += (_, _) => Services.PadNavigator.SetFocus(SelectedNav());
        AddHandler(GotFocusEvent, new RoutedEventHandler((_, _) => Dispatcher.BeginInvoke(UpdatePadHint, System.Windows.Threading.DispatcherPriority.Loaded)), true);
    }

    /// <summary>The section shown last (kept while VN Library runs).</summary>
    private static string _lastSection = "Appearance";
    private static bool _tvSectionShown;

    private System.Windows.Controls.RadioButton SelectedNav() =>
        new[] { NavAppearance, NavScreenshots, NavController, NavTv, NavSteam, NavData, NavAbout }.FirstOrDefault(r => r.IsChecked == true) ?? NavAppearance;

    private void Section_Checked(object sender, RoutedEventArgs e)
    {
        var map = new (System.Windows.Controls.RadioButton Nav, FrameworkElement Sec, string Name)[]
        {
            (NavAppearance, SecAppearance, "Appearance"), (NavScreenshots, SecScreenshots, "Screenshots"), (NavController, SecController, "Controller"),
            (NavTv, SecTv, "TV"), (NavSteam, SecSteam, "Steam"), (NavData, SecData, "Data"), (NavAbout, SecAbout, "About"),
        };
        foreach (var (nav, sec, name) in map)
        {
            bool on = ReferenceEquals(nav, sender);
            sec.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            if (on) _lastSection = name;
        }
        SettingsScroll?.ScrollToTop();
    }

    /// <summary>Moving through the sidebar (arrow keys, Tab, controller) shows each section at once.</summary>
    private void Section_Focused(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.RadioButton { IsChecked: not true } r) r.IsChecked = true;
    }

    private void UpdateSteamText()
    {
        var s = App.Services.Settings;
        var detected = App.Services.DetectSteamRoot();
        SteamText.Text = detected is null
            ? "Steam installation: not found. Choose the folder that contains steam.exe."
            : $"Steam installation: {detected}{(string.IsNullOrEmpty(s.SteamPathOverride) ? " (detected automatically)" : " (chosen manually)")}";
        ResetSteamButton.Visibility = string.IsNullOrEmpty(s.SteamPathOverride) ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Applies at once: the main window recolours (animated) to the selected novel's palette or back to warm.</summary>
    private void Theme_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        var mode = ThemeArtwork.IsChecked == true ? Core.Models.AppThemeMode.FollowArtwork : Core.Models.AppThemeMode.Warm;
        if (App.Services.Settings.Theme == mode) return;
        App.Services.Settings.Theme = mode;
        App.Services.SaveSettings();
        Core.Log.Info($"Theme: {mode}");
        (Owner as MainWindow)?.ApplyVisualSettings();
    }

    /// <summary>Applies at once (the library behind this dialog switches); saved immediately. Transparency is unaffected.</summary>
    private void Glass_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        App.Services.Settings.GlassEnabled = GlassCheck.IsChecked == true;
        App.Services.SaveSettings();
        Core.Log.Info($"Settings: frosted glass {(App.Services.Settings.GlassEnabled ? "on" : "off")}");
        (Owner as MainWindow)?.ApplyVisualSettings();
    }

    /// <summary>v1.39 Hide NSFW artwork: saved at once; pages showing covers and screenshots follow.</summary>
    private void HideNsfw_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        bool on = HideNsfwCheck.IsChecked == true;
        if (App.Services.Settings.HideNsfwArtwork == on) return;
        App.Services.Settings.HideNsfwArtwork = on;
        App.Services.SaveSettings();
        Core.Vndb.ArtFilter.HideNsfw = on;
        Core.Log.Info($"Settings: Hide NSFW artwork {(on ? "on" : "off")}");
        (Owner as MainWindow ?? Application.Current?.MainWindow as MainWindow)?.OnArtFilterChanged();
    }

    /// <summary>Live: every VN Library window (this one included) resizes its text while the slider moves; saved shortly after.</summary>
    private void TextSize_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (TextSizeValue is null) return;
        UpdateTextSizeUi();
        if (!_ready) return;
        double v = Math.Round(TextSizeSlider.Value) / 100.0;
        TextScale.Set(v);
        App.Services.Settings.TextScale = TextScale.UserScale;
        App.Services.SaveSettings();
        Core.Log.Info($"Settings: text size {TextScale.UserScale:P0}");
    }

    private void TextSizeReset_Click(object sender, RoutedEventArgs e) => TextSizeSlider.Value = 100;

    private void UpdateTextSizeUi()
    {
        int v = (int)Math.Round(TextSizeSlider.Value);
        TextSizeValue.Text = $"{v}%";
        TextSizeReset.IsEnabled = v != 100;
    }

    private void Shutter_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        App.Services.Settings.ShutterSound = ShutterCheck.IsChecked == true;
        App.Services.SaveSettings();
        if (App.Services.Settings.ShutterSound) Shutter.Play(); // preview
    }

    private void Tilt_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        App.Services.Settings.TiltEnabled = TiltCheck.IsChecked == true;
        App.Services.SaveSettings();
        if (Owner?.DataContext is ViewModels.MainViewModel vm) vm.TiltEnabled = App.Services.Settings.TiltEnabled;
    }

    /// <summary>v1.60.1 keyboard choices for the Friends overlay (a custom value from settings.json is kept as an extra choice).</summary>
    public static readonly string[] OverlayKeys = ["Ctrl+Shift+F", "Ctrl+Alt+F", "Ctrl+Shift+O", "Ctrl+Alt+O"];

    private void OverlayKey_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (!_ready || OverlayKeyBox.SelectedItem is not System.Windows.Controls.ComboBoxItem { Tag: string k }) return;
        App.Services.Settings.FriendsOverlayKey = k;
        App.Services.SaveSettings();
        (Application.Current.MainWindow as MainWindow)?.ReapplyOverlayShortcuts("Settings: keyboard shortcut");
        Core.Log.Info($"Settings: Friends overlay keyboard shortcut → {k}");
    }

    private void OverlayPad_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (!_ready || OverlayPadBox.SelectedItem is not System.Windows.Controls.ComboBoxItem { Tag: string v }) return;
        App.Services.Settings.FriendsOverlayPad = v;
        App.Services.SaveSettings();
        (Application.Current.MainWindow as MainWindow)?.ReapplyOverlayShortcuts("Settings: controller shortcut");
        Core.Log.Info($"Settings: Friends overlay controller shortcut → {(v.Length == 0 ? "none" : v)}");
    }

    private void ShotKey_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (!_ready || ShotKeyBox.SelectedItem is not System.Windows.Controls.ComboBoxItem { Tag: int vk }) return;
        App.Services.Settings.ScreenshotKey = vk;
        App.Services.SaveSettings();
        (Owner as MainWindow)?.ApplyCaptureSettings();
    }

    private void ContinueBanner_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        App.Services.Settings.ShowContinueBanner = ContinueBannerCheck.IsChecked == true;
        App.Services.SaveSettings();
        if (Owner?.DataContext is ViewModels.MainViewModel vm) vm.ShowContinueBanner = App.Services.Settings.ShowContinueBanner;
    }

    /// <summary>v1.68 Experimental Series layout (was the Series part's ⋯ menu): saved at once; the main window applies it.</summary>
    private void SeriesExp_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        bool on = SeriesExpCheck.IsChecked == true;
        if (Application.Current?.MainWindow is MainWindow mw) mw.SetSeriesExperiment(on, "Settings window");
        else { App.Services.Settings.TvSeriesPartExperiment = on; App.Services.SaveSettings(); }
    }

    /// <summary>v1.73 Show original titles: saved at once; the main window redraws the shown pages.</summary>
    private void OriginalTitles_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        bool on = OriginalTitlesCheck.IsChecked == true;
        if (Application.Current?.MainWindow is MainWindow mw) mw.SetShowOriginalTitles(on, "Settings window");
        else { App.Services.Settings.ShowOriginalTitles = on; App.Services.SaveSettings(); }
    }

    private void Visual_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        App.Services.Settings.BackgroundEnabled = BackgroundCheck.IsChecked == true;
        App.Services.Settings.AcrylicEnabled = AcrylicCheck.IsChecked == true;
        App.Services.SaveSettings();
        (Owner as MainWindow)?.ApplyVisualSettings();
    }

    /// <summary>Live preview: the library window behind this dialog updates while the slider moves.</summary>
    private void Transparency_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (TransparencyValue is null) return;
        UpdateTransparencyUi();
        if (!_ready) return;
        App.Services.Settings.WindowTransparency = (int)Math.Round(TransparencySlider.Value);
        (Owner as MainWindow)?.ApplyTransparency();
    }

    private void UpdateTransparencyUi()
    {
        int v = (int)Math.Round(TransparencySlider.Value);
        TransparencyValue.Text = $"{v}%";
        AcrylicCheck.IsEnabled = v > 0 && Backdrop.BlurSupported && Backdrop.Unavailable is null;
    }

    private void ChooseSteam_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Choose your Steam folder (contains steam.exe and steamapps)" };
        if (dlg.ShowDialog(DialogOwner) != true) return;
        if (!SteamLocator.IsSteamRoot(dlg.FolderName))
        {
            MessageBox.Show(DialogOwner, "That folder doesn't look like a Steam installation. It should contain steam.exe or steamapps\\libraryfolders.vdf.",
                "Not a Steam folder", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        App.Services.Settings.SteamPathOverride = dlg.FolderName;
        App.Services.SaveSettings();
        UpdateSteamText();
    }

    private void ResetSteam_Click(object sender, RoutedEventArgs e)
    {
        App.Services.Settings.SteamPathOverride = null;
        App.Services.SaveSettings();
        UpdateSteamText();
    }

    // ---------- v1.26 portable backup ----------

    /// <summary>Set when the user chose a backup to import: the main window shows the preview after Settings closes.</summary>
    public string? ImportRequested { get; private set; }

    /// <summary>Where backups go by default (TV Mode saves there without a file dialog; Import lists it first).</summary>
    public static string BackupFolder => Environment.GetEnvironmentVariable("VNLIBRARY_DEBUG_SAVE_AS") is { Length: > 0 } d && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("VNLIBRARY_DEBUG_WINDOW"))
        ? d : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "VN Library backups");

    private bool CouchSize => Tv;

    private async void Export_Click(object sender, RoutedEventArgs e)
    {
        string name = $"VN Library backup {DateTime.Now:yyyy-MM-dd HH.mm}{PortableBackup.Extension}";
        string? dest;
        if (CouchSize || BackupFolder != Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "VN Library backups"))
            dest = Path.Combine(BackupFolder, name); // TV Mode (and verification runs): no file dialog
        else
        {
            Directory.CreateDirectory(BackupFolder);
            var dlg = new Microsoft.Win32.SaveFileDialog { Title = "Export library", FileName = name, DefaultExt = PortableBackup.Extension, AddExtension = true, OverwritePrompt = true,
                Filter = $"VN Library backup|*{PortableBackup.Extension}", InitialDirectory = BackupFolder };
            dest = dlg.ShowDialog(DialogOwner) == true ? dlg.FileName : null;
        }
        if (dest is null) return;
        bool art = ExportArtCheck.IsChecked == true;
        ExportButton.IsEnabled = ImportButton.IsEnabled = false;
        BackupStatus.Text = "Exporting…";
        try
        {
            var version = typeof(App).Assembly.GetName().Version?.ToString(3) ?? "";
            var sum = await Task.Run(() => PortableBackup.Export(App.Services.Store, dest, art, version));
            BackupStatus.Text = $"Saved {sum.Entries} edition{(sum.Entries == 1 ? "" : "s")}{(art ? $" and {sum.ArtFiles} artwork file{(sum.ArtFiles == 1 ? "" : "s")}" : "")} ({Math.Max(1, sum.Bytes / 1024):N0} KB) to {dest}";
        }
        catch (Exception ex) { Log.Error("Export failed", ex); BackupStatus.Text = $"Couldn't export: {ex.Message}"; }
        finally { ExportButton.IsEnabled = ImportButton.IsEnabled = true; }
    }

    private void Import_Click(object sender, RoutedEventArgs e)
    {
        if (Environment.GetEnvironmentVariable("VNLIBRARY_DEBUG_IMPORT_FILE") is { Length: > 0 } dbg && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("VNLIBRARY_DEBUG_WINDOW")))
        { ChooseImport(dbg); return; }
        if (!CouchSize)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Import library", Filter = $"VN Library backup|*{PortableBackup.Extension}|All files|*.*",
                InitialDirectory = Directory.Exists(BackupFolder) ? BackupFolder : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) };
            if (dlg.ShowDialog(DialogOwner) == true) ChooseImport(dlg.FileName);
            return;
        }
        // TV Mode: the backups in the usual places, newest first, as buttons (no file dialog from the couch).
        BackupPicks.Children.Clear();
        var places = new[] { BackupFolder, Environment.GetFolderPath(Environment.SpecialFolder.Desktop), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads") };
        var files = places.Where(Directory.Exists).SelectMany(d => { try { return Directory.EnumerateFiles(d, "*" + PortableBackup.Extension); } catch { return []; } })
            .Distinct(StringComparer.OrdinalIgnoreCase).Select(f => new FileInfo(f)).OrderByDescending(f => f.LastWriteTimeUtc).Take(8).ToList();
        if (files.Count == 0) { BackupStatus.Text = $"No backups found in {BackupFolder}, on the desktop or in Downloads. Copy the .vnlbackup file to one of them."; return; }
        BackupStatus.Text = "Choose a backup to preview (nothing changes until you confirm):";
        System.Windows.Controls.Button? first = null;
        foreach (var f in files)
        {
            var b = new System.Windows.Controls.Button { Style = (Style)FindResource("SecondaryButton"), Content = $"{Path.GetFileNameWithoutExtension(f.Name)}   ·   {f.LastWriteTime:d MMM yyyy HH:mm}   ·   {Path.GetFileName(f.DirectoryName)}", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 8) };
            System.Windows.Automation.AutomationProperties.SetName(b, $"Import {f.Name}");
            var path = f.FullName;
            b.Click += (_, _) => ChooseImport(path);
            BackupPicks.Children.Add(b);
            first ??= b;
        }
        if (first is not null) PadNavigator.SetFocus(first);
    }

    private void ChooseImport(string file)
    {
        ImportRequested = file;
        Log.Info($"Import chosen: {file}");
        if (Embedded) { Finish(); return; } // v1.29 TV page
        DialogResult = true;
    }

    private void OpenData_Click(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{App.Services.Paths.Root}\"") { UseShellExecute = true })?.Dispose();

    private void OpenLog_Click(object sender, RoutedEventArgs e)
    {
        var log = Log.FilePath;
        if (log is not null && File.Exists(log))
            Process.Start(new ProcessStartInfo(log) { UseShellExecute = true })?.Dispose();
    }

    /// <summary>v1.14 controller navigation and Return to launcher (applied when Settings closes).</summary>
    private void Controller_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        App.Services.Settings.ControllerNavigation = PadNavCheck.IsChecked == true;
        App.Services.Settings.ReturnToLauncherOnExit = ReturnCheck.IsChecked == true;
        App.Services.Settings.KeepGameWindowsInOrder = WindowOrderCheck.IsChecked == true;
        // v1.21: the controller keeps working here until Settings closes; say so, with a one-press way back.
        PadNavWarning.Visibility = _navWasOn && PadNavCheck.IsChecked != true ? Visibility.Visible : Visibility.Collapsed;
        Log.Info($"Settings: controller navigation {(PadNavCheck.IsChecked == true ? "on" : "off (applies when Settings closes)")}, return to launcher {(ReturnCheck.IsChecked == true ? "on" : "off")}");
    }

    /// <summary>v1.40 reflect the saved Start in choice (not chosen = TV Mode).</summary>
    public void SyncStartMode()
    {
        bool desk = Core.Models.StartupMode.Normalize(App.Services.Settings.StartupMode) == Core.Models.StartupMode.Desktop;
        bool was = _ready; _ready = false;
        StartDesktop.IsChecked = desk; StartTv.IsChecked = !desk;
        _ready = was;
    }

    private void StartMode_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        App.Services.Settings.StartupMode = StartDesktop.IsChecked == true ? Core.Models.StartupMode.Desktop : Core.Models.StartupMode.Tv;
        App.Services.SaveSettings();
        Log.Info($"Settings: Start in {App.Services.Settings.StartupMode}");
    }

    /// <summary>v1.24 TV UI size and the TV launch menu: saved and applied at once (TV Mode re-scales behind this window).</summary>
    private void TvSize_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        var st = App.Services.Settings;
        st.TvUiSize = TvSizeCompact.IsChecked == true ? "Compact" : TvSizeLarge.IsChecked == true ? "Large" : "Default";
        st.TvLaunchSheet = TvLaunchSheetCheck.IsChecked == true;
        st.TvMotion = TvMotionOff.IsChecked == true ? "Off" : TvMotionFull.IsChecked == true ? "Full" : "Subtle"; // v1.25
        App.Services.SaveSettings();
        (Application.Current.MainWindow as MainWindow)?.ApplyTvUiSize();
        Log.Info($"Settings: TV UI size {st.TvUiSize}, motion {st.TvMotion}, TV launch menu on A {(st.TvLaunchSheet ? "on" : "off")}");
    }

    // ---------- v1.28 interface sounds ----------

    private System.Windows.Threading.DispatcherTimer? _volumeSample;

    private void TvSounds_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        App.Services.Settings.TvSounds = TvSoundsCheck.IsChecked == true;
        App.Services.SaveSettings();
        Log.Info($"Settings: interface sounds {(App.Services.Settings.TvSounds ? "on" : "off")}, volume {App.Services.Settings.TvSoundVolume}");
        if (App.Services.Settings.TvSounds) (Application.Current.MainWindow as MainWindow)?.PreviewTvSounds(App.Services.Settings.TvSoundVolume, all: false);
    }

    /// <summary>Saved at once; when the slider rests, one Confirm plays at the new level.</summary>
    private void TvSoundVolume_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (TvSoundVolumeValue is null) return;
        UpdateTvSoundUi();
        if (!_ready) return;
        App.Services.Settings.TvSoundVolume = (int)Math.Round(TvSoundVolumeSlider.Value);
        App.Services.SaveSettings();
        _volumeSample ??= new System.Windows.Threading.DispatcherTimer(TimeSpan.FromMilliseconds(260), System.Windows.Threading.DispatcherPriority.Normal, (_, _) =>
        {
            _volumeSample!.Stop();
            Log.Info($"Settings: interface sound volume {App.Services.Settings.TvSoundVolume}");
            (Application.Current.MainWindow as MainWindow)?.PreviewTvSounds(App.Services.Settings.TvSoundVolume, all: false);
        }, Dispatcher);
        _volumeSample.Stop();
        _volumeSample.Start();
    }

    private void TvSoundPreview_Click(object sender, RoutedEventArgs e) =>
        (Application.Current.MainWindow as MainWindow)?.PreviewTvSounds((int)Math.Round(TvSoundVolumeSlider.Value), all: true);

    private void UpdateTvSoundUi()
    {
        int v = (int)Math.Round(TvSoundVolumeSlider.Value);
        TvSoundVolumeValue.Text = $"{v}%";
        TvSoundPreview.IsEnabled = v > 0;
    }

    // ---------- v1.26 TV look ----------

    private void InitTvLook()
    {
        var st = App.Services.Settings;
        TvAccentPanel.Children.Clear();
        foreach (var a in Core.Models.TvAppearance.Accents)
        {
            bool on = a.Hex is null ? Core.Models.TvAppearance.AccentOf(st.TvAccent).Hex is null : string.Equals(st.TvAccent, a.Name, StringComparison.OrdinalIgnoreCase);
            var rb = new System.Windows.Controls.RadioButton { GroupName = "TvAccent", Margin = new Thickness(0, 0, 18, 4), Tag = a.Name, IsChecked = on };
            var sp = new System.Windows.Controls.StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
            if (a.Hex is { } hex)
                sp.Children.Add(new System.Windows.Shapes.Ellipse { Width = 14, Height = 14, Margin = new Thickness(0, 1, 7, 0), VerticalAlignment = VerticalAlignment.Center,
                    Fill = new System.Windows.Media.SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex)) });
            sp.Children.Add(new System.Windows.Controls.TextBlock { Text = a.Label, VerticalAlignment = VerticalAlignment.Center });
            rb.Content = sp;
            System.Windows.Automation.AutomationProperties.SetName(rb, $"TV accent: {a.Label}");
            rb.Checked += TvLook_Changed;
            TvAccentPanel.Children.Add(rb);
        }
        (Core.Models.TvAppearance.Background(st.TvBackground) switch
        {
            Core.Models.TvAppearance.BackgroundImage => TvBgImage,
            Core.Models.TvAppearance.BackgroundTheme => TvBgTheme,
            _ => TvBgArtwork,
        }).IsChecked = true;
        TvWelcomeCheck.IsChecked = st.TvWelcome;
        TvWelcomeStartPanel.Children.Clear();
        foreach (var (value, label) in Core.Models.TvAppearance.StartPages)
        {
            var rb = new System.Windows.Controls.RadioButton { GroupName = "TvWelcomeStart", Content = label, Tag = value, Margin = new Thickness(0, 0, 18, 4), IsChecked = Core.Models.TvAppearance.StartPage(st.TvWelcomeStart) == value };
            System.Windows.Automation.AutomationProperties.SetName(rb, $"Welcome opens: {label}");
            rb.Checked += TvLook_Changed;
            TvWelcomeStartPanel.Children.Add(rb);
        }
        UpdateTvLookText();
    }

    private void UpdateTvLookText()
    {
        var st = App.Services.Settings;
        TvBgChoose.Visibility = TvBgImage.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        TvBgStatus.Text = TvBgImage.IsChecked != true
            ? (TvBgTheme.IsChecked == true ? "A calm background in the theme's colours; the artwork stays in the panels." : "The focused game's banner or screenshot, as before.")
            : string.IsNullOrWhiteSpace(st.TvBackgroundImage) ? "Choose a picture. Until then the quiet theme colours are used."
            : File.Exists(st.TvBackgroundImage) ? $"Picture: {st.TvBackgroundImage}"
            : $"Can't find {st.TvBackgroundImage}, so the quiet theme colours are used. Choose another picture.";
        TvWelcomeOptions.Visibility = TvWelcomeCheck.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        TvWelcomeStatus.Text = string.IsNullOrWhiteSpace(st.TvWelcomeImage) ? "Built-in picture (the theme's colours)."
            : File.Exists(st.TvWelcomeImage) ? $"Picture: {st.TvWelcomeImage}" : $"Can't find {st.TvWelcomeImage}; the built-in picture is shown.";
    }

    private void TvLook_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        var st = App.Services.Settings;
        st.TvAccent = TvAccentPanel.Children.OfType<System.Windows.Controls.RadioButton>().FirstOrDefault(r => r.IsChecked == true)?.Tag as string ?? Core.Models.TvAppearance.ThemeAccent;
        st.TvBackground = TvBgImage.IsChecked == true ? Core.Models.TvAppearance.BackgroundImage : TvBgTheme.IsChecked == true ? Core.Models.TvAppearance.BackgroundTheme : Core.Models.TvAppearance.BackgroundArtwork;
        st.TvWelcome = TvWelcomeCheck.IsChecked == true;
        st.TvWelcomeStart = TvWelcomeStartPanel.Children.OfType<System.Windows.Controls.RadioButton>().FirstOrDefault(r => r.IsChecked == true)?.Tag as string ?? Core.Models.TvAppearance.StartLast;
        App.Services.SaveSettings();
        (Application.Current.MainWindow as MainWindow)?.ApplyTvLook();
        UpdateTvLookText();
        Log.Info($"Settings: TV accent {st.TvAccent}, background {st.TvBackground}{(st.TvBackground == "Image" ? $" ({st.TvBackgroundImage ?? "none"})" : "")}, welcome {(st.TvWelcome ? $"on, opens {st.TvWelcomeStart}" : "off")}");
    }

    /// <summary>A picture: Desktop shows the file dialog; TV Mode lists recent pictures as buttons (no file dialog from the couch).</summary>
    private void PickPicture(string what, Action<string> chosen)
    {
        if (Environment.GetEnvironmentVariable("VNLIBRARY_DEBUG_PICK_IMAGE") is { Length: > 0 } dbg && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("VNLIBRARY_DEBUG_WINDOW")))
        { chosen(dbg); return; }
        var pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        if (!Tv)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = what, Filter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.webp|All files|*.*", InitialDirectory = pictures };
            if (dlg.ShowDialog(DialogOwner) == true) chosen(dlg.FileName);
            return;
        }
        TvPicturePicks.Children.Clear();
        var exts = new[] { ".png", ".jpg", ".jpeg", ".bmp", ".webp" };
        var folders = new[] { pictures, Path.Combine(pictures, "Screenshots"), Path.Combine(pictures, "VN Library") };
        var files = folders.Where(Directory.Exists)
            .SelectMany(d => { try { return Directory.EnumerateFiles(d).ToList(); } catch { return new List<string>(); } })
            .Where(f => exts.Contains(Path.GetExtension(f).ToLowerInvariant())).Select(f => new FileInfo(f)).OrderByDescending(f => f.LastWriteTimeUtc).Take(8).ToList();
        if (files.Count == 0)
        {
            TvPicturePicks.Children.Add(new System.Windows.Controls.TextBlock { Text = $"No pictures in {pictures}. Put one there (or in Pictures › VN Library) and try again.", TextWrapping = TextWrapping.Wrap });
            return;
        }
        System.Windows.Controls.Button? first = null;
        foreach (var f in files)
        {
            var b = new System.Windows.Controls.Button { Style = (Style)FindResource("SecondaryButton"), Content = $"{f.Name}   ·   {f.LastWriteTime:d MMM yyyy}", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 6) };
            var path = f.FullName;
            b.Click += (_, _) => { TvPicturePicks.Children.Clear(); chosen(path); };
            System.Windows.Automation.AutomationProperties.SetName(b, $"Use picture {f.Name}");
            TvPicturePicks.Children.Add(b);
            first ??= b;
        }
        if (first is not null) PadNavigator.SetFocus(first);
    }

    private void TvBgChoose_Click(object sender, RoutedEventArgs e) => PickPicture("TV background picture", path =>
    {
        App.Services.Settings.TvBackgroundImage = path;
        if (TvBgImage.IsChecked != true) TvBgImage.IsChecked = true; // saves through TvLook_Changed
        else TvLook_Changed(sender, e);
    });

    private void TvWelcomeChoose_Click(object sender, RoutedEventArgs e) => PickPicture("Welcome picture", path =>
    {
        App.Services.Settings.TvWelcomeImage = path;
        TvLook_Changed(sender, e);
    });

    private void TvWelcomeBuiltIn_Click(object sender, RoutedEventArgs e)
    {
        App.Services.Settings.TvWelcomeImage = null;
        TvLook_Changed(sender, e);
    }

    private void TvLookReset_Click(object sender, RoutedEventArgs e)
    {
        var st = App.Services.Settings;
        st.TvAccent = Core.Models.TvAppearance.ThemeAccent; st.TvBackground = Core.Models.TvAppearance.BackgroundArtwork; st.TvBackgroundImage = null;
        st.TvWelcome = false; st.TvWelcomeImage = null; st.TvWelcomeStart = Core.Models.TvAppearance.StartLast;
        if (!st.TvOledBlack) st.TvTheme = Core.Models.TvAppearance.ThemeMuted; // v1.63 the default appearance is Muted (an OLED Black choice is kept)
        _ready = false;
        InitTvLook();
        _ready = true;
        App.Services.SaveSettings();
        (Application.Current.MainWindow as MainWindow)?.ApplyTvLook();
        Log.Info("Settings: TV appearance reset (theme accent, artwork background, no welcome screen)");
    }


    private void PadNavKeep_Click(object sender, RoutedEventArgs e)
    {
        PadNavCheck.IsChecked = true;
        PadNavigator.SetFocus(PadNavCheck);
    }

    /// <summary>The main window's controller mode (the last input came from the pad).</summary>
    public static Func<bool>? PadModeActive { get; set; }

    /// <summary>
    /// v1.21 recovery: turning controller navigation off with the controller would leave the pad unable to reach Settings
    /// again. Closing then asks first (Win32 message box, which the controller drives: arrows, A, B); Cancel (the default, also B)
    /// keeps navigation on. Keyboard or mouse users are not asked.
    /// </summary>
    private void ConfirmNavigationOff(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (!_navWasOn || PadNavCheck.IsChecked == true || PadModeActive?.Invoke() != true) return;
        var r = MessageBox.Show(DialogOwner,
            "Turn off controller navigation?\n\nAfter Settings closes, the controller will no longer move around VN Library; you'll need a keyboard or mouse to turn it back on (Settings → Controller & games). Games keep their own bindings.\n\nOK: turn it off.   Cancel (B): keep it on.",
            "Controller navigation", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel);
        if (r != MessageBoxResult.OK)
        {
            PadNavCheck.IsChecked = true; // Controller_Changed stores it
            Log.Info("Settings: turning controller navigation off was cancelled from the controller; it stays on");
        }
        else Log.Info("Settings: controller navigation turned off (confirmed with the controller)");
    }

    private void GameProfile_Click(object sender, RoutedEventArgs e)
    {
        if (_openGameProfile is null) return;
        Log.Info("Settings: opening the focused game's controller profile");
        _openGameProfile(DialogOwner);
        PadNavigator.SetFocus(GameProfileButton);
    }

    /// <summary>v1.21 right stick: the section page scrolls (the sidebar is short).</summary>
    public System.Windows.Controls.ScrollViewer? PadScrollTarget() => SettingsScroll;

    private void Done_Click(object sender, RoutedEventArgs e) { if (Embedded) Finish(); else Close(); }

    // ---------- v1.29 Settings as a page of TV Mode ----------

    /// <summary>True when the form lives in the main window (<see cref="Detach"/>); Done raises <see cref="Finished"/>.</summary>
    public bool Embedded { get; private set; }
    public event Action? Finished;
    private FrameworkElement? _root;
    private Window DialogOwner => Embedded ? Application.Current.MainWindow : this;

    /// <summary>Takes the form out of this (never shown) window so TV Mode can host it: same controls, same live settings.</summary>
    public FrameworkElement Detach()
    {
        Embedded = true;
        var root = (FrameworkElement)Content;
        Content = null;
        root.Resources.MergedDictionaries.Add(Resources);
        _root = root;
        SettingsScroll.VerticalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Hidden;
        DoneButton.IsCancel = false; DoneButton.IsDefault = false; // keys are the TV page's (Esc / B go back one level)
        root.Loaded += (_, _) => PadNavigator.SetFocus(SelectedNav());
        return root;
    }

    /// <summary>Embedded: leave Settings (asks first when it would turn controller navigation off from the controller), then save.</summary>
    public void Finish()
    {
        if (!Embedded) { Close(); return; }
        var args = new System.ComponentModel.CancelEventArgs();
        ConfirmNavigationOff(this, args);
        StopScrollGlide();
        App.Services.SaveSettings();
        Finished?.Invoke();
    }

    /// <summary>The control the page holds focus on is part of this form.</summary>
    public bool Owns(DependencyObject d) => _root is not null ? _root.IsAncestorOf(d) : IsAncestorOf(d);
    public bool InSidebar(DependencyObject d) => SectionNav.IsAncestorOf(d);
    public bool IsDone(DependencyObject d) => ReferenceEquals(d, DoneButton);
    public System.Windows.Controls.Button ProfileButton => GameProfileButton;

    /// <summary>
    /// v1.20 controller rules: B from a control on the page goes back to its section in the sidebar (B there, or on Done,
    /// closes Settings). Moving keeps the focused control in view with room for its focus ring when the page scrolls. On a
    /// slider, left / right change the value (its ring shows arrows); up / down move on.
    /// </summary>
    public bool HandlePad(Core.Input.NavCommand cmd)
    {
        var f = PadNavigator.FocusOf(DialogOwner) as FrameworkElement;
        switch (cmd)
        {
            case Core.Input.NavCommand.Back when f is not null && SettingsScroll.IsAncestorOf(f):
                PadNavigator.SetFocus(SelectedNav());
                Log.Info($"Settings: B → {_lastSection} in the sidebar");
                return true;
            case Core.Input.NavCommand.Up or Core.Input.NavCommand.Down or Core.Input.NavCommand.Left or Core.Input.NavCommand.Right:
                if (f is null || !Owns(f)) { PadNavigator.SetFocus(SelectedNav()); return true; }
                // v1.29: Up from Done goes back to the last control of the open section (never into the sidebar, which would switch sections).
                if (cmd == Core.Input.NavCommand.Up && ReferenceEquals(f, DoneButton) && LastControl() is { } back)
                {
                    PadNavigator.SetFocus(back);
                    Reveal(back);
                    return true;
                }
                // From the sidebar, Right enters the open section at its first control.
                if (cmd == Core.Input.NavCommand.Right && SectionNav.IsAncestorOf(f) && FirstControl() is { } first)
                {
                    PadNavigator.SetFocus(first);
                    Reveal(first);
                    return true;
                }
                // Up / Down stay in the column they start in (sidebar or page); Done is reachable from both.
                bool inPage = SettingsScroll.IsAncestorOf(f);
                // v1.29: inside the page, Done (always on screen) is reached only from the section's last control, so Down walks every
                // control, also those below the visible part (the page glides to each), instead of jumping to Done.
                bool lastInPage = inPage && LastControl() is { } lc && Math.Abs(lc.TransformToAncestor(SettingsScroll).Transform(new Point()).Y - f.TransformToAncestor(SettingsScroll).Transform(new Point()).Y) < 6; // f is on the last row
                Func<FrameworkElement, bool>? otherColumn = cmd is Core.Input.NavCommand.Up or Core.Input.NavCommand.Down
                    ? fe => inPage ? SectionNav.IsAncestorOf(fe) || (ReferenceEquals(fe, DoneButton) && !lastInPage) : SettingsScroll.IsAncestorOf(fe)
                    : null;
                var moved = PadNavigator.Move(_root ?? (FrameworkElement)this, cmd, otherColumn, (sv, d) => GlideBy(d == Core.Input.NavCommand.Up ? -90 : 90), rowFirst: true);
                if (moved is not null) Reveal(moved);
                UpdatePadHint();
                return true;
        }
        return false;
    }

    /// <summary>The footer says what left / right do while a slider has focus (and that the value changes right away).</summary>
    private void UpdatePadHint()
    {
        var f = PadNavigator.FocusOf(DialogOwner) as FrameworkElement;
        PadHint.Text = f is System.Windows.Controls.Slider s
            ? $"◀ ▶  Left / right change {System.Windows.Automation.AutomationProperties.GetName(s).ToLowerInvariant()} (applies at once) · up / down move on"
            : "";
    }

    private FrameworkElement? LastControl()
    {
        var sec = new FrameworkElement[] { SecAppearance, SecScreenshots, SecController, SecTv, SecSteam, SecData }.FirstOrDefault(x => x.Visibility == Visibility.Visible);
        return sec is null ? null : PadNavigator.Collect(sec, null).OrderBy(c => c.TransformToAncestor(sec).Transform(new Point()).Y).LastOrDefault();
    }

    private FrameworkElement? FirstControl()
    {
        var sec = new FrameworkElement[] { SecAppearance, SecScreenshots, SecController, SecTv, SecSteam, SecData }.FirstOrDefault(x => x.Visibility == Visibility.Visible);
        return sec is null ? null : PadNavigator.Collect(sec, null).FirstOrDefault();
    }

    private void Reveal(FrameworkElement el)
    {
        if (!SettingsScroll.IsAncestorOf(el)) return;
        if (ReferenceEquals(el, FirstControl())) { GlideTo(0); return; } // the section title comes back too
        // v1.29: the focused control (with room for its ring) glides fully into view, once: no BringIntoView snap per press, and a
        // new press while gliding retargets the same glide instead of restarting from a jump.
        el.UpdateLayout();
        double top, bottom;
        try
        {
            top = el.TransformToAncestor(SettingsScroll).Transform(new Point()).Y + SettingsScroll.VerticalOffset; // content coordinates
            bottom = top + el.ActualHeight;
        }
        catch (InvalidOperationException) { return; }
        double cur = _glideOn ? _glideTo : SettingsScroll.VerticalOffset;
        double target = Core.Input.ScrollLogic.RevealOffset(cur, SettingsScroll.ViewportHeight, SettingsScroll.ScrollableHeight, top, bottom, 26, false);
        if (Math.Abs(target - cur) > 0.5) GlideTo(target);
    }

    // A short eased glide of the settings page (D-pad / arrow focus moves; the right stick scrolls continuously by itself).
    private double _glideFrom, _glideTo;
    private long _glideStart;
    private bool _glideOn;
    public static Func<int>? GlideMs { get; set; }

    private void GlideBy(double delta) => GlideTo((_glideOn ? _glideTo : SettingsScroll.VerticalOffset) + delta);

    private void GlideTo(double target)
    {
        target = Math.Clamp(target, 0, Math.Max(0, SettingsScroll.ScrollableHeight));
        int ms = GlideMs?.Invoke() ?? 140;
        if (ms <= 0) { StopScrollGlide(); SettingsScroll.ScrollToVerticalOffset(target); return; }
        _glideFrom = SettingsScroll.VerticalOffset;
        _glideTo = target;
        _glideStart = Environment.TickCount64;
        if (!_glideOn) { System.Windows.Media.CompositionTarget.Rendering += OnGlideFrame; _glideOn = true; }
    }

    private void OnGlideFrame(object? sender, EventArgs e)
    {
        int ms = Math.Max(1, GlideMs?.Invoke() ?? 140);
        double t = Math.Clamp((Environment.TickCount64 - _glideStart) / (double)ms, 0, 1);
        double k = 1 - Math.Pow(1 - t, 3);
        SettingsScroll.ScrollToVerticalOffset(_glideFrom + (_glideTo - _glideFrom) * k);
        if (t >= 1) StopScrollGlide();
    }

    /// <summary>The right stick took over (or Settings closes): the glide stops where it is.</summary>
    public void StopScrollGlide()
    {
        if (!_glideOn) return;
        System.Windows.Media.CompositionTarget.Rendering -= OnGlideFrame;
        _glideOn = false;
    }
}
