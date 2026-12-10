patch('MainWindow.Tv.cs', [
('''        TvRecentList.ItemsSource = _tvRecent;
''', ''),
('''        var recent = RecentPlays.Pick(_vm.Entries.Select(e => e.Model)).Select(m => _vm.Entries.First(e => e.Id == m.Id)).ToList();''',
 '''        var recent = RecentPlays.Pick(_vm.Entries.Select(e => e.Model), TvRecentMax).Select(m => _vm.Entries.First(e => e.Id == m.Id)).ToList(); // v1.29 the rail'''),
('''        if (!changed) { UpdateTvEmptyStates(); return; }''', '''        if (!changed) { UpdateTvEmptyStates(); RefreshTvRecentInfo(); return; }'''),
('''        Replace(_tvRecent, recent);
        Replace(_tvLibrary, all);''', '''        bool recentChanged = !recent.SequenceEqual(_tvRecent);
        Replace(_tvRecent, recent);
        Replace(_tvLibrary, all);
        if (recentChanged) RebuildTvRail(); // v1.29
        else RefreshTvRecentInfo();'''),
('''        bool details = TvDetailsOpen;
        TvFeature.Visibility = TvContinueScroll.Visibility == Visibility.Visible && !details ? Visibility.Visible : Visibility.Collapsed;
''', '''        // v1.29: the rail and its title area only when something was played; then Play Next is shown opened (it is all there is).
        bool anyRecent = _tvRecent.Count > 0;
        TvRecentInfo.Visibility = TvRecentClip.Visibility = anyRecent ? Visibility.Visible : Visibility.Collapsed;
        if (cont && !anyRecent && _vm.PlayNext.Count > 0 && !_tvQueueOpen) SetTvQueueOpen(true, "nothing played yet", focus: false);
'''),
('''            foreach (var el in new UIElement[] { TvContinueScroll, TvContinueEmpty, TvFeature, TvLibraryScroll,''', '''            foreach (var el in new UIElement[] { TvContinueScroll, TvContinueEmpty, TvLibraryScroll,'''),
('''        LayoutTvQueue(); // v1.27 Play Next poster row
        UpdateTvTabs();  // v1.27 five tabs''', '''        LayoutTvQueue(); // v1.27 Play Next poster row
        UpdateTvTabs();  // v1.27 five tabs
        // v1.29: while Details rests on top, the page under it stays hidden from focus (it rises again when Details closes).
        if (TvDetailsOpen && _tvDetailsSettled && !_tvDetailsClosing)
            foreach (var u in TvDetailsUnderlay(_tvPage)) if (u.Visibility == Visibility.Visible) u.Visibility = Visibility.Hidden;'''),
('''        if (_tvRecent.Count > 0) { ShowTvPage(LibraryPage.Continue); FocusTvGame(_tvRecent[0], "play"); }
        else if (_vm.PlayNext.Count > 0) { ShowTvPage(LibraryPage.Continue); FocusTvGame(null, "qplay"); } // v1.18: nothing played yet, but games are queued''',
 '''        if (_tvRecent.Count > 0) { ShowTvPage(LibraryPage.Continue); FocusTvGame(_tvRecent[0], "rcover"); }
        else if (_vm.PlayNext.Count > 0) { ShowTvPage(LibraryPage.Continue); FocusTvGame(null, "qposter"); } // v1.18: nothing played yet, but games are queued'''),
# OnTvFocus
('''        if (f.DataContext is EntryViewModel vm && f.Tag is string part && (TvRecentList.IsAncestorOf(f) || TvLibraryList.IsAncestorOf(f)))
        {
            _tvFocus = (vm.Id, part);
            if (!ReferenceEquals(_vm.Selected, vm)) _vm.Selected = vm; // the background and the game menu follow the focus
        }''', '''        if (f.DataContext is EntryViewModel vm && f.Tag is string part && (TvRecentList.IsAncestorOf(f) || TvLibraryList.IsAncestorOf(f)))
        {
            _tvFocus = (vm.Id, part);
            if (!ReferenceEquals(_vm.Selected, vm)) _vm.Selected = vm; // the background and the game menu follow the focus
            if (part == "rcover" && _railPosters.IndexOf(f as Button ?? new Button()) is var ri and >= 0 && ri != _railIndex) SelectTvRail(ri, "focus"); // v1.29 (a click or a restore)
        }'''),
('''            // v1.27 the bar acts on the focused poster; the row glides to keep it in view
            if (qpart == "qposter") { if (!ReferenceEquals(TvQueueBar.DataContext, row)) TvQueueBar.DataContext = row; FollowTvQueue(_vm.PlayNext.IndexOf(row)); }''',
 '''            // v1.27 the row glides to keep the focused poster in view (v1.29: its actions are in X)
            if (qpart == "qposter") { _tvQueueLast = row.Id; if (!ReferenceEquals(TvQueueBar.DataContext, row)) TvQueueBar.DataContext = row; FollowTvQueue(_vm.PlayNext.IndexOf(row)); }'''),
# FocusTvGame continue branch
('''            if (_tvRecent.Count == 0 && _vm.PlayNext.Count > 0) return FocusQueue(null, "qposter"); // v1.27 the first poster
            if (_tvRecent.Count == 0) target = TvBrowseButton;
            else
            {
                vm = vm is not null && _tvRecent.Contains(vm) ? vm : _vm.Selected is { } s && _tvRecent.Contains(s) ? s : _tvRecent[0];
                if (part is not ("play" or "note" or "status" or "details")) part = "play";
                target = TvPart(TvRecentList, vm, part) ?? TvPart(TvRecentList, vm, "play");
            }''', '''            if (_tvRecent.Count == 0 && _vm.PlayNext.Count > 0) return FocusQueue(null, "qposter"); // v1.27 the first poster
            if (part == "qentry" && TvQueueEntry.IsVisible) { FocusTvQueueEntry(); return true; }
            if (_tvRecent.Count == 0) target = TvBrowseButton;
            else
            {
                // v1.29: every Continue part of a game (Play, Note, Status, Details of the old rows) is now its rail cover
                vm = vm is not null && _tvRecent.Contains(vm) ? vm : _vm.Selected is { } s && _tvRecent.Contains(s) ? s : _tvRecent[0];
                return FocusTvRail(vm);
            }'''),
# TvReveal
('''            if (TvRecentList.IsAncestorOf(el)) show = FindCard(el) ?? el;
            else if (TvPlayNextList.IsAncestorOf(el) || TvQueueBar.IsAncestorOf(el)) show = TvQueueArea; // v1.27 posters and their bar together''',
 '''            if (TvRecentList.IsAncestorOf(el)) { TvContinueScroll.ScrollToVerticalOffset(0); return; } // v1.29 the rail with its title area
            else if (TvPlayNextList.IsAncestorOf(el) || TvQueueBar.IsAncestorOf(el)) show = TvQueueArea; // v1.27 posters and their bar together'''),
('''
        static FrameworkElement? FindCard(DependencyObject d)
        {
            while (d is not null and not ContentPresenter) { if (d is Border { Name: "Card" } b) return b; d = VisualTreeHelper.GetParent(d); }
            return null;
        }
''', ''),
# HandleTvPad details branch
('''                case NavCommand.Back or NavCommand.Details: CloseTvDetails(cmd == NavCommand.Back ? "B" : "Y"); break;''',
 '''                case NavCommand.Back when _tvReadMore: SetTvReadMore(false, "B"); break; // v1.29: Read more closes first
                case NavCommand.Back or NavCommand.Details: CloseTvDetails(cmd == NavCommand.Back ? "B" : "Y"); break;'''),
('''                case NavCommand.Menu when inPanel && f!.Tag is "dshot": OpenTvShotSheet(f); break; // v1.25 picture actions on its thumbnail
                case NavCommand.Menu: OpenTvGameMenu(inPanel ? f : TvDetailsPlay); break;''',
 '''                case NavCommand.Menu when inPanel && f!.Tag is "dshot": OpenTvShotSheet(f); break; // v1.25 picture actions on its thumbnail
                case NavCommand.Menu when _tvReadMore: break;
                case NavCommand.Menu: OpenTvGameMenu(inPanel && f!.Tag is "dplay" or "dmore" or "dnote" or "dstatus" or "dclose" ? f : TvDetailsPlay); break;'''),
('''                    if (inPanel) PadNavigator.Activate(f!); else PadNavigator.SetFocus(TvDetailsPlay);''',
 '''                    if (inPanel) PadNavigator.Activate(f!); else PadNavigator.SetFocus(_tvReadMore ? TvDetailsAbout : TvDetailsPlay);'''),
('''                    if (!inPanel) { PadNavigator.SetFocus(TvDetailsPlay); break; }''', '''                    if (!inPanel) { PadNavigator.SetFocus(_tvReadMore ? TvDetailsAbout : TvDetailsPlay); break; }'''),
('''                if (TvQueueMove(f!, cmd)) return true; // v1.27 Play Next posters and their bar''',
 '''                if (TvRailMove(f!, cmd)) return true;  // v1.29 the Continue rail
                if (TvQueueNav(f!, cmd)) return true;  // v1.29 Play Next entry, posters and buttons'''),
# TvBack
('''        if (TvQueueBar.IsAncestorOf(f) && f.DataContext is PlayNextRowViewModel qrow) { FocusQueue(qrow.Id, "qposter"); return; } // v1.27 the bar → its poster
        if (f.Tag is "pick" or "discover" or "wishlist" or "shuffle") { FocusTvGame(null, _tvRecent.Count > 0 ? "play" : "qposter"); return; }''',
 '''        // v1.29: B in opened Play Next closes it (focus on its entry); with nothing played yet the entry is all there is
        if (TvQueueSection.IsAncestorOf(f) && _tvPage == LibraryPage.Continue) { SetTvQueueOpen(false, "B", focus: true); return; }
        if (f.Tag is "pick" or "discover" or "wishlist" or "shuffle") { FocusTvGame(null, _tvRecent.Count > 0 ? "rcover" : "qposter"); return; }'''),
('''        if (f.Tag is "note" or "status" or "details" && f.DataContext is EntryViewModel vm) { FocusTvGame(vm, "play"); return; }''',
 '''        if (f.Tag is "note" or "status" or "details" && f.DataContext is EntryViewModel vm) { FocusTvGame(vm, "rcover"); return; }
        if (ReferenceEquals(f, TvQueueEntry) && _tvRecent.Count > 0) { FocusTvRail(null); return; } // v1.29 back up to the rail'''),
# TvKey
('''        if (TvDetailsOpen && key is Key.Escape or Key.I) { CloseTvDetails(key == Key.I ? "I" : "Esc"); return true; }''',
 '''        if (TvDetailsOpen && key is Key.Escape or Key.Back) { HandleTvPad(NavCommand.Back); return true; } // v1.29: Read more closes first
        if (TvDetailsOpen && key == Key.I) { CloseTvDetails("I"); return true; }'''),
])
