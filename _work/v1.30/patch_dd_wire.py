import os
R = r'C:\Claude Projects\VN\src\VNLibrary'
def patch(name, pairs):
    p = os.path.join(R, name)
    s = open(p, encoding='utf-8').read()
    for old, new in pairs:
        assert old in s, (name, old[:90])
        s = s.replace(old, new, 1)
    open(p, 'w', encoding='utf-8').write(s)

patch('MainWindow.V130DiscoverDetails.cs', [
    ('if (mine.FirstOrDefault(e => e.CanLaunch) is { } play)', 'if (mine.FirstOrDefault() is { } play) // an edition in the library (Launch reports a missing game itself)'),
])
patch('MainWindow.Tv.cs', [
    ('        if (TvSheetOpen) { HandleTvSheetPad(cmd); return true; } // v1.21 status sheet',
     '        if (TvSheetOpen) { HandleTvSheetPad(cmd); return true; } // v1.21 status sheet\n        if (TvDdOpen) { HandleTvDdPad(cmd); return true; }               // v1.30 Discover details'),
    ('        if (TvRefineOpen && TvRefineKey(e)) return true;     // v1.30',
     '        if (TvRefineOpen && TvRefineKey(e)) return true;     // v1.30\n        if (TvDdOpen && !TvSheetOpen && TvDdKey(e)) return true; // v1.30'),
])
patch('MainWindow.TvPolish.cs', [
    ('''        else if (TvRefineOpen)''',
     '''        else if (TvDdOpen && !TvSheetOpen && f is not (MenuItem or ComboBoxItem))
        {
            // v1.30 Discover details
            foreach (var (hp, hk, ht, hr) in TvDdHints()) { if (!pad && hk.Length == 0) continue; Add(pad ? hp : "", pad && hp.Length > 0 ? "" : hk, ht, hr); }
        }
        else if (TvRefineOpen)'''),
    ('''            if (f?.Tag is "dposter") Add("", "←/→", "Browse", () => { });''',
     '''            if (f?.Tag is "dposter") Add("", "←/→", "Browse", () => { });
            if (f?.Tag is "dposter") Add("Y", "I", "Details", Cmd(NavCommand.Details)); // v1.30'''),
])
patch('MainWindow.V130.cs', [
    ('private bool TvPageCovered => TvControllerOpen || TvSettingsOpen || TvRefineOpen ||', 'private bool TvPageCovered => TvControllerOpen || TvSettingsOpen || TvRefineOpen || TvDdOpen ||'),
])
patch('MainWindow.Stick.cs', [
    ('        if (TvSettingsOpen) return (TvSetScroll, "TV Settings"); // v1.30 the native page',
     '        if (TvSettingsOpen) return (TvSetScroll, "TV Settings"); // v1.30 the native page\n        if (TvDdOpen) return _ddReadMore ? (TvDdSynScroll, "Discover details synopsis") : null; // v1.30'),
])
print('ok')
