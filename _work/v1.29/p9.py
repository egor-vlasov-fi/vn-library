patch('MainWindow.MyCollections.cs', [
('''    private sealed record CollectionTile(Guid? Id, string Name, IReadOnlyList<EntryViewModel> Games, int Count, bool Showing, string? Rule = null, string? Glyph = null);''',
 '''    private sealed record CollectionTile(Guid? Id, string Name, IReadOnlyList<EntryViewModel> Games, int Count, bool Showing, string? Rule = null, string? Glyph = null,
        bool BuiltIn = false, bool Pinned = false, DateTime? Created = null);'''),
('''        var ids = _vm.Entries.Select(x => x.Id).ToHashSet();
        var list = new List<CollectionTile> { new(null, "All games", _vm.Entries.ToList(), _vm.Entries.Count, !_vm.HasActiveCollection) };
        foreach (var c in _vm.Collections.Items.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var games = c.Entries.Select(e => _vm.Entries.FirstOrDefault(x => x.Id == e)).OfType<EntryViewModel>().ToList();
            list.Add(new(c.Id, c.Name, games, _vm.Collections.Count(c.Id, ids), _vm.ActiveCollectionId == c.Id));
        }
        // v1.25 smart collections: their games follow the rule (favorite, reading status, last played, source).
        // v1.26 the user's own smart collections (their rule is shown on the tile), then the built-in ones.
        foreach (var r in _vm.SmartRules.Sorted)
        {
            var games = _vm.Entries.Where(e => _vm.InCollection(r.Id, e)).ToList();
            list.Add(new(r.Id, r.Name, games, games.Count, _vm.ActiveCollectionId == r.Id, r.Filter.RuleText(_vm.TagName), ""));
        }
        foreach (var s in SmartCollections.All)
        {
            var games = _vm.Entries.Where(e => _vm.InCollection(s.Id, e)).ToList();
            list.Add(new(s.Id, s.Name, games, games.Count, _vm.ActiveCollectionId == s.Id, s.Rule, s.Glyph));
        }
        return list;''', '''        // v1.29 order: All games, Favorites, then the user's collections (manual and smart; pinned first, then by the chosen sort),
        // then the other built-in smart collections (TV shows those in a collapsed "Smart collections" section).
        var ids = _vm.Entries.Select(x => x.Id).ToHashSet();
        var pinned = S.Settings.PinnedCollections;
        var list = new List<CollectionTile> { new(null, "All games", _vm.Entries.ToList(), _vm.Entries.Count, !_vm.HasActiveCollection, BuiltIn: true) };
        CollectionTile Builtin(SmartCollections.Smart s)
        {
            var games = _vm.Entries.Where(e => _vm.InCollection(s.Id, e)).ToList();
            return new(s.Id, s.Name, games, games.Count, _vm.ActiveCollectionId == s.Id, s.Rule, s.Glyph, BuiltIn: true);
        }
        list.Add(Builtin(SmartCollections.Favorites));
        var mine = new Dictionary<Guid, CollectionTile>();
        foreach (var c in _vm.Collections.Items)
        {
            var games = c.Entries.Select(e => _vm.Entries.FirstOrDefault(x => x.Id == e)).OfType<EntryViewModel>().ToList();
            mine[c.Id] = new(c.Id, c.Name, games, _vm.Collections.Count(c.Id, ids), _vm.ActiveCollectionId == c.Id, Pinned: pinned.Contains(c.Id), Created: c.CreatedUtc);
        }
        // v1.26 the user's own smart collections (their rule is shown on the tile)
        foreach (var r in _vm.SmartRules.Items)
        {
            var games = _vm.Entries.Where(e => _vm.InCollection(r.Id, e)).ToList();
            mine[r.Id] = new(r.Id, r.Name, games, games.Count, _vm.ActiveCollectionId == r.Id, r.Filter.RuleText(_vm.TagName), "\\uE945", Pinned: pinned.Contains(r.Id), Created: r.CreatedUtc);
        }
        foreach (var id in CollectionOrder.Arrange(mine.Values.Select(t => new CollectionOrder.Item(t.Id!.Value, t.Name, t.Created ?? default)), S.Settings.CollectionSort, pinned))
            list.Add(mine[id]);
        foreach (var s in SmartCollections.All.Where(s => s.Id != SmartCollections.Favorites.Id)) list.Add(Builtin(s));
        return list;'''),
('''        System.Windows.Automation.AutomationProperties.SetName(b, $"{t.Name}, {CollectionMosaic.CountText(t.Count)}{(t.Rule is { } r2 ? $", smart: {r2}" : "")}{(t.Showing ? ", showing" : "")}");''',
 '''        if (t.Pinned) // v1.29 a pinned collection of the user's: a small pin at the top left
            face.Children.Add(new Border
            {
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(10), Width = tv ? 40 : 28, Height = tv ? 40 : 28,
                CornerRadius = new CornerRadius(tv ? 20 : 14), Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x10, 0x0C, 0x0E)), BorderBrush = new SolidColorBrush(Color.FromArgb(0xB3, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1.5),
                Child = new TextBlock { Text = "\\uE718", FontFamily = (FontFamily)FindResource("IconFont"), FontSize = tv ? 17 : 12, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                ToolTip = "Pinned",
            });
        System.Windows.Automation.AutomationProperties.SetName(b, $"{t.Name}, {CollectionMosaic.CountText(t.Count)}{(t.Rule is { } r2 ? $", smart: {r2}" : "")}{(t.Pinned ? ", pinned" : "")}{(t.Showing ? ", showing" : "")}");'''),
])
