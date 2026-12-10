patch('MainWindow.V129Details.cs', [
('''        double room = TvDetails.ActualHeight - TvDetailsShotsSection.ActualHeight - top - TvDetailsActionsHost.ActualHeight - TvDetailsActionsHost.Margin.Top - 18;
        int lines = Math.Clamp((int)Math.Floor(room / lh), 2, 5);''', '''        TvDetailsMinor.Visibility = Visibility.Visible;
        TvRoot.UpdateLayout();
        double Room() => TvDetails.ActualHeight - TvDetailsShotsSection.ActualHeight - top - TvDetailsActionsHost.ActualHeight - TvDetailsActionsHost.Margin.Top - 18;
        double room = Room();
        if (room < 2 * lh)
        {
            // A long title at a large TV UI size: the quiet row (Status, Note, Close) gives way so nothing overlaps the filmstrip.
            // Status and Note stay in the game menu (X); B closes.
            TvDetailsMinor.Visibility = Visibility.Collapsed;
            TvRoot.UpdateLayout();
            room = Room();
        }
        int lines = Math.Clamp((int)Math.Floor(room / lh), 1, 5);'''),
])
patch('MainWindow.xaml', [
('''                <Grid x:Name="TvDetailsArtFrame" HorizontalAlignment="Right" RenderTransformOrigin="0.65,0.45">''',
 '''                <Grid x:Name="TvDetailsArtFrame" HorizontalAlignment="Right" RenderTransformOrigin="0.65,0.45">
                    <!-- soft edges: a picture that can't fill the frame (small art on a 4K screen) never ends in a hard seam -->
                    <Grid.OpacityMask>
                        <LinearGradientBrush StartPoint="0,0" EndPoint="0,1">
                            <GradientStop Color="#00000000" Offset="0" />
                            <GradientStop Color="#FF000000" Offset="0.14" />
                            <GradientStop Color="#FF000000" Offset="0.9" />
                            <GradientStop Color="#40000000" Offset="1" />
                        </LinearGradientBrush>
                    </Grid.OpacityMask>'''),
('''<c:FramedImage x:Name="TvDetailsWide" ForceFit="Fill" MaxUpscale="1.8" MaxOverflow="1.5" Visibility="Collapsed" />''',
 '''<c:FramedImage x:Name="TvDetailsWide" ForceFit="Fill" MaxUpscale="3.2" MaxOverflow="2.2" Visibility="Collapsed" />'''),
])
patch('MainWindow.V127.cs', [
('''        bool hadPosterFocus = TvDiscoverPage.IsVisible && (had is null or Window || had is { Tag: "dposter" } || ReferenceEquals(had, TvDiscoverFind) || !had.IsVisible);''',
 '''        bool hadPosterFocus = TvDiscoverPage.IsVisible && (had is null or Window || had is { Tag: "dposter" } || ReferenceEquals(had, TvDiscoverFind) || !had.IsVisible
            || (_dStripFallback && ReferenceEquals(had, _discover?.FindButton))); // v1.29: the empty strip had sent focus to Find; the first set takes it back
        _dStripFallback = false;'''),
('''        // v1.29: no suggestions yet: the one Find suggestions, in the filters (the page shows from its top when it fits)
        TvDiscoverScroll.ScrollToVerticalOffset(0);''', '''        // v1.29: no suggestions yet: the one Find suggestions, in the filters (the page shows from its top when it fits)
        _dStripFallback = true;
        TvDiscoverScroll.ScrollToVerticalOffset(0);'''),
('''    private void FocusTvDiscoverStrip()''', '''    private bool _dStripFallback;
    private void FocusTvDiscoverStrip()'''),
])
