using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using VNLibrary.ViewModels;
using VNLibrary.Views;
using VNLibrary.Core;
using VNLibrary.Core.Input;
using VNLibrary.Core.Saves;
using VNLibrary.Services;

namespace VNLibrary;

/// <summary>
/// v1.24 TV Details focus order. The panel is a fixed header (Play, Note, Status, Close) over a scrolling body (About, Newest
/// save, Screenshots). D-pad moves follow the reading order (<see cref="OrderedNav"/>) instead of plain geometry, which used to
/// jump from a screenshot straight to a header button: inside the screenshot grid first, then the source tabs, then Show
/// thumbnail, then About (its text is a reading target of its own when there is no Read more), and only from About up into
/// the header.
/// </summary>
public partial class MainWindow
{
    /// <summary>The header button Up from the body returns to (the one last used before moving down).</summary>
    private FrameworkElement? _tvDetailsLastHeader;

    private FrameworkElement? TvDetailsNavMove(FrameworkElement f, NavCommand cmd)
    {
        var header = PadNavigator.Collect(TvDetailsActions, null);
        // About's text is a stop of its own only when there is no Read more (Read more is then About's stop).
        var body = PadNavigator.Collect(TvDetailsScrollContent, fe => ReferenceEquals(fe, TvDetailsAbout) && TvDetailsMore.IsVisible);
        var hr = header.Select(h => PadNavigator.RectIn(h, TvDetailsActions)).ToList();
        var br = body.Select(b => PadNavigator.RectIn(b, TvDetailsScrollContent)).ToList();
        bool fromHeader = TvDetailsTop.IsAncestorOf(f);
        int from = fromHeader ? header.IndexOf(f) : body.IndexOf(f);
        int last = _tvDetailsLastHeader is { } lh ? header.IndexOf(lh) : -1;
        double top = TvDetailsScroll.VerticalOffset - TvDetailsScrollContent.Margin.Top;
        var step = OrderedNav.Step(hr, br, fromHeader, from, cmd, last, top, top + TvDetailsScroll.ViewportHeight);
        if (step is not { } s)
        {
            // Nothing further down: let the rest of the text glide into view (the end of a long gallery stays readable).
            if (cmd == NavCommand.Down && !fromHeader) TvDetailsScroll.ScrollToVerticalOffset(Math.Min(TvDetailsScroll.ScrollableHeight, TvDetailsScroll.VerticalOffset + 160));
            return null;
        }
        var target = s.Header ? header[s.Index] : body[s.Index];
        // Entering the source tabs from above or below reaches the source being shown, not whichever tab is nearer.
        if (target is RadioButton && TvDetailsShotTabs.IsAncestorOf(target) && !TvDetailsShotTabs.IsAncestorOf(f))
            target = TvShotTabMine.IsChecked == true ? TvShotTabMine : TvShotTabVndb;
        if (fromHeader && !s.Header) _tvDetailsLastHeader = f;
        PadNavigator.SetFocus(target);
        if (s.Header && !fromHeader) TvDetailsScroll.ScrollToVerticalOffset(0); // back at the top: About shows whole under the header
        else if (!s.Header) TvDetailsReveal(target);
        return target;
    }

    /// <summary>About's text as a reading target: A opens the full synopsis, like Read more.</summary>
    private void TvDetailsAbout_Click(object sender, RoutedEventArgs e) => TvDetailsMore_Click(sender, e);

    // ---------- Game menu children: B goes back to the menu row that opened them ----------

    /// <summary>Details opened from the game menu: reopens the menu on its Details row (null: Details was opened directly).</summary>
    private Action? _tvDetailsReturn;
    /// <summary>Technical details opened from the game menu: reopens Artwork &amp; more on that row.</summary>
    private Action? _tvOverlayReturn;

    /// <summary>After a dialog opened from the game menu closes (Artwork, Game settings): back to the same menu row.</summary>
    private void ReturnToTvMenu(Action reopen, string what)
    {
        if (!_tv) return;
        Log.Info($"TV game menu: {what} closed; back to its row");
        reopen();
    }

    // ---------- Controller settings as a TV page ----------

    private ControllerWindow? _tvCtl;
    private EntryViewModel? _tvCtlVm;
    private Action? _tvCtlReturn;
    private bool TvControllerOpen => TvControllerPage.Visibility == Visibility.Visible;

    /// <summary>TV: the game's controller settings inside TV Mode (Desktop keeps its window).</summary>
    private void OpenTvController(EntryViewModel target, Action? back)
    {
        if (!_tv) { OpenController(target); return; }
        var vm = _vm.Entries.FirstOrDefault(x => x.Id == target.Id);
        if (vm is null) return;
        Log.Info($"Controller settings for {vm.Id} ('{vm}') as a TV page");
        var dlg = new ControllerWindow(vm.Model);
        var root = dlg.Detach();
        root.LayoutTransform = new ScaleTransform(1.3, 1.3); // desktop-sized form at couch size (TV scaling comes on top)
        _tvCtl = dlg; _tvCtlVm = vm; _tvCtlReturn = back;
        dlg.Finished += ok => CloseTvController(ok);
        TvControllerCard.Height = Math.Clamp(TvOverlayRoom() - 60, 420, 960); // v1.24: fits every TV UI size
        TvControllerCard.Width = Math.Min(1500, Math.Max(800, TvRoot.ActualWidth / Math.Max(0.1, TvScale.ScaleX) - 120));
        TvControllerHost.Child = root;
        TvControllerPage.Visibility = Visibility.Visible;
        Dispatcher.BeginInvoke(() =>
        {
            var first = PadNavigator.Collect(TvControllerHost, null).FirstOrDefault(c => c.IsVisible);
            if (first is not null) PadNavigator.SetFocus(first);
            QueueTvHints();
            Log.Info($"TV controller page: focus {PadNavigator.DescribeFocus(this)}");
        }, DispatcherPriority.Loaded);
    }

    private void CloseTvController(bool saved)
    {
        if (_tvCtl is not { } dlg || _tvCtlVm is not { } vm) return;
        _tvCtl = null; _tvCtlVm = null;
        var back = _tvCtlReturn; _tvCtlReturn = null;
        TvControllerHost.Child = null;
        TvControllerPage.Visibility = Visibility.Collapsed;
        try { dlg.Close(); } catch (InvalidOperationException) { }
        if (saved && dlg.EntryChanged)
        {
            vm.Refresh();
            SaveLibrary();
            UpdateCaptureHook();
            UpdateGallery(selectionChanged: false);
        }
        Log.Info($"TV controller page closed ({(saved ? "saved" : "cancelled")})");
        if (back is not null && _tv) back();
        else Dispatcher.BeginInvoke(EnsureTvFocus, DispatcherPriority.Loaded);
        QueueTvHints();
    }

    /// <summary>Controller commands on the TV controller page: the D-pad moves row by row, A presses, B cancels, X / Y do nothing.</summary>
    private void HandleTvControllerPad(NavCommand cmd)
    {
        switch (cmd)
        {
            case NavCommand.Back: _tvCtl?.Cancel(); break;
            case NavCommand.Accept:
                if (PadNavigator.FocusOf(this) is FrameworkElement f && TvControllerHost.IsAncestorOf(f)) PadNavigator.Activate(f);
                break;
            case NavCommand.Up or NavCommand.Down or NavCommand.Left or NavCommand.Right:
                var moved = PadNavigator.Move(TvControllerHost, cmd, null, rowFirst: true);
                moved?.BringIntoView(new Rect(-20, -24, moved.ActualWidth + 40, moved.ActualHeight + 48));
                break;
        }
    }

    /// <summary>Keyboard on the TV controller page: Set key… captures the next key; Esc cancels; the rest is the form's own.</summary>
    private bool TvControllerKey(KeyEventArgs e)
    {
        if (!TvControllerOpen || _tvCtl is not { } dlg) return false;
        if (dlg.IsCapturingKey) { dlg.ForwardKey(e); return true; }
        if (e.Key == Key.Escape) { e.Handled = true; dlg.Cancel(); return true; }
        return false;
    }

    // ---------- TV UI size ----------

    /// <summary>Settings changed the TV UI size: re-scale now (the layout re-flows; focus stays where it is).</summary>
    public void ApplyTvUiSize()
    {
        if (!_tv) return;
        UpdateTvScale();
        Dispatcher.BeginInvoke(() =>
        {
            if (TvDetailsOpen) FitTvAbout();
            if (PadNavigator.FocusOf(this) is FrameworkElement f && TvRoot.IsAncestorOf(f)) TvReveal(f);
        }, DispatcherPriority.Loaded);
    }

    /// <summary>Height (layout units) the sheets and pages may use: the TV layout minus the footer and some air.</summary>
    private double TvOverlayRoom() => TvSheet.Parent is FrameworkElement host && host.ActualHeight > 0 ? host.ActualHeight : 1080;

    // ---------- Section 3: TV launch menu (A on a Library cover) ----------

    /// <summary>Newest save chosen in the launch menu: once the save section has read the saves, focus goes to it.</summary>
    private bool _tvFocusSaveWhenReady;

    /// <summary>A on a TV Library cover: the launch menu when it's on in Settings, else the game starts at once (as before).</summary>
    private void TvCoverAccept(EntryViewModel vm, FrameworkElement cover)
    {
        if (!S.Settings.TvLaunchSheet) { Launch(vm, "TV Mode Library"); return; }
        OpenTvLaunchSheet(vm, cover, null);
    }

    /// <summary>
    /// v1.24 compact launch menu: Play (the usual launch), Newest save (information only: date, label, picture; it never loads or
    /// writes a save) when the edition's saves are supported, and Controller settings. B closes it and focus stays on the cover.
    /// </summary>
    private void OpenTvLaunchSheet(EntryViewModel vm, FrameworkElement cover, string? focusKey)
    {
        var restore = TvGameRestore(vm, "cover", null);
        void Back(string key) => OpenTvLaunchSheet(vm, cover, key);
        var rows = new List<SheetRow>
        {
            new(null, false, "Play", false, "Play", () => Launch(vm, "TV launch menu")) { Glyph = "", Primary = true, Key = "play" },
        };
        bool saves = SaveDetection.LocationFor(vm.Model, SteamInstallDirCached, DebugSaveDir) is not null;
        if (saves)
        {
            string note = _saves is { } known && known.Id == vm.Id && known.Summary.Newest is { } n ? SaveDetection.WhenText(n, DateTime.Now) : "Date, label, picture";
            rows.Add(new SheetRow(null, false, "Newest save", false, $"Newest save: {note}", () =>
            {
                _tvFocusSaveWhenReady = true;
                OpenTvDetails(vm, "cover", "launch menu: Newest save");
                _tvDetailsReturn = () => Back("save");
                FocusTvSaveSection();
            }) { Glyph = "", Note = note, Key = "save" });
        }
        rows.Add(new SheetRow(null, false, "Controller settings", false, "Controller settings", () => OpenTvController(vm, () => Back("controller"))) { Glyph = "", Key = "controller" });
        OpenTvSheet(vm.Title, saves ? "Newest save only shows what's in it; it never loads or changes a save." : vm.Edition ?? "", rows, cover, "launch menu", focusKey: focusKey, onCancel: restore, width: 700);
    }

    /// <summary>Newest save chosen: focus Show thumbnail (or the section's place) once the saves are read, with the section in view.</summary>
    private void FocusTvSaveSection()
    {
        if (!_tvFocusSaveWhenReady || !TvDetailsOpen) return;
        if (TvSaveThumbButton.IsVisible) { _tvFocusSaveWhenReady = false; PadNavigator.SetFocus(TvSaveThumbButton); TvDetailsReveal(TvSaveThumbButton); QueueTvHints(); return; }
        if (TvSaveSection.IsVisible && TvSaveWhen.Text is { Length: > 0 } t && t != "Checking…")
        {
            // No picture in this save: the section's text is shown; focus stays on Play.
            _tvFocusSaveWhenReady = false;
            TvDetailsReveal(TvDetailsAbout.IsVisible ? TvDetailsAbout : TvDetailsMore);
            Dispatcher.BeginInvoke(() => TvSaveSection.BringIntoView(), DispatcherPriority.Loaded);
        }
    }

    // ---------- Section 3: My Collections page (TV Library) ----------

    private bool TvCollectionsOpen => TvCollectionsPage.Visibility == Visibility.Visible;

    /// <summary>My Collections: All games, every collection (cover mosaic, name, count) and Manage…; focus on <paramref name="focusId"/>'s card.</summary>
    private void OpenTvCollectionsPage(Guid? focusId, string how)
    {
        if (TvDetailsOpen) CloseTvDetails("My Collections", refocus: false, animate: false);
        if (_tvPage != LibraryPage.Library) ShowTvPage(LibraryPage.Library);
        var ids = _vm.Entries.Select(x => x.Id).ToHashSet();
        TvCollectionsGrid.Children.Clear();
        Button? focus = null;
        void Card(Guid? id, string name, IEnumerable<EntryViewModel> games, int count, bool showing)
        {
            var mosaic = new System.Windows.Controls.Primitives.UniformGrid { Rows = 2, Columns = 2 };
            foreach (var g in games.Take(4)) mosaic.Children.Add(new Image { Source = g.Cover, Stretch = Stretch.UniformToFill, Margin = new Thickness(0, 0, 2, 2) });
            var face = new Grid();
            if (mosaic.Children.Count > 0) face.Children.Add(mosaic);
            else face.Children.Add(new TextBlock { Text = "\uE8F1", FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 54, Foreground = (Brush)FindResource("MutedBrush"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 60) });
            face.Children.Add(new Border
            {
                VerticalAlignment = VerticalAlignment.Bottom, Padding = new Thickness(18, 30, 18, 14),
                Background = new LinearGradientBrush(Color.FromArgb(0, 0x15, 0x0F, 0x11), Color.FromArgb(0xF0, 0x15, 0x0F, 0x11), 90),
                Child = new StackPanel
                {
                    Children =
                    {
                        new TextBlock { Text = name, FontSize = 27, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("T_FFF8F1EC"), TextTrimming = TextTrimming.CharacterEllipsis },
                        new TextBlock { Text = (count == 0 ? "Empty" : count == 1 ? "1 game" : $"{count} games") + (showing ? " · showing" : ""), FontSize = 20, Foreground = (Brush)FindResource("T_FFEADFD9") },
                    },
                },
            });
            var b = new Button { Style = (Style)FindResource("TvCover"), Width = 360, Height = 236, Margin = new Thickness(0, 0, 40, 40), Content = face, Tag = "colcard", DataContext = id };
            System.Windows.Automation.AutomationProperties.SetName(b, $"{name}, {(count == 1 ? "1 game" : $"{count} games")}{(showing ? ", showing" : "")}");
            b.Click += (_, _) => EnterTvCollection(id);
            TvCollectionsGrid.Children.Add(b);
            if (id == focusId) focus = b;
        }
        Card(null, "All games", _vm.Entries, _vm.Entries.Count, !_vm.HasActiveCollection);
        foreach (var c in _vm.Collections.Items.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var games = c.Entries.Select(e => _vm.Entries.FirstOrDefault(x => x.Id == e)).OfType<EntryViewModel>().ToList();
            Card(c.Id, c.Name, games, _vm.Collections.Count(c.Id, ids), _vm.ActiveCollectionId == c.Id);
        }
        var manage = new Button { Style = (Style)FindResource("TvButton"), Tag = "colmanage", Height = 60, Padding = new Thickness(26, 0, 26, 0), Margin = new Thickness(0, 88, 40, 40), VerticalAlignment = VerticalAlignment.Top,
            Content = new StackPanel { Orientation = Orientation.Horizontal, Children =
            {
                new TextBlock { Text = "\uE70F", FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 19, Margin = new Thickness(0, 1, 12, 0), VerticalAlignment = VerticalAlignment.Center },
                new TextBlock { Text = "New, rename or delete…", VerticalAlignment = VerticalAlignment.Center },
            } } };
        System.Windows.Automation.AutomationProperties.SetName(manage, "Manage collections");
        manage.Click += (_, _) => OpenTvCollectionsSheet(manage);
        TvCollectionsGrid.Children.Add(manage);
        int n = _vm.Collections.Items.Count;
        TvCollectionsSub.Text = n == 0
            ? "No collections yet. Choose New to make one, then add games from a game's menu (X → Collections)."
            : $"{n} collection{(n == 1 ? "" : "s")}. A shows its games; B in a collection comes back here.";
        TvCollectionsPage.Visibility = Visibility.Visible;
        UpdateTvEmptyStates();
        TvCollectionsScroll.ScrollToTop();
        var first = focus ?? TvCollectionsGrid.Children.OfType<Button>().First();
        Dispatcher.BeginInvoke(() => { PadNavigator.SetFocus(first); first.BringIntoView(new Rect(-30, -30, first.ActualWidth + 60, first.ActualHeight + 60)); QueueTvHints(); }, DispatcherPriority.Loaded);
        Log.Info($"TV My Collections opened ({how}): {n} collection(s), showing '{_vm.CollectionLabel}'");
    }

    /// <summary>A on a card: the Library shows that collection (All games: everything) with focus on its first game.</summary>
    private void EnterTvCollection(Guid? id)
    {
        CloseTvCollectionsPage(refocus: false);
        if (id is Guid g) OpenCollectionInLibrary(g, "My Collections");
        else { ShowCollection(null, "My Collections"); Dispatcher.BeginInvoke(() => FocusTvGame(null, "cover"), DispatcherPriority.Loaded); }
    }

    private void CloseTvCollectionsPage(bool refocus)
    {
        if (!TvCollectionsOpen) return;
        TvCollectionsPage.Visibility = Visibility.Collapsed;
        TvCollectionsGrid.Children.Clear();
        UpdateTvEmptyStates();
        if (refocus) Dispatcher.BeginInvoke(() => FocusTvGame(null, "cover"), DispatcherPriority.Loaded);
        QueueTvHints();
    }

    private void HandleTvCollectionsPad(NavCommand cmd)
    {
        switch (cmd)
        {
            case NavCommand.Back: CloseTvCollectionsPage(refocus: true); Log.Info("TV My Collections closed (B)"); break;
            case NavCommand.Accept:
                if (PadNavigator.FocusOf(this) is FrameworkElement f && TvCollectionsPage.IsAncestorOf(f)) PadNavigator.Activate(f);
                break;
            case NavCommand.PrevTab or NavCommand.NextTab:
                CloseTvCollectionsPage(refocus: false);
                StepTab(cmd == NavCommand.NextTab ? 1 : -1, cmd == NavCommand.NextTab ? "RB" : "LB");
                break;
            case NavCommand.Up or NavCommand.Down or NavCommand.Left or NavCommand.Right:
                var moved = PadNavigator.Move(TvCollectionsPage, cmd, null, (sv, d) => sv.ScrollToVerticalOffset(sv.VerticalOffset + (d == NavCommand.Up ? -160 : 160)));
                moved?.BringIntoView(new Rect(-30, -30, moved.ActualWidth + 60, moved.ActualHeight + 60));
                break;
        }
    }
}
