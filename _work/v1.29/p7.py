patch('MainWindow.V129.cs', [
('''        if (moved && DebugHooks)
        {
            int ver = ++_railProbe;
            var t = new DispatcherTimer(TimeSpan.FromMilliseconds(Motion.StripGlide(TvMotion) + 400), DispatcherPriority.Background, (s, _) =>
            {
                ((DispatcherTimer)s!).Stop();
                if (ver != _railProbe) return;
                Log.Info("Continue rail settled: " + string.Join(" | ", _railPosters.Select((p, i) => $"{i}:{Canvas.GetLeft(p):0} s{((ScaleTransform)p.RenderTransform).ScaleX:0.00} o{p.Opacity:0.00}")));
            }, Dispatcher);
            t.Start();
        }''', '''        if (moved)
        {
            // Once the glide's time is up, every cover is put exactly at rest (whatever interrupted an animation meanwhile).
            int ver = ++_railProbe;
            var t = new DispatcherTimer(TimeSpan.FromMilliseconds(Motion.StripGlide(TvMotion) + 120), DispatcherPriority.Background, (s, _) =>
            {
                ((DispatcherTimer)s!).Stop();
                if (ver != _railProbe || _railPosters.Count == 0) return;
                LayoutTvRail(animate: false, dir: 0);
                if (DebugHooks) Log.Info("Continue rail settled: " + string.Join(" | ", _railPosters.Select((p, i) => $"{i}:{Canvas.GetLeft(p):0} s{((ScaleTransform)p.RenderTransform).ScaleX:0.00} o{p.Opacity:0.00}")));
            }, Dispatcher);
            t.Start();
        }'''),
])
