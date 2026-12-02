using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using VNLibrary.Core;
using VNLibrary.Core.Models;
using VNLibrary.Services;
using VNLibrary.ViewModels;

namespace VNLibrary;

/// <summary>
/// v1.26 bookmarks: a title and an optional note per bookmark, for Steam and local editions alike, kept in VN Library's own
/// data (and in backups). Desktop: the game menu's Bookmarks submenu (and the line in Details); TV: X › Bookmarks, with the
/// on-screen keyboard for titles and notes.
/// </summary>
public partial class MainWindow
{
    private BookmarkSet _marks = new();

    private void InitBookmarks()
    {
        try { _marks = new BookmarkSet(S.Store.LoadBookmarks()); Log.Info($"Bookmarks: {_marks.Items.Count} loaded"); }
        catch (Exception ex) { Log.Error("Could not read bookmarks", ex); }
        _marks.Changed += () =>
        {
            try { S.Store.SaveBookmarks(_marks.Items); }
            catch (Exception ex) { Log.Error("Could not save bookmarks", ex); _vm.SetStatus("Couldn't save your bookmarks. Details are in the log.", error: true); }
            RefreshBookmarkSummaries();
        };
        _vm.Entries.CollectionChanged += (_, e) =>
        {
            if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Remove) _marks.Prune(_vm.Entries.Select(x => x.Id));
            RefreshBookmarkSummaries();
        };
        RefreshBookmarkSummaries();
    }

    private void RefreshBookmarkSummaries()
    {
        foreach (var e in _vm.Entries)
        {
            var list = _marks.Of(e.Id);
            e.BookmarkSummary = list.Count == 0 ? "" : list.Count == 1 ? list[0].Title : $"{list[0].Title} (+{list.Count - 1} more)";
        }
    }

    private void SaveBookmark(EntryViewModel vm, Bookmark? existing, string title, string? note)
    {
        if (existing is null)
        {
            if (_marks.Add(vm.Id, title, note) is { } b) { Log.Info($"Bookmark added for '{vm}': '{b.Title}'{(b.Note is null ? "" : " (with a note)")}"); _vm.SetStatus($"Bookmarked “{b.Title}”."); }
        }
        else if (_marks.Update(existing.Id, title, note)) { Log.Info($"Bookmark updated for '{vm}': '{BookmarkSet.CleanTitle(title)}'"); _vm.SetStatus("Bookmark saved."); }
    }

    private void DeleteBookmark(EntryViewModel vm, Bookmark b)
    {
        if (_marks.Delete(b.Id)) { Log.Info($"Bookmark deleted for '{vm}': '{b.Title}'"); _vm.SetStatus($"Deleted the bookmark “{b.Title}”."); }
    }

    // ---------- Desktop ----------

    /// <summary>Desktop dialog: add (existing null) or edit a bookmark.</summary>
    private void EditBookmarkDialog(EntryViewModel vm, Bookmark? existing)
    {
        var dlg = new Views.BookmarkDialog(vm.Title, existing) { Owner = this };
        _bookmarkDialog = dlg;
        try
        {
            if (dlg.ShowDialog() != true) return;
            if (dlg.Result == Views.BookmarkDialog.Outcome.Delete && existing is not null) DeleteBookmark(vm, existing);
            else if (dlg.Result == Views.BookmarkDialog.Outcome.Save) SaveBookmark(vm, existing, dlg.TitleText, dlg.NoteText);
        }
        finally { _bookmarkDialog = null; }
    }
    private Views.BookmarkDialog? _bookmarkDialog;

    /// <summary>Desktop game menu: Bookmarks submenu (each bookmark opens it for editing; Add bookmark…).</summary>
    private void FillBookmarksMenu(MenuItem item, EntryViewModel vm)
    {
        item.Items.Clear();
        foreach (var b in _marks.Of(vm.Id))
        {
            var mark = b;
            var mi = Item(b.Title, "", () => EditBookmarkDialog(vm, mark), note: b.Note is { } n ? (n.Length > 40 ? n[..40] + "…" : n).Replace('\n', ' ') : null);
            System.Windows.Automation.AutomationProperties.SetName(mi, $"Bookmark {b.Title}");
            item.Items.Add(mi);
        }
        if (item.Items.Count > 0) item.Items.Add(new Separator());
        item.Items.Add(Item("Add bookmark…", "", () => EditBookmarkDialog(vm, null)));
        int n2 = _marks.Count(vm.Id);
        var head = new StackPanel { Orientation = Orientation.Horizontal };
        head.Children.Add(new TextBlock { Text = "Bookmarks" });
        if (n2 > 0) head.Children.Add(new TextBlock { Text = $"{n2}", FontSize = 11.5, Margin = new Thickness(10, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)FindResource("MutedBrush") });
        item.Header = head;
    }

    /// <summary>Details › the bookmark line: the same menu as the game menu's Bookmarks.</summary>
    private void DetailsBookmarks_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Selected is not { } vm || sender is not FrameworkElement anchor) return;
        var menu = new ContextMenu { Style = (Style)FindResource("VnContextMenu"), PlacementTarget = anchor, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        var holder = new MenuItem();
        FillBookmarksMenu(holder, vm);
        foreach (var it in holder.Items.Cast<object>().ToList()) { holder.Items.Remove(it); menu.Items.Add(it); }
        menu.Opened += (_, _) => AnimateMenuIn(menu);
        menu.IsOpen = true;
    }

    // ---------- TV ----------

    /// <summary>TV game menu › Bookmarks: Add bookmark… (keyboard: title, then an optional note), each bookmark → Edit / Delete.</summary>
    private void OpenTvBookmarks(EntryViewModel vm, FrameworkElement anchor, string part, Guid? rowId, string? focusKey = null)
    {
        var restore = TvGameRestore(vm, part, rowId);
        void Again(string key) => OpenTvBookmarks(vm, anchor, part, rowId, key);
        var rows = new List<SheetRow>
        {
            new(null, false, "Add bookmark…", false, "Add bookmark", () => AskName("New bookmark: title", "", "Next", title =>
            {
                SaveBookmark(vm, null, title, null);
                var added = _marks.Of(vm.Id).FirstOrDefault();
                if (added is null) { Again("add"); return; }
                OpenTvBookmarkPage(vm, added.Id, anchor, () => Again(added.Id.ToString()), restore);
            }, () => Again("add"), maxLength: BookmarkSet.MaxTitleLength)) { Glyph = "", Primary = _marks.Count(vm.Id) == 0, Key = "add" },
        };
        foreach (var b in _marks.Of(vm.Id))
        {
            var id = b.Id;
            rows.Add(new SheetRow(null, false, b.Title, false, $"Bookmark {b.Title}", () => OpenTvBookmarkPage(vm, id, anchor, () => Again(id.ToString()), restore))
                { Glyph = "", Note = b.Note is { } n ? (n.Length > 28 ? n[..28] + "…" : n).Replace('\n', ' ') : (b.UpdatedUtc ?? b.CreatedUtc).ToLocalTime().ToString("d MMM"), Opens = true, Key = id.ToString() });
        }
        OpenTvSheet("Bookmarks", $"{vm.Title} · your places in this game", rows, anchor, "game menu: bookmarks", back: () => OpenTvGameSheet(vm, anchor, part, rowId, "bookmarks"),
            focusKey: focusKey, onCancel: restore, width: TvMenuWidth);
    }

    private void OpenTvBookmarkPage(EntryViewModel vm, Guid id, FrameworkElement anchor, Action back, Action restore)
    {
        if (_marks.Get(id) is not { } b) { back(); return; }
        void Self() => OpenTvBookmarkPage(vm, id, anchor, back, restore);
        OpenTvSheet(b.Title, b.Note ?? "No note yet", new List<SheetRow>
        {
            new(null, false, "Edit title…", false, "Edit bookmark title", () => AskName("Bookmark title", b.Title, "Save", t => { SaveBookmark(vm, b, t, b.Note); Self(); }, Self, maxLength: BookmarkSet.MaxTitleLength)) { Glyph = "", Key = "title" },
            new(null, false, b.Note is null ? "Add a note…" : "Edit note…", false, b.Note is null ? "Add a note" : "Edit note",
                () => AskName("Bookmark note", b.Note ?? "", "Save", t => { SaveBookmark(vm, b, b.Title, t); Self(); }, Self, maxLength: 300, freeText: true)) { Glyph = "", Key = "note" },
            new(null, false, "Delete bookmark", false, "Delete bookmark", () => { DeleteBookmark(vm, b); back(); }) { Glyph = "", Key = "delete" },
        }, anchor, "bookmark", back: back, onCancel: restore, width: TvMenuWidth);
    }
}
