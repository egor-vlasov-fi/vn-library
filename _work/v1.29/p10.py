patch('MainWindow.V124.cs', [
('''    private void OpenTvCollectionsPage(Guid? focusId, string how)
    {''', '''    private void OpenTvCollectionsPage(Guid? focusId, string how, bool focusSection = false, bool focusSort = false)
    {'''),
('''        TvCollectionsGrid.Children.Clear();
        Button? focus = null;
        foreach (var t in CollectionTiles())
        {
            var b = BuildCollectionTile(t, tv: true);
            b.Click += (_, _) => EnterTvCollection(t.Id);
            TvCollectionsGrid.Children.Add(b);
            if (t.Id == focusId) focus = b;
        }''', '''        TvCollectionsGrid.Children.Clear();
        Button? focus = null;
        // v1.29: All games, Favorites, your collections; then the built-in smart collections in a collapsed section
        var tiles = CollectionTiles();
        if (focusId is Guid fg && tiles.FirstOrDefault(x => x.Id == fg) is { } ft0 && InSmartSection(ft0)) _tvSmartOpen = true; // B from one of them: its tile
        var main = tiles.Where(x => !InSmartSection(x)).ToList();
        var smartTiles = tiles.Where(InSmartSection).ToList();
        void AddTile(CollectionTile t)
        {
            var b = BuildCollectionTile(t, tv: true);
            b.Click += (_, _) => EnterTvCollection(t.Id);
            TvCollectionsGrid.Children.Add(b);
            if (t.Id == focusId && (focusId is not null || focus is null)) focus = b;
        }
        foreach (var t in main) AddTile(t);
        TvCollectionsGrid.Children.Add(GridBreak());
        var section = BuildSmartSectionHeader(smartTiles.Count);
        TvCollectionsGrid.Children.Add(section);
        TvCollectionsGrid.Children.Add(GridBreak());
        if (_tvSmartOpen) foreach (var t in smartTiles) AddTile(t);
        if (focusSection) focus = section;
        if (focusSort) focus = TvColSortButton;
        UpdateTvColSortText();'''),
('''        var manage = new Button { Style = (Style)FindResource("TvButton"), Tag = "colmanage", Height = 60, Padding = new Thickness(26, 0, 26, 0), Margin = new Thickness(0, 88, 40, 40), VerticalAlignment = VerticalAlignment.Top,''',
 '''        var manage = new Button { Style = (Style)FindResource("TvButton"), Tag = "colmanage", Height = 60, Padding = new Thickness(26, 0, 26, 0), Margin = new Thickness(0, 88, 40, 40), VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed,'''),
('''        TvCollectionsGrid.Children.Add(manage);''', '''        _ = manage; // v1.29: New collection and the sort are toolbar actions; rename / delete are in Y on a tile'''),
('''            : $"{yours}. A opens one; X edits yours; B in a collection comes back to its tile.";''',
 '''            : $"{yours}. A opens one, Y shows its menu; B inside a collection comes back to its tile.";'''),
('''        var first = focus ?? TvCollectionsGrid.Children.OfType<Button>().First();''',
 '''        var first = focus ?? TvCollectionsGrid.Children.OfType<Button>().First(b => b.IsVisible);'''),
('''            case NavCommand.Menu: // v1.26 X on a tile: edit rule / rename / delete
                if (PadNavigator.FocusOf(this) is FrameworkElement tf && TvCollectionsPage.IsAncestorOf(tf)) OpenTvTileMenu(tf);
                break;''', '''            case NavCommand.Menu or NavCommand.Details: // v1.29 Y (and X, as before) on a tile: its collection menu
                if (PadNavigator.FocusOf(this) is FrameworkElement tf && TvCollectionsPage.IsAncestorOf(tf) && tf.DataContext is CollectionTile) OpenTvCollectionMenu(tf);
                break;'''),
])
patch('MainWindow.TvPolish.cs', [
('''            Add("A", "Enter", f?.Tag is "colmanage" ? "Manage collections" : "Show its games", Cmd(NavCommand.Accept));
            if (f?.DataContext is CollectionTile { Id: Guid tid }) // v1.26
            {
                if (_vm.SmartRules.Get(tid) is not null) Add("X", "Menu", "Edit rule, rename or delete", Cmd(NavCommand.Menu));
                else if (_vm.Collections.Get(tid) is not null) Add("X", "Menu", "Rename or delete", Cmd(NavCommand.Menu));
            }''', '''            Add("A", "Enter", f?.Tag switch
            {
                "colmanage" => "Manage collections", "colnew" => "New collection", "colsort" => $"Sort by {(CollectionOrder.Parse(S.Settings.CollectionSort) == CollectionOrder.ByName ? "newest first" : "name")}",
                "colsmart" => _tvSmartOpen ? "Hide smart collections" : "Show smart collections", _ => "Show its games",
            }, Cmd(NavCommand.Accept));
            if (f?.DataContext is CollectionTile) Add("Y", "I", "Collection menu", Cmd(NavCommand.Details)); // v1.29'''),
])
