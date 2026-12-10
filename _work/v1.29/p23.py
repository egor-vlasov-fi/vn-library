patch('MainWindow.V127.cs', [
('''            || (_dStripFallback && ReferenceEquals(had, _discover?.FindButton))); // v1.29: the empty strip had sent focus to Find; the first set takes it back''',
 '''            || (_dStripFallback && ReferenceEquals(had, _discover?.FindButton)) // v1.29: the empty strip had sent focus to Find; the first set takes it back
            || (arrive && (ReferenceEquals(had, _discover?.FindButton) || ReferenceEquals(had, _discover?.CancelSearchButton)))); // a search just finished: its posters'''),
])
