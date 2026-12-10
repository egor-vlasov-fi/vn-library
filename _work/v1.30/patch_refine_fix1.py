import os
R = r'C:\Claude Projects\VN\src\VNLibrary'
def patch(name, pairs):
    p = os.path.join(R, name)
    s = open(p, encoding='utf-8').read()
    for old, new in pairs:
        assert old in s, (name, old[:90])
        s = s.replace(old, new, 1)
    open(p, 'w', encoding='utf-8').write(s)

patch(r'Views\DiscoverWindow.Refine.cs', [
    ('''    /// <summary>Find suggestions with the current filters''',
     '''    /// <summary>Why Find suggestions can't run yet (nothing to go on), or null.</summary>
    public string? FindBlocker
    {
        get
        {
            bool refs = (ModeGame.IsChecked == true && GameBox.SelectedItem is DiscoverGame) || (ModeFavorites.IsChecked == true && _favorites.Count > 0);
            return refs || _tags.Count > 0 || LangBox.SelectedIndex > 0 || LengthBox.SelectedIndex > 0 ? null
                : "Choose something to go on: a game to start from, your favorites, a tag, a language or a length.";
        }
    }

    /// <summary>Find suggestions with the current filters'''),
])
patch('MainWindow.V130Discover.cs', [
    ('''        if (_discover is not { } d || !TvRefineOpen) return;
        HideTvRefine();''',
     '''        if (_discover is not { } d || !TvRefineOpen) return;
        if (d.FindBlocker is { } why)
        {
            // Nothing to search with: say so here (Refine stays open, nothing else changes).
            TvRefSelected.Text = why; TvRefCheck.Visibility = Visibility.Collapsed;
            Cue(UiCue.Back, "Find blocked");
            Log.Info($"TV Discover: {how} from Refine not run: {why}");
            return;
        }
        HideTvRefine();'''),
    ('''        _vm.Entries.Select(e => !e.BannerFromCover && e.Banner is { } b ? b : e.Cover).OfType<ImageSource>().Distinct().ToList();''',
     '''        _vm.Entries.Where(e => !e.CoverIsPlaceholder).Select(e => !e.BannerFromCover && e.Banner is { } b ? b : e.Cover).OfType<ImageSource>().Distinct().ToList();'''),
])
patch('MainWindow.xaml', [
    ('''                                    <TextBox x:Name="TvRefSearch" Style="{StaticResource TvSearch}" Tag="refsearch" Width="420" Margin="0,0,18,10" AutomationProperties.Name="Search all VNDB tags" />''',
     '''                                    <Grid Margin="0,0,18,10">
                                        <TextBox x:Name="TvRefSearch" Style="{StaticResource TvSearch}" Tag="refsearch" Width="420" AutomationProperties.Name="Search all VNDB tags" />
                                        <TextBlock x:Name="TvRefSearchHint" Text="Search all VNDB tags…" FontSize="21" Margin="26,0,0,0" VerticalAlignment="Center" IsHitTestVisible="False" Foreground="{DynamicResource T_FFEADFD9}" />
                                    </Grid>'''),
])
patch('MainWindow.V130Discover.cs', [('TvRefSearch.TextChanged += (_, _) => _discover?.SearchTagNames(TvRefSearch.Text);',
 'TvRefSearch.TextChanged += (_, _) => { TvRefSearchHint.Visibility = TvRefSearch.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; _discover?.SearchTagNames(TvRefSearch.Text); };')])
print('ok')
