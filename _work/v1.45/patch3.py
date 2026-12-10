exec(open('_work/v1.45/patch1.py').read().split("src = 'src/VNLibrary/'")[0])
x = 'src/VNLibrary/Views/EditEntryWindow.xaml'
edit(x, '''                <!-- VNDB -->
                <TextBlock x:Name="VndbLabel" Text="VNDB" Style="{StaticResource SectionLabel}" Margin="0,22,0,6" />
                <Border Background="{DynamicResource SurfaceBrush}" CornerRadius="10" Padding="14,12">''', '''                <!-- v1.45 Game Shelf: the year (the catalog sets it; type your own when there is no match) -->
                <StackPanel x:Name="GameYearSection" Visibility="Collapsed" Margin="0,12,0,0">
                    <TextBlock Text="Year (optional)" Style="{StaticResource FieldLabel}" />
                    <TextBox x:Name="GameYearBox" Width="160" HorizontalAlignment="Left" MaxLength="4" AutomationProperties.Name="Year" ToolTip="The year the game came out, e.g. 2003" />
                </StackPanel>

                <!-- VNDB -->
                <TextBlock x:Name="VndbLabel" Text="VNDB" Style="{StaticResource SectionLabel}" Margin="0,22,0,6" />
                <Border x:Name="VndbBox" Background="{DynamicResource SurfaceBrush}" CornerRadius="10" Padding="14,12">''')
edit(x, '''                <TextBlock Text="Text languages" Style="{StaticResource SectionLabel}" Margin="0,22,0,2" />
                <TextBlock x:Name="VndbLanguagesText" TextWrapping="Wrap" FontSize="13" Margin="0,4,0,0" />
                <Grid Margin="0,2,0,0">''', '''                <TextBlock x:Name="LanguagesLabel" Text="Text languages" Style="{StaticResource SectionLabel}" Margin="0,22,0,2" />
                <TextBlock x:Name="VndbLanguagesText" TextWrapping="Wrap" FontSize="13" Margin="0,4,0,0" />
                <Grid x:Name="LanguagesGrid" Margin="0,2,0,0">''')
print('ok')
