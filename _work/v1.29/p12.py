patch('MainWindow.V127.cs', [
('''            if (target < section) target = y + h + TvRevealPad + 10 <= view ? 0 : section;''',
 '''            if (target < section) target = y + h + TvRevealPad + 10 <= view ? 0 : section;
            // A filter control (not a result row) shows the whole Refine section from its start whenever it fits that way.
            else if (DiscoverRowOf(el) is null && y + h + TvRevealPad + 10 - section <= view) target = section;'''),
])
patch('MainWindow.xaml', [
('''                        <ScrollViewer x:Name="TvDiscoverScroll" Grid.Row="1" VerticalScrollBarVisibility="Hidden" HorizontalScrollBarVisibility="Disabled" Focusable="False">''',
 '''                        <ScrollViewer x:Name="TvDiscoverScroll" Grid.Row="1" VerticalScrollBarVisibility="Hidden" HorizontalScrollBarVisibility="Disabled" Focusable="False">
                            <!-- a soft top edge: results that scroll under the fixed heading fade instead of being cut -->
                            <ScrollViewer.OpacityMask>
                                <LinearGradientBrush StartPoint="0,0" EndPoint="0,40" MappingMode="Absolute">
                                    <GradientStop Color="#00000000" Offset="0" />
                                    <GradientStop Color="#FF000000" Offset="1" />
                                </LinearGradientBrush>
                            </ScrollViewer.OpacityMask>'''),
('''                                <!-- v1.29 the strip's section starts here (the heading above is fixed) -->
''', '''                                <!-- v1.29 the strip's section starts here (the heading above is fixed; 12 px of air under the soft edge) -->
                                <Border Height="12" />
'''),
])
