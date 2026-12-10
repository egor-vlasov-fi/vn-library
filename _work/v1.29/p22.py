patch('MainWindow.xaml', [
('''                                <TextBlock x:Name="TvDetailsShotsCount" HorizontalAlignment="Right" VerticalAlignment="Center" FontSize="20" Margin="0,0,4,0" Foreground="{DynamicResource T_FFEADFD9}" />
''', ''),
('''                                                <TextBlock x:Name="TvShotCountVndb" Margin="9,0,0,0" Opacity="0.7" />
                                            </StackPanel>
                                        </RadioButton>
                                    </StackPanel>''', '''                                                <TextBlock x:Name="TvShotCountVndb" Margin="9,0,0,0" Opacity="0.7" />
                                            </StackPanel>
                                        </RadioButton>
                                    </StackPanel>
                                    <!-- v1.29: next to the tabs, over the dark side (never on bright art at the right edge) -->
                                    <TextBlock x:Name="TvDetailsShotsCount" VerticalAlignment="Center" FontSize="20" Margin="26,0,0,0" Foreground="{DynamicResource T_FFEADFD9}" />'''),
])
