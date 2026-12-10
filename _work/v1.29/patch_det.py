p = r'C:\Claude Projects\VN\src\VNLibrary\MainWindow.xaml'
S = r'C:\Claude Projects\VN\_work\v1.29'
s = open(p, encoding='utf-8-sig').read()
bom = open(p, 'rb').read(3) == b'\xef\xbb\xbf'

def once(sub):
    assert s.count(sub) == 1, (s.count(sub), sub[:80])
    return s.index(sub)

# 1. styles before TvCover
styles = open(S + r'\styles.xaml', encoding='utf-8').read().replace('T_33F4ECE7', 'T_40F4ECE7')
i = once('        <Style x:Key="TvCover" TargetType="Button">')
s = s[:i] + styles + s[i:]

# 2. Details grid
a = once('                    <!-- v1.20 Details (Y): a fixed top')
b = once('                </Grid>\n\n                <!-- Footer: the buttons')
s = s[:a] + open(S + r'\details.xaml', encoding='utf-8').read() + s[b:]

# 3. Backdrop between TvArtHost and TvScaled
backdrop = '''            <!-- v1.29 Details backdrop: the game's own wide artwork on the right (subject framing kept), its colours as a gradient when
                 there is none (then the cover stands large on the right), and a matte dark gradient that protects the text on the left.
                 Independent of the TV background setting and of the UI accent. -->
            <Grid x:Name="TvDetailsBackdrop" Visibility="Collapsed" Opacity="0" IsHitTestVisible="False" ClipToBounds="True">
                <Border x:Name="TvDetailsBase" Background="{DynamicResource BgBrush}" />
                <Border x:Name="TvDetailsArtTint" />
                <Grid x:Name="TvDetailsArtFrame" HorizontalAlignment="Right" RenderTransformOrigin="0.65,0.45">
                    <Grid.RenderTransform><ScaleTransform x:Name="TvDetailsArtZoom" ScaleX="1" ScaleY="1" /></Grid.RenderTransform>
                    <c:FramedImage x:Name="TvDetailsWide" ForceFit="Fill" MaxUpscale="1.8" MaxOverflow="1.5" Visibility="Collapsed" />
                </Grid>
                <Grid x:Name="TvDetailsCoverHost" HorizontalAlignment="Right" VerticalAlignment="Center" Visibility="Collapsed">
                    <Border CornerRadius="18" Background="#000000" Margin="-6,14,-6,-26" Opacity="0.35" />
                    <Border x:Name="TvDetailsCoverFrame" CornerRadius="14" c:RoundClip.Radius="14" Background="{DynamicResource T_B30E0A0B}" BorderBrush="#33FFFFFF" BorderThickness="1">
                        <Image x:Name="TvDetailsCover" Stretch="UniformToFill" RenderOptions.BitmapScalingMode="HighQuality" />
                    </Border>
                </Grid>
                <Border x:Name="TvDetailsLeftScrim" />
                <Border x:Name="TvDetailsBottomScrim" VerticalAlignment="Bottom" />
                <Border x:Name="TvDetailsTopScrim" VerticalAlignment="Top" />
            </Grid>
'''
i = once('            <Grid x:Name="TvScaled" RenderTransformOrigin="0.5,0.5">')
s = s[:i] + backdrop + s[i:]

# 4. Breadcrumb in the header (shown instead of the tabs while Details is open)
anchor = '''                        </StackPanel>
                    </StackPanel>
                    <StackPanel x:Name="TvHeaderRight"'''
i = once(anchor)
crumb = '''                        </StackPanel>
                        <TextBlock x:Name="TvDetailsCrumb" FontSize="25" VerticalAlignment="Center" Margin="14,0,0,0" Foreground="{DynamicResource T_FFEADFD9}" Visibility="Collapsed"
                                   AutomationProperties.Name="TV location" />
                    </StackPanel>
                    <StackPanel x:Name="TvHeaderRight"'''
s = s[:i] + crumb + s[i + len(anchor):]
open(p, 'w', encoding='utf-8-sig' if bom else 'utf-8').write(s)
print('ok')
