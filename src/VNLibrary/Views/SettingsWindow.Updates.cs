using System.Windows;
using VNLibrary.Services;

namespace VNLibrary.Views;

/// <summary>
/// v1.59 Desktop Settings › About &amp; updates: the same flow as TV Settings (<see cref="UpdateService"/>): installed version and feed,
/// Stable / Preview, Check for updates, Update (progress, Cancel), Restart now (explained before it closes anything), release notes.
/// </summary>
public partial class SettingsWindow
{
    private static UpdateService Upd => UpdateService.Instance;

    private void InitUpdates()
    {
        UpdInstalledText.Text = $"VN Library {UpdateService.InstalledText}";
        (UpdateService.Preview ? UpdPreview : UpdStable).IsChecked = true;
        Upd.Changed += ShowUpdateState;
        Closed += (_, _) => Upd.Changed -= ShowUpdateState;
        ShowUpdateState();
    }

    private void ShowUpdateState()
    {
        var (repo, source) = UpdateService.Feed;
        UpdSourceText.Text = $".NET {Environment.Version} · x64 · installed in {UpdateService.InstallDir}\n" +
                             (repo is null ? $"No update source is set ({source})." : $"Updates come from the Releases of github.com/{repo} ({source}).");
        var st = Upd.State;
        var rel = Upd.Available;
        bool ready = st == UpdateService.Phase.Ready, downloading = st == UpdateService.Phase.Downloading;
        UpdCheckButton.Visibility = downloading || ready ? Visibility.Collapsed : Visibility.Visible;
        UpdCheckButton.IsEnabled = !Upd.Busy && repo is not null;
        UpdUpdateButton.Visibility = rel is not null && !ready ? Visibility.Visible : Visibility.Collapsed;
        UpdUpdateButton.IsEnabled = !Upd.Busy;
        UpdUpdateButton.Content = rel is null ? "Update" : Upd.LastWasError && st == UpdateService.Phase.Available ? $"Try again: update to {rel.Version.ToString(3)}" : $"Update to {rel.Version.ToString(3)}";
        UpdRestartButton.Visibility = ready ? Visibility.Visible : Visibility.Collapsed;
        UpdCancelButton.Visibility = downloading ? Visibility.Visible : Visibility.Collapsed;
        UpdProgress.Visibility = downloading ? Visibility.Visible : Visibility.Collapsed;
        UpdProgress.Value = Upd.Progress;
        UpdStable.IsEnabled = UpdPreview.IsEnabled = !Upd.Busy && !ready;
        UpdStatusText.Text = ready
            ? $"{Upd.Message}\nRestart now closes VN Library, replaces its program files with version {rel?.Version.ToString(3)} and opens it again by itself. Your library, settings, artwork and phone pairing are kept; if the new version doesn't open, this one is put back."
            : Upd.Message ?? (repo is null ? "" : "Asks GitHub for a newer version. Nothing is downloaded until you press Update.");
        UpdStatusText.Foreground = Upd.LastWasError ? (System.Windows.Media.Brush)FindResource("DangerBrush") : (System.Windows.Media.Brush)FindResource("TextBrush");
        bool notes = rel is not null;
        UpdNotesTitle.Visibility = UpdNotesBox.Visibility = notes ? Visibility.Visible : Visibility.Collapsed;
        if (rel is not null)
        {
            UpdNotesTitle.Text = $"What's new in {rel.Version.ToString(3)}{(rel.Prerelease ? " (preview)" : "")}{(rel.Published is { } p ? $" · {p.ToLocalTime():d MMM yyyy}" : "")}";
            UpdNotesText.Text = rel.Notes is { Length: > 0 } n ? (n.Length > 4000 ? n[..4000].TrimEnd() + "…" : n) : "No release notes.";
        }
    }

    private void UpdChannel_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        bool preview = ReferenceEquals(sender, UpdPreview);
        if (preview != UpdateService.Preview) Upd.SetChannel(preview);
    }

    private void UpdCheck_Click(object sender, RoutedEventArgs e) => _ = Upd.CheckAsync("Settings");
    private void UpdUpdate_Click(object sender, RoutedEventArgs e) => _ = Upd.DownloadAsync("Settings");
    private void UpdCancel_Click(object sender, RoutedEventArgs e) => Upd.Cancel();
    private void UpdRestart_Click(object sender, RoutedEventArgs e) { App.Services.SaveSettings(); Upd.InstallAndRestart("Settings"); }
}
