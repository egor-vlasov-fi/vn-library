s0 = open(D + 'MainWindow.xaml', encoding='utf-8-sig').read()
a = s0.index('                                <WrapPanel x:Name="TvDiscoverStripHead"')
b = s0.index('                                <Grid x:Name="TvDiscoverStripClip"')
head = s0[a:b]
patch('MainWindow.xaml', [
(head, '''                                <!-- v1.29 the strip's section starts here (the heading above is fixed) -->
'''),
('''                    <Grid x:Name="TvDiscoverPage" Grid.RowSpan="2" Grid.ColumnSpan="2" Visibility="Collapsed" Panel.ZIndex="5" AutomationProperties.Name="TV Discover on VNDB">
                        <ScrollViewer x:Name="TvDiscoverScroll" VerticalScrollBarVisibility="Hidden" HorizontalScrollBarVisibility="Disabled" Focusable="False">''',
 '''                    <Grid x:Name="TvDiscoverPage" Grid.RowSpan="2" Grid.ColumnSpan="2" Visibility="Collapsed" Panel.ZIndex="5" AutomationProperties.Name="TV Discover on VNDB">
                        <!-- v1.29 one page: a fixed, compact Suggestions heading (never scrolled under the header), then the strip, the
                             filters and the results in one scrolling column; scrolling stops at section starts, so nothing is half cut -->
                        <Grid.RowDefinitions>
                            <RowDefinition Height="Auto" />
                            <RowDefinition Height="*" />
                        </Grid.RowDefinitions>
''' + head.replace('<WrapPanel x:Name="TvDiscoverStripHead" Orientation="Horizontal" Margin="20,0,0,0">', '<WrapPanel x:Name="TvDiscoverStripHead" Orientation="Horizontal" Margin="20,0,0,4">') + '''                        <ScrollViewer x:Name="TvDiscoverScroll" Grid.Row="1" VerticalScrollBarVisibility="Hidden" HorizontalScrollBarVisibility="Disabled" Focusable="False">'''),
('''                                        <TextBlock x:Name="TvDiscoverStripEmptyText" FontSize="22" Margin="0,8,0,20" Foreground="{DynamicResource T_FFEADFD9}" TextWrapping="Wrap" MaxWidth="1100" HorizontalAlignment="Left"
                                                   Text="Choose what to base them on below, then Find suggestions. Suggested posters appear here; nothing is fetched until you ask." />
                                        <Button x:Name="TvDiscoverFind" Tag="dfind" Style="{StaticResource TvButton}" Click="TvDiscoverFind_Click" HorizontalAlignment="Left" Height="56" FontSize="21" Padding="24,0"''',
 '''                                        <TextBlock x:Name="TvDiscoverStripEmptyText" FontSize="22" Margin="0,8,0,20" Foreground="{DynamicResource T_FFEADFD9}" TextWrapping="Wrap" MaxWidth="1100" HorizontalAlignment="Left"
                                                   Text="Choose what to base them on below, then Find suggestions. Nothing is fetched until you ask." />
                                        <!-- v1.29: one Find suggestions (in the filters); this jump button is kept hidden for the old code paths -->
                                        <Button x:Name="TvDiscoverFind" Tag="dfind" Style="{StaticResource TvButton}" Click="TvDiscoverFind_Click" HorizontalAlignment="Left" Height="56" FontSize="21" Padding="24,0" Visibility="Collapsed"'''),
('''                                <Border x:Name="TvDiscoverCard" Margin="20,6,0,34" CornerRadius="24" c:RoundClip.Radius="24" Background="{DynamicResource PanelBrush}"
                                        BorderBrush="{DynamicResource T_40F2A488}" BorderThickness="1.5" AutomationProperties.Name="TV Discover search">''',
 '''                                <StackPanel x:Name="TvDiscoverRefineHead" Margin="20,10,0,2">
                                    <TextBlock Text="Refine suggestions" FontSize="30" FontWeight="SemiBold" Foreground="{DynamicResource T_FFF8F1EC}" />
                                    <TextBlock FontSize="19" Margin="0,4,0,0" Foreground="{DynamicResource T_FFEADFD9}" TextWrapping="Wrap"
                                               Text="Choose what to base them on and filter, then Find suggestions. Only public VNDB ids and these filters are sent." />
                                </StackPanel>
                                <Border x:Name="TvDiscoverCard" Margin="20,6,0,34" CornerRadius="20" c:RoundClip.Radius="20" Background="{DynamicResource T_B3150F11}"
                                        BorderBrush="{DynamicResource T_1FF2A488}" BorderThickness="1" AutomationProperties.Name="TV Discover search">'''),
])
patch('Views/DiscoverWindow.xaml', [
('''        <StackPanel Margin="28,20,28,8">
            <TextBlock Text="Discover on VNDB"''', '''        <StackPanel x:Name="TitlePanel" Margin="28,20,28,8">
            <TextBlock Text="Discover on VNDB"'''),
('''Text="Results match any of the chosen tags; works with more of them rank higher. Up to 5 tags. Spoiler tags and tags that barely apply are never used." />''',
 '''Text="Up to 5 tags: results match any of them, and works with more of them rank higher (spoiler and barely-applying tags are never used)." />'''),
])
patch('Views/DiscoverWindow.xaml.cs', [
('''    public void SetTabMode(bool tab) => CloseButton.Visibility = tab ? Visibility.Collapsed : Visibility.Visible;''',
 '''    public void SetTabMode(bool tab)
    {
        CloseButton.Visibility = tab ? Visibility.Collapsed : Visibility.Visible;
        // v1.29 TV tab: the page has its own headings (Suggestions, Refine suggestions); the form's title would repeat them
        TitlePanel.Visibility = tab ? Visibility.Collapsed : Visibility.Visible;
    }'''),
])
patch('MainWindow.V127.cs', [
('''            if (!el.IsVisible || !TvDiscoverScroll.IsAncestorOf(el)) return;
            if (top) { TvDiscoverScroll.ScrollToVerticalOffset(0); return; }
            double y;
            try { y = el.TransformToAncestor(TvDiscoverStack).Transform(new Point()).Y; } catch (InvalidOperationException) { return; }
            double h = el.ActualHeight, off = TvDiscoverScroll.VerticalOffset, view = TvDiscoverScroll.ViewportHeight;
            double target = ScrollLogic.RevealOffset(off, view, TvDiscoverScroll.ScrollableHeight, y, y + h, TvRevealPad + 10, preferTop: false);''',
 '''            if (!el.IsVisible || !TvDiscoverScroll.IsAncestorOf(el)) return;
            if (top) { TvDiscoverScroll.ScrollToVerticalOffset(0); return; }
            double y, section;
            try { y = el.TransformToAncestor(TvDiscoverStack).Transform(new Point()).Y; section = TvDiscoverRefineHead.TransformToAncestor(TvDiscoverStack).Transform(new Point()).Y - 6; }
            catch (InvalidOperationException) { return; }
            double h = el.ActualHeight, off = TvDiscoverScroll.VerticalOffset, view = TvDiscoverScroll.ViewportHeight;
            double target = ScrollLogic.RevealOffset(off, view, TvDiscoverScroll.ScrollableHeight, y, y + h, TvRevealPad + 10, preferTop: false);
            // v1.29: in the filters / results, the page never rests with the strip half scrolled away: at most the strip is shown
            // whole (offset 0, when the control fits that way) or the Refine section starts right under the fixed heading.
            if (target < section) target = y + h + TvRevealPad + 10 <= view ? 0 : section;
            target = Math.Clamp(target, 0, TvDiscoverScroll.ScrollableHeight);'''),
])
