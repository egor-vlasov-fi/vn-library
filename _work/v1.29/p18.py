patch('Views/SettingsWindow.xaml.cs', [
('''                bool lastInPage = inPage && LastControl() is { } lc && ReferenceEquals(lc, f);''',
 '''                bool lastInPage = inPage && LastControl() is { } lc && Math.Abs(lc.TransformToAncestor(SettingsScroll).Transform(new Point()).Y - f.TransformToAncestor(SettingsScroll).Transform(new Point()).Y) < 6; // f is on the last row'''),
])
