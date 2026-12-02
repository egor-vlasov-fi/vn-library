using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using VNLibrary.Core;
using VNLibrary.Core.Steam;
using VNLibrary.Services;

namespace VNLibrary.Views;

public partial class SettingsWindow : Window, IPadDialog, IPadScrollDialog
{
    private readonly bool _ready;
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
        (App.Services.Settings.TvUiSize switch { "Compact" => TvSizeCompact, "Large" => TvSizeLarge, _ => TvSizeDefault }).IsChecked = true;
        (Core.Models.Motion.Parse(App.Services.Settings.TvMotion) switch { Core.Models.MotionLevel.Off => TvMotionOff, Core.Models.MotionLevel.Full => TvMotionFull, _ => TvMotionSubtle }).IsChecked = true;
        if (!SystemParameters.ClientAreaAnimation) TvMotionHint.Text = "Windows animation effects are off (Settings → Accessibility → Visual effects), so TV Mode doesn't animate whatever is chosen here.";
        TvLaunchSheetCheck.IsChecked = App.Services.Settings.TvLaunchSheet;
        (App.Services.Settings.Theme == Core.Models.AppThemeMode.FollowArtwork ? ThemeArtwork : ThemeWarm).IsChecked = true;
        BackgroundCheck.IsChecked = App.Services.Settings.BackgroundEnabled;
        ContinueBannerCheck.IsChecked = App.Services.Settings.ShowContinueBanner;
        AcrylicCheck.IsChecked = App.Services.Settings.AcrylicEnabled;
        TransparencySlider.Value = App.Services.Settings.EffectiveTransparency;
        foreach (var (vk, name) in Services.CaptureHotkey.Choices)
            ShotKeyBox.Items.Add(new System.Windows.Controls.ComboBoxItem { Content = name, Tag = vk });
        int cur = App.Services.Settings.ScreenshotKey;
        ShotKeyBox.SelectedItem = ShotKeyBox.Items.Cast<System.Windows.Controls.ComboBoxItem>().FirstOrDefault(i => (int)i.Tag == cur)
                                  ?? ShotKeyBox.Items.Cast<System.Windows.Controls.ComboBoxItem>().First(i => (int)i.Tag == 0x7B);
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
        _ready = true;
        (_lastSection switch { "Screenshots" => NavScreenshots, "Controller" => NavController, "Steam" => NavSteam, "Data" => NavData, _ => NavAppearance }).IsChecked = true;
        Loaded += (_, _) => Services.PadNavigator.SetFocus(SelectedNav());
        AddHandler(GotFocusEvent, new RoutedEventHandler((_, _) => Dispatcher.BeginInvoke(UpdatePadHint, System.Windows.Threading.DispatcherPriority.Loaded)), true);
    }

    /// <summary>The section shown last (kept while VN Library runs).</summary>
    private static string _lastSection = "Appearance";

    private System.Windows.Controls.RadioButton SelectedNav() =>
        new[] { NavAppearance, NavScreenshots, NavController, NavSteam, NavData }.FirstOrDefault(r => r.IsChecked == true) ?? NavAppearance;

    private void Section_Checked(object sender, RoutedEventArgs e)
    {
        var map = new (System.Windows.Controls.RadioButton Nav, FrameworkElement Sec, string Name)[]
        {
            (NavAppearance, SecAppearance, "Appearance"), (NavScreenshots, SecScreenshots, "Screenshots"), (NavController, SecController, "Controller"),
            (NavSteam, SecSteam, "Steam"), (NavData, SecData, "Data"),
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
        if (dlg.ShowDialog(this) != true) return;
        if (!SteamLocator.IsSteamRoot(dlg.FolderName))
        {
            MessageBox.Show(this, "That folder doesn't look like a Steam installation. It should contain steam.exe or steamapps\\libraryfolders.vdf.",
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
        // v1.21: the controller keeps working here until Settings closes; say so, with a one-press way back.
        PadNavWarning.Visibility = _navWasOn && PadNavCheck.IsChecked != true ? Visibility.Visible : Visibility.Collapsed;
        Log.Info($"Settings: controller navigation {(PadNavCheck.IsChecked == true ? "on" : "off (applies when Settings closes)")}, return to launcher {(ReturnCheck.IsChecked == true ? "on" : "off")}");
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
        var r = MessageBox.Show(this,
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
        _openGameProfile(this);
        PadNavigator.SetFocus(GameProfileButton);
    }

    /// <summary>v1.21 right stick: the section page scrolls (the sidebar is short).</summary>
    public System.Windows.Controls.ScrollViewer? PadScrollTarget() => SettingsScroll;

    private void Done_Click(object sender, RoutedEventArgs e) => Close();

    /// <summary>
    /// v1.20 controller rules: B from a control on the page goes back to its section in the sidebar (B there, or on Done,
    /// closes Settings). Moving keeps the focused control in view with room for its focus ring when the page scrolls. On a
    /// slider, left / right change the value (its ring shows arrows); up / down move on.
    /// </summary>
    public bool HandlePad(Core.Input.NavCommand cmd)
    {
        var f = PadNavigator.FocusOf(this) as FrameworkElement;
        switch (cmd)
        {
            case Core.Input.NavCommand.Back when f is not null && SettingsScroll.IsAncestorOf(f):
                PadNavigator.SetFocus(SelectedNav());
                Log.Info($"Settings: B → {_lastSection} in the sidebar");
                return true;
            case Core.Input.NavCommand.Up or Core.Input.NavCommand.Down or Core.Input.NavCommand.Left or Core.Input.NavCommand.Right:
                if (f is null || !IsAncestorOf(f)) { PadNavigator.SetFocus(SelectedNav()); return true; }
                // From the sidebar, Right enters the open section at its first control.
                if (cmd == Core.Input.NavCommand.Right && SectionNav.IsAncestorOf(f) && FirstControl() is { } first)
                {
                    PadNavigator.SetFocus(first);
                    Reveal(first);
                    return true;
                }
                // Up / Down stay in the column they start in (sidebar or page); Done is reachable from both.
                bool inPage = SettingsScroll.IsAncestorOf(f);
                Func<FrameworkElement, bool>? otherColumn = cmd is Core.Input.NavCommand.Up or Core.Input.NavCommand.Down
                    ? fe => inPage ? SectionNav.IsAncestorOf(fe) : SettingsScroll.IsAncestorOf(fe)
                    : null;
                var moved = PadNavigator.Move(this, cmd, otherColumn, (sv, d) => { if (d == Core.Input.NavCommand.Up) sv.LineUp(); else sv.LineDown(); }, rowFirst: true);
                if (moved is not null) Reveal(moved);
                UpdatePadHint();
                return true;
        }
        return false;
    }

    /// <summary>The footer says what left / right do while a slider has focus (and that the value changes right away).</summary>
    private void UpdatePadHint()
    {
        var f = PadNavigator.FocusOf(this) as FrameworkElement;
        PadHint.Text = f is System.Windows.Controls.Slider s
            ? $"◀ ▶  Left / right change {System.Windows.Automation.AutomationProperties.GetName(s).ToLowerInvariant()} (applies at once) · up / down move on"
            : "";
    }

    private FrameworkElement? FirstControl()
    {
        var sec = new FrameworkElement[] { SecAppearance, SecScreenshots, SecController, SecSteam, SecData }.FirstOrDefault(x => x.Visibility == Visibility.Visible);
        return sec is null ? null : PadNavigator.Collect(sec, null).FirstOrDefault();
    }

    private void Reveal(FrameworkElement el)
    {
        if (!SettingsScroll.IsAncestorOf(el)) return;
        if (ReferenceEquals(el, FirstControl())) { SettingsScroll.ScrollToTop(); return; } // the section title comes back too
        el.BringIntoView(new Rect(-16, -24, el.ActualWidth + 32, el.ActualHeight + 48));
    }
}
