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
    public bool TooSmall => !Image.IsFullWindowSize;
    public string Caption => $"{Image.Width}×{Image.Height}" +
        (Image.Width >= 1920 && Image.Height >= 1080 ? " · recommended" : TooSmall ? " · below 1280×720" : "") +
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

    public BackgroundPickerWindow(LibraryEntry entry)
    {
        InitializeComponent();
        DarkWindow.Apply(this);
        _entry = entry;
        Fill();
        Closed += (_, _) => _cts.Cancel();
    }

    private void Fill()
    {
        var all = _entry.Vndb?.Screenshots ?? new List<VndbImage>();
        bool showSensitive = ShowSensitiveCheck.IsChecked == true;
        var shown = all.Where(s => showSensitive || !s.IsSensitive)
                       .OrderByDescending(s => s.IsFullWindowSize).ThenByDescending(s => (long)s.Width * s.Height).ToList();
        Shots.ItemsSource = shown.Select(s => new ShotItem { Image = s, Thumb = Remote(s.Thumbnail ?? s.Url, 186) }).ToList();
        int hidden = all.Count - shown.Count;
        ListInfo.Text = _entry.Vndb is null
            ? "Link this edition to VNDB (Edit → Find on VNDB) to choose from its screenshots, or use a local image."
            : all.Count == 0 ? "VNDB has no screenshots for this work."
            : $"{shown.Count} screenshot{(shown.Count == 1 ? "" : "s")}{(hidden > 0 ? $", {hidden} flagged one{(hidden == 1 ? "" : "s")} hidden" : "")}. Thumbnails may show spoilers; check the preview.";
    }

    private void Filter_Changed(object sender, RoutedEventArgs e) => Fill();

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
        PreviewEmpty.Visibility = Visibility.Collapsed;
        if (item.TooSmall)
        {
            PreviewInfo.Text = $"{item.Image.Width}×{item.Image.Height} is below the 1280×720 minimum for a full-window background.";
            return;
        }
        PreviewInfo.Text = $"Downloading {item.Image.Width}×{item.Image.Height} screenshot…";
        try
        {
            var dl = Path.Combine(App.Services.Store.DownloadsDir, $"background-{Guid.NewGuid():N}{Path.GetExtension(new Uri(item.Image.Url).AbsolutePath)}");
            await App.Services.Vndb.DownloadAsync(item.Image.Url, dl, ct);
            var bmp = await Task.Run(() => Art.Load(dl, 1600), ct);
            if (v != _version) return;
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
        await ShowFile(file, bmp);
    }

    private async Task ShowFile(string file, BitmapSource? bmp)
    {
        var size = await Task.Run(() => Art.PixelSize(file));
        PreviewImage.Source = bmp;
        PreviewEmpty.Visibility = bmp is null ? Visibility.Visible : Visibility.Collapsed;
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
        Log.Info($"Background chosen for '{_entry.Title}': {Path.GetFileName(_candidate)}");
        DialogResult = true;
    }
}
