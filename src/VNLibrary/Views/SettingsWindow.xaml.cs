using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using VNLibrary.Core;
using VNLibrary.Core.Steam;
using VNLibrary.Services;

namespace VNLibrary.Views;

public partial class SettingsWindow : Window
{
    private readonly bool _ready;

    public SettingsWindow()
    {
        InitializeComponent();
        DarkWindow.Apply(this);
        TiltCheck.IsChecked = App.Services.Settings.TiltEnabled;
        GlassCheck.IsChecked = App.Services.Settings.GlassEnabled;
        TextSizeSlider.Value = Math.Round(TextScale.UserScale * 100);
        UpdateTextSizeUi();
        // Never taller than the screen: the settings scroll instead (large text sizes).
        MaxHeight = SystemParameters.WorkArea.Height - 40;
        ShutterCheck.IsChecked = App.Services.Settings.ShutterSound;
        PadNavCheck.IsChecked = App.Services.Settings.ControllerNavigation;
        ReturnCheck.IsChecked = App.Services.Settings.ReturnToLauncherOnExit;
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
        DataText.Text = App.Services.Paths.Root;
        var v = typeof(App).Assembly.GetName().Version;
        AboutText.Text = $"VN Library {v?.ToString(3)} · .NET {Environment.Version} · {(Environment.Is64BitProcess ? "x64" : "x86")}";
        UpdateSteamText();
        _ready = true;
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
    }

    private void Done_Click(object sender, RoutedEventArgs e) => Close();
}
