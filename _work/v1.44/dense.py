p = r'C:\Claude Projects\VN\src\VNLibrary\MainWindow.ProfileSky.cs'
s = open(p, encoding='utf-8').read()
rep = [
    # dense decision at the start of the layout
    ('''    private void BuildSkyProfile(ProfileModel m)
    {
        var card = _profCard!;''',
     '''    /// <summary>Large UI sizes (or a short window) leave less room: the hero, the numbers and the tiles get smaller, so everything
    /// still fits without scrolling (only a long Recently played list scrolls).</summary>
    private bool _profDense;

    private void BuildSkyProfile(ProfileModel m)
    {
        var card = _profCard!;
        double room = _profRoot?.Parent is FrameworkElement host && host.ActualHeight > 0 ? host.ActualHeight - card.Margin.Top - card.Margin.Bottom : 950;
        _profDense = room < 900;
        double k = _profDense ? 0.8 : 1;
        Log.Info($"My Profile: {room:0} px tall for the page ({(_profDense ? "dense" : "roomy")})");'''),
    ('var avatar = AvatarCircle(196);', 'var avatar = AvatarCircle(Math.Round(196 * k));'),
    ('who.Children.Add(ProfLine(m.Name, 76, weight: FontWeights.SemiBold, display: true));', 'who.Children.Add(ProfLine(m.Name, Math.Round(76 * k), weight: FontWeights.SemiBold, display: true));'),
    ('var hero = new Grid { Margin = new Thickness(0, 0, 0, 30) };', 'var hero = new Grid { Margin = new Thickness(0, 0, 0, 30 * k) };'),
    ('var strip = new Border { CornerRadius = new CornerRadius(20), BorderThickness = new Thickness(1.2), Padding = new Thickness(0, 16, 0, 18), Margin = new Thickness(0, 0, 0, 30) };',
     'var strip = new Border { CornerRadius = new CornerRadius(20), BorderThickness = new Thickness(1.2), Padding = new Thickness(0, 16 * k, 0, 18 * k), Margin = new Thickness(0, 0, 0, 30 * k) };'),
    ('sp.Children.Add(ProfLine(cells[i].Item1, 46, weight: FontWeights.SemiBold, display: true));', 'sp.Children.Add(ProfLine(cells[i].Item1, Math.Round(46 * k), weight: FontWeights.SemiBold, display: true));'),
    ('poster.Width = 176; poster.Height = 246;', 'double pk = _profDense ? 0.78 : 1; poster.Width = Math.Round(176 * pk); poster.Height = Math.Round(246 * pk);'),
    ('var title = ProfLine(fav?.Title ?? "Not chosen yet", fav is null ? 36 : 46, weight: FontWeights.SemiBold, display: true, wrap: true);',
     'var title = ProfLine(fav?.Title ?? "Not chosen yet", (fav is null ? 36 : 46) * pk, weight: FontWeights.SemiBold, display: true, wrap: true);'),
    ('title.MaxHeight = 128;', 'title.MaxHeight = 128 * pk;'),
    ('var head = ProfLine("Recently played", 36, weight: FontWeights.SemiBold, display: true); head.Margin = new Thickness(2, 0, 0, 16);',
     'var head = ProfLine("Recently played", _profDense ? 30 : 36, weight: FontWeights.SemiBold, display: true); head.Margin = new Thickness(2, 0, 0, _profDense ? 8 : 16);'),
    ('var head = ProfLine("Collections", 36, weight: FontWeights.SemiBold, display: true); head.Margin = new Thickness(2, 0, 0, 16);',
     'var head = ProfLine("Collections", _profDense ? 30 : 36, weight: FontWeights.SemiBold, display: true); head.Margin = new Thickness(2, 0, 0, _profDense ? 8 : 16);'),
    ('var row = new Grid { Margin = new Thickness(20, 12, 22, 12) };', 'var row = new Grid { Margin = _profDense ? new Thickness(18, 8, 20, 8) : new Thickness(20, 12, 22, 12) };'),
    ('var thumb = new Border { Width = 74, Height = 100,', 'var thumb = new Border { Width = _profDense ? 56 : 74, Height = _profDense ? 76 : 100,'),
    ('b.Height = 200; b.Margin = new Thickness(0, 0, 22, 0);', 'b.Height = _profDense ? 150 : 200; b.Margin = new Thickness(0, 0, 22, 0);'),
    ('link.HorizontalContentAlignment = HorizontalAlignment.Left; link.Margin = new Thickness(-8, 16, 0, 0);', 'link.HorizontalContentAlignment = HorizontalAlignment.Left; link.Margin = new Thickness(-8, _profDense ? 8 : 16, 0, 0);'),
]
for a, b in rep:
    assert s.count(a) == 1, a[:70]
    s = s.replace(a, b)
open(p, 'w', encoding='utf-8').write(s)
print('ok')
