import sys, re
D = r'C:\Claude Projects\VN\src\VNLibrary' + '\\'

def load(f):
    p = D + f
    bom = open(p, 'rb').read(3) == b'\xef\xbb\xbf'
    return p, bom, open(p, encoding='utf-8-sig').read()

def save(p, bom, s):
    open(p, 'w', encoding='utf-8-sig' if bom else 'utf-8').write(s)

def remove_member(s, sig):
    """Remove the member whose declaration line contains sig, with its leading /// comment block, through its closing brace."""
    assert s.count(sig) == 1, (s.count(sig), sig)
    i = s.index(sig)
    line_start = s.rindex('\n', 0, i) + 1
    # include preceding doc comments / attributes
    start = line_start
    while True:
        prev_end = start - 1
        if prev_end <= 0: break
        prev_start = s.rindex('\n', 0, prev_end) + 1
        line = s[prev_start:prev_end].strip()
        if line.startswith('///') or line.startswith('//') and 'v1.' in line and False:
            start = prev_start
        else:
            break
    # find body: first '{' after sig, or '=>' expression ending with ';'
    j = i + len(sig)
    brace = s.find('{', j)
    arrow = s.find('=>', j)
    semi = s.find(';', j)
    if arrow != -1 and (brace == -1 or arrow < brace) and semi != -1 and semi < (brace if brace != -1 else 10**9):
        end = semi + 1
    else:
        depth = 0; k = brace
        while True:
            c = s[k]
            if c == '{': depth += 1
            elif c == '}':
                depth -= 1
                if depth == 0: break
            k += 1
        end = k + 1
    # eat trailing newline and one blank line
    if s[end:end+1] == '\n': end += 1
    if s[end:end+1] == '\n' and s[start-2:start] == '\n\n': end += 1
    return s[:start] + s[end:]

p, bom, s = load('MainWindow.TvPolish.cs')
for sig in ['public sealed record TvShot(', 'private void OpenTvDetails(EntryViewModel vm, string part, string how)', 'private void FitTvAbout()',
            'private void TvDetailsMore_Click(', 'private void TvDetailsViewAll_Click(', 'private void TvDetailsShot_Click(',
            'private void LoadTvShots(EntryViewModel vm, ShotSource source)', 'private double TvGridShiftFor(', 'private void SlideTvGrid(',
            'private void CloseTvDetails(string how, bool refocus = true, bool animate = true)', 'private void LoadTvDetailsArt(EntryViewModel vm, int v)']:
    s = remove_member(s, sig)
s = s.replace('''    /// <summary>Library: how far the covers slid left so the opening cover stays visible beside the panel.</summary>
    private double _tvGridShift;
''', '')
save(p, bom, s)

p, bom, s = load('MainWindow.Tv.cs')
s = remove_member(s, 'private void TvDetailsReveal(FrameworkElement el)')
save(p, bom, s)

p, bom, s = load('MainWindow.V124.cs')
s = remove_member(s, 'private FrameworkElement? TvDetailsNavMove(FrameworkElement f, NavCommand cmd)')
s = remove_member(s, 'private void TvDetailsAbout_Click(object sender, RoutedEventArgs e)')
save(p, bom, s)
print('ok')
