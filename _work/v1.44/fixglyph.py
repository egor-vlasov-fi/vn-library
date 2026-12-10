p = r'C:\Claude Projects\VN\src\VNLibrary\MainWindow.ProfileSky.cs'
L = open(p, encoding='utf-8').read().split('\n')
BS = chr(92)
def E(code): return '"' + BS + 'u' + code + '"'
def fix(lineno, old, new):
    i = lineno - 1
    assert old in L[i], (lineno, L[i][:80])
    L[i] = L[i].replace(old, new, 1)
fix(167, 'Text = ""', 'Text = ' + E('E76C'))
fix(174, 'Text = ""', 'Text = ' + E('E711'))
fix(192, 'Text = ""', 'Text = ' + E('E70F'))
fix(251, 'Text = fav is null ? "" : ""', 'Text = fav is null ? ' + E('E710') + ' : ' + E('E8B9'))
fix(354, 'Text = ""', 'Text = ' + E('E76C'))
for ln, code in [(545, 'E70F'), (546, 'E77B'), (547, 'E734'), (548, 'E91B'), (567, 'E894'), (592, 'E722'), (593, 'EB9F'), (595, 'E72C'), (605, 'E722'), (613, 'EB9F'), (614, 'E838'), (673, 'E7A7')]:
    fix(ln, 'Glyph = ""', 'Glyph = ' + E(code))
s = '\n'.join(L)
rep = [
    ('var back = new Border { Child = text, Padding = new Thickness(30, 18, 40, 18), Margin = new Thickness(14, 0, 0, 0), CornerRadius = new CornerRadius(22), VerticalAlignment = VerticalAlignment.Center };',
     'var back = new Border { Child = text, Padding = new Thickness(30, 18, 90, 18), Margin = new Thickness(14, 0, 0, 0), CornerRadius = new CornerRadius(22), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };'),
    ('new(Color.FromArgb((byte)(s.ScrimAlpha * 0.6 * 255), s.Surface.R, s.Surface.G, s.Surface.B), 0.7),',
     'new(Color.FromArgb((byte)(s.ScrimAlpha * 0.55 * 255), s.Surface.R, s.Surface.G, s.Surface.B), 0.6),'),
    ('var thumb = new Border { Width = 66, Height = 88,', 'var thumb = new Border { Width = 74, Height = 100,'),
    ('b.Height = 176; b.Margin = new Thickness(0, 0, 22, 0);', 'b.Height = 200; b.Margin = new Thickness(0, 0, 22, 0);'),
]
for a, b in rep:
    assert a in s, a[:60]
    s = s.replace(a, b)
open(p, 'w', encoding='utf-8').write(s)
print('ok')
