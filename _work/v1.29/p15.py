p = D + 'Views/SettingsWindow.xaml'
bom = open(p, 'rb').read(3) == b'\xef\xbb\xbf'
s = open(p, encoding='utf-8-sig').read()
def cut(a_marker, b_marker):
    global s
    a = s.index(a_marker); b = s.index(b_marker)
    block = s[a:b]; s = s[:a] + s[b:]
    return block
# the whole old TV block (from the TV MODE label to the per-game bindings label)
tv = cut('                    <!-- v1.24 TV Mode -->', '                    <TextBlock Text="PER-GAME BINDINGS')
def take(a_marker, b_marker):
    global tv
    a = tv.index(a_marker); b = tv.index(b_marker) if b_marker else len(tv)
    block = tv[a:b]; tv = tv[:a] + tv[b:]
    return block
size_motion = take('                    <TextBlock Text="TV UI size"', '                    <!-- v1.28 interface sounds -->')
sounds = take('                    <!-- v1.28 interface sounds -->', '                    <!-- v1.26 TV look')
accent_bg = take('                    <!-- v1.26 TV look', '                    <CheckBox x:Name="TvWelcomeCheck"')
welcome = take('                    <CheckBox x:Name="TvWelcomeCheck"', '                    <Button x:Name="TvLookReset"')
rest = take('                    <Button x:Name="TvLookReset"', None)  # reset, picture picks, launch sheet
accent_bg = accent_bg.replace('''                    <WrapPanel x:Name="TvAccentPanel" />''', '''                    <WrapPanel x:Name="TvAccentPanel" />
                    <TextBlock x:Name="TvAccentHint" Style="{StaticResource Hint}" Margin="0,2,0,0" TextWrapping="Wrap"
                               Text="The accent colours TV Mode's controls only: the Play button, the chosen tab and source, focus outlines and small highlights. Follow the theme uses the theme's accent, so with Colours set to Follow novel artwork it changes with the selected game; a fixed colour stays the same for every game. Game artwork is never tinted." />''')
accent_bg = accent_bg.replace('''                    <TextBlock Text="Background" Margin="0,14,0,6" />''', '''                    <TextBlock Text="Background" Margin="0,14,0,6" />
                    <TextBlock Style="{StaticResource Hint}" Margin="0,0,0,6" TextWrapping="Wrap" Text="Separate from the accent: what fills the screen behind TV Mode. Details always shows the game's own artwork." />''')
sec = '''                <!-- v1.29 TV Mode: its own section (Welcome screen and Interface sounds first, easy to find from the couch) -->
                <StackPanel x:Name="SecTv" Visibility="Collapsed">
                    <TextBlock Text="TV Mode" Style="{StaticResource SectionTitle}" />
                    <TextBlock Text="WHEN TV MODE STARTS" FontSize="11.5" FontWeight="SemiBold" Foreground="{DynamicResource AccentBrush}" Margin="0,0,0,8" />
''' + welcome.replace('Margin="0,14,0,0" Checked="TvLook_Changed"', 'Margin="0,0,0,0" Checked="TvLook_Changed"') + '''                    <TextBlock Text="SOUND" FontSize="11.5" FontWeight="SemiBold" Foreground="{DynamicResource AccentBrush}" Margin="0,24,0,0" />
''' + sounds + '''                    <TextBlock Text="LOOK" FontSize="11.5" FontWeight="SemiBold" Foreground="{DynamicResource AccentBrush}" Margin="0,24,0,0" />
''' + accent_bg + rest.replace('<Button x:Name="TvLookReset"', '<Button x:Name="TvLookReset"', 1) + '''                    <TextBlock Text="SIZE AND MOTION" FontSize="11.5" FontWeight="SemiBold" Foreground="{DynamicResource AccentBrush}" Margin="0,24,0,8" />
''' + size_motion + '''                </StackPanel>

'''
anchor = '                <!-- Steam -->'
i = s.index(anchor)
s = s[:i] + sec + s[i:]
s = s.replace('''                <RadioButton x:Name="NavSteam"''', '''                <RadioButton x:Name="NavTv" Style="{StaticResource NavItem}" GroupName="Section" Tag="&#xE7F4;" Content="TV Mode" Checked="Section_Checked" GotFocus="Section_Focused"
                             AutomationProperties.Name="TV Mode settings" />
                <RadioButton x:Name="NavSteam"''', 1)
open(p, 'w', encoding='utf-8-sig' if bom else 'utf-8').write(s)
print('xaml ok; leftover tv block:', repr(tv.strip()[:120]))
