import os, re
R = r'C:\Claude Projects\VN\src\VNLibrary'
def patch(name, pairs):
    p = os.path.join(R, name)
    s = open(p, encoding='utf-8').read()
    for old, new in pairs:
        assert old in s, (name, old[:90])
        s = s.replace(old, new, 1)
    open(p, 'w', encoding='utf-8').write(s)

patch('MainWindow.V130Settings.cs', [
    ('private UIElement BuildSetRow(SetRow r)', 'private UIElement BuildSetRow(SetRow r, Action<SetRow>? onFocus = null)'),
    ('t.MouseLeftButtonUp += (_, e) => { e.Handled = true; PadNavigator.SetFocus(r.Ui!); AdjustSetRow(r, dir); };',
     't.MouseLeftButtonUp += (_, e) => { e.Handled = true; PadNavigator.SetFocus(r.Ui!); if (onFocus is null) AdjustSetRow(r, dir); else AdjustRefRow(r, dir); };'),
    ('b.Click += (_, _) => { if (r.Kind != SetKind.Note) AcceptSetRow(r); };',
     'b.Click += (_, _) => { if (r.Kind == SetKind.Note) return; if (onFocus is null) AcceptSetRow(r); else { PadNavigator.SetFocus(b); HandleTvRefinePad(NavCommand.Accept); } };'),
    ('b.GotFocus += (_, _) => { _setLastRow[_setSections[_setSection].Key] = r.Key; RevealSetRow(r); UpdateTvSetHelp(); };',
     'b.GotFocus += (_, _) => { if (onFocus is not null) { b.BringIntoView(new Rect(0, -12, b.ActualWidth, b.ActualHeight + 24)); onFocus(r); return; } _setLastRow[_setSections[_setSection].Key] = r.Key; RevealSetRow(r); UpdateTvSetHelp(); };'),
])
patch('MainWindow.Tv.cs', [
    ('        if (TvSettingsOpen) { HandleTvSettingsPad(cmd); return true; }     // v1.29 Settings page',
     '        if (TvSettingsOpen) { HandleTvSettingsPad(cmd); return true; }     // v1.29 Settings page\n        if (TvRefineOpen) { HandleTvRefinePad(cmd); return true; }         // v1.30 Discover Refine'),
    ('        if (TvSettingsOpen && TvSettingsKey(e)) return true; // v1.29',
     '        if (TvSettingsOpen && TvSettingsKey(e)) return true; // v1.29\n        if (TvRefineOpen && TvRefineKey(e)) return true;     // v1.30'),
])
patch('MainWindow.TvPolish.cs', [
    ('''        else if (DiscoverOpen && f is not ComboBoxItem && !TvSheetOpen && !(f is not null && TvHeader.IsAncestorOf(f)))''',
     '''        else if (TvRefineOpen)
        {
            // v1.30 Discover Refine
            foreach (var (hp, hk, ht, hr) in TvRefineHints()) { if (!pad && hk.Length == 0) continue; Add(pad ? hp : "", pad && hp.Length > 0 ? "" : hk, ht, hr); }
        }
        else if (DiscoverOpen && f is not ComboBoxItem && !TvSheetOpen && !(f is not null && TvHeader.IsAncestorOf(f)))'''),
])
patch('MainWindow.V130.cs', [
    ('private bool TvPageCovered => TvControllerOpen || TvSettingsOpen ||', 'private bool TvPageCovered => TvControllerOpen || TvSettingsOpen || TvRefineOpen ||'),
])
patch('MainWindow.V124.cs', [
    ('            _discover.ResultsChanged += OnDiscoverResultsChanged; // v1.27 TV poster strip',
     '            _discover.ResultsChanged += OnDiscoverResultsChanged; // v1.27 TV poster strip\n            _discover.SearchStateChanged += () => Dispatcher.BeginInvoke(UpdateTvDiscoverStatus, DispatcherPriority.Background); // v1.30\n            _discover.TagMatchesChanged += BuildRefMatches;'),
    ('            SyncTvDiscoverStrip(arrive: false);\n', '            SyncTvDiscoverStrip(arrive: false);\n            UpdateTvDiscoverStatus();\n'),
])
patch('MainWindow.V127.cs', [
    ('private const double DItemW = 220, DItemH = 314, DGap = 28,', 'private const double DItemW = 236, DItemH = 337, DGap = 28,'), # v1.30 slightly larger posters
    ('private bool TvDiscoverInStrip(DependencyObject? d) => d is Visual v && (TvDiscoverStrip.IsAncestorOf(v) || TvDiscoverStripHead.IsAncestorOf(v) || TvDiscoverStripEmpty.IsAncestorOf(v));',
     'private bool TvDiscoverInStrip(DependencyObject? d) => d is Visual v && (TvDiscoverStrip.IsAncestorOf(v) || TvDiscoverStripHead.IsAncestorOf(v) || TvDiscoverStripEmpty.IsAncestorOf(v) || TvDiscoverStatus.IsAncestorOf(v));'),
    ('|| (arrive && (ReferenceEquals(had, _discover?.FindButton) || ReferenceEquals(had, _discover?.CancelSearchButton))));',
     '|| (arrive && (ReferenceEquals(had, _discover?.FindButton) || ReferenceEquals(had, _discover?.CancelSearchButton) || ReferenceEquals(had, TvDiscoverRefine) || ReferenceEquals(had, TvDiscoverRetry))));'),
    ('''        _dStripFallback = true;
        TvDiscoverScroll.ScrollToVerticalOffset(0);
        FocusDiscoverForm();''',
     '''        // v1.30: no suggestions yet: the empty strip's Refine and find (the form is gone from TV)
        TvDiscoverScroll.ScrollToVerticalOffset(0);
        PadNavigator.SetFocus(TvDiscoverFind.IsVisible ? TvDiscoverFind : TvDiscoverRefine);
        QueueTvHints();'''),
    ('''        if (_discover?.FindButton is FrameworkElement sb) { PadNavigator.SetFocus(sb); RevealInTvDiscover(sb, top: false); QueueTvHints(); }''',
     '''        OpenTvRefine(TvDiscoverFind, "empty strip"); // v1.30'''),
    ('''                case NavCommand.Down: FocusDiscoverForm(); return;
                case NavCommand.Accept or NavCommand.Menu: if (f.DataContext is Views.DiscoverRow r) OpenTvDiscoverSheet(r, f); return;''',
     '''                case NavCommand.Down: if (TvDiscoverRetry.IsVisible) { PadNavigator.SetFocus(TvDiscoverRetry); QueueTvHints(); } return; // v1.30 the form is gone
                case NavCommand.Accept or NavCommand.Menu: if (f.DataContext is Views.DiscoverRow r) OpenTvDiscoverSheet(r, f); return;
                case NavCommand.Details: if (f.DataContext is Views.DiscoverRow dr) OpenTvDiscoverDetails(dr, "Y"); return; // v1.30'''),
    ('''            case NavCommand.Up:
                if (ReferenceEquals(f, TvDiscoverFind)) { PadNavigator.SetFocus(TvTabDiscover); QueueTvHints(); return; }
                PadNavigator.SetFocus(TvTabDiscover); QueueTvHints(); return;
            case NavCommand.Down:
                if (_dSeq.Count > 0 && !ReferenceEquals(f, TvDiscoverFind)) FocusTvDiscoverPoster(_dFocus);
                else FocusDiscoverForm();
                return;''',
     '''            case NavCommand.Up:
                if (ReferenceEquals(f, TvDiscoverRetry) || (ReferenceEquals(f, TvDiscoverFind) && TvDiscoverRefine.IsVisible)) { FocusTvDiscoverStrip(); if (ReferenceEquals(PadNavigator.FocusOf(this), TvDiscoverFind)) PadNavigator.SetFocus(TvDiscoverRefine); QueueTvHints(); return; }
                PadNavigator.SetFocus(TvTabDiscover); QueueTvHints(); return;
            case NavCommand.Down:
                if (ReferenceEquals(f, TvDiscoverRetry)) return;
                if (_dSeq.Count > 0 && !ReferenceEquals(f, TvDiscoverFind)) FocusTvDiscoverPoster(_dFocus);
                else if (TvDiscoverFind.IsVisible && !ReferenceEquals(f, TvDiscoverFind)) PadNavigator.SetFocus(TvDiscoverFind);
                else if (TvDiscoverRetry.IsVisible) PadNavigator.SetFocus(TvDiscoverRetry);
                QueueTvHints();
                return;'''),
])
# Remove "Show in results" from the suggestion sheet (the form is not shown in TV any more)
p = os.path.join(R, 'MainWindow.V127.cs'); s = open(p, encoding='utf-8').read()
i = s.index('        rows.Add(new(null, false, "Show in results"'); j = s.index('        rows.Add(new(null, false, "Open on VNDB"')
s = s[:i] + '''        rows.Add(new(null, false, "Details", false, "Details: synopsis, screenshots and actions", () => Dispatcher.BeginInvoke(() => OpenTvDiscoverDetails(r, "actions menu"), DispatcherPriority.Loaded)) { Glyph = "\\uE946", Key = "details" }); // v1.30
''' + s[j:]
open(p, 'w', encoding='utf-8').write(s)
print('ok')
