p = r'C:\Claude Projects\VN\src\VNLibrary\MainWindow.xaml'
s = open(p, encoding='utf-8').read()
i = s.index('                <!-- v1.29 general Settings as a page of TV Mode')
j = s.index('                <Grid x:Name="TvControllerPage"')
new = '''                <!-- v1.30 Settings as a native TV page (reference: tv-settings): categories on the left, one roomy row per setting in the
                     centre (the whole row is the focus target), help for the focused setting on the right (below the row at Large UI).
                     The rows drive the same controls and saving as the desktop Settings window (MainWindow.V130Settings.cs). -->
                <Grid x:Name="TvSettingsPage" Grid.RowSpan="2" Visibility="Collapsed" AutomationProperties.Name="TV settings">
                    <Border Background="#E8090608" />
                    <Grid x:Name="TvSettingsCard" Margin="72,30,72,18">
                        <Grid.RowDefinitions>
                            <RowDefinition Height="Auto" />
                            <RowDefinition Height="Auto" />
                            <RowDefinition Height="*" />
                        </Grid.RowDefinitions>
                        <TextBlock x:Name="TvSetCrumb" Text="VN Library  /  Settings" FontSize="24" Foreground="{DynamicResource T_FFEADFD9}" />
                        <TextBlock Grid.Row="1" Text="Settings" FontFamily="{StaticResource DisplayFont}" FontSize="62" FontWeight="SemiBold" Foreground="{DynamicResource T_FFF8F1EC}" Margin="0,0,0,22" />
                        <Grid x:Name="TvSetBody" Grid.Row="2">
                            <Grid.ColumnDefinitions>
                                <ColumnDefinition Width="330" />
                                <ColumnDefinition Width="1.5" />
                                <ColumnDefinition Width="*" />
                                <ColumnDefinition x:Name="TvSetHelpDividerCol" Width="1.5" />
                                <ColumnDefinition x:Name="TvSetHelpCol" Width="400" />
                            </Grid.ColumnDefinitions>
                            <StackPanel x:Name="TvSetCats" Margin="0,4,26,0" AutomationProperties.Name="Settings sections" />
                            <Border Grid.Column="1" Background="#38FFFFFF" />
                            <Grid Grid.Column="2" Margin="34,0,34,0">
                                <Grid.RowDefinitions>
                                    <RowDefinition Height="Auto" />
                                    <RowDefinition Height="*" />
                                </Grid.RowDefinitions>
                                <TextBlock x:Name="TvSetSectionTitle" FontFamily="{StaticResource DisplayFont}" FontSize="46" FontWeight="SemiBold" Foreground="{DynamicResource T_FFF8F1EC}" Margin="2,0,0,14" />
                                <!-- the rows' margin leaves room for the focus outline at the edges; the list scrolls only as far as the focused row needs -->
                                <ScrollViewer x:Name="TvSetScroll" Grid.Row="1" VerticalScrollBarVisibility="Hidden" HorizontalScrollBarVisibility="Disabled" Focusable="False" Margin="-8,0,-8,0">
                                    <StackPanel x:Name="TvSetRows" Margin="8,6,8,30" AutomationProperties.Name="Settings" />
                                </ScrollViewer>
                            </Grid>
                            <Border x:Name="TvSetHelpDivider" Grid.Column="3" Background="#38FFFFFF" />
                            <StackPanel x:Name="TvSetHelp" Grid.Column="4" Margin="34,14,0,0">
                                <TextBlock x:Name="TvSetHelpTitle" FontFamily="{StaticResource DisplayFont}" FontSize="38" FontWeight="SemiBold" TextWrapping="Wrap" Foreground="{DynamicResource T_FFF8F1EC}" />
                                <TextBlock x:Name="TvSetHelpText" FontSize="24" LineHeight="34" TextWrapping="Wrap" Margin="0,14,0,0" Foreground="{DynamicResource T_FFEADFD9}" />
                                <StackPanel x:Name="TvSetHelpHint" Orientation="Horizontal" Margin="0,26,0,0">
                                    <Border CornerRadius="10" BorderThickness="2" BorderBrush="#8CFFFFFF" Padding="12,4" VerticalAlignment="Center">
                                        <TextBlock x:Name="TvSetHelpKeys" FontSize="24" FontWeight="SemiBold" Foreground="{DynamicResource T_FFF8F1EC}" />
                                    </Border>
                                    <TextBlock x:Name="TvSetHelpAction" FontSize="24" Margin="14,0,0,0" VerticalAlignment="Center" TextWrapping="Wrap" MaxWidth="250" Foreground="{DynamicResource T_FFF8F1EC}" />
                                </StackPanel>
                            </StackPanel>
                        </Grid>
                    </Grid>
                </Grid>
'''
s = s[:i] + new + s[j:]
anchor = '        <Style x:Key="TvSheetRow" TargetType="Button">'
styles = '''        <!-- v1.30 TV Settings: a section in the category list. Open section: accent text and a quiet accent bar; controller focus:
             a single bright outline (the two never look alike) -->
        <Style x:Key="TvSetCat" TargetType="Button">
            <Setter Property="FocusVisualStyle" Value="{x:Null}" />
            <Setter Property="Foreground" Value="{DynamicResource T_FFF8F1EC}" />
            <Setter Property="FontSize" Value="30" />
            <Setter Property="Height" Value="66" />
            <Setter Property="Margin" Value="0,0,0,6" />
            <Setter Property="HorizontalContentAlignment" Value="Left" />
            <Setter Property="Cursor" Value="Hand" />
            <Setter Property="Template">
                <Setter.Value>
                    <ControlTemplate TargetType="Button">
                        <Grid>
                            <Border x:Name="Bd" CornerRadius="10" Background="Transparent" BorderBrush="Transparent" BorderThickness="3" Padding="26,0,14,0">
                                <ContentPresenter VerticalAlignment="Center" />
                            </Border>
                            <Border x:Name="Marker" Width="5" Height="36" HorizontalAlignment="Left" Margin="7,0,0,0" CornerRadius="2.5" Background="{DynamicResource AccentBrush}" Opacity="0" IsHitTestVisible="False" />
                        </Grid>
                        <ControlTemplate.Triggers>
                            <Trigger Property="Tag" Value="open"><Setter TargetName="Marker" Property="Opacity" Value="1" /></Trigger>
                            <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Bd" Property="Background" Value="#14FFFFFF" /></Trigger>
                            <Trigger Property="IsFocused" Value="True">
                                <Setter TargetName="Bd" Property="BorderBrush" Value="White" />
                                <Setter TargetName="Bd" Property="Background" Value="#26FFFFFF" />
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
            <Style.Triggers>
                <Trigger Property="Tag" Value="open"><Setter Property="Foreground" Value="{DynamicResource AccentBrush}" /></Trigger>
            </Style.Triggers>
        </Style>
        <!-- v1.30 TV Settings: one setting. The whole row is the focus target (single bright outline); a thin divider between rows -->
        <Style x:Key="TvSetRow" TargetType="Button">
            <Setter Property="FocusVisualStyle" Value="{x:Null}" />
            <Setter Property="Foreground" Value="{DynamicResource T_FFF8F1EC}" />
            <Setter Property="FontSize" Value="30" />
            <Setter Property="MinHeight" Value="80" />
            <Setter Property="HorizontalContentAlignment" Value="Stretch" />
            <Setter Property="Cursor" Value="Hand" />
            <Setter Property="Template">
                <Setter.Value>
                    <ControlTemplate TargetType="Button">
                        <Grid>
                            <Border x:Name="Line" VerticalAlignment="Bottom" Height="1.5" Background="#30FFFFFF" Margin="4,0" />
                            <Border x:Name="Bd" CornerRadius="8" Background="Transparent" BorderBrush="Transparent" BorderThickness="3" Padding="20,10,20,10" Margin="0,2">
                                <ContentPresenter VerticalAlignment="Center" />
                            </Border>
                        </Grid>
                        <ControlTemplate.Triggers>
                            <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Bd" Property="Background" Value="#12FFFFFF" /></Trigger>
                            <Trigger Property="IsFocused" Value="True">
                                <Setter TargetName="Bd" Property="BorderBrush" Value="White" />
                                <Setter TargetName="Bd" Property="Background" Value="#24FFFFFF" />
                                <Setter TargetName="Line" Property="Opacity" Value="0" />
                            </Trigger>
                            <Trigger Property="IsEnabled" Value="False"><Setter Property="Opacity" Value="0.42" /></Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>
'''
assert anchor in s
s = s.replace(anchor, styles + anchor, 1)
open(p, 'w', encoding='utf-8').write(s)
print('ok')
