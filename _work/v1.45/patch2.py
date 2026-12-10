import sys
exec(open('_work/v1.45/patch1.py').read().split("src = 'src/VNLibrary/'")[0])
src = 'src/VNLibrary/'
# tabs: CurrentTvTab knows the Game Shelf page; GoTvTab shows it for Want / Discover
edit(src+'MainWindow.V127.cs', '''    private TvTab CurrentTvTab =>
        DiscoverOpen ? TvTab.Discover''', '''    private TvTab CurrentTvTab =>
        GsPageShown ? _gsTab!.Value // v1.45 Game Shelf's Want to play / Discover
        : DiscoverOpen ? TvTab.Discover''')
edit(src+'MainWindow.V127.cs', '''        if (TvDetailsOpen) CloseTvDetails("page changed", refocus: false, animate: false);
        switch (tab)
        {
            case TvTab.Collections:''', '''        if (TvDetailsOpen) CloseTvDetails("page changed", refocus: false, animate: false);
        if (GsDetailsOpen) CloseGsDetails("page changed", refocus: false); // v1.45
        if (GamesActive && tab is TvTab.Want or TvTab.Discover) { ShowGsPage(tab, how); WatchTvFrames($"{TvTabName(from)} → {TvTabName(CurrentTvTab)} ({how})", swTab); return; } // v1.45 Game Shelf's own pages
        if (GsPageShown) { HideGsPage(); _tvPage = LibraryPage.Library; }
        switch (tab)
        {
            case TvTab.Collections:''')
edit(src+'MainWindow.V127.cs', '''        TvTab.Collections => "My Collections", TvTab.Continue => "Continue", TvTab.Want => "Want to read", TvTab.Discover => "Discover", _ => "Library",
    };''', '''        TvTab.Collections => "My Collections", TvTab.Continue => "Continue", TvTab.Want => "Want to read", TvTab.Discover => "Discover", _ => "Library",
    };
    private string TvTabTitle(TvTab t) => GamesActive && t == TvTab.Want ? "Want to play" : TvTabName(t); // v1.45''')
edit(src+'MainWindow.V127.cs', '''        if (_tv && !TvWelcomeOpen) RememberTvPage(cur switch { TvTab.Collections => "Collections", TvTab.Discover => "Discover", _ => _tvPage.ToString() }); // where I left off''',
'''        if (_tv && !TvWelcomeOpen) RememberTvPage(cur switch { TvTab.Collections => "Collections", TvTab.Discover => "Discover", TvTab.Want when GsPageShown => "WantToRead", _ => _tvPage.ToString() }); // where I left off''')
edit(src+'MainWindow.V127.cs', '''            b.ToolTip = TvTabName(t) + (prev''', '''            b.ToolTip = TvTabTitle(t) + (prev''')
# input: Game Details and the Game Shelf page
edit(src+'MainWindow.Tv.cs', '''        if (SeriesOpen) { HandleSeriesPad(cmd); return true; }           // v1.38 Series shelf''', '''        if (SeriesOpen) { HandleSeriesPad(cmd); return true; }           // v1.38 Series shelf
        if (GsDetailsOpen) { HandleGsDetailsPad(cmd); return true; }     // v1.45 Game Shelf Details''')
edit(src+'MainWindow.Tv.cs', '''        if (DiscoverOpen && !inHeader && !TvDetailsOpen) { HandleTvDiscoverPad(cmd); return true; }       // v1.27 Discover tab''', '''        if (DiscoverOpen && !inHeader && !TvDetailsOpen) { HandleTvDiscoverPad(cmd); return true; }       // v1.27 Discover tab
        if (GsPageShown && !inHeader && !TvDetailsOpen) { HandleGsPagePad(cmd); return true; }           // v1.45 Want to play / Discover games''')
edit(src+'MainWindow.Tv.cs', '''        if (Keyboard.FocusedElement is TextBox wtb && WantSearchKey(wtb, key)) return true; // v1.40 Search saved / Search VNDB fields''', '''        if (Keyboard.FocusedElement is TextBox wtb && WantSearchKey(wtb, key)) return true; // v1.40 Search saved / Search VNDB fields
        if (Keyboard.FocusedElement is TextBox gtb && GsSearchKey(gtb, key)) return true; // v1.45 game catalog search
        if (key == Key.F2 && !OskOpen && !TvSheetOpen) { SwitchShelf(GamesActive ? Core.Games.Shelf.Vn : Core.Games.Shelf.Games, "F2"); return true; } // v1.45
        if (GsDetailsOpen && !TvSheetOpen && GsDetailsKey(e)) return true; // v1.45''')
edit(src+'MainWindow.Tv.cs', '''        || PickerOverlay.Visibility == Visibility.Visible || TvSheetOpen || SeriesOpen || ProfileOpen''', '''        || PickerOverlay.Visibility == Visibility.Visible || TvSheetOpen || SeriesOpen || GsDetailsOpen || ProfileOpen''')
edit(src+'MainWindow.V130.cs', '''    private bool TvPageCovered => TvVsOpen || SeriesOpen ||''', '''    private bool TvPageCovered => TvVsOpen || SeriesOpen || GsDetailsOpen ||''')
# pages: nothing of the VN pages shows behind the Game Shelf page
edit(src+'MainWindow.Tv.cs', '''        LayoutTvQueue(); // v1.27 Play Next poster row''', '''        if (GsPageShown && _tv) // v1.45 Want to play / Discover games: a page of its own
        {
            foreach (UIElement el in TvPages.Children)
                if (el is FrameworkElement { Name.Length: > 0 } && !ReferenceEquals(el, TvDetails) && el.Visibility != Visibility.Collapsed) el.Visibility = Visibility.Collapsed;
            foreach (var el in new UIElement[] { TvLibraryEmpty, TvNoResults, TvFilterBar, TvCollectionHead, TvWantPage, TvWantEmpty, TvContinueScroll, TvContinueEmpty, TvLibraryScroll, TvLibCarousel })
                el.Visibility = Visibility.Collapsed;
        }
        LayoutTvQueue(); // v1.27 Play Next poster row''')
# hints
edit(src+'MainWindow.TvPolish.cs', '''        else if (SeriesOpen && !TvSheetOpen && f is not (MenuItem or ComboBoxItem))
        {''', '''        else if (GsDetailsOpen && !TvSheetOpen && f is not (MenuItem or ComboBoxItem)) // v1.45 Game Details
        {
            foreach (var (hp, hk, ht, hr) in GsDetailsHints()) { if (!pad && hk.Length == 0) continue; Add(pad ? hp : "", pad && hp.Length > 0 ? "" : hk, ht, hr); }
        }
        else if (GsPageShown && !TvSheetOpen && f is not null && _gsRoot!.IsAncestorOf(f)) // v1.45 Want to play / Discover games
        {
            foreach (var (hp, hk, ht, hr) in GsPageHints(f)) { if (!pad && hk.Length == 0) continue; if (ht.Length == 0) continue; Add(pad ? hp : "", pad && hp.Length > 0 ? "" : hk, ht, hr); }
        }
        else if (SeriesOpen && !TvSheetOpen && f is not (MenuItem or ComboBoxItem))
        {''')
# Details of a game: Game Shelf's own screen
edit(src+'MainWindow.V129Details.cs', '''    private void OpenTvDetails(EntryViewModel vm, string part, string how)
    {''', '''    private void OpenTvDetails(EntryViewModel vm, string part, string how)
    {
        if (GamesActive && _tv) { OpenGsDetailsForEntry(vm, PadNavigator.FocusOf(this) as FrameworkElement, how); return; } // v1.45 Game Shelf Details''')
# Add on Game Shelf
edit(src+'MainWindow.Tv.cs', '''    private void TvAdd_Click(object sender, RoutedEventArgs e) => OpenAddMenu((FrameworkElement)sender);''', '''    private void TvAdd_Click(object sender, RoutedEventArgs e) { if (GamesActive) OpenGsAddSheet((FrameworkElement)sender); else OpenAddMenu((FrameworkElement)sender); } // v1.45''')
print('ok')
