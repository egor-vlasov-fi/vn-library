patch('Views/DiscoverWindow.xaml.cs', [
('''            if (rows.Count > 0) Dispatcher.BeginInvoke(() => { ResultsScroll.ScrollToTop(); if (ResultButton(0) is { } first) PadNavigator.SetFocus(first); }, System.Windows.Threading.DispatcherPriority.Loaded);''',
 '''            // v1.29 TV tab: the page puts focus on the first suggested poster (one place to land); elsewhere the first result row.
            if (rows.Count > 0) Dispatcher.BeginInvoke(() => { ResultsScroll.ScrollToTop(); if (!_tabMode && ResultButton(0) is { } first) PadNavigator.SetFocus(first); }, System.Windows.Threading.DispatcherPriority.Loaded);'''),
('''    public void SetTabMode(bool tab)
    {''', '''    private bool _tabMode;
    public void SetTabMode(bool tab)
    {
        _tabMode = tab;'''),
])
