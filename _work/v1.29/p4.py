patch('MainWindow.xaml', [
('''<ScrollViewer x:Name="TvContinueScroll" Grid.Row="1" Grid.ColumnSpan="2" VerticalScrollBarVisibility="Hidden" HorizontalScrollBarVisibility="Disabled" Focusable="False">''',
 '''<ScrollViewer x:Name="TvContinueScroll" Grid.Row="1" Grid.ColumnSpan="2" Margin="-72,0,-72,0" VerticalScrollBarVisibility="Hidden" HorizontalScrollBarVisibility="Disabled" Focusable="False">'''),
('''                        <StackPanel x:Name="TvContinueStack">
                        <StackPanel x:Name="TvRecentInfo"''', '''                        <StackPanel x:Name="TvContinueStack" Margin="72,0,72,0">
                        <StackPanel x:Name="TvRecentInfo"'''),
])
patch('MainWindow.Tv.cs', [
('''        TvRecentInfo.Visibility = TvRecentClip.Visibility = anyRecent ? Visibility.Visible : Visibility.Collapsed;''',
 '''        TvRecentInfo.Visibility = TvRecentClip.Visibility = anyRecent && !_tvQueueOpen ? Visibility.Visible : Visibility.Collapsed; // open Play Next takes the rail's place'''),
])
patch('MainWindow.V129.cs', [
('''        TvQueueSection.Visibility = open ? Visibility.Visible : Visibility.Collapsed;''',
 '''        TvQueueSection.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        // Open, the queue takes the rail's place (the entry moves up under the header); closed, the rail and its title come back.
        bool rail = !open && _tvRecent.Count > 0;
        TvRecentInfo.Visibility = TvRecentClip.Visibility = rail ? Visibility.Visible : Visibility.Collapsed;
        if (changed && !open && rail && Animate) { PanelEntrance(TvRecentInfo, 200, -16); PanelEntrance(TvRecentClip, 220, -24); }'''),
('''                case NavCommand.Up:
                    if (_railPosters.Count > 0) { FocusTvRail(null); return true; }
                    return false; // nothing played yet: the header''', '''                case NavCommand.Up:
                    if (_railPosters.Count == 0) return false; // nothing played yet: the header
                    if (_tvQueueOpen) SetTvQueueOpen(false, "Up from Play Next", focus: false);
                    TvRoot.UpdateLayout();
                    FocusTvRail(null);
                    return true;'''),
])
