patch('MainWindow.TvLook.cs', [
('''    private void RememberTvPage(string v)
    {
        if (S.Settings.TvLastPage == v) return;''', '''    private void RememberTvPage(string v)
    {
        // v1.29: nothing is remembered while TV Mode is still starting (its default page would overwrite "Where I left off"
        // before the welcome screen had read it).
        if (_tvStarting || S.Settings.TvLastPage == v) return;'''),
('''        if (!TvWelcomeOpen) return;
        _welcome!.Visibility = Visibility.Collapsed;''', '''        if (!TvWelcomeOpen) return;
        _welcome!.Visibility = Visibility.Collapsed;
        _tvStarting = false;'''),
])
patch('MainWindow.Tv.cs', [
('''        if (_tv || _tvTransition) return;
        SetSoundsHalted(false, "TV Mode on"); // v1.28''', '''        if (_tv || _tvTransition) return;
        _tvStarting = true; // v1.29 until the start page (or the welcome screen's choice) is shown
        SetSoundsHalted(false, "TV Mode on"); // v1.28'''),
('''        if (!skipWelcome && S.Settings.TvWelcome) { ShowTvWelcome(); return; } // v1.26''', '''        if (!skipWelcome && S.Settings.TvWelcome) { ShowTvWelcome(); return; } // v1.26
        _tvStarting = false;'''),
('''    private bool _tv;''', '''    private bool _tv, _tvStarting;'''),
('''        Dispatcher.BeginInvoke(() =>
        {
            if (afterEnter is not null) afterEnter();
            else OpenTvStart();
        }, DispatcherPriority.Loaded);''', '''        Dispatcher.BeginInvoke(() =>
        {
            if (afterEnter is not null) { _tvStarting = false; afterEnter(); }
            else OpenTvStart();
        }, DispatcherPriority.Loaded);'''),
])
