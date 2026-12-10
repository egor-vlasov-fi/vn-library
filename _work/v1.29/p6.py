patch('MainWindow.V129Details.cs', [
('''                var grow = new DoubleAnimation(from, to, dur) { EasingFunction = MotionEase };''',
 '''                // The filmstrip and Play leave first; the synopsis grows into the room once it is clearing.
                var grow = new DoubleAnimation(from, to, dur) { EasingFunction = MotionEase, BeginTime = TimeSpan.FromMilliseconds(ms * 0.28) };'''),
('''                var away = new DoubleAnimation(Motion.Offset(level, 110), dur) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };''',
 '''                var away = new DoubleAnimation(Motion.Offset(level, 110), TimeSpan.FromMilliseconds(ms * 0.7)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };'''),
('''                TvDetailsShotsSection.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(ms * 0.8)));
                var actions = new DoubleAnimation(0, TimeSpan.FromMilliseconds(ms * 0.6));''',
 '''                TvDetailsShotsSection.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(ms * 0.5)));
                var actions = new DoubleAnimation(0, TimeSpan.FromMilliseconds(ms * 0.4));'''),
('''                var shrink = new DoubleAnimation(from, to, dur) { EasingFunction = MotionEase };''',
 '''                var shrink = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(ms * 0.75)) { EasingFunction = MotionEase };'''),
('''                TvDetailsStripShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, dur) { EasingFunction = MotionEase });
                TvDetailsShotsSection.BeginAnimation(OpacityProperty, new DoubleAnimation(1, dur) { EasingFunction = MotionEase });
                TvDetailsActionsHost.BeginAnimation(OpacityProperty, new DoubleAnimation(1, dur) { EasingFunction = MotionEase });
                TvDetailsActionsShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, dur) { EasingFunction = MotionEase });''',
 '''                // The synopsis shortens first; Play and the filmstrip come back as it clears their room. A delayed animation shows the
                // base value until it starts, so the base values are set to where things are now (no flash).
                var later = TimeSpan.FromMilliseconds(ms * 0.3);
                TvDetailsStripShift.Y = TvDetailsStripShift.Y; TvDetailsShotsSection.Opacity = TvDetailsShotsSection.Opacity;
                TvDetailsActionsHost.Opacity = TvDetailsActionsHost.Opacity; TvDetailsActionsShift.Y = TvDetailsActionsShift.Y;
                TvDetailsStripShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, dur) { EasingFunction = MotionEase, BeginTime = later });
                TvDetailsShotsSection.BeginAnimation(OpacityProperty, new DoubleAnimation(1, dur) { EasingFunction = MotionEase, BeginTime = later });
                TvDetailsActionsHost.BeginAnimation(OpacityProperty, new DoubleAnimation(1, dur) { EasingFunction = MotionEase, BeginTime = later });
                TvDetailsActionsShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, dur) { EasingFunction = MotionEase, BeginTime = later });'''),
('''        _tvDetailsClosing = true;
        bool finished = false;''', '''        _tvDetailsClosing = true;
        ShowTvDetailsCrumb(false); // the tabs are back at once (the page is coming back)
        bool finished = false;'''),
])
