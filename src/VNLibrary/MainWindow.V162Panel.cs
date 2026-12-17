using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Input;
using VNLibrary.Core.Models;
using VNLibrary.Services;

namespace VNLibrary;

/// <summary>
/// v1.62 the launcher's compact overlay panel (Add from Steam, Quick Search): a centred card over a light scrim in the current TV
/// theme's own surfaces (Muted: the dusk card, steel focus, white ring), with a title and destination, one search field, optional
/// filter chips, a status line, the results list (it scrolls inside the card) and a small footer. Keyboard, mouse and controller
/// share one model: Up / Down move field → chips → results → footer, Left / Right move along chips and the footer, A / Enter
/// activates, B / Esc closes (or a page of its own does it first), letters typed anywhere go to the field. In TV Mode A on the field
/// opens the on-screen keyboard (the same one as Search VNDB); the list follows as each letter is typed.
/// </summary>
public partial class MainWindow
{
    internal sealed class LauncherPanel
    {
        public required string Name { get; init; }
        public required Grid Root { get; init; }
        public required Border Card { get; init; }
        public required TextBlock Title { get; init; }
        public required TextBlock Sub { get; init; }
        /// <summary>v1.64 small buttons beside <see cref="Sub"/> (Add from Steam's destination: VN Library / Game Shelf); Up from the field.</summary>
        public required StackPanel Head { get; init; }
        public required TextBox Box { get; init; }
        public required TextBlock Hint { get; init; }
        public required WrapPanel Chips { get; init; }
        public required TextBlock Status { get; init; }
        public required ScrollViewer Scroll { get; init; }
        public required StackPanel List { get; init; }
        public required TextBlock Result { get; init; }
        public required StackPanel Buttons { get; init; }
        public required FrameworkElement Anchor { get; set; }
        /// <summary>Closes the panel (B, Esc, a click outside, Cancel).</summary>
        public Action<string> OnClose { get; set; } = _ => { };
        /// <summary>A / Enter / a click on a result row.</summary>
        public Action<Button, string> OnActivate { get; set; } = (_, _) => { };
        /// <summary>X / Space on a row (Add from Steam: tick it); null = A does it.</summary>
        public Action<Button, string>? OnToggle { get; set; }
        /// <summary>The field's text changed (typed, the on-screen keyboard, pasted).</summary>
        public Action OnQuery { get; set; } = () => { };
        /// <summary>LB / RB: the previous / next filter chip.</summary>
        public bool ChipsCycle { get; set; }
        /// <summary>≡ Menu (the controller's Start button, NavCommand.Window; Ctrl+Enter): the footer's main action (Add). v1.63: 1.62 bound
        /// it to NavCommand.Menu, which is X, so ≡ did nothing and X added.</summary>
        public Action<string>? OnMenu { get; set; }
        /// <summary>Enter in the field activates the first result (Quick Search) instead of moving to it.</summary>
        public bool EnterActivatesFirst { get; set; }
        /// <summary>v1.64 more results below the rendered ones: appends the next batch, true when rows were added (Down on the last row,
        /// or the list scrolled near its end).</summary>
        public Func<bool>? OnMore { get; set; }
        /// <summary>The row focused last (Up from the footer returns there).</summary>
        public Button? LastRow { get; set; }
    }

    private LauncherPanel? _panel;
    private bool PanelOpen => _panel is { Root.Visibility: Visibility.Visible };

    private LauncherPanel BuildLauncherPanel(string name, string title, string boxName, string hint, double width, FrameworkElement anchor)
    {
        var root = new Grid { Visibility = Visibility.Collapsed };
        AutomationProperties.SetName(root, name);
        var scrim = new Border { Background = MutedOn ? MutedSheetScrim : SheetScrim };
        root.Children.Add(scrim);
        var card = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Width = width, CornerRadius = new CornerRadius(26),
            Padding = new Thickness(32, 26, 32, 20), BorderThickness = new Thickness(1.5), LayoutTransform = TvScale,
            Effect = new DropShadowEffect { BlurRadius = 40, ShadowDepth = 8, Direction = 270, Opacity = 0.55, Color = Colors.Black },
        };
        card.SetResourceReference(Border.BackgroundProperty, "T_F51D1518");
        card.SetResourceReference(Border.BorderBrushProperty, "T_40F2A488");
        if (MutedOn) card.Resources["T_40F4ECE7"] = MutedRowFocus; // the focused row's fill: a quiet steel tint in Muted
        var dock = new DockPanel { LastChildFill = true };
        // the head: title (and destination), the field, chips, status
        var head = new StackPanel();
        var titleRow = new DockPanel { Margin = new Thickness(4, 0, 4, 14) };
        var sub = new TextBlock { FontSize = 19, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
        sub.SetResourceReference(TextBlock.ForegroundProperty, "T_FFEADFD9");
        var headButtons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), Visibility = Visibility.Collapsed };
        DockPanel.SetDock(headButtons, Dock.Right);
        DockPanel.SetDock(sub, Dock.Right);
        var titleText = new TextBlock { Text = title, FontSize = 27, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        titleText.SetResourceReference(TextBlock.ForegroundProperty, "T_FFF8F1EC");
        titleRow.Children.Add(headButtons); titleRow.Children.Add(sub); titleRow.Children.Add(titleText);
        head.Children.Add(titleRow);
        var box = new TextBox { Style = (Style)FindResource("TvSearch"), FontSize = 27, Height = 66, Tag = "panelbox", Margin = new Thickness(4, 0, 4, 0) };
        AutomationProperties.SetName(box, boxName);
        var hintText = new TextBlock { Text = hint, FontSize = 24, Margin = new Thickness(58, 0, 0, 1), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        hintText.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        var icon = new TextBlock { Style = (Style)FindResource("Icon"), Text = "", FontSize = 23, Margin = new Thickness(24, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        icon.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        head.Children.Add(new Grid { Children = { box, icon, hintText } });
        var chips = new WrapPanel { Margin = new Thickness(4, 16, 4, 0), Visibility = Visibility.Collapsed };
        head.Children.Add(chips);
        var status = new TextBlock { FontSize = 18, Margin = new Thickness(6, 12, 6, 4), TextWrapping = TextWrapping.Wrap, MaxHeight = 52, TextTrimming = TextTrimming.WordEllipsis };
        status.SetResourceReference(TextBlock.ForegroundProperty, "T_FFEADFD9");
        head.Children.Add(status);
        DockPanel.SetDock(head, Dock.Top);
        dock.Children.Add(head);
        // the footer: the result line on the left, the actions on the right (room for the whole focus ring above and below)
        var foot = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 4, 12), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(buttons, Dock.Right);
        var result = new TextBlock { FontSize = 18, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 18, 0), MaxHeight = 78, TextTrimming = TextTrimming.WordEllipsis };
        result.SetResourceReference(TextBlock.ForegroundProperty, "T_FFEADFD9");
        foot.Children.Add(buttons); foot.Children.Add(result);
        var footHolder = new Border { BorderThickness = new Thickness(0, 1.5, 0, 0), BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)), Child = foot };
        DockPanel.SetDock(footHolder, Dock.Bottom);
        dock.Children.Add(footHolder);
        // the results: their own scroll area (padding inside it, so the first and last row's focus ring is whole)
        var list = new StackPanel { Margin = new Thickness(14, 12, 14, 12) };
        var scroll = new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, PanningMode = PanningMode.VerticalOnly, Margin = new Thickness(-14, 6, -14, 0) };
        dock.Children.Add(scroll);
        card.Child = dock;
        root.Children.Add(card);
        var p = new LauncherPanel { Name = name, Root = root, Card = card, Title = titleText, Sub = sub, Head = headButtons, Box = box, Hint = hintText, Chips = chips, Status = status, Scroll = scroll, List = list, Result = result, Buttons = buttons, Anchor = anchor };
        scrim.MouseLeftButtonDown += (_, e) => { e.Handled = true; p.OnClose("click outside"); };
        // v1.64 the wheel or the scroll bar near the end of the rendered rows loads the next batch (one at a time)
        bool moreQueued = false;
        scroll.ScrollChanged += (_, e) =>
        {
            if (p.OnMore is null || moreQueued || e.VerticalChange <= 0 || scroll.ScrollableHeight <= 0 || scroll.VerticalOffset < scroll.ScrollableHeight - 420) return;
            moreQueued = true;
            Dispatcher.BeginInvoke(() => { moreQueued = false; if (ReferenceEquals(_panel, p)) p.OnMore?.Invoke(); }, DispatcherPriority.Background);
        };
        box.TextChanged += (_, _) => { hintText.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; if (ReferenceEquals(_panel, p)) p.OnQuery(); };
        // above the pages, below the choice sheet (a row's actions open over the panel). v1.64 in the sheet's own parent (TvScaled):
        // 1.62–1.63 looked for the sheet among TvRoot's children, never found it and put the panel on top of everything, so a result's
        // actions opened UNDER the panel (Quick Search: the panel's Close took a click meant for the sheet; Details opened from an action
        // sheet left over the library). TvScaled already scales by the TV UI size, so the card has no scale of its own there.
        if (TvSheet.Parent is Panel host && host.Children.IndexOf(TvSheet) is var at and >= 0)
        {
            card.LayoutTransform = Transform.Identity;
            host.Children.Insert(at, root);
            Panel.SetZIndex(root, Panel.GetZIndex(TvSheet));
        }
        else TvRoot.Children.Add(root);
        Grid.SetRowSpan(root, 3);
        SizeLauncherPanel(p);
        root.SizeChanged += (_, _) => SizeLauncherPanel(p);
        return p;
    }

    /// <summary>A fixed height (results arriving never move the field) that fits the screen at every TV size.</summary>
    private void SizeLauncherPanel(LauncherPanel p)
    {
        double h = (TvRoot.ActualHeight > 0 ? TvRoot.ActualHeight : 1080) / Math.Max(0.5, TvScale.ScaleY);
        double w = (TvRoot.ActualWidth > 0 ? TvRoot.ActualWidth : 1920) / Math.Max(0.5, TvScale.ScaleX);
        p.Card.Height = Math.Clamp(h - 150, 420, 900);
        p.Card.Width = Math.Clamp(Math.Min(p.Card.Width is > 0 and var cw ? cw : 1040, w - 120), 640, 1120);
    }

    private void ShowLauncherPanel(LauncherPanel p, string how)
    {
        _panel = p;
        ((Border)p.Root.Children[0]).Background = MutedOn ? MutedSheetScrim : SheetScrim;
        p.Root.Visibility = Visibility.Visible;
        SizeLauncherPanel(p);
        if (Animate) PanelEntrance(p.Card, 150, 14);
        p.Root.UpdateLayout();
        PadNavigator.SetFocus(p.Box);
        p.Box.CaretIndex = p.Box.Text.Length;
        Log.Info($"{p.Name}: opened ({how}); focus {PadNavigator.DescribeFocus(this)}");
        QueueTvHints();
    }

    /// <summary>Hides the panel and puts focus back on what opened it.</summary>
    private void HideLauncherPanel(LauncherPanel p, string how)
    {
        if (p.Root.Visibility != Visibility.Visible) return;
        if (p.Anchor is { IsVisible: true } a) PadNavigator.SetFocus(a);
        p.Root.Visibility = Visibility.Collapsed;
        if (ReferenceEquals(_panel, p)) _panel = null;
        Log.Info($"{p.Name}: closed ({how}); focus {PadNavigator.DescribeFocus(this)}");
        if (p.Anchor is not { IsVisible: true }) Dispatcher.BeginInvoke(EnsureTvFocus, DispatcherPriority.Loaded);
        QueueTvHints();
    }

    // ---------- rows ----------

    internal sealed record PanelChip(string Text, string Kind);

    /// <summary>One result: optional checkbox, a small cover, the source label, the title, an edition / detail line and status chips.</summary>
    private Button PanelRow(string tag, string source, string sourceKind, string title, string? detail, IEnumerable<PanelChip> chips, string automation,
        bool? check = null, bool checkEnabled = true, Func<Task<ImageSource?>>? cover = null, bool portrait = true)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        if (check is bool on)
        {
            var box = new Border { Width = 32, Height = 32, CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(2), Margin = new Thickness(0, 0, 18, 0), VerticalAlignment = VerticalAlignment.Center, Tag = "check" };
            box.BorderBrush = new SolidColorBrush(checkEnabled ? Color.FromArgb(0xD0, 0xF4, 0xEC, 0xE7) : Color.FromArgb(0x50, 0xF4, 0xEC, 0xE7));
            if (on) box.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
            box.Child = new TextBlock { Style = (Style)FindResource("Icon"), Text = on ? "" : "", FontSize = 18, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            g.Children.Add(box);
        }
        var img = new Image { Stretch = Stretch.UniformToFill };
        var thumb = new Border { Width = portrait ? 52 : 92, Height = portrait ? 74 : 43, CornerRadius = new CornerRadius(6), ClipToBounds = true, Margin = new Thickness(0, 0, 18, 0), VerticalAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)), Child = img };
        Grid.SetColumn(thumb, 1); g.Children.Add(thumb);
        if (cover is not null) _ = cover().ContinueWith(t => { if (t.IsCompletedSuccessfully && t.Result is { } src) img.Source = src; }, TaskScheduler.FromCurrentSynchronizationContext());
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var src = new TextBlock { Text = source.ToUpperInvariant(), FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 2), Foreground = SourceBrush(sourceKind) };
        words.Children.Add(src);
        var t = new TextBlock { Text = title, FontSize = 23, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        t.SetResourceReference(TextBlock.ForegroundProperty, "T_FFF8F1EC");
        words.Children.Add(t);
        var line = new WrapPanel { Margin = new Thickness(0, 5, 0, 0) };
        if (detail is { Length: > 0 })
        {
            var d = new TextBlock { Text = detail, FontSize = 17, Margin = new Thickness(0, 0, 12, 4), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 520 };
            d.SetResourceReference(TextBlock.ForegroundProperty, "T_FFEADFD9");
            line.Children.Add(d);
        }
        foreach (var c in chips) line.Children.Add(Chip(c));
        if (line.Children.Count > 0) words.Children.Add(line);
        Grid.SetColumn(words, 2); g.Children.Add(words);
        var b = new Button { Style = (Style)FindResource("TvQuietButton"), Height = double.NaN, MinHeight = 64, Tag = tag, Content = g, Padding = new Thickness(18, 10, 18, 10), Margin = new Thickness(0, 0, 0, 6),
            HorizontalContentAlignment = HorizontalAlignment.Stretch, HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(b, automation);
        if (check is bool on2) AutomationProperties.SetItemStatus(b, !checkEnabled ? "in library" : on2 ? "checked" : "not checked");
        return b;
    }

    private static Brush SourceBrush(string kind) => kind switch
    {
        "steam" => Frozen(Color.FromRgb(0x8F, 0xB8, 0xDE)),
        "vndb" => Frozen(Color.FromRgb(0xC7, 0xA6, 0xE8)),
        "local" => Frozen(Color.FromRgb(0xE8, 0xC9, 0x8F)),
        _ => Frozen(Color.FromRgb(0xB0, 0xA8, 0xAC)),
    };

    private static SolidColorBrush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    /// <summary>A small status pill: ok (a fact the launcher knows), unknown (not established), warn, info.</summary>
    private static Border Chip(PanelChip c)
    {
        var (bg, fg) = c.Kind switch
        {
            "ok" => (Color.FromArgb(0x40, 0x6F, 0xC2, 0x8B), Color.FromRgb(0xD6, 0xF2, 0xDE)),
            "lib" => (Color.FromArgb(0x48, 0xE8, 0xC9, 0x8F), Color.FromRgb(0xF6, 0xE7, 0xC9)),
            "warn" => (Color.FromArgb(0x48, 0xE0, 0x8A, 0x6A), Color.FromRgb(0xF8, 0xD8, 0xCB)),
            "steam" => (Color.FromArgb(0x40, 0x66, 0x9C, 0xD0), Color.FromRgb(0xD8, 0xE8, 0xF8)),
            "vndb" => (Color.FromArgb(0x40, 0xA2, 0x7C, 0xD0), Color.FromRgb(0xEC, 0xDD, 0xFA)),
            _ => (Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF), Color.FromRgb(0xD4, 0xCC, 0xD0)),
        };
        return new Border
        {
            CornerRadius = new CornerRadius(9), Padding = new Thickness(10, 2, 10, 3), Margin = new Thickness(0, 0, 8, 4), Background = Frozen(bg), VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = c.Text, FontSize = 15, Foreground = Frozen(fg) },
        };
    }

    private Button PanelButton(string text, string tag, Action run, bool accent = false, string? automation = null)
    {
        var b = new Button { Style = (Style)FindResource(accent ? "TvAccentButton" : "TvButton"), Tag = tag, Height = 54, FontSize = 20, Padding = new Thickness(24, 0, 24, 0), Margin = new Thickness(14, 0, 0, 0), Content = text };
        AutomationProperties.SetName(b, automation ?? text);
        b.Click += (_, _) => run();
        return b;
    }

    private Button PanelChipButton(string text, string tag, bool on, Action run)
    {
        var b = new Button { Style = (Style)FindResource(on ? "TvAccentButton" : "TvButton"), Tag = tag, Height = 46, FontSize = 19, Padding = new Thickness(20, 0, 20, 0), Margin = new Thickness(0, 0, 12, 6), Content = text };
        AutomationProperties.SetName(b, text);
        AutomationProperties.SetItemStatus(b, on ? "selected" : "");
        b.Click += (_, _) => run();
        return b;
    }

    // ---------- navigation ----------

    private static List<Button> PanelRows(LauncherPanel p) => p.List.Children.OfType<Button>().Where(b => b.IsVisible && b.IsEnabled).ToList();
    private static List<Button> PanelChips(LauncherPanel p) => p.Chips.Children.OfType<Button>().Where(b => b.IsVisible && b.IsEnabled).ToList();
    private static List<Button> PanelFoot(LauncherPanel p) => p.Buttons.Children.OfType<Button>().Where(b => b.IsVisible && b.IsEnabled).ToList();
    private static List<Button> PanelHead(LauncherPanel p) => p.Head.Children.OfType<Button>().Where(b => b.IsVisible && b.IsEnabled).ToList();

    /// <summary>Brings a row into view inside the results area with a little room above and below (its ring stays whole).</summary>
    private void PanelReveal(LauncherPanel p, FrameworkElement row)
    {
        p.Scroll.UpdateLayout();
        if (!p.Scroll.IsAncestorOf(row)) return;
        var top = row.TranslatePoint(new Point(0, 0), p.Scroll).Y;
        double pad = 22, bottom = top + row.ActualHeight;
        if (top < pad) p.Scroll.ScrollToVerticalOffset(Math.Max(0, p.Scroll.VerticalOffset + top - pad));
        else if (bottom > p.Scroll.ViewportHeight - pad) p.Scroll.ScrollToVerticalOffset(p.Scroll.VerticalOffset + bottom - p.Scroll.ViewportHeight + pad);
    }

    private void PanelFocus(LauncherPanel p, FrameworkElement? f)
    {
        if (f is null) return;
        PadNavigator.SetFocus(f);
        if (f is Button b && p.List.IsAncestorOf(b)) { PanelReveal(p, b); p.LastRow = b; }
        else if (ReferenceEquals(f, p.Box)) p.Scroll.ScrollToVerticalOffset(0);
        Cue(UiCue.Navigate, p.Name);
        QueueTvHints();
    }

    /// <summary>The controller while a panel is open (the on-screen keyboard and a row's action sheet go first).</summary>
    private bool PanelPad(NavCommand cmd)
    {
        if (!PanelOpen || OskOpen || TvSheetOpen || MediaOpen) return false;
        var p = _panel!;
        var f = PadNavigator.FocusOf(this) as FrameworkElement;
        var rows = PanelRows(p); var chips = PanelChips(p); var foot = PanelFoot(p); var head = PanelHead(p);
        bool inBox = ReferenceEquals(f, p.Box), inChips = f is Button cb && chips.Contains(cb), inFoot = f is Button fb && foot.Contains(fb), inHead = f is Button hb && head.Contains(hb);
        int ri = f is Button rb ? rows.IndexOf(rb) : -1;
        if (f is null || (!inBox && !inChips && !inFoot && !inHead && ri < 0)) { PanelFocus(p, p.Box); return true; } // focus wandered: back to the field
        switch (cmd)
        {
            case NavCommand.Back: p.OnClose("B"); return true;
            case NavCommand.Window when p.OnMenu is not null: p.OnMenu("≡ Menu"); return true; // v1.63 Start, from any row, field or chip
            case NavCommand.Down when inHead: PanelFocus(p, p.Box); return true; // v1.64 the destination row → the field
            case NavCommand.Down when ri >= 0 && ri + 1 == rows.Count && p.OnMore?.Invoke() == true:
            {
                // v1.64 the last rendered row: the next batch comes in below and Down goes on to the next game
                p.Root.UpdateLayout();
                var more = PanelRows(p);
                PanelFocus(p, ri + 1 < more.Count ? more[ri + 1] : more[ri]);
                return true;
            }
            case NavCommand.Down:
                if (inBox) PanelFocus(p, (FrameworkElement?)chips.FirstOrDefault() ?? (FrameworkElement?)rows.FirstOrDefault() ?? foot.FirstOrDefault());
                else if (inChips) PanelFocus(p, (FrameworkElement?)rows.FirstOrDefault() ?? foot.FirstOrDefault());
                else if (ri >= 0) PanelFocus(p, ri + 1 < rows.Count ? rows[ri + 1] : (FrameworkElement?)foot.FirstOrDefault() ?? rows[ri]);
                return true;
            case NavCommand.Up:
                if (inFoot) PanelFocus(p, p.LastRow is { IsVisible: true } lr && rows.Contains(lr) ? lr : (FrameworkElement?)rows.LastOrDefault() ?? (FrameworkElement?)chips.FirstOrDefault() ?? p.Box);
                else if (ri > 0) PanelFocus(p, rows[ri - 1]);
                else if (ri == 0) PanelFocus(p, (FrameworkElement?)chips.FirstOrDefault() ?? p.Box);
                else if (inChips) PanelFocus(p, p.Box);
                else if (inBox && head.Count > 0) PanelFocus(p, head.FirstOrDefault(h => AutomationProperties.GetItemStatus(h) == "selected") ?? head[0]); // v1.64 the destination
                return true;
            case NavCommand.Left or NavCommand.Right:
            {
                int d = cmd == NavCommand.Right ? 1 : -1;
                if (inChips) { int i = chips.IndexOf((Button)f!); if (i + d >= 0 && i + d < chips.Count) PanelFocus(p, chips[i + d]); }
                else if (inFoot) { int i = foot.IndexOf((Button)f!); if (i + d >= 0 && i + d < foot.Count) PanelFocus(p, foot[i + d]); }
                else if (inHead) { int i = head.IndexOf((Button)f!); if (i + d >= 0 && i + d < head.Count) PanelFocus(p, head[i + d]); }
                return true;
            }
            case NavCommand.PrevTab or NavCommand.NextTab when p.ChipsCycle && chips.Count > 0:
            {
                int cur = chips.FindIndex(c => AutomationProperties.GetItemStatus(c) == "selected");
                int next = Math.Clamp((cur < 0 ? 0 : cur) + (cmd == NavCommand.NextTab ? 1 : -1), 0, chips.Count - 1);
                if (next != cur) chips[next].RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, chips[next]));
                return true;
            }
            case NavCommand.Accept:
                if (inBox) { OpenOsk(p.Box, $"A on {p.Name}'s field"); return true; }
                if (ri >= 0) { p.OnActivate(rows[ri], "A"); return true; }
                if (f is Button ab) ab.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, ab));
                return true;
            case NavCommand.Details when ri >= 0 && p.OnToggle is not null: // Y also ticks, for one-handed use
                p.OnToggle(rows[ri], "Y");
                return true;
            default: return true; // nothing under the panel reacts while it is open
        }
    }

    /// <summary>Keys while a panel is open: arrows, Enter, Esc and Space as the controller; letters go to the field from anywhere in it.</summary>
    private bool PanelKey(KeyEventArgs e)
    {
        if (!PanelOpen || OskOpen || TvSheetOpen || MediaOpen) return false;
        var p = _panel!;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        bool inBox = ReferenceEquals(Keyboard.FocusedElement, p.Box);
        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        NavCommand? nav = key switch
        {
            Key.Escape => NavCommand.Back,
            Key.Up => NavCommand.Up,
            Key.Down => NavCommand.Down,
            Key.Left or Key.Right when !inBox => key == Key.Left ? NavCommand.Left : NavCommand.Right,
            _ => null,
        };
        if (nav is { } n) { e.Handled = true; PanelPad(n); return true; }
        if (key == Key.Enter)
        {
            e.Handled = true;
            if (inBox && p.EnterActivatesFirst && PanelRows(p).FirstOrDefault() is { } first) { p.OnActivate(first, "Enter (top result)"); return true; }
            if (inBox) { if (PanelRows(p).FirstOrDefault() is { } r0) PanelFocus(p, r0); return true; }
            if (ctrl && p.OnMenu is not null) { p.OnMenu("Ctrl+Enter"); return true; }
            PanelPad(NavCommand.Accept);
            return true;
        }
        if (key == Key.Space && !inBox && PadNavigator.FocusOf(this) is Button sb && p.List.IsAncestorOf(sb))
        {
            e.Handled = true;
            if (p.OnToggle is { } tg) tg(sb, "Space"); else p.OnActivate(sb, "Space");
            return true;
        }
        if (!inBox && !ctrl && (key is >= Key.A and <= Key.Z or >= Key.D0 and <= Key.D9 or >= Key.NumPad0 and <= Key.NumPad9 or Key.OemMinus or Key.OemPeriod or Key.Back))
        {
            // typing from a row or a chip: the letter goes to the field (Backspace edits it)
            p.Box.Focus(); p.Box.CaretIndex = p.Box.Text.Length;
            if (key == Key.Back) { if (p.Box.Text.Length > 0) p.Box.Text = p.Box.Text[..^1]; p.Box.CaretIndex = p.Box.Text.Length; e.Handled = true; }
            return true; // the letter itself arrives as text input in the field
        }
        return false;
    }

    /// <summary>The hints bar while a panel is open.</summary>
    private string PanelHintAccept()
    {
        if (_panel is not { } p) return "Select";
        var f = PadNavigator.FocusOf(this) as FrameworkElement;
        if (ReferenceEquals(f, p.Box)) return "Keyboard";
        if (f is Button b && p.List.IsAncestorOf(b)) return p.OnToggle is null ? "Open" : AutomationProperties.GetItemStatus(b) == "checked" ? "Uncheck" : "Check";
        return f is Button fb ? AutomationProperties.GetName(fb) : "Select";
    }
}
