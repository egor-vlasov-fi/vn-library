p = r'C:\Claude Projects\VN\src\VNLibrary\MainWindow.xaml'
S = r'C:\Claude Projects\VN\_work\v1.29'
s = open(p, encoding='utf-8-sig').read()
bom = open(p, 'rb').read(3) == b'\xef\xbb\xbf'
start = s.index('                    <!-- Continue: the five most recent games -->')
end = s.index('                        <!-- v1.27 Play Next as a poster row in queue order (numbered).')
new = open(S + r'\cont.xaml', encoding='utf-8').read()
s = s[:start] + new + s[end:]
a = s.index('                    <!-- The focused game, large (Continue only). Its note stays hidden. -->')
b = s.index('                    <StackPanel x:Name="TvContinueEmpty"')
seg = s[:a]
old = '                        </Grid>\n                        </StackPanel>\n                    </ScrollViewer>\n'
i = seg.rindex(old)
seg = seg[:i] + '                        </Grid>\n                        </StackPanel>\n                        </StackPanel>\n                    </ScrollViewer>\n' + seg[i + len(old):]
s = seg + s[b:]
open(p, 'w', encoding='utf-8-sig' if bom else 'utf-8').write(s)
print('ok')
