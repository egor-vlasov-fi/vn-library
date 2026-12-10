patch('MainWindow.TvMenu.cs', [
('''                () => TogglePlayNext(vm, "TV game menu")) { Glyph''',
 '''                () => { if (queued >= 0 && rowId is Guid q) RemoveFromPlayNext(q, "TV game menu", refocus: true, "qposter"); else TogglePlayNext(vm, "TV game menu"); }) { Glyph'''),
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
