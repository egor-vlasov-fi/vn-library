using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using VNLibrary.Controls;
using VNLibrary.Core;
using VNLibrary.Core.Input;
using VNLibrary.Core.Models;
using VNLibrary.Services;
using VNLibrary.ViewModels;

namespace VNLibrary;

/// <summary>
/// v1.21 TV choice sheet: the reading-status picker (and the status filter) in TV Mode as part of the scaled TV layout instead
/// of a context menu, so rows, labels and icons are as large as the other TV controls whatever the screen and its scaling. The
/// saved choice is marked (accent fill, bar and a "Saved" check); the row the controller is on has the white focus ring. Focus
/// starts on the saved choice; A chooses, B / Esc / a click outside cancel, and focus returns to the button that opened it.
/// </summary>
public partial class MainWindow
{
    private sealed record SheetRow(ReadingStatus? Icon, bool ShowIcon, string Label, bool Saved, string AutomationName, Action Choose);

    private bool TvSheetOpen => TvSheet.Visibility == Visibility.Visible;
    private FrameworkElement? _tvSheetAnchor;
    private string _tvSheetName = "";

    private void OpenTvSheet(string title, string subtitle, IReadOnlyList<SheetRow> rows, FrameworkElement anchor, string name)
    {
        _tvSheetAnchor = anchor;
        _tvSheetName = name;
        TvSheetTitle.Text = title;
        TvSheetSubtitle.Text = subtitle;
        TvSheetRows.Children.Clear();
        Button? focus = null;
        foreach (var r in rows)
        {
            var row = new Button { Style = (Style)FindResource("TvSheetRow"), Tag = r.Saved ? "saved" : null };
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var icon = r.ShowIcon ? new StatusIcon { Status = r.Icon, Width = 40, Height = 40, VerticalAlignment = VerticalAlignment.Center }
                : (FrameworkElement)new Border { Width = 40, Height = 40 };
            grid.Children.Add(icon);
            var label = new TextBlock { Text = r.Label, FontSize = 28, FontWeight = r.Saved ? FontWeights.SemiBold : FontWeights.Normal, Margin = new Thickness(22, 0, 0, 2), VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)FindResource("T_FFF8F1EC") };
            Grid.SetColumn(label, 1);
            grid.Children.Add(label);
            if (r.Saved)
            {
                var pill = new Border
                {
                    CornerRadius = new CornerRadius(16), Padding = new Thickness(14, 4, 16, 6), VerticalAlignment = VerticalAlignment.Center,
                    Background = (Brush)FindResource("AccentBrush"),
                    Child = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Children =
                        {
                            new TextBlock { Text = "", FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 18, Margin = new Thickness(0, 3, 9, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)FindResource("OnAccentBrush") },
                            new TextBlock { Text = "Saved", FontSize = 21, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)FindResource("OnAccentBrush") },
                        },
                    },
                };
                Grid.SetColumn(pill, 2);
                grid.Children.Add(pill);
            }
            row.Content = grid;
            var choose = r.Choose;
            row.Click += (_, _) => CloseTvSheet("chosen", choose);
            System.Windows.Automation.AutomationProperties.SetName(row, r.AutomationName + (r.Saved ? " (saved)" : ""));
            TvSheetRows.Children.Add(row);
            if (r.Saved) focus ??= row;
        }
        TvSheet.Visibility = Visibility.Visible;
        var first = focus ?? TvSheetRows.Children.OfType<Button>().FirstOrDefault(b => b.IsEnabled);
        Dispatcher.BeginInvoke(() => { if (first is not null) PadNavigator.SetFocus(first); QueueTvHints(); }, DispatcherPriority.Loaded);
        Log.Info($"TV sheet '{name}' opened: {rows.Count} rows, saved {rows.FirstOrDefault(r => r.Saved)?.Label ?? "none"}; focus on {(focus is null ? "the first row" : "the saved row")}");
    }

    private void CloseTvSheet(string how, Action? choose)
    {
        if (!TvSheetOpen) return;
        TvSheet.Visibility = Visibility.Collapsed;
        TvSheetRows.Children.Clear();
        Log.Info($"TV sheet '{_tvSheetName}' closed ({how})");
        var anchor = _tvSheetAnchor;
        _tvSheetAnchor = null;
        choose?.Invoke();
        Dispatcher.BeginInvoke(() =>
        {
            if (anchor is { IsVisible: true } && !OverlayOpen) { PadNavigator.SetFocus(anchor); if (TvDetails.IsAncestorOf(anchor)) TvDetailsReveal(anchor); }
            else EnsureTvFocus();
            QueueTvHints();
        }, DispatcherPriority.Loaded);
    }

    private void HandleTvSheetPad(NavCommand cmd)
    {
        var rows = TvSheetRows.Children.OfType<Button>().Where(b => b.IsEnabled && b.IsVisible).ToList();
        var f = PadNavigator.FocusOf(this) as Button;
        int i = f is null ? -1 : rows.IndexOf(f);
        switch (cmd)
        {
            case NavCommand.Up or NavCommand.Down:
                if (rows.Count == 0) break;
                // Stops at the ends (no wrap): from the couch, holding Down lands on the last row instead of cycling.
                int next = i < 0 ? 0 : Math.Clamp(i + (cmd == NavCommand.Down ? 1 : -1), 0, rows.Count - 1);
                PadNavigator.SetFocus(rows[next]);
                break;
            case NavCommand.Accept:
                if (i >= 0) PadNavigator.Activate(rows[i]);
                else if (rows.Count > 0) PadNavigator.SetFocus(rows[0]);
                break;
            case NavCommand.Back or NavCommand.Menu or NavCommand.Details:
                CloseTvSheet(cmd == NavCommand.Back ? "B" : cmd.ToString(), null);
                break;
        }
        QueueTvHints();
    }

    private bool TvSheetKey(KeyEventArgs e)
    {
        if (!TvSheetOpen) return false;
        switch (e.Key)
        {
            case Key.Up: HandleTvSheetPad(NavCommand.Up); return true;
            case Key.Down: HandleTvSheetPad(NavCommand.Down); return true;
            case Key.Enter or Key.Space: HandleTvSheetPad(NavCommand.Accept); return true;
            case Key.Escape: CloseTvSheet("Esc", null); return true;
            case Key.Tab or Key.Left or Key.Right: return true; // focus stays in the sheet
        }
        return false;
    }

    private void TvSheetScrim_MouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        CloseTvSheet("click outside", null);
    }

    /// <summary>TV: set one edition's reading status (Reading, On hold, Finished, Plan to read, Clear status).</summary>
    private void OpenTvStatusSheet(EntryViewModel vm, FrameworkElement anchor)
    {
        var rows = new List<SheetRow>();
        foreach (ReadingStatus? st in ReadingStatusText.All.Cast<ReadingStatus?>().Append(null))
        {
            var status = st;
            bool saved = status is not null && status == vm.Status;
            string label = status is null ? "Clear status" : ReadingStatusText.Name(status);
            rows.Add(new SheetRow(status, true, label, saved, $"Status: {label}", () => SetReadingStatus(vm, status)));
        }
        OpenTvSheet("Reading status", $"{vm.Title} · set by you; launching never changes it", rows, anchor, "reading status");
        if (vm.Status is null && TvSheetRows.Children.OfType<Button>().LastOrDefault() is { } clear) clear.IsEnabled = false; // nothing to clear
    }

    /// <summary>TV: the Library status filter (All, each status, No status).</summary>
    private void OpenTvStatusFilterSheet(FrameworkElement anchor, string subtitle, StatusChoice? current, Action<StatusChoice> apply)
    {
        var rows = StatusChoice.Picker.Select(c => new SheetRow(c.Status, !c.IsAll && c.Status is not null, c.Label, current == c, $"Show: {c.Label}", () => apply(c))).ToList();
        OpenTvSheet("Show", subtitle, rows, anchor, "status filter");
    }
}
