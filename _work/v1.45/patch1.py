import re, sys
def edit(path, old, new, count=1):
    b = open(path, 'rb').read().decode('utf-8')
    crlf = '\r\n' in b
    s = b.replace('\r\n', '\n')
    if s.count(old) < 1: sys.exit(f'NOT FOUND in {path}: {old[:90]!r}')
    if count == 1 and s.count(old) > 1: sys.exit(f'AMBIGUOUS in {path}: {old[:90]!r}')
    s = s.replace(old, new, count)
    if crlf: s = s.replace('\n', '\r\n')
    open(path, 'wb').write(s.encode('utf-8'))
src = 'src/VNLibrary/'
# 1 SaveLibrary routes by shelf
edit(src+'MainWindow.xaml.cs', '''            S.Store.Save(_vm.Entries.Select(e => e.Model));
            return true;''', '''            // v1.45 VN Library entries to library.json (whichever shelf is shown), Game Shelf's to games.json
            S.Store.Save(VnModels);
            if (_gameShelfLoaded && GamesActive) return SaveGameShelf("library");
            return true;''')
# 2 init after collections
edit(src+'MainWindow.xaml.cs', '''        InitCollections();
        _vm.UpdateSharedTitles();''', '''        InitCollections();
        InitGameShelf(); // v1.45 Game Shelf (games.json; shown in TV Mode with the header switch)
        _vm.UpdateSharedTitles();''')
# 3 window state per shelf
edit(src+'MainWindow.xaml.cs', '''        S.Settings.LastSelectedEntry = _vm.Selected?.Id;''', '''        S.Settings.LastSelectedEntry = GamesActive ? _shelfMem[Core.Games.Shelf.Vn].Selected : _vm.Selected?.Id; // v1.45
        if (GamesActive) S.Settings.GameLastSelectedEntry = _vm.Selected?.Id;''')
# 4 queue save
edit(src+'MainWindow.PlayNext.cs', '''            S.Store.SavePlayNext(_queue.Items);''', '''            if (GamesActive) { if (!SaveGameShelf($"Play Next {why}")) return false; } // v1.45 Game Shelf's own queue
            else S.Store.SavePlayNext(_queue.Items);''')
# 5 collections save
edit(src+'MainWindow.Collections.cs', '''        try { S.Store.SaveCollections(_vm.Collections.Items, _vm.ActiveCollectionId); }''', '''        try
        {
            if (GamesActive) { SaveGameShelf("collections"); return; } // v1.45 Game Shelf's own collections
            S.Store.SaveCollections(_vm.Collections.Items, _vm.ActiveCollectionId);
        }''')
# 6 wishlist label keeps "Want to play" on Game Shelf
edit(src+'MainWindow.V121.cs', '''        TvTabWishlistText.Text = text;   // v1.22 TV tab''', '''        TvTabWishlistText.Text = GamesActive ? GsWantTabText() : text;   // v1.22 TV tab (v1.45 Game Shelf: Want to play)''')
# 7 remember page per shelf
edit(src+'MainWindow.TvLook.cs', '''        if (_tvStarting || S.Settings.TvLastPage == v) return;
        S.Settings.TvLastPage = v;''', '''        if (_tvStarting) return;
        if (GamesActive) { if (S.Settings.GameTvLastPage == v) return; S.Settings.GameTvLastPage = v; } // v1.45 each shelf its own
        else { if (S.Settings.TvLastPage == v) return; S.Settings.TvLastPage = v; }''')
# 8 header row: the switch first
edit(src+'MainWindow.V130.cs', '''        var row = new List<FrameworkElement>();
        foreach (var t in TvTabOrder)''', '''        var row = new List<FrameworkElement>();
        if (TvShelfSwitch.IsVisible) row.Add(TvShelfSwitch); // v1.45
        foreach (var t in TvTabOrder)''')
# 9 Back on the switch leaves the header like the other header buttons
edit(src+'MainWindow.Tv.cs', '''        if (ReferenceEquals(f, TvDesktopButton) || ReferenceEquals(f, TvWindowButton)''', '''        if (ReferenceEquals(f, TvShelfSwitch) || ReferenceEquals(f, TvDesktopButton) || ReferenceEquals(f, TvWindowButton)''')
# 10 TV start on the remembered shelf; leaving TV goes back to VN Library
edit(src+'MainWindow.Tv.cs', '''        TvRoot.Visibility = Visibility.Visible;
        ApplyTvOverlayScale();
        InitTvPrompts();
        RefreshTvLists(null);''', '''        TvRoot.Visibility = Visibility.Visible;
        ApplyTvOverlayScale();
        InitTvPrompts();
        if (_gameShelfLoaded) ApplyStartShelf(); // v1.45 the shelf TV Mode was left on
        RefreshTvLists(null);''')
edit(src+'MainWindow.Tv.cs', '''        Log.Info($"TV Mode off ({origin})");''', '''        Log.Info($"TV Mode off ({origin})");
        if (GsDetailsOpen) CloseGsDetails("leaving TV Mode", refocus: false); // v1.45
        HideGsPage();
        LeaveShelfForDesktop(); // v1.45 Desktop Mode shows VN Library''')
# 11 start page on Game Shelf: where it was left
edit(src+'MainWindow.Tv.cs', '''        if (!skipWelcome && S.Settings.TvWelcome) { ShowTvWelcome(); return; } // v1.26
        _tvStarting = false;''', '''        if (!skipWelcome && S.Settings.TvWelcome) { ShowTvWelcome(); return; } // v1.26
        _tvStarting = false;
        if (GamesActive && S.Settings.GameTvLastPage is { } gp) // v1.45 Game Shelf opens where it was left
        {
            GoTvTab(TabFromSetting(gp), "TV Mode start (Game Shelf)");
            Dispatcher.BeginInvoke(() => { if (!GsPageShown && PadNavigator.FocusOf(this) is not FrameworkElement { IsVisible: true }) FocusTvGame(null, "cover"); }, DispatcherPriority.Loaded);
            Log.Info($"TV Mode opened on Game Shelf ({gp})");
            return;
        }''')
print('ok')
