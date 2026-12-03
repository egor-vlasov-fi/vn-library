using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using VNLibrary.Core;
using VNLibrary.Core.Models;
using VNLibrary.Core.Storage;
using VNLibrary.Services;

namespace VNLibrary.Views;

/// <summary>
/// v1.26 import preview: what the backup holds, what will happen to games that are already here, the choices (conflicts,
/// settings, artwork), and relinking local games whose program is somewhere else on this PC. Nothing is changed until
/// "Import and restart"; Cancel (B / Esc) leaves everything as it was.
/// </summary>
public sealed class ImportWindow : Window
{
    private readonly string _file;
    private ImportPreview _preview;
    private readonly Dictionary<Guid, string> _relink = new();
    private readonly StackPanel _explain = new(), _relinkList = new();
    private readonly RadioButton _keep, _prefer;
    private readonly CheckBox _settings, _art;
    private readonly TextBlock _relinkHead;
    private readonly Button _find;

    /// <summary>The chosen options when the user confirmed; null when cancelled.</summary>
    public ImportOptions? Confirmed { get; private set; }

    public ImportWindow(string file, ImportPreview preview, double scale)
    {
        _file = file;
        _preview = preview;
        Title = "Import a VN Library backup";
        Width = 760;
        SizeToContent = SizeToContent.Height;
        MaxHeight = SystemParameters.WorkArea.Height - 60;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        DarkWindow.Apply(this);

        var root = new StackPanel { Margin = new Thickness(28, 22, 28, 22) };
        root.Children.Add(new TextBlock { Text = "Import a backup", FontFamily = (FontFamily)FindResource("DisplayFont"), FontSize = 22, FontWeight = FontWeights.SemiBold });
        root.Children.Add(new TextBlock
        {
            Text = $"{Path.GetFileName(file)} · made {(preview.CreatedUtc == default ? "on an unknown date" : preview.CreatedUtc.ToLocalTime().ToString("d MMM yyyy HH:mm"))}{(preview.AppVersion.Length > 0 ? $" by VN Library {preview.AppVersion}" : "")}",
            Margin = new Thickness(0, 4, 0, 14), Foreground = (Brush)FindResource("MutedBrush"), TextWrapping = TextWrapping.Wrap,
        });
        root.Children.Add(_explain);

        root.Children.Add(Label("When a game is already on this PC"));
        _keep = new RadioButton { Content = "Keep this PC's data, fill in what's missing from the backup", IsChecked = true, Margin = new Thickness(0, 4, 0, 4), GroupName = "conflict" };
        _prefer = new RadioButton { Content = "Use the backup's data (this PC's install folders stay)", Margin = new Thickness(0, 4, 0, 4), GroupName = "conflict" };
        System.Windows.Automation.AutomationProperties.SetName(_keep, "Conflicts: keep this PC's data");
        System.Windows.Automation.AutomationProperties.SetName(_prefer, "Conflicts: use the backup's data");
        _keep.Checked += (_, _) => Refresh(); _prefer.Checked += (_, _) => Refresh();
        root.Children.Add(_keep); root.Children.Add(_prefer);
        _settings = new CheckBox { Content = "Also use the backup's settings (theme, text size, TV options…)", Margin = new Thickness(0, 10, 0, 4), IsEnabled = preview.HasSettings };
        _art = new CheckBox { Content = $"Include artwork ({preview.ArtFiles} file{(preview.ArtFiles == 1 ? "" : "s")})", IsChecked = preview.ArtFiles > 0, IsEnabled = preview.ArtFiles > 0, Margin = new Thickness(0, 4, 0, 4) };
        _settings.Checked += (_, _) => Refresh(); _settings.Unchecked += (_, _) => Refresh();
        System.Windows.Automation.AutomationProperties.SetName(_settings, "Also use the backup's settings");
        System.Windows.Automation.AutomationProperties.SetName(_art, "Include artwork");
        root.Children.Add(_settings); root.Children.Add(_art);

        _relinkHead = Label("Local games to relink");
        root.Children.Add(_relinkHead);
        root.Children.Add(_relinkList);
        _find = new Button { Content = "Find them in a folder…", Style = (Style)FindResource("SecondaryButton"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) };
        System.Windows.Automation.AutomationProperties.SetName(_find, "Find missing programs in a folder");
        _find.Click += (_, _) => FindInFolder();
        root.Children.Add(_find);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 22, 0, 0) };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 100, Margin = new Thickness(0, 0, 8, 0), Style = (Style)FindResource("SecondaryButton") };
        var ok = new Button { Content = "Import and restart", IsDefault = true, MinWidth = 160, Style = (Style)FindResource("AccentButton") };
        System.Windows.Automation.AutomationProperties.SetName(ok, "Import and restart");
        System.Windows.Automation.AutomationProperties.SetName(cancel, "Cancel import");
        ok.Click += (_, _) => { Confirmed = Options(); Log.Info($"Import confirmed: {Confirmed.Conflict}, settings {Confirmed.IncludeSettings}, art {Confirmed.IncludeArtwork}, {_relink.Count} relinked"); DialogResult = true; };
        cancel.Click += (_, _) => Log.Info("Import cancelled at the preview (nothing changed)");
        buttons.Children.Add(cancel); buttons.Children.Add(ok);
        root.Children.Add(buttons);

        var scroll = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Content = scroll;
        if (scale > 1.01) { root.LayoutTransform = new ScaleTransform(scale, scale); Width = Math.Min(SystemParameters.WorkArea.Width - 60, Width * scale); }
        Loaded += (_, _) => PadNavigator.SetFocus(ok);
        Refresh();
    }

    private TextBlock Label(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 16, 0, 4) };

    private ImportOptions Options() => new()
    {
        Conflict = _prefer.IsChecked == true ? ImportConflict.PreferBackup : ImportConflict.KeepThisPc,
        IncludeSettings = _settings.IsChecked == true,
        IncludeArtwork = _art.IsChecked == true,
        Relink = new Dictionary<Guid, string>(_relink),
    };

    private void Refresh()
    {
        if (_explain is null || _relinkList is null) return;
        try { _preview = PortableBackup.Inspect(_file, App.Services.Store.Load(), Options()); }
        catch (Exception ex) { Log.Warn($"Import preview refresh failed: {ex.Message}"); }
        _explain.Children.Clear();
        foreach (var line in _preview.Explain(Options()))
            _explain.Children.Add(new TextBlock { Text = "•  " + line, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) });
        _relinkList.Children.Clear();
        var local = _preview.Items.Where(i => i.Source == EntrySource.Local && (i.MissingExe is not null || _relink.ContainsKey(i.BackupId))).ToList();
        _relinkHead.Visibility = _find.Visibility = local.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var i in local)
        {
            var row = new Grid { Margin = new Thickness(0, 4, 0, 4) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            bool done = _relink.TryGetValue(i.BackupId, out var now);
            row.Children.Add(new TextBlock
            {
                Text = done ? $"{i.Title}: {now}" : $"{i.Title}: {i.ExeName} isn't at {i.MissingExe}", TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center,
                Foreground = (Brush)FindResource(done ? "TextBrush" : "WarnBrush"),
            });
            var pick = new Button { Content = done ? "Change…" : "Choose program…", Style = (Style)FindResource("GhostButton"), Margin = new Thickness(10, 0, 0, 0) };
            System.Windows.Automation.AutomationProperties.SetName(pick, $"Choose the program for {i.Title}");
            Grid.SetColumn(pick, 1);
            var item = i;
            pick.Click += (_, _) => ChooseProgram(item);
            row.Children.Add(pick);
            _relinkList.Children.Add(row);
        }
    }

    private void ChooseProgram(VNLibrary.Core.Storage.ImportItem i)
    {
        string? path = Environment.GetEnvironmentVariable("VNLIBRARY_DEBUG_PICK_EXE") is { Length: > 0 } dbg ? dbg : null;
        if (path is null)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = $"Where is {i.ExeName}? ({i.Title})", Filter = "Programs|*.exe|All files|*.*", FileName = i.ExeName ?? "" };
            if (dlg.ShowDialog(this) != true) return;
            path = dlg.FileName;
        }
        _relink[i.BackupId] = path;
        Log.Info($"Import relink: '{i.Title}' → {path}");
        Refresh();
    }

    private void FindInFolder()
    {
        string? folder = Environment.GetEnvironmentVariable("VNLIBRARY_DEBUG_RELINK_DIR") is { Length: > 0 } dbg ? dbg : null;
        if (folder is null)
        {
            var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Folder where your games are on this PC" };
            if (dlg.ShowDialog(this) != true) return;
            folder = dlg.FolderName;
        }
        var found = Relink.FindInFolder(folder, _preview.NeedsRelink);
        foreach (var (k, v) in found) _relink[k] = v;
        Log.Info($"Import relink: searched {folder}, found {found.Count} of {_preview.NeedsRelink.Count()}");
        Refresh();
    }
}
