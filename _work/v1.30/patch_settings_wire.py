import os
R = r'C:\Claude Projects\VN\src\VNLibrary'
def patch(name, pairs):
    p = os.path.join(R, name)
    s = open(p, encoding='utf-8').read()
    for old, new in pairs:
        assert old in s, (name, old[:70])
        s = s.replace(old, new, 1)
    open(p, 'w', encoding='utf-8').write(s)

patch('MainWindow.V130Settings.cs', [
    ('Help = () = >"Applies', 'Help = () => "Applies'),
    ('''        _setSections = BuildSetSections(dlg);''', '''        TvSetBody.SizeChanged -= TvSetBody_SizeChanged;
        TvSetBody.SizeChanged += TvSetBody_SizeChanged;
        _setSections = BuildSetSections(dlg);'''),
    ('''    private bool SetNarrow =>''', '''    private void TvSetBody_SizeChanged(object sender, SizeChangedEventArgs e) { if (TvSettingsOpen) LayoutTvSet(); }

    private bool SetNarrow =>'''),
])
patch(r'Views\SettingsWindow.xaml', [
    ('<Button Style="{StaticResource SecondaryButton}" Content="Choose Steam folder…" Click="ChooseSteam_Click"', '<Button x:Name="SteamChooseButton" Style="{StaticResource SecondaryButton}" Content="Choose Steam folder…" Click="ChooseSteam_Click"'),
    ('<Button Style="{StaticResource SecondaryButton}" Content="Open data folder" Click="OpenData_Click"', '<Button x:Name="OpenDataButton" Style="{StaticResource SecondaryButton}" Content="Open data folder" Click="OpenData_Click"'),
    ('<Button Style="{StaticResource GhostButton}" Content="Open log" Click="OpenLog_Click"', '<Button x:Name="OpenLogButton" Style="{StaticResource GhostButton}" Content="Open log" Click="OpenLog_Click"'),
])
patch('MainWindow.Stick.cs', [
    ('if (TvSettingsOpen && _tvSettings?.PadScrollTarget() is { } ssv) { _tvSettings.StopScrollGlide(); return (ssv, "TV Settings"); } // v1.29',
     'if (TvSettingsOpen) return (TvSetScroll, "TV Settings"); // v1.30 the native page'),
])
patch('MainWindow.TvPolish.cs', [
    ('''        else if (TvSettingsOpen && f is not ComboBoxItem)
        {
            // v1.29 Settings page: A on the control, the stick scrolls the page, B goes back one level (page → sidebar → close)
            bool sidebar = f is not null && _tvSettings?.InSidebar(f) == true;
            Add("A", "Enter", f is Slider ? "" : f is CheckBox ? "Turn on / off" : f is RadioButton && !sidebar ? "Choose" : sidebar ? "Open section" : "Select", Cmd(NavCommand.Accept));
            if (f is Slider) Add("", "←/→", "Change value", () => { });
            if (TvCanStickScroll()) Add("RS", "PgUp/PgDn", "Scroll", () => { });
            Add("B", "Esc", sidebar || (f is not null && _tvSettings?.IsDone(f) == true) ? "Close Settings" : "Back to sections", Cmd(NavCommand.Back));
        }''', '''        else if (TvSettingsOpen && f is not (ComboBoxItem or MenuItem) && !TvControllerOpen)
        {
            // v1.30 native Settings page: only what works on the focused part (sections, a value row, an action, a picker)
            foreach (var (hp, hk, ht, hr) in TvSettingsHints()) Add(pad ? hp : "", pad && hp.Length > 0 ? "" : hk, ht, hr);
        }'''),
])
patch('MainWindow.Window.cs', [
    ('public void OpenWindowMenu(FrameworkElement? anchor, string how, FrameworkElement? origin = null)',
     'public void OpenWindowMenu(FrameworkElement? anchor, string how, FrameworkElement? origin = null, string? focusName = null)'),
    ('''            Dispatcher.BeginInvoke(() => PadNavigator.FocusMenuItem(menu.Items.OfType<MenuItem>().FirstOrDefault(m => m.IsEnabled)), DispatcherPriority.Loaded);''',
     '''            Dispatcher.BeginInvoke(() => PadNavigator.FocusMenuItem(
                menu.Items.OfType<MenuItem>().FirstOrDefault(m => m.IsEnabled && focusName is not null && System.Windows.Automation.AutomationProperties.GetName(m) == focusName)
                ?? menu.Items.OfType<MenuItem>().FirstOrDefault(m => m.IsEnabled)), DispatcherPriority.Loaded); // v1.30 back from Settings: its own row'''),
])
os.remove(os.path.join(R, 'MainWindow.V129Settings.cs'))
print('ok')
