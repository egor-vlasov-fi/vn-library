patch('MainWindow.V129.cs', [
('''        if (changed && !open && rail && Animate) { PanelEntrance(TvRecentInfo, 200, -16); PanelEntrance(TvRecentClip, 220, -24); }''',
 '''        if (changed && !open && rail && Animate)
        {
            var d = TimeSpan.FromMilliseconds(Motion.Duration(TvMotion, 200));
            TvRecentInfo.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, d) { EasingFunction = MotionEase });
            TvRecentInfoShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-Motion.Offset(TvMotion, 16), 0, d) { EasingFunction = MotionEase });
            PanelEntrance(TvRecentClip, 220, -24);
        }'''),
])
patch('MainWindow.V129Details.cs', [
('''        if (u.RenderTransform is TranslateTransform t && !t.IsFrozen) return t;''',
 '''        if (u.RenderTransform is TranslateTransform t && !t.IsFrozen) return t;
        if (u.RenderTransform is TransformGroup g && g.Children.OfType<TranslateTransform>().FirstOrDefault() is { IsFrozen: false } gt) return gt; // a page entrance's transforms'''),
])
