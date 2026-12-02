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
    private sealed record SheetRow(ReadingStatus? Icon, bool ShowIcon, string Label, bool Saved, string AutomationName, Action Choose)
    {
        /// <summary>v1.22: an icon-font glyph instead of a status icon.</summary>
        public string? Glyph { get; init; }
        /// <summary>v1.22: muted text on the right (the current status, how many collections…).</summary>
        public string? Note { get; init; }
        /// <summary>v1.22: the pill text of the saved / current choice ("Saved", "Showing", "Added").</summary>
        public string SavedText { get; init; } = "Saved";
        /// <summary>v1.22: a group heading (not a choice; focus skips it).</summary>
        public bool Heading { get; init; }
        /// <summary>v1.22: opens another page of the sheet (a chevron on the right); the sheet stays open.</summary>
        public bool Opens { get; init; }
        /// <summary>v1.22: the most important choice (accent icon, semibold).</summary>
        public bool Primary { get; init; }
        public bool Enabled { get; init; } = true;
        /// <summary>v1.22: a toggle that keeps the sheet open (the page redraws itself).</summary>
        public bool Stay { get; init; }
        /// <summary>v1.22: the row's id, so a page can come back to it (B from a sub-page).</summary>
        public string? Key { get; init; }
        /// <summary>v1.24: the shortcut for this row (a pad button: drawn as its Xbox glyph; keyboard: a key cap), never a bare letter.</summary>
        public (string Pad, string Key)? Shortcut { get; init; }
    }

    private bool TvSheetOpen => TvSheet.Visibility == Visibility.Visible;
    private FrameworkElement? _tvSheetAnchor;
    private string _tvSheetName = "";
    /// <summary>v1.22: B on a sub-page goes back to its parent page instead of closing.</summary>
    private Action? _tvSheetBack;
    /// <summary>v1.22: run when the sheet closes without a choice (B / Esc / click outside) instead of refocusing the anchor.</summary>
    private Action? _tvSheetOnCancel;

    private void OpenTvSheet(string title, string subtitle, IReadOnlyList<SheetRow> rows, FrameworkElement anchor, string name, Action? back = null, string? focusKey = null, Action? onCancel = null, double width = 660)
    {
        Cue(UiCue.Confirm, $"sheet '{name}' opened"); // v1.28 (inside a B input this is dropped: B plays Back)
        TvSheetCard.Width = width;
        TvSheetScroll.MaxHeight = Math.Clamp(TvOverlayRoom() - 170, 300, 760); // v1.24: the card stays on screen at every TV UI size (v1.25: FitTvSheet ends it on a whole row)
        TvSheetScrimGhost.BeginAnimation(OpacityProperty, null); TvSheetScrimGhost.Visibility = Visibility.Collapsed; // v1.24: back to a menu: no double dimming
        _tvSheetAnchor = anchor;
        _tvSheetName = name;
        _tvSheetBack = back;
        _tvSheetOnCancel = onCancel;
        TvSheetTitle.Text = title;
        TvSheetSubtitle.Text = subtitle;
        TvSheetSubtitle.Visibility = subtitle.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        TvSheetRows.Children.Clear();
        _tvSheetShortcuts.Clear();
        TvSheetScroll.ScrollToTop();
        Button? focus = null, keyed = null;
        bool firstHeading = true;
        foreach (var r in rows)
        {
            if (r.Heading)
            {
                TvSheetRows.Children.Add(new TextBlock
                {
                    Text = r.Label.ToUpperInvariant(), FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("AccentBrush"),
                    Margin = new Thickness(6, firstHeading ? 0 : 14, 0, 10),
                });
                firstHeading = false;
                continue;
            }
            var row = new Button { Style = (Style)FindResource("TvSheetRow"), Tag = r.Saved ? "saved" : null, IsEnabled = r.Enabled };
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            FrameworkElement icon = r.Glyph is { } g
                ? new TextBlock { Text = g, FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 30, Width = 40, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                    Foreground = (Brush)FindResource(r.Primary ? "AccentBrush" : "T_FFF8F1EC") }
                : r.ShowIcon ? new StatusIcon { Status = r.Icon, Width = 40, Height = 40, VerticalAlignment = VerticalAlignment.Center }
                : new Border { Width = 40, Height = 40 };
            grid.Children.Add(icon);
            var label = new TextBlock { Text = r.Label, FontSize = 28, FontWeight = r.Saved || r.Primary ? FontWeights.SemiBold : FontWeights.Normal, Margin = new Thickness(22, 0, 12, 2),
                VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)FindResource("T_FFF8F1EC"), TextTrimming = TextTrimming.CharacterEllipsis };
            Grid.SetColumn(label, 1);
            grid.Children.Add(label);
            var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (r.Note is { Length: > 0 } note)
                right.Children.Add(new TextBlock { Text = note, FontSize = 22, Margin = new Thickness(0, 0, r.Opens || r.Saved ? 14 : 0, 1), VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)FindResource("T_FFEADFD9") });
            if (r.Shortcut is { } sc)
                right.Children.Add(_tvPadPrompts ? PadGlyph(sc.Pad, 0.8) : new Border
                {
                    CornerRadius = new CornerRadius(6), Padding = new Thickness(9, 1, 9, 3), BorderThickness = new Thickness(1.5), VerticalAlignment = VerticalAlignment.Center,
                    BorderBrush = (Brush)FindResource("T_8CF4ECE7"),
                    Child = new TextBlock { Text = sc.Key, FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("T_FFEADFD9") },
                });
            if (r.Saved)
            {
                right.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(16), Padding = new Thickness(14, 4, 16, 6), VerticalAlignment = VerticalAlignment.Center,
                    Background = (Brush)FindResource("AccentBrush"),
                    Child = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Children =
                        {
                            new TextBlock { Text = "\uE73E", FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 18, Margin = new Thickness(0, 3, 9, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)FindResource("OnAccentBrush") },
                            new TextBlock { Text = r.SavedText, FontSize = 21, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)FindResource("OnAccentBrush") },
                        },
                    },
                });
            }
            if (r.Opens)
                right.Children.Add(new TextBlock { Text = "\uE76C", FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 20, Margin = new Thickness(r.Saved ? 14 : 0, 2, 0, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)FindResource("MutedBrush") });
            Grid.SetColumn(right, 2);
            grid.Children.Add(right);
            row.Content = grid;
            var choose = r.Choose;
            bool opens = r.Opens || r.Stay;
            row.Click += (_, _) => { if (opens) choose(); else CloseTvSheet("chosen", choose); };
            System.Windows.Automation.AutomationProperties.SetName(row, r.AutomationName + (r.Saved ? $" ({r.SavedText.ToLowerInvariant()})" : ""));
            row.GotKeyboardFocus += (_, _) => row.BringIntoView(new Rect(0, -26, row.ActualWidth, row.ActualHeight + 52)); // v1.24: with its glow
            TvSheetRows.Children.Add(row);
            if (r.Shortcut is { } shortcut && r.Enabled) _tvSheetShortcuts[shortcut.Pad] = row; // v1.25: the badge's button really works
            if (r.Saved && r.Enabled) focus ??= row;
            if (focusKey is not null && r.Key == focusKey && r.Enabled) keyed = row;
        }
        bool wasOpen = TvSheet.Visibility == Visibility.Visible;
        TvSheet.Visibility = Visibility.Visible;
        if (Animate) PanelEntrance(TvSheetCard, wasOpen ? 120 : 150, wasOpen ? 6 : 14); // v1.25: same entrance as every TV panel (a sub-page: shorter)
        var first = keyed ?? focus ?? TvSheetRows.Children.OfType<Button>().FirstOrDefault(b => b.IsEnabled);
        Dispatcher.BeginInvoke(() => { FitTvSheet(); if (first is not null) PadNavigator.SetFocus(first); QueueTvHints(); }, DispatcherPriority.Loaded);
        Log.Info($"TV sheet '{name}' opened: {rows.Count(x => !x.Heading)} rows, saved {rows.FirstOrDefault(r => r.Saved)?.Label ?? "none"}; focus on {(keyed is not null ? $"'{focusKey}'" : focus is null ? "the first row" : "the saved row")}");
    }

    /// <summary>
    /// v1.25 a sheet taller than the screen (8 rows at Large TV UI on 1080p) ends on a whole row instead of half a row, and its
    /// bottom edge fades while more rows are below (the fade goes once the last row is in view).
    /// </summary>
    private void FitTvSheet()
    {
        double limit = Math.Clamp(TvOverlayRoom() - 170, 300, 760);
        TvSheetScroll.MaxHeight = limit;
        TvSheetScroll.UpdateLayout();
        double top = TvSheetRows.Margin.Top, glow = TvSheetRows.Margin.Bottom + 10;
        if (TvSheetRows.ActualHeight + top + TvSheetRows.Margin.Bottom <= limit) { UpdateTvSheetFade(); return; }
        double fit = 0;
        foreach (var row in TvSheetRows.Children.OfType<FrameworkElement>().Where(r => r.IsVisible))
        {
            double bottom;
            try { bottom = row.TransformToAncestor(TvSheetRows).Transform(new Point(0, row.ActualHeight)).Y + top; } catch (InvalidOperationException) { continue; }
            if (bottom + glow <= limit) fit = bottom + glow; else break;
        }
        if (fit > 200) TvSheetScroll.MaxHeight = fit;
        UpdateTvSheetFade();
    }

    private bool _tvSheetFadeHooked;

    private void UpdateTvSheetFade()
    {
        if (!_tvSheetFadeHooked) { _tvSheetFadeHooked = true; TvSheetScroll.ScrollChanged += (_, _) => UpdateTvSheetFade(); }
        bool more = TvSheetScroll.ScrollableHeight - TvSheetScroll.VerticalOffset > 1;
        if (!more) { TvSheetScroll.OpacityMask = null; return; }
        if (TvSheetScroll.OpacityMask is not null) return;
        TvSheetScroll.OpacityMask = new LinearGradientBrush(new GradientStopCollection
        {
            new(Colors.Black, 0), new(Colors.Black, 0.86), new(Color.FromArgb(0x30, 0, 0, 0), 1),
        }, new Point(0, 0), new Point(0, 1));
    }

    private void CloseTvSheet(string how, Action? choose)
    {
        if (!TvSheetOpen) return;
        TvSheet.Visibility = Visibility.Collapsed;
        FadeTvSheetScrim();
        TvSheetRows.Children.Clear();
        Log.Info($"TV sheet '{_tvSheetName}' closed ({how})");
        var anchor = _tvSheetAnchor;
        // v1.22: "restore" puts focus back where the sheet was opened from (the game), also after a choice.
        var restore = _tvSheetOnCancel;
        bool detailsBefore = TvDetailsOpen;
        int overlayBefore = OverlaySignature(); // v1.26: a sheet over a page (My Collections) still restores focus on that page
        var focusBefore = PadNavigator.FocusOf(this);
        _tvSheetAnchor = null;
        _tvSheetBack = null;
        _tvSheetOnCancel = null;
        if (choose is not null) CueAction(UiCue.Confirm, $"sheet '{_tvSheetName}' choice", choose); // v1.28: one cue (Launch for Play)
        Dispatcher.BeginInvoke(() =>
        {
            // v1.22: a choice that opened another sheet, an overlay, Details or a screen keeps its own focus.
            if (TvSheetOpen || OskOpen || OverlaySignature() != overlayBefore || (TvDetailsOpen && !detailsBefore)) { QueueTvHints(); return; }
            // The choice already put focus somewhere on screen (e.g. Open collection → its first game): keep it.
            if (choose is not null && PadNavigator.FocusOf(this) is FrameworkElement now && !ReferenceEquals(now, focusBefore) && now.IsVisible
                && TvRoot.IsAncestorOf(now) && !TvSheet.IsAncestorOf(now)) { QueueTvHints(); return; }
            if (restore is not null) { restore(); QueueTvHints(); return; }
            if (anchor is { IsVisible: true } && !OverlayOpen) { PadNavigator.SetFocus(anchor); if (TvDetails.IsAncestorOf(anchor)) TvDetailsReveal(anchor); }
            else EnsureTvFocus();
            QueueTvHints();
        }, DispatcherPriority.Loaded);
    }

    /// <summary>
    /// v1.24: the dimmed backdrop fades out instead of vanishing in one frame, so a choice that opens something (Details slides
    /// in) looks the same as opening it directly. A plain brush, so it costs nothing while the panel slides.
    /// </summary>
    private void FadeTvSheetScrim()
    {
        if (!Animate) return;
        var a = new System.Windows.Media.Animation.DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(170)) { EasingFunction = new System.Windows.Media.Animation.QuadraticEase() };
        a.Completed += (_, _) => { TvSheetScrimGhost.BeginAnimation(OpacityProperty, null); TvSheetScrimGhost.Opacity = 0; TvSheetScrimGhost.Visibility = Visibility.Collapsed; };
        TvSheetScrimGhost.Visibility = Visibility.Visible;
        TvSheetScrimGhost.BeginAnimation(OpacityProperty, a);
    }

    /// <summary>v1.25 rows that show a controller badge (Y Details, X More actions): that button runs the row.</summary>
    private readonly Dictionary<string, Button> _tvSheetShortcuts = new();

    private void HandleTvSheetPad(NavCommand cmd)
    {
        if ((cmd == NavCommand.Details && _tvSheetShortcuts.TryGetValue("Y", out var sb)) || (cmd == NavCommand.Menu && _tvSheetShortcuts.TryGetValue("X", out sb)))
        {
            Log.Info($"TV sheet '{_tvSheetName}': {(cmd == NavCommand.Details ? "Y" : "X")} → '{System.Windows.Automation.AutomationProperties.GetName(sb)}'");
            PadNavigator.SetFocus(sb);
            PadNavigator.Activate(sb);
            QueueTvHints();
            return;
        }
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
                if (next == 0) TvSheetScroll.ScrollToTop(); // v1.22: a group heading above the first row comes back into view
                break;
            case NavCommand.Accept:
                if (i >= 0) PadNavigator.Activate(rows[i]);
                else if (rows.Count > 0) PadNavigator.SetFocus(rows[0]);
                break;
            case NavCommand.Back when _tvSheetBack is { } back:
                Log.Info($"TV sheet '{_tvSheetName}': B → previous page");
                Cue(UiCue.Back, "sheet: back to the previous page"); // v1.28
                back(); // v1.22: a sub-page goes back to its parent page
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
            case Key.Escape or Key.Back: HandleTvSheetPad(NavCommand.Back); return true; // v1.22: Esc on a sub-page = back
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
    private void OpenTvStatusSheet(EntryViewModel vm, FrameworkElement anchor, Action? back = null, Action? restore = null)
    {
        var rows = new List<SheetRow>();
        foreach (ReadingStatus? st in ReadingStatusText.All.Cast<ReadingStatus?>().Append(null))
        {
            var status = st;
            bool saved = status is not null && status == vm.Status;
            string label = status is null ? "Clear status" : ReadingStatusText.Name(status);
            rows.Add(new SheetRow(status, true, label, saved, $"Status: {label}", () => SetReadingStatus(vm, status)));
        }
        OpenTvSheet("Reading status", $"{vm.Title} · set by you; launching never changes it", rows, anchor, "reading status", back: back, onCancel: restore,
            width: back is null ? 660 : TvMenuWidth); // v1.22: from the game menu, B goes back to it
        if (vm.Status is null && TvSheetRows.Children.OfType<Button>().LastOrDefault() is { } clear) clear.IsEnabled = false; // nothing to clear
    }

    /// <summary>TV: the Library status filter (All, each status, No status).</summary>
    private void OpenTvStatusFilterSheet(FrameworkElement anchor, string subtitle, StatusChoice? current, Action<StatusChoice> apply)
    {
        var rows = StatusChoice.Picker.Select(c => new SheetRow(c.Status, !c.IsAll && c.Status is not null, c.Label, current == c, $"Show: {c.Label}", () => apply(c))).ToList();
        OpenTvSheet("Show", subtitle, rows, anchor, "status filter");
    }
}
