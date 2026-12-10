using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using VNLibrary.Core;
using VNLibrary.Core.Models;
using VNLibrary.Core.Vndb;
using VNLibrary.Services;

namespace VNLibrary.Views;

public sealed class ShotItem
{
    public required VndbImage Image { get; init; }
    public ImageSource? Thumb { get; init; }
    /// <summary>v1.19: set for the Banner picker (wide images; 1280 px wide minimum).</summary>
    public bool ForBanner { get; init; }
    public bool TooSmall => ForBanner ? !BackgroundPickerWindow.BannerSizeOk(Image.Width, Image.Height) : !Image.IsFullWindowSize;
    public string Caption => $"{Image.Width}×{Image.Height}" +
        (ForBanner
            ? (Image.Width >= 1920 && Image.Width >= Image.Height * 2 ? " · great banner" : TooSmall ? " · below 1280 wide" : Image.Width < Image.Height * 1.6 ? " · will be cropped" : "")
            : (Image.Width >= 1920 && Image.Height >= 1080 ? " · recommended" : TooSmall ? " · below 1280×720" : "")) +
        (Image.IsSensitive ? " · flagged" : "");
}

/// <summary>
/// Pick a full-window background from VNDB screenshots or a local file. Images under 1280×720 are rejected.
/// <see cref="ChosenFile"/> is a local path (the user's file, or a downloaded screenshot) for the Edit window to import.
/// </summary>
public partial class BackgroundPickerWindow : Window
{
    private readonly LibraryEntry _entry;
    private CancellationTokenSource _cts = new();
    private int _version;
    private string? _candidate;

    public string? ChosenFile { get; private set; }
    /// <summary>The chosen file is a VNDB screenshot (not a local image).</summary>
    public bool ChosenFromVndb { get; private set; }
    private readonly bool _banner;
    private bool _fromVndb;

    /// <summary>v1.19 banner minimum: 1280 px wide and at least 300 px tall.</summary>
    public static bool BannerSizeOk(int w, int h) => w >= 1280 && h >= 300;

    /// <param name="banner">Banner mode: wide images, shown in the banner's shape (<paramref name="bannerAspect"/>) with the library's framing.</param>
    public BackgroundPickerWindow(LibraryEntry entry, bool banner = false, double bannerAspect = 3.2, double bannerTarget = 0.5)
    {
        InitializeComponent();
        DarkWindow.Apply(this);
        _entry = entry;
        _banner = banner;
        MinSizeBox.SelectedIndex = banner ? 1 : 0;
        if (banner)
        {
            Title = "Choose a banner";
            ((System.Windows.Controls.TextBlock)((System.Windows.Controls.StackPanel)SubHeading.Parent).Children[0]).Text = "Choose a banner";
            SubHeading.Text = "The wide picture at the top of the Library. Wide images (2:1 or wider) at 1920 px or more look sharpest; 1280 px wide is the minimum. You can drag the framing afterwards.";
            UseButton.Content = "Use as banner";
            WideOnlyCheck.IsChecked = true;
            PreviewShade.Fill = new SolidColorBrush(Color.FromArgb(0x26, 0x0E, 0x10, 0x14));
            PreviewImage.Visibility = Visibility.Collapsed;
            PreviewBanner.Visibility = Visibility.Visible;
            PreviewBanner.BannerTarget = bannerTarget;
            PreviewFrame.VerticalAlignment = VerticalAlignment.Top;
            PreviewFrame.SizeChanged += (_, e) => { if (e.WidthChanged) PreviewFrame.Height = Math.Max(120, e.NewSize.Width / Math.Clamp(bannerAspect, 1.2, 6)); };
        }
        ShowSensitiveCheck.IsChecked = !ArtFilter.HideNsfw; // v1.39 flagged screenshots are listed unless Hide NSFW artwork is on
        Fill();
        Closed += (_, _) => _cts.Cancel();
    }

    private void Fill()
    {
        var all = _entry.Vndb?.Screenshots ?? new List<VndbImage>();
        bool showSensitive = ShowSensitiveCheck.IsChecked == true;
        int minW = MinSizeBox?.SelectedItem is System.Windows.Controls.ComboBoxItem { Tag: string t } && int.TryParse(t, out var mw) ? mw : 0;
        bool wide = WideOnlyCheck?.IsChecked == true;
        var shown = all.Where(s => showSensitive || !s.IsSensitive)
                       .Where(s => s.Width >= minW && (!wide || s.Width * 9 >= s.Height * 16))
                       .OrderByDescending(s => s.IsFullWindowSize).ThenByDescending(s => (long)s.Width * s.Height).ToList();
        Shots.ItemsSource = shown.Select(s => new ShotItem { Image = s, ForBanner = _banner, Thumb = Remote(s.Thumbnail ?? s.Url, 186) }).ToList();
        int hidden = all.Count - shown.Count;
        ListInfo.Text = _entry.Vndb is null
            ? "Link this edition to VNDB (Edit → Find on VNDB) to choose from its screenshots, or use a local image."
            : all.Count == 0 ? "VNDB has no screenshots for this work."
            : $"{shown.Count} screenshot{(shown.Count == 1 ? "" : "s")}{(hidden > 0 ? $", {hidden} flagged one{(hidden == 1 ? "" : "s")} hidden" : "")}. Thumbnails may show spoilers; check the preview.";
    }

    private void Filter_Changed(object sender, RoutedEventArgs e) { if (_entry is not null && Shots is not null) Fill(); }

    private static ImageSource? Remote(string url, int width)
    {
        try
        {
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.UriSource = new Uri(url);
            bi.DecodePixelWidth = width;
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.EndInit();
            return bi;
        }
        catch { return null; }
    }

    private async void Shots_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (Shots.SelectedItem is not ShotItem item) return;
        _cts.Cancel();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        int v = ++_version;
        SetCandidate(null);
        PreviewImage.Source = item.Thumb;
        PreviewBanner.Source = item.Thumb;
        PreviewEmpty.Visibility = Visibility.Collapsed;
        if (item.TooSmall)
        {
            PreviewInfo.Text = _banner ? $"{item.Image.Width}×{item.Image.Height} is below the 1280 px wide minimum for a banner."
                : $"{item.Image.Width}×{item.Image.Height} is below the 1280×720 minimum for a full-window background.";
            return;
        }
        PreviewInfo.Text = $"Downloading {item.Image.Width}×{item.Image.Height} screenshot…";
        try
        {
            var dl = Path.Combine(App.Services.Store.DownloadsDir, $"background-{Guid.NewGuid():N}{Path.GetExtension(new Uri(item.Image.Url).AbsolutePath)}");
            await App.Services.Vndb.DownloadAsync(item.Image.Url, dl, ct);
            var bmp = await Task.Run(() => Art.Load(dl, 1600), ct);
            if (v != _version) return;
            _fromVndb = true;
            await ShowFile(dl, bmp);
        }
        catch (OperationCanceledException) { }
        catch (VndbException ex) { if (v == _version) PreviewInfo.Text = ex.Message; }
    }

    private async void Local_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Title = "Choose a background image (at least 1280×720)", Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp;*.tif;*.tiff|All files|*.*", CheckFileExists = true };
        if (dlg.ShowDialog(this) != true) return;
        _cts.Cancel();
        int v = ++_version;
        Shots.SelectedItem = null;
        var file = dlg.FileName;
        var bmp = await Task.Run(() => Art.Load(file, 1600));
        if (v != _version) return;
        if (bmp is null) { SetCandidate(null); PreviewInfo.Text = $"That image couldn't be read: {Path.GetFileName(file)}. Try a PNG or JPEG."; return; }
        _fromVndb = false;
        await ShowFile(file, bmp);
    }

    private async Task ShowFile(string file, BitmapSource? bmp)
    {
        var size = await Task.Run(() => Art.PixelSize(file));
        PreviewImage.Source = bmp;
        PreviewBanner.Source = bmp;
        PreviewBanner.AutoSubjectX = MainWindow.SubjectFor(file);
        PreviewEmpty.Visibility = bmp is null ? Visibility.Visible : Visibility.Collapsed;
        if (_banner)
        {
            if (size is not { } b || !BannerSizeOk(b.Width, b.Height))
            {
                SetCandidate(null);
                PreviewInfo.Text = size is { } b0 ? $"{b0.Width}×{b0.Height} is below the 1280 px wide minimum for a banner. Choose a larger image." : "That image couldn't be read.";
                return;
            }
            double ratio = (double)b.Width / b.Height;
            PreviewInfo.Text = $"{b.Width}×{b.Height} · " + (b.Width >= 1920 && ratio >= 2 ? "great for the banner"
                : ratio < 1.6 ? "fairly tall: Fill crops the top and bottom (Fit shows it whole)"
                : b.Width < 1920 ? "meets the minimum (1920 px or wider looks sharper)" : "good for the banner")
                + ". Shown as the banner will look at the current window size.";
            SetCandidate(file);
            return;
        }
        if (!Art.IsBackgroundSize(size))
        {
            SetCandidate(null);
            PreviewInfo.Text = size is { } s0 ? $"{s0.Width}×{s0.Height} is below the 1280×720 minimum for a full-window background. Choose a larger image." : "That image couldn't be read.";
            return;
        }
        var s = size!.Value;
        PreviewInfo.Text = $"{s.Width}×{s.Height}{(s.Width >= 1920 && s.Height >= 1080 ? " · great for the full window" : " · meets the 1280×720 minimum (1920×1080 or larger looks sharper)")}. Shown darkened, as in the library.";
        SetCandidate(file);
    }

    private void SetCandidate(string? file)
    {
        _candidate = file;
        UseButton.IsEnabled = file is not null;
    }

    private void Use_Click(object sender, RoutedEventArgs e)
    {
        if (_candidate is null) return;
        ChosenFile = _candidate;
        ChosenFromVndb = _fromVndb;
        Log.Info($"{(_banner ? "Banner" : "Background")} chosen for '{_entry.Title}': {Path.GetFileName(_candidate)}");
        DialogResult = true;
    }
}
