p = r'C:\Claude Projects\VN\src\VNLibrary\MainWindow.xaml'
s = open(p, encoding='utf-8-sig').read()
bom = open(p, 'rb').read(3) == b'\xef\xbb\xbf'
def once(sub):
    assert s.count(sub) == 1, (s.count(sub), sub[:90]); return s.index(sub)
h0 = once('                        <!-- v1.18 Play Next (TV): the same queue as Desktop Mode; v1.29')
h1 = once('                        <TextBlock x:Name="TvPlayNextEmpty"')
header = s[h0:h1]
s = s[:h0] + s[h1:]
# header goes after the TvQueueArea grid, i.e. before the closing of TvQueueSection
end = once('                        </Grid>\n                        </StackPanel>\n                        </StackPanel>\n                    </ScrollViewer>\n')
cut = end + len('                        </Grid>\n')
s = s[:cut] + header.replace('Margin="16,0,24,0">', 'Margin="16,4,24,6">') + s[cut:]
s = s.replace('<TextBlock x:Name="TvPlayNextCount" Text="{Binding PlayNextCountText}" FontSize="22" Margin="2,8,34,0"',
              '<TextBlock x:Name="TvPlayNextCount" Text="{Binding PlayNextCountText}" Visibility="Collapsed" FontSize="22" Margin="2,8,34,0"')
s = s.replace('<Button x:Name="TvDetailsPlay" Tag="dplay" Style="{StaticResource TvAccentButton}"', '<Button x:Name="TvDetailsPlay" Tag="dplay" Style="{StaticResource TvMattePrimary}"')
open(p, 'w', encoding='utf-8-sig' if bom else 'utf-8').write(s)
print('ok')
