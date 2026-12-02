using System.IO;
using System.Windows;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Storage;
using VNLibrary.Services;

namespace VNLibrary;

/// <summary>
/// v1.26 portable library: Settings › Data › Import library… lands here. The backup is checked and previewed first (nothing is
/// written); "Import and restart" stages it and restarts, and the new start applies it before loading anything (see
/// <see cref="PortableBackup"/>). The outcome is shown once the window is up.
/// </summary>
public partial class MainWindow
{
    private void OpenImportPreview(string file, FrameworkElement? returnFocus)
    {
        ImportPreview preview;
        try { preview = PortableBackup.Inspect(file, S.Store.Load()); }
        catch (BackupException ex)
        {
            Log.Warn($"Import refused at the preview: {ex.Message}");
            MessageBox.Show(this, ex.Message + "\n\nNothing was changed.", "Import library", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        Log.Info($"Import preview: {file}: {preview.Items.Count} editions ({preview.Added} new, {preview.Matched} here), {preview.NeedsRelink.Count()} to relink, {preview.ArtFiles} art files");
        var dlg = new Views.ImportWindow(file, preview, _tv ? Math.Max(1, TvScale.ScaleX * 1.3) : 1) { Owner = this };
        if (dlg.ShowDialog() != true || dlg.Confirmed is not { } options)
        {
            Dispatcher.BeginInvoke(() => { if (returnFocus is { IsVisible: true }) PadNavigator.SetFocus(returnFocus); else if (_tv) EnsureTvFocus(); }, DispatcherPriority.Loaded);
            return;
        }
        try { PortableBackup.Stage(file, S.Paths, options); }
        catch (Exception ex)
        {
            Log.Error("Couldn't stage the import", ex);
            MessageBox.Show(this, $"Couldn't prepare the import: {ex.Message}\n\nNothing was changed.", "Import library", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        App.Restart("import");
    }

    /// <summary>After a restart that applied an import: say what happened (and where the copy of the previous data is).</summary>
    private void ShowImportOutcome()
    {
        if (App.ImportOutcome is not { } o) return;
        string text = o.Result is { } r
            ? $"Imported {Path.GetFileName(o.Source)}: {r.Added} new game{(r.Added == 1 ? "" : "s")}, {r.Updated + r.Merged} already here combined{(r.Relinked > 0 ? $", {r.Relinked} relinked" : "")}{(r.ArtFiles > 0 ? $", {r.ArtFiles} artwork files" : "")}.\n\nYour data from before the import is in {r.SnapshotFolder}."
            : $"The import of {Path.GetFileName(o.Source)} didn't complete, so nothing was changed.\n\n{o.Error}";
        Log.Info("Import outcome shown: " + text.Replace("\n", " "));
        _vm.SetStatus(o.Result is not null ? "Import complete." : "Import didn't complete; nothing was changed.", error: o.Result is null);
        if (DebugHooks) return; // verification runs read the log instead of a dialog
        MessageBox.Show(this, text, "Import library", MessageBoxButton.OK, o.Result is null ? MessageBoxImage.Warning : MessageBoxImage.Information);
    }
}
