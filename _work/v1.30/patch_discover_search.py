p = r'C:\Claude Projects\VN\src\VNLibrary\Views\DiscoverWindow.xaml.cs'
s = open(p, encoding='utf-8').read()
pairs = [
('''        SetBusy(true);
        Results.ItemsSource = null;
        ResultsChanged?.Invoke();
        ShowEmpty("Searching VNDB…", "This takes a few seconds.", retry: false);''',
'''        // v1.30: the last successful results stay listed while searching and when the request fails (Retry is offered).
        bool hadRows = CurrentRows.Count > 0;
        LastError = null;
        SetBusy(true);
        if (!hadRows) ShowEmpty("Searching VNDB…", "This takes a few seconds.", retry: false);
        else StatusText.Text = "Searching VNDB…";'''),
('''            Results.ItemsSource = rows;
            ResultsChanged?.Invoke();''',
'''            Results.ItemsSource = rows;
            LastError = null;
            ResultsChanged?.Invoke();'''),
('''        catch (OperationCanceledException) { ShowEmpty("Search cancelled", "Nothing was changed.", retry: true); }''',
'''        catch (OperationCanceledException)
        {
            if (CurrentRows.Count == 0) ShowEmpty("Search cancelled", "Nothing was changed.", retry: true);
            else StatusText.Text = "Search cancelled; the previous suggestions are still here.";
        }'''),
('''            ShowEmpty(title, ex.Message + " Pick from my library still works offline.", retry: true);
            StatusText.Text = "";''',
'''            LastError = $"{title}. {ex.Message}";
            if (CurrentRows.Count == 0) { ShowEmpty(title, ex.Message + " Pick from my library still works offline.", retry: true); StatusText.Text = ""; }
            else StatusText.Text = $"{title}; the previous suggestions are still here. Try again in a moment.";'''),
('''        finally { if (ReferenceEquals(_cts, cts)) SetBusy(false); }''',
'''        finally { if (ReferenceEquals(_cts, cts)) SetBusy(false); SearchStateChanged?.Invoke(); }'''),
('''        SearchButton.IsEnabled = !busy;
        CancelSearchButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;''',
'''        SearchButton.IsEnabled = !busy;
        CancelSearchButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        SearchStateChanged?.Invoke();
        if (_tabMode) return; // v1.30 TV: the Discover tab owns focus (the form is hidden)'''),
('''            Log.Info($"Discover: tag search '{q}': {_lastMatches.Count} match(es)");''',
'''            Log.Info($"Discover: tag search '{q}': {_lastMatches.Count} match(es)");
            TagMatchesChanged?.Invoke();'''),
('''            Log.Warn($"Discover: tag search failed: {ex.Message}");''',
'''            Log.Warn($"Discover: tag search failed: {ex.Message}");
            TagMatchesChanged?.Invoke();'''),
]
for o, n in pairs:
    assert o in s, o[:80]
    s = s.replace(o, n, 1)
open(p, 'w', encoding='utf-8').write(s)
print('ok')
