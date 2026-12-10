patch('MainWindow.V127.cs', [
('''        if (_dSeq.Count > 0) { FocusTvDiscoverPoster(_dFocus); return; }
        PadNavigator.SetFocus(TvDiscoverFind);
        TvDiscoverScroll.ScrollToVerticalOffset(0);
        QueueTvHints();''', '''        if (_dSeq.Count > 0) { FocusTvDiscoverPoster(_dFocus); return; }
        // v1.29: no suggestions yet: the one Find suggestions, in the filters (the page shows from its top when it fits)
        TvDiscoverScroll.ScrollToVerticalOffset(0);
        FocusDiscoverForm();'''),
('''                    if (cmd == NavCommand.Up) FocusTvDiscoverStrip();''',
 '''                    if (cmd == NavCommand.Up && _dSeq.Count == 0) { TvDiscoverScroll.ScrollToVerticalOffset(0); PadNavigator.SetFocus(TvTabDiscover); QueueTvHints(); } // v1.29 nothing above but the tabs
                    else if (cmd == NavCommand.Up) FocusTvDiscoverStrip();'''),
])
