using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Models;
using VNLibrary.Services;
using VNLibrary.ViewModels;

namespace VNLibrary;

/// <summary>
/// v1.19 collections: user-made groups inside VN Library (Steam's collections are untouched). The shelf shows all games or one
/// collection, together with the search and the status filter; a game's menu has a Collections submenu to add or remove it
/// (with the controller too: X, then Collections). Saved only in preview-data.json, so stable-build saves keep them.
/// </summary>
public partial class MainWindow
{
    private void InitCollections()
    {
        try
        {
            var (items, active) = S.Store.LoadCollections();
            _vm.LoadCollections(new CollectionSet(items), active);
            Log.Info($"Collections: {items.Count} loaded{(_vm.HasActiveCollection ? $"; showing '{_vm.CollectionLabel}'" : "")}");
        }
        catch (Exception ex) { Log.Error("Could not read collections", ex); }
        _vm.Collections.Changed += SaveCollections;
        // An edition removed from the library leaves every collection too (the games themselves are never removed by collections).
        _vm.Entries.CollectionChanged += (_, e) =>
        {
            if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Remove && _vm.Collections.Prune(_vm.Entries.Select(x => x.Id)) > 0)
                Log.Info("Collections: removed editions taken out of their collections");
        };
    }

    private void SaveCollections()
    {
        try
        {
            if (GamesActive) { SaveGameShelf("collections"); return; } // v1.45 Game Shelf's own collections
            S.Store.SaveCollections(_vm.Collections.Items, _vm.ActiveCollectionId);
        }
        catch (Exception ex) { Log.Error("Could not save collections", ex); _vm.SetStatus("Couldn't save your collections. Details are in the log.", error: true); }
    }

    private void ShowCollection(Guid? id, string how)
    {
        _vm.ActiveCollectionId = id;
        SaveCollections();
        Log.Info($"Collection shown ({how}): {_vm.CollectionLabel}");
        if (_tv) { RefreshTvLists("collection changed"); UpdateTvFilterBar(); UpdateTvEmptyStates(); } // v1.22: empty-collection text
    }

    private void CollectionsButton_Click(object sender, RoutedEventArgs e) => OpenCollectionsMenu((FrameworkElement)sender, tv: false);
    private void TvCollections_Click(object sender, RoutedEventArgs e) => OpenTvCollectionsPage(_vm.ActiveCollectionId, "My Collections button"); // v1.24: a page of cards

    private MenuItem Item(string header, string? glyph, Action click, bool check = false, string? note = null)
    {
        object head = header;
        if (note is not null)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(new TextBlock { Text = header });
            sp.Children.Add(new TextBlock { Text = note, FontSize = 11.5, Margin = new Thickness(10, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)FindResource("MutedBrush") });
            head = sp;
        }
        var mi = new MenuItem { Header = head };
        System.Windows.Automation.AutomationProperties.SetName(mi, header);
        if (check) mi.Icon = new TextBlock { Style = (Style)FindResource("Icon"), Text = "", FontSize = 13, Foreground = (Brush)FindResource("AccentBrush") };
        else if (glyph is not null) mi.Icon = new TextBlock { Style = (Style)FindResource("Icon"), Text = glyph, FontSize = 14 };
        mi.Click += (_, _) => click();
        return mi;
    }

    /// <summary>The shelf's collection picker: All games, each collection, then New / Rename / Delete.</summary>
    private void OpenCollectionsMenu(FrameworkElement anchor, bool tv)
    {
        var menu = new ContextMenu { Style = (Style)FindResource("VnContextMenu"), PlacementTarget = anchor, Placement = PlacementMode.Bottom, MinWidth = 240 };
        if (tv) menu.LayoutTransform = new ScaleTransform(Math.Max(1, TvScale.ScaleX * 1.35), Math.Max(1, TvScale.ScaleX * 1.35));
        menu.Items.Add(new MenuItem { Style = (Style)FindResource("VnMenuTitle"), Header = "Collections", Tag = "With the search and status filter" });
        if (!tv && !DeskCollectionsOpen) { menu.Items.Add(Item("My Collections…", "", () => OpenDeskCollectionsPage("collections menu"), note: "all as tiles")); menu.Items.Add(new Separator()); } // v1.25
        var ids = _vm.Entries.Select(x => x.Id).ToHashSet();
        menu.Items.Add(Item("All games", "", () => ShowCollection(null, "menu"), check: !_vm.HasActiveCollection, note: $"{_vm.Entries.Count}"));
        foreach (var c in _vm.Collections.Items.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var id = c.Id;
            menu.Items.Add(Item(c.Name, "", () => ShowCollection(id, "menu"), check: _vm.ActiveCollectionId == id, note: $"{_vm.Collections.Count(id, ids)}"));
        }
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("New collection…", "", () => NewCollection(null)));
        menu.Items.Add(Item("New smart collection…", "", () => NewEmptySmart(anchor), note: "fills itself by a rule")); // v1.26
        if (_vm.ActiveCollectionId is Guid active && _vm.Collections.Get(active) is { } cur)
        {
            menu.Items.Add(Item($"Rename “{cur.Name}”…", "", () => RenameCollection(active)));
            menu.Items.Add(Item($"Delete “{cur.Name}”…", "", () => DeleteCollection(active)));
        }
        menu.Opened += (_, _) => AnimateMenuIn(menu);
        menu.Closed += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            if (anchor.IsVisible && !OverlayOpen && Keyboard.FocusedElement is not MenuItem && OwnedWindows.Count == 0) PadNavigator.SetFocus(anchor);
        }, DispatcherPriority.Loaded);
        menu.IsOpen = true;
        Dispatcher.BeginInvoke(() => menu.Items.OfType<MenuItem>().FirstOrDefault(m => m.IsEnabled)?.Focus(), DispatcherPriority.Loaded);
    }

    /// <summary>The game menu's Collections submenu: tick to add or remove; New collection adds the game to it.</summary>
    private void FillCollectionsMenu(MenuItem item, EntryViewModel vm)
    {
        item.Visibility = Visibility.Visible;
        item.Items.Clear();
        var target = vm;
        foreach (var c in _vm.Collections.Items.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var id = c.Id;
            bool inIt = _vm.Collections.Contains(id, vm.Id);
            var mi = Item(c.Name, null, () => ToggleInCollection(id, target), check: inIt);
            if (!inIt) mi.Icon = new TextBlock { Style = (Style)FindResource("Icon"), Text = "", FontSize = 14, Foreground = (Brush)FindResource("MutedBrush") };
            System.Windows.Automation.AutomationProperties.SetName(mi, $"{(inIt ? "In" : "Add to")} collection {c.Name}");
            item.Items.Add(mi);
        }
        if (item.Items.Count > 0) item.Items.Add(new Separator());
        item.Items.Add(Item("New collection…", "", () => NewCollection(target)));
        int n = _vm.Collections.Of(vm.Id).Count();
        var head = new StackPanel { Orientation = Orientation.Horizontal };
        head.Children.Add(new TextBlock { Text = "Collections" });
        if (n > 0) head.Children.Add(new TextBlock { Text = $"{n}", FontSize = 11.5, Margin = new Thickness(10, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)FindResource("MutedBrush") });
        item.Header = head;
    }

    private void ToggleInCollection(Guid collectionId, EntryViewModel vm)
    {
        if (_vm.Collections.Get(collectionId) is not { } c) return;
        bool now = _vm.Collections.Toggle(collectionId, vm.Id);
        Log.Info($"Collection '{c.Name}': {vm.Id} ('{vm}') {(now ? "added" : "removed")}");
        _vm.SetStatus(now ? $"Added \"{vm.Title}\" to {c.Name}." : $"Removed \"{vm.Title}\" from {c.Name}.");
        _vm.RaiseCollection();
        if (_tv) RefreshTvLists("collection changed");
    }

    private void NewCollection(EntryViewModel? addTo)
    {
        var name = Views.NameDialog.Ask(this, "New collection", "Name", _vm.Collections.UniqueName("New collection"), "Create",
            _tv ? Math.Max(1, TvScale.ScaleX * 1.3) : 1, focusAccept: _tv);
        if (name is null) return;
        var c = _vm.Collections.Create(name);
        if (c is null) return;
        Log.Info($"Collection created: '{c.Name}'");
        if (addTo is not null) { _vm.Collections.Add(c.Id, addTo.Id); _vm.SetStatus($"Created {c.Name} with \"{addTo.Title}\"."); }
        else _vm.SetStatus($"Created {c.Name}. Add games from their menu (Collections).");
        _vm.RaiseCollection();
        OfferOpenCollection(c, addTo); // v1.22: "Open collection" right away
    }

    private void RenameCollection(Guid id)
    {
        if (_vm.Collections.Get(id) is not { } c) return;
        var name = Views.NameDialog.Ask(this, "Rename collection", "Name", c.Name, "Rename", _tv ? Math.Max(1, TvScale.ScaleX * 1.3) : 1);
        if (name is null) return;
        string old = c.Name;
        if (_vm.Collections.Rename(id, name)) { Log.Info($"Collection renamed: '{old}' → '{c.Name}'"); _vm.RaiseCollection(); }
    }

    private void DeleteCollection(Guid id)
    {
        if (_vm.Collections.Get(id) is not { } c) return;
        var r = MessageBox.Show(this, $"Delete the collection \"{c.Name}\"?\n\nIts games stay in your library.", "Delete collection", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (r != MessageBoxResult.Yes) return;
        string name = c.Name;
        if (_vm.ActiveCollectionId == id) _vm.ActiveCollectionId = null;
        _vm.Collections.Delete(id);
        _vm.RaiseCollection();
        Log.Info($"Collection deleted: '{name}' (its games stay in the library)");
        _vm.SetStatus($"Deleted the collection {name}. Its games are still in your library.");
        if (_tv) RefreshTvLists("collection deleted");
    }

    // ---------- v1.19 Phase 4B: Discover on VNDB ----------

    private void Discover_Click(object sender, RoutedEventArgs e) => OpenDiscover(null, "Discover button");

    private void MenuMoreLike_Click(object sender, RoutedEventArgs e)
    {
        if (MenuTarget(sender) is { } vm) OpenDiscover(vm.Model.VndbId, "More like this");
    }

    /// <summary>Discover (reference = a VNDB-linked library game, favorites or filters). Nothing is fetched until the user asks.</summary>
    private void OpenDiscover(string? referenceVnId, string how)
    {
        var games = _vm.Entries.Where(x => !string.IsNullOrWhiteSpace(x.Model.VndbId))
            .GroupBy(x => x.Model.VndbId!, StringComparer.OrdinalIgnoreCase).Select(g => new Views.DiscoverGame(g.First().Title, g.Key))
            .OrderBy(g => g.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
        // Explicit likes only: favorites (never play time).
        var favorites = _vm.Entries.Where(x => x.Model.Favorite && !string.IsNullOrWhiteSpace(x.Model.VndbId)).Select(x => x.Model.VndbId!).Distinct().ToList();
        var owned = _vm.Entries.Where(x => !x.Model.IsDemo).Select(x => x.Model.VndbId).Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!).ToHashSet(StringComparer.OrdinalIgnoreCase); // v1.39 a demo doesn't make the work owned
        Log.Info($"Discover opened ({how}){(referenceVnId is null ? "" : $" for {referenceVnId}")}: {games.Count} linked games, {favorites.Count} favorites");
        ShowDiscoverPage(games, favorites, owned, referenceVnId, PadNavigator.FocusOf(this) as FrameworkElement); // v1.24: a page of this window
    }
}
