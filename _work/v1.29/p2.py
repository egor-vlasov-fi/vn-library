patch('MainWindow.V124.cs', [
('''        if (!_tvFocusSaveWhenReady || !TvDetailsOpen) return;
        if (TvSaveThumbButton.IsVisible) { _tvFocusSaveWhenReady = false; PadNavigator.SetFocus(TvSaveThumbButton); TvDetailsReveal(TvSaveThumbButton); QueueTvHints(); return; }
        if (TvSaveSection.IsVisible && TvSaveWhen.Text is { Length: > 0 } t && t != "Checking…")
        {
            // No picture in this save: the section's text is shown; focus stays on Play.
            _tvFocusSaveWhenReady = false;
            TvDetailsReveal(TvDetailsAbout.IsVisible ? TvDetailsAbout : TvDetailsMore);
            Dispatcher.BeginInvoke(() => TvSaveSection.BringIntoView(), DispatcherPriority.Loaded);
        }''', '''        if (!_tvFocusSaveWhenReady || !TvDetailsOpen) return;
        // v1.29: the newest save is part of Read more; it opens with the save in view once the saves have been read.
        if (TvSaveSection.Visibility == Visibility.Visible && TvSaveWhen.Text is { Length: > 0 } t && t != "Checking…")
        {
            _tvFocusSaveWhenReady = false;
            FitTvAbout();
            SetTvReadMore(true, "launch menu: Newest save", focusSave: true);
        }'''),
('''        var restore = TvGameRestore(vm, "cover", null);''',
 '''        // v1.29: back to where A was pressed (a rail cover, a Library cover or a Play Next poster)
        var restore = TvGameRestore(vm, cover.Tag as string is { Length: > 0 } ct ? ct : "cover", (cover.DataContext as PlayNextRowViewModel)?.Id);'''),
])
patch('MainWindow.Saves.cs', [
('''        SaveSection.Visibility = TvSaveSection.Visibility = Visibility.Visible;
        bool sameGame''', '''        SaveSection.Visibility = TvSaveSection.Visibility = Visibility.Visible;
        if (_tv && TvDetailsOpen) Dispatcher.BeginInvoke(FitTvAbout, DispatcherPriority.Loaded); // v1.29: Read more also opens the newest save
        bool sameGame'''),
])
patch('MainWindow.xaml.cs', [
('''        if (_tv && TvDetailsOpen && _focusBeforeOverlay is FrameworkElement { IsVisible: true } tvf && TvDetails.IsAncestorOf(tvf)) { PadNavigator.SetFocus(tvf); TvDetailsReveal(tvf); QueueTvHints(); }''',
 '''        if (_tv && TvDetailsOpen && wasViewer && ReturnFromViewerToStrip(_viewerIndex)) { QueueTvHints(); } // v1.29: the exact frame it showed last
        else if (_tv && TvDetailsOpen && _focusBeforeOverlay is FrameworkElement { IsVisible: true } tvf && TvDetails.IsAncestorOf(tvf)) { PadNavigator.SetFocus(tvf); TvDetailsReveal(tvf); QueueTvHints(); }'''),
])
patch('MainWindow.Stick.cs', [
('''        if (_tv) return TvDetailsOpen ? (TvDetailsScroll, "TV Details (About / Screenshots)") : null;''',
 '''        if (_tv) return TvDetailsOpen && _tvReadMore ? (TvDetailsScroll, "TV Details synopsis (Read more)") : null; // v1.29: the art and the rest stay still'''),
])
patch('MainWindow.PlayNext.cs', [
('''        var row = (id is Guid g ? _vm.PlayNext.FirstOrDefault(r => r.Id == g) : null) ?? _vm.PlayNext[0];
        FrameworkElement? target = null;''', '''        var row = (id is Guid g ? _vm.PlayNext.FirstOrDefault(r => r.Id == g) : null) ?? _vm.PlayNext[0];
        FrameworkElement? target = null;
        if (_tv && !_tvQueueOpen && _tvPage == LibraryPage.Continue) { SetTvQueueOpen(true, "focus on a queued game", focus: false); TvRoot.UpdateLayout(); } // v1.29'''),
('''        FrameworkElement b = _tv ? (TvPickButton.IsVisible ? TvPickButton : TvEmptyPickButton) : PickButton;''',
 '''        if (_tv && !_tvQueueOpen && _tvPage == LibraryPage.Continue && !TvEmptyPickButton.IsVisible) { SetTvQueueOpen(true, "focus on Pick", focus: false); TvRoot.UpdateLayout(); } // v1.29
        FrameworkElement b = _tv ? (TvPickButton.IsVisible ? TvPickButton : TvEmptyPickButton) : PickButton;'''),
])
patch('MainWindow.V127.cs', [
('''        TvQueueArea.Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed;
        TvQueueBar.Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (n == 0) { TvQueueBar.DataContext = null; return; }
        if (n == 1)
        {
            Grid.SetRow(TvQueueBar, 0); Grid.SetColumn(TvQueueBar, 1);
            TvQueueBar.Margin = new Thickness(4, 0, 0, 60);
            TvQueueClip.Width = 32 + 262 + 30; // the large poster and room for its ring
        }
        else
        {
            Grid.SetRow(TvQueueBar, 1); Grid.SetColumn(TvQueueBar, 0);
            TvQueueBar.Margin = new Thickness(16, 0, 0, 0);
            double room = TvContinueScroll.ActualWidth > 0 ? TvContinueScroll.ActualWidth - 8 : 1100;
            TvQueueClip.Width = Math.Max(QPitch * 2 + 62, Math.Min(1180, room));
        }''', '''        UpdateTvQueueEntry(); // v1.29 the compact entry
        TvQueueArea.Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed;
        TvQueueBar.Visibility = Visibility.Collapsed; // v1.29: a poster's actions are in its X menu
        if (n == 0) { TvQueueBar.DataContext = null; return; }
        if (n == 1) TvQueueClip.Width = 32 + 262 + 30; // the large poster and room for its ring
        else
        {
            double room = TvContinueScroll.ActualWidth > 0 ? TvContinueScroll.ActualWidth - 8 : 1100;
            TvQueueClip.Width = Math.Max(QPitch * 2 + 62, Math.Min(1700, room));
        }'''),
('''        if (QueueRowOf(sender) is not { } row) return;
        if (row.CanPlay) { QueuePlay_Click(sender, e); return; }
        FocusQueue(row.Id, "qremove"); // unavailable or deleted: its actions (Remove is the one that applies)''',
 '''        if (QueueRowOf(sender) is not { } row || sender is not FrameworkElement poster) return;
        // v1.29: A goes through the TV launch menu (Play first), like a rail or Library cover; a game that can't start: its actions
        if (row.CanPlay && row.Entry is { } vm) { TvCoverAccept(vm, poster); return; }
        if (row.Entry is { } other) OpenTvGameSheet(other, poster, "qposter", row.Id);
        else OpenTvQueueRowSheet(row, poster);'''),
])
patch('MainWindow.Tv.cs', [
('''        var vm = f is not null && TvRoot.IsAncestorOf(f) ? f.DataContext as EntryViewModel ?? (f.DataContext as PlayNextRowViewModel)?.Entry : null;
        if (vm is null) return;''', '''        if (f is { DataContext: PlayNextRowViewModel { Entry: null } gone, Tag: "qposter" }) { OpenTvQueueRowSheet(gone, f); return; } // v1.29 a deleted game's poster
        var vm = f is not null && TvRoot.IsAncestorOf(f) ? f.DataContext as EntryViewModel ?? (f.DataContext as PlayNextRowViewModel)?.Entry : null;
        if (vm is null) return;'''),
])
patch('MainWindow.TvMenu.cs', [
('''            new(null, false, queued >= 0 ? $"Remove from Play Next (#{queued + 1})" : "Add to Play Next", false, queued >= 0 ? "Remove from Play Next" : "Add to Play Next",
                () => TogglePlayNext(vm, "TV game menu")) { Glyph = queued >= 0 ? "" : "", Key = "playnext" },''',
 '''            new(null, false, queued >= 0 ? $"Remove from Play Next (#{queued + 1})" : "Add to Play Next", false, queued >= 0 ? "Remove from Play Next" : "Add to Play Next",
                () => { if (queued >= 0 && rowId is Guid q) RemoveFromPlayNext(q, "TV game menu", refocus: true, "qposter"); else TogglePlayNext(vm, "TV game menu"); })
                { Glyph = queued >= 0 ? "" : "", Key = "playnext" },'''),
('''        string sub = vm.Edition is { Length: > 0 } ed ? ed : "";
        OpenTvSheet(vm.Title, sub, rows, anchor, "game menu", back: _tvGameMenuParent, focusKey: focusKey, onCancel: restore, width: TvMenuWidth);''',
 '''        // v1.29: opened from a Play Next poster, its queue actions (Earlier / Later / Remove) come right after Play and Details
        if (rowId is Guid qid && TvQueueRows(qid, vm.Title).ToList() is { Count: > 0 } qrows)
        {
            rows.RemoveAll(r => r.Key == "playnext");
            rows.InsertRange(2, qrows);
        }
        string sub = vm.Edition is { Length: > 0 } ed ? ed : "";
        OpenTvSheet(vm.Title, sub, rows, anchor, "game menu", back: _tvGameMenuParent, focusKey: focusKey, onCancel: restore, width: TvMenuWidth);'''),
])
patch('MainWindow.TvPolish.cs', [
('''                "play" or "cover" or "qplay" => "Play",
                "qposter" => (f!.DataContext as PlayNextRowViewModel)?.CanPlay == true ? "Play" : "Actions", // v1.27''',
 '''                "play" or "cover" or "qplay" or "rcover" => "Play",
                "qposter" => (f!.DataContext as PlayNextRowViewModel)?.CanPlay == true ? "Play" : "Actions", // v1.27
                "qentry" => _tvQueueOpen ? "Hide Play Next" : _vm.PlayNext.Count > 0 ? "Show Play Next" : "Open Play Next", // v1.29'''),
('''            if (onGame && tag != "details") Add("Y", "I", "Details", Cmd(NavCommand.Details));
            if (onGame) Add("X", "Menu", "Game menu", Cmd(NavCommand.Menu));''',
 '''            if (tag is "rcover" && _railPosters.Count > 1) Add("", "←/→", "Browse", () => { }); // v1.29 the rail
            if (onGame && tag != "details") Add("Y", "I", "Details", Cmd(NavCommand.Details));
            if (onGame) Add("X", "Menu", tag == "qposter" ? "Move or remove" : "Game menu", Cmd(NavCommand.Menu));
            else if (tag == "qposter") Add("X", "Menu", "Move or remove", Cmd(NavCommand.Menu));'''),
('''                _ when f is not null && TvQueueBar.IsAncestorOf(f) => "Back to poster", // v1.27''',
 '''                _ when f is not null && TvQueueSection.IsAncestorOf(f) && _tvPage == LibraryPage.Continue => "Close Play Next", // v1.29
                "qentry" when _tvRecent.Count > 0 => "Back to games",'''),
])
