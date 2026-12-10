p = r'C:\Claude Projects\VN\src\VNLibrary\MainWindow.xaml'
s = open(p, encoding='utf-8').read()

def rep(old, new):
    global s
    assert old in s, old[:90]
    s = s.replace(old, new, 1)

# 1. Refine button after Next, and the active-filter summary under the heading row.
rep('''                                            <TextBlock Text="Next" />
                                            <TextBlock Style="{StaticResource Icon}" Text="&#xE72A;" FontSize="17" Margin="12,1,0,0" Foreground="{Binding Foreground, RelativeSource={RelativeSource AncestorType=Button}}" />
                                        </StackPanel>
                                    </Button>
                                </WrapPanel>''',
'''                                            <TextBlock Text="Next" />
                                            <TextBlock Style="{StaticResource Icon}" Text="&#xE72A;" FontSize="17" Margin="12,1,0,0" Foreground="{Binding Foreground, RelativeSource={RelativeSource AncestorType=Button}}" />
                                        </StackPanel>
                                    </Button>
                                    <!-- v1.30 Refine: a full-screen screen (Source / Tags / Options) instead of the form under the posters -->
                                    <Button x:Name="TvDiscoverRefine" Tag="drefine" Style="{StaticResource TvButton}" Click="TvDiscoverRefine_Click" Margin="0,6,16,6" Height="56" FontSize="21" Padding="22,0"
                                            AutomationProperties.Name="Refine suggestions">
                                        <StackPanel Orientation="Horizontal">
                                            <TextBlock Style="{StaticResource Icon}" Text="&#xE71C;" FontSize="18" Margin="0,1,12,0" Foreground="{Binding Foreground, RelativeSource={RelativeSource AncestorType=Button}}" />
                                            <TextBlock Text="Refine" />
                                        </StackPanel>
                                    </Button>
                                    <TextBlock x:Name="TvDiscoverSummary" FontSize="20" Margin="0,8,0,0" VerticalAlignment="Center" TextTrimming="CharacterEllipsis" MaxWidth="760"
                                               Foreground="{DynamicResource T_FFEADFD9}" AutomationProperties.Name="Active filters" />
                                </WrapPanel>''')

# 2. The empty strip's button opens Refine (visible), and a compact status line under the posters; the old form is hidden in TV.
rep('''<Button x:Name="TvDiscoverFind" Tag="dfind" Style="{StaticResource TvButton}" Click="TvDiscoverFind_Click" HorizontalAlignment="Left" Height="56" FontSize="21" Padding="24,0" Visibility="Collapsed"''',
    '''<Button x:Name="TvDiscoverFind" Tag="dfind" Style="{StaticResource TvAccentButton}" Click="TvDiscoverFind_Click" HorizontalAlignment="Left" Height="56" FontSize="21" Padding="24,0"''')
rep('''                                <StackPanel x:Name="TvDiscoverRefineHead" Margin="20,10,0,2">''',
'''                                <!-- v1.30 compact status: searching, a failed search (the previous posters stay) with Retry -->
                                <StackPanel x:Name="TvDiscoverStatus" Orientation="Horizontal" Margin="20,0,0,10" Visibility="Collapsed">
                                    <TextBlock x:Name="TvDiscoverStatusText" FontSize="21" VerticalAlignment="Center" TextWrapping="Wrap" MaxWidth="1100" Foreground="{DynamicResource T_FFF8F1EC}" />
                                    <Button x:Name="TvDiscoverRetry" Tag="dretry" Style="{StaticResource TvButton}" Click="TvDiscoverRetry_Click" Margin="22,0,0,0" Height="52" FontSize="20" Padding="22,0"
                                            Content="Retry" AutomationProperties.Name="Retry the search" Visibility="Collapsed" />
                                </StackPanel>
                                <StackPanel x:Name="TvDiscoverRefineHead" Margin="20,10,0,2" Visibility="Collapsed">''')
rep('''                                <Border x:Name="TvDiscoverCard" Margin="20,6,0,34"''', '''                                <Border x:Name="TvDiscoverCard" Visibility="Collapsed" Margin="20,6,0,34"''')

# 3. The Refine page (before the Settings page).
anchor = '''                <!-- v1.30 Settings as a native TV page'''
page = '''                <!-- v1.30 Discover Refine (reference: refine-tags-midnight-train): Source / Tags / Options with LB / RB; illustrated tag cards;
                     Find suggestions from every section. B leaves without changing the search. -->
                <Grid x:Name="TvRefinePage" Grid.RowSpan="2" Visibility="Collapsed" AutomationProperties.Name="TV Discover refine">
                    <Border Background="#FF0B0809" />
                    <Grid x:Name="TvRefineCard" Margin="72,28,72,18">
                        <Grid.RowDefinitions>
                            <RowDefinition Height="Auto" />
                            <RowDefinition Height="Auto" />
                            <RowDefinition Height="*" />
                            <RowDefinition Height="Auto" />
                        </Grid.RowDefinitions>
                        <TextBlock Text="Discover  /  Refine" FontSize="24" VerticalAlignment="Center" Foreground="{DynamicResource T_FFEADFD9}" />
                        <StackPanel x:Name="TvRefTabs" Orientation="Horizontal" HorizontalAlignment="Right" VerticalAlignment="Center">
                            <Border CornerRadius="8" BorderThickness="2" BorderBrush="#B3FFFFFF" Padding="9,1" Margin="0,0,22,0" VerticalAlignment="Center">
                                <TextBlock x:Name="TvRefLb" Text="LB" FontSize="17" FontWeight="SemiBold" Foreground="{DynamicResource T_FFF8F1EC}" />
                            </Border>
                            <StackPanel x:Name="TvRefTabRow" Orientation="Horizontal" />
                            <Border CornerRadius="8" BorderThickness="2" BorderBrush="#B3FFFFFF" Padding="9,1" Margin="4,0,0,0" VerticalAlignment="Center">
                                <TextBlock x:Name="TvRefRb" Text="RB" FontSize="17" FontWeight="SemiBold" Foreground="{DynamicResource T_FFF8F1EC}" />
                            </Border>
                        </StackPanel>
                        <TextBlock x:Name="TvRefTitle" Grid.Row="1" FontFamily="{StaticResource DisplayFont}" FontSize="60" FontWeight="SemiBold" Margin="0,4,0,18"
                                   TextTrimming="CharacterEllipsis" Foreground="{DynamicResource T_FFF8F1EC}" />
                        <Grid Grid.Row="2">
                            <!-- Tags: the cards, then the full catalog by name -->
                            <Grid x:Name="TvRefTagsView">
                                <Grid.RowDefinitions>
                                    <RowDefinition Height="*" />
                                    <RowDefinition Height="Auto" />
                                </Grid.RowDefinitions>
                                <ScrollViewer x:Name="TvRefCardsScroll" HorizontalScrollBarVisibility="Hidden" VerticalScrollBarVisibility="Disabled" Focusable="False" Margin="-14,0,-14,0">
                                    <StackPanel x:Name="TvRefCards" Orientation="Horizontal" Margin="14,10,14,14" AutomationProperties.Name="Tags" />
                                </ScrollViewer>
                                <WrapPanel x:Name="TvRefSearchRow" Grid.Row="1" Margin="0,10,0,0" Orientation="Horizontal">
                                    <TextBox x:Name="TvRefSearch" Style="{StaticResource TvSearch}" Tag="refsearch" Width="420" Margin="0,0,18,10" AutomationProperties.Name="Search all VNDB tags" />
                                    <WrapPanel x:Name="TvRefMatches" Orientation="Horizontal" />
                                </WrapPanel>
                            </Grid>
                            <!-- Source and Options: one roomy row per setting (the Settings rows) -->
                            <ScrollViewer x:Name="TvRefRowsScroll" VerticalScrollBarVisibility="Hidden" HorizontalScrollBarVisibility="Disabled" Focusable="False" Margin="-8,0,-8,0" MaxWidth="1280" HorizontalAlignment="Left" Visibility="Collapsed">
                                <StackPanel x:Name="TvRefRows" Margin="8,6,8,20" Width="1240" />
                            </ScrollViewer>
                        </Grid>
                        <Grid Grid.Row="3" Margin="0,14,0,0">
                            <StackPanel Orientation="Horizontal" VerticalAlignment="Center">
                                <TextBlock x:Name="TvRefCheck" Text="&#x2714;" FontSize="26" VerticalAlignment="Center" Margin="0,0,14,0" Foreground="{DynamicResource AccentBrush}" />
                                <TextBlock x:Name="TvRefSelected" FontSize="26" VerticalAlignment="Center" TextTrimming="CharacterEllipsis" MaxWidth="1150" Foreground="{DynamicResource T_FFF8F1EC}" />
                            </StackPanel>
                            <Button x:Name="TvRefFind" Tag="reffind" Style="{StaticResource TvAccentButton}" Click="TvRefFind_Click" HorizontalAlignment="Right" Height="68" FontSize="26" Padding="34,0"
                                    AutomationProperties.Name="Find suggestions">
                                <StackPanel Orientation="Horizontal">
                                    <TextBlock Text="Find suggestions" FontWeight="SemiBold" />
                                    <TextBlock Text="  &#x2192;" FontWeight="SemiBold" />
                                </StackPanel>
                            </Button>
                        </Grid>
                    </Grid>
                </Grid>
'''
rep(anchor, page + anchor)

# 4. Tag card style: artwork, big name; selected = accent edge + check; controller focus = the bright white outline.
anchor2 = '        <Style x:Key="TvSetCat" TargetType="Button">'
style = '''        <Style x:Key="TvRefCard" TargetType="Button">
            <Setter Property="FocusVisualStyle" Value="{x:Null}" />
            <Setter Property="Foreground" Value="{DynamicResource T_FFF8F1EC}" />
            <Setter Property="Cursor" Value="Hand" />
            <Setter Property="Margin" Value="0,0,30,0" />
            <Setter Property="Template">
                <Setter.Value>
                    <ControlTemplate TargetType="Button">
                        <Grid>
                            <Border x:Name="Bd" CornerRadius="26" c:RoundClip.Radius="26" Background="#FF1A1416" BorderBrush="#40FFFFFF" BorderThickness="2">
                                <ContentPresenter />
                            </Border>
                            <Border x:Name="Sel" CornerRadius="26" BorderThickness="5" BorderBrush="{DynamicResource AccentBrush}" Opacity="0" IsHitTestVisible="False" />
                            <Border x:Name="Ring" Margin="-9" CornerRadius="33" BorderThickness="5" BorderBrush="White" Opacity="0" IsHitTestVisible="False" />
                        </Grid>
                        <ControlTemplate.Triggers>
                            <Trigger Property="Tag" Value="selected"><Setter TargetName="Sel" Property="Opacity" Value="1" /></Trigger>
                            <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Bd" Property="BorderBrush" Value="#8CFFFFFF" /></Trigger>
                            <Trigger Property="IsFocused" Value="True"><Setter TargetName="Ring" Property="Opacity" Value="1" /></Trigger>
                            <Trigger Property="IsEnabled" Value="False"><Setter Property="Opacity" Value="0.45" /></Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>
'''
rep(anchor2, style + anchor2)
open(p, 'w', encoding='utf-8').write(s)
print('ok')
