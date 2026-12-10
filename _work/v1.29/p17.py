patch('MainWindow.Tv.cs', [
('''        if (TvControllerOpen) { HandleTvControllerPad(cmd); return true; } // v1.24 controller settings page''',
 '''        if (TvControllerOpen) { HandleTvControllerPad(cmd); return true; } // v1.24 controller settings page
        if (TvSettingsOpen) { HandleTvSettingsPad(cmd); return true; }     // v1.29 Settings page'''),
('''        || PickerOverlay.Visibility == Visibility.Visible || TvSheetOpen || TvControllerOpen || TvCollectionsOpen || DiscoverOpen || ShuffleOpen''',
 '''        || PickerOverlay.Visibility == Visibility.Visible || TvSheetOpen || TvControllerOpen || TvSettingsOpen || TvCollectionsOpen || DiscoverOpen || ShuffleOpen'''),
('''        if (TvCollectionsOpen && key is Key.Escape or Key.Back) { HandleTvPad(NavCommand.Back); return true; } // v1.24: Esc goes back, never leaves TV Mode here''',
 '''        if (TvCollectionsOpen && key is Key.Escape or Key.Back) { HandleTvPad(NavCommand.Back); return true; } // v1.24: Esc goes back, never leaves TV Mode here
        if (TvSettingsOpen && TvSettingsKey(e)) return true; // v1.29'''),
])
patch('MainWindow.Stick.cs', [
('''        if (TvSheetOpen) return null; // v1.21 TV status sheet: rows are chosen with the D-pad''',
 '''        if (TvSheetOpen) return null; // v1.21 TV status sheet: rows are chosen with the D-pad
        if (TvSettingsOpen && _tvSettings?.PadScrollTarget() is { } ssv) { _tvSettings.StopScrollGlide(); return (ssv, "TV Settings"); } // v1.29'''),
])
patch('MainWindow.TvPolish.cs', [
('''        else if (TvControllerOpen && f is not ComboBoxItem)''', '''        else if (TvSettingsOpen && f is not ComboBoxItem)
        {
            // v1.29 Settings page: A on the control, the stick scrolls the page, B goes back one level (page → sidebar → close)
            bool sidebar = f is not null && _tvSettings?.InSidebar(f) == true;
            Add("A", "Enter", f is Slider ? "" : f is CheckBox ? "Turn on / off" : f is RadioButton && !sidebar ? "Choose" : sidebar ? "Open section" : "Select", Cmd(NavCommand.Accept));
            if (f is Slider) Add("", "←/→", "Change value", () => { });
            if (TvCanStickScroll()) Add("RS", "PgUp/PgDn", "Scroll", () => { });
            Add("B", "Esc", sidebar || (f is not null && _tvSettings?.IsDone(f) == true) ? "Close Settings" : "Back to sections", Cmd(NavCommand.Back));
        }
        else if (TvControllerOpen && f is not ComboBoxItem)'''),
])
