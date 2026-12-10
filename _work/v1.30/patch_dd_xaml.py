p = r'C:\Claude Projects\VN\src\VNLibrary\MainWindow.xaml'
s = open(p, encoding='utf-8').read()
anchor = '''                <!-- v1.30 Discover Refine (reference'''
page = '''                <!-- v1.30 Discover Details (reference: discover-details-lantern-beyond): the title, a short synopsis and actions over its
                     artwork, its own screenshots on the right, and the suggestions rail underneath (Left / Right switch titles) -->
                <Grid x:Name="TvDdPage" Grid.RowSpan="2" Visibility="Collapsed" AutomationProperties.Name="TV Discover details">
                    <Border Background="#FF0B0809" />
                    <Grid x:Name="TvDdArtHost" VerticalAlignment="Top" Height="700" ClipToBounds="True" IsHitTestVisible="False">
                        <Image x:Name="TvDdArt" Stretch="UniformToFill" HorizontalAlignment="Right" VerticalAlignment="Center" Width="1400" />
                        <Border>
                            <Border.Background>
                                <LinearGradientBrush StartPoint="0,0" EndPoint="1,0">
                                    <GradientStop Color="#FF0B0809" Offset="0" />
                                    <GradientStop Color="#F00B0809" Offset="0.3" />
                                    <GradientStop Color="#800B0809" Offset="0.62" />
                                    <GradientStop Color="#400B0809" Offset="1" />
                                </LinearGradientBrush>
                            </Border.Background>
                        </Border>
                        <Border VerticalAlignment="Bottom" Height="260">
                            <Border.Background>
                                <LinearGradientBrush StartPoint="0,0" EndPoint="0,1">
                                    <GradientStop Color="#000B0809" Offset="0" />
                                    <GradientStop Color="#FF0B0809" Offset="1" />
                                </LinearGradientBrush>
                            </Border.Background>
                        </Border>
                    </Grid>
                    <Grid x:Name="TvDdCard" Margin="72,26,72,14">
                        <Grid.RowDefinitions>
                            <RowDefinition Height="Auto" />
                            <RowDefinition Height="*" />
                            <RowDefinition Height="Auto" />
                        </Grid.RowDefinitions>
                        <TextBlock Text="Discover  /  Details" FontSize="24" Foreground="{DynamicResource T_FFEADFD9}" />
                        <TextBlock x:Name="TvDdCount" HorizontalAlignment="Right" FontSize="24" Foreground="{DynamicResource T_FFEADFD9}" />
                        <Grid Grid.Row="1" Margin="0,14,0,10">
                            <Grid.ColumnDefinitions>
                                <ColumnDefinition Width="*" />
                                <ColumnDefinition Width="Auto" />
                            </Grid.ColumnDefinitions>
                            <StackPanel x:Name="TvDdInfo" MaxWidth="980" HorizontalAlignment="Left" Margin="0,0,40,0">
                                <TextBlock x:Name="TvDdTitle" FontFamily="{StaticResource DisplayFont}" FontSize="70" FontWeight="SemiBold" TextWrapping="Wrap" MaxHeight="190"
                                           TextTrimming="WordEllipsis" LineHeight="86" LineStackingStrategy="BlockLineHeight" Foreground="{DynamicResource T_FFF8F1EC}" />
                                <TextBlock x:Name="TvDdTags" FontSize="25" Margin="2,6,0,0" TextTrimming="CharacterEllipsis" Foreground="{DynamicResource T_FFEADFD9}" />
                                <ScrollViewer x:Name="TvDdSynScroll" MaxHeight="128" Margin="2,16,0,0" VerticalScrollBarVisibility="Hidden" HorizontalScrollBarVisibility="Disabled" Focusable="False">
                                    <TextBlock x:Name="TvDdSynopsis" FontSize="27" FontStyle="Italic" LineHeight="40" TextWrapping="Wrap" Foreground="{DynamicResource T_FFF8F1EC}" />
                                </ScrollViewer>
                                <WrapPanel x:Name="TvDdActions" Margin="0,24,0,0" AutomationProperties.Name="Actions" />
                            </StackPanel>
                            <StackPanel Grid.Column="1" VerticalAlignment="Bottom" Margin="0,0,0,6">
                                <TextBlock x:Name="TvDdShotsHead" Text="Screenshots" FontSize="24" FontWeight="SemiBold" Margin="2,0,0,10" Foreground="{DynamicResource T_FFF8F1EC}" />
                                <StackPanel x:Name="TvDdShots" Orientation="Horizontal" AutomationProperties.Name="Screenshots" />
                                <TextBlock x:Name="TvDdShotsNote" FontSize="20" Margin="2,6,0,0" Foreground="{DynamicResource T_FFEADFD9}" />
                            </StackPanel>
                        </Grid>
                        <StackPanel Grid.Row="2">
                            <Border Height="1.5" Background="#38FFFFFF" Margin="0,0,0,12" />
                            <TextBlock Text="Suggestions" FontSize="32" FontWeight="SemiBold" Margin="0,0,0,10" Foreground="{DynamicResource T_FFF8F1EC}" />
                            <Grid x:Name="TvDdRailClip" ClipToBounds="True" Height="290" Margin="-26,0,-72,0">
                                <Canvas>
                                    <StackPanel x:Name="TvDdRail" Orientation="Horizontal" Canvas.Left="0" Margin="34,12,0,0" AutomationProperties.Name="Suggestions" />
                                </Canvas>
                            </Grid>
                        </StackPanel>
                    </Grid>
                </Grid>
'''
assert anchor in s
s = s.replace(anchor, page + anchor, 1)
open(p, 'w', encoding='utf-8').write(s)
print('ok')
