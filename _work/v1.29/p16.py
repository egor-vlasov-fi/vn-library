patch('Views/SettingsWindow.xaml.cs', [
('''        (_lastSection switch { "Screenshots" => NavScreenshots, "Controller" => NavController, "Steam" => NavSteam, "Data" => NavData, _ => NavAppearance }).IsChecked = true;
        Loaded +=''', '''        if (Tv && !_tvSectionShown) { _lastSection = "TV"; _tvSectionShown = true; } // v1.29: from TV Mode, the TV Mode section first (once per run)
        (_lastSection switch { "Screenshots" => NavScreenshots, "Controller" => NavController, "TV" => NavTv, "Steam" => NavSteam, "Data" => NavData, _ => NavAppearance }).IsChecked = true;
        Loaded +='''),
('''    private static string _lastSection = "Appearance";''', '''    private static string _lastSection = "Appearance";
    private static bool _tvSectionShown;'''),
('''        new[] { NavAppearance, NavScreenshots, NavController, NavSteam, NavData }.FirstOrDefault(r => r.IsChecked == true) ?? NavAppearance;''',
 '''        new[] { NavAppearance, NavScreenshots, NavController, NavTv, NavSteam, NavData }.FirstOrDefault(r => r.IsChecked == true) ?? NavAppearance;'''),
('''            (NavAppearance, SecAppearance, "Appearance"), (NavScreenshots, SecScreenshots, "Screenshots"), (NavController, SecController, "Controller"),
            (NavSteam, SecSteam, "Steam"), (NavData, SecData, "Data"),''', '''            (NavAppearance, SecAppearance, "Appearance"), (NavScreenshots, SecScreenshots, "Screenshots"), (NavController, SecController, "Controller"),
            (NavTv, SecTv, "TV"), (NavSteam, SecSteam, "Steam"), (NavData, SecData, "Data"),'''),
('''        if (dlg.ShowDialog(this) != true) return;''', '''        if (dlg.ShowDialog(DialogOwner) != true) return;'''),
('''            MessageBox.Show(this, "That folder''', '''            MessageBox.Show(DialogOwner, "That folder'''),
('''            dest = dlg.ShowDialog(this) == true ? dlg.FileName : null;''', '''            dest = dlg.ShowDialog(DialogOwner) == true ? dlg.FileName : null;'''),
('''            if (dlg.ShowDialog(this) == true) ChooseImport(dlg.FileName);''', '''            if (dlg.ShowDialog(DialogOwner) == true) ChooseImport(dlg.FileName);'''),
('''            if (dlg.ShowDialog(this) == true) chosen(dlg.FileName);''', '''            if (dlg.ShowDialog(DialogOwner) == true) chosen(dlg.FileName);'''),
('''        ImportRequested = file;
        Log.Info($"Import chosen: {file}");
        DialogResult = true;''', '''        ImportRequested = file;
        Log.Info($"Import chosen: {file}");
        if (Embedded) { Finish(); return; } // v1.29 TV page
        DialogResult = true;'''),
('''        var r = MessageBox.Show(this,
            "Turn off controller navigation?''', '''        var r = MessageBox.Show(DialogOwner,
            "Turn off controller navigation?'''),
('''        _openGameProfile(this);''', '''        _openGameProfile(DialogOwner);'''),
('''    private void Done_Click(object sender, RoutedEventArgs e) => Close();''', '''    private void Done_Click(object sender, RoutedEventArgs e) { if (Embedded) Finish(); else Close(); }

    // ---------- v1.29 Settings as a page of TV Mode ----------

    /// <summary>True when the form lives in the main window (<see cref="Detach"/>); Done raises <see cref="Finished"/>.</summary>
    public bool Embedded { get; private set; }
    public event Action? Finished;
    private FrameworkElement? _root;
    private Window DialogOwner => Embedded ? Application.Current.MainWindow : this;

    /// <summary>Takes the form out of this (never shown) window so TV Mode can host it: same controls, same live settings.</summary>
    public FrameworkElement Detach()
    {
        Embedded = true;
        var root = (FrameworkElement)Content;
        Content = null;
        root.Resources.MergedDictionaries.Add(Resources);
        _root = root;
        SettingsScroll.VerticalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Hidden;
        DoneButton.IsCancel = false; DoneButton.IsDefault = false; // keys are the TV page's (Esc / B go back one level)
        root.Loaded += (_, _) => PadNavigator.SetFocus(SelectedNav());
        return root;
    }

    /// <summary>Embedded: leave Settings (asks first when it would turn controller navigation off from the controller), then save.</summary>
    public void Finish()
    {
        if (!Embedded) { Close(); return; }
        var args = new System.ComponentModel.CancelEventArgs();
        ConfirmNavigationOff(this, args);
        StopScrollGlide();
        App.Services.SaveSettings();
        Finished?.Invoke();
    }

    /// <summary>The control the page holds focus on is part of this form.</summary>
    public bool Owns(DependencyObject d) => _root is not null ? _root.IsAncestorOf(d) : IsAncestorOf(d);
    public bool InSidebar(DependencyObject d) => SectionNav.IsAncestorOf(d);
    public bool IsDone(DependencyObject d) => ReferenceEquals(d, DoneButton);
    public System.Windows.Controls.Button ProfileButton => GameProfileButton;'''),
('''        var f = PadNavigator.FocusOf(this) as FrameworkElement;
        switch (cmd)
        {
            case Core.Input.NavCommand.Back when f is not null && SettingsScroll.IsAncestorOf(f):''', '''        var f = PadNavigator.FocusOf(DialogOwner) as FrameworkElement;
        switch (cmd)
        {
            case Core.Input.NavCommand.Back when f is not null && SettingsScroll.IsAncestorOf(f):'''),
('''                if (f is null || !IsAncestorOf(f)) { PadNavigator.SetFocus(SelectedNav()); return true; }''',
 '''                if (f is null || !Owns(f)) { PadNavigator.SetFocus(SelectedNav()); return true; }'''),
('''                var moved = PadNavigator.Move(this, cmd, otherColumn, (sv, d) => { if (d == Core.Input.NavCommand.Up) sv.LineUp(); else sv.LineDown(); }, rowFirst: true);''',
 '''                var moved = PadNavigator.Move(_root ?? (FrameworkElement)this, cmd, otherColumn, (sv, d) => GlideBy(d == Core.Input.NavCommand.Up ? -90 : 90), rowFirst: true);'''),
('''        var f = PadNavigator.FocusOf(this) as FrameworkElement;
        PadHint.Text''', '''        var f = PadNavigator.FocusOf(DialogOwner) as FrameworkElement;
        PadHint.Text'''),
('''        var sec = new FrameworkElement[] { SecAppearance, SecScreenshots, SecController, SecSteam, SecData }.FirstOrDefault(x => x.Visibility == Visibility.Visible);''',
 '''        var sec = new FrameworkElement[] { SecAppearance, SecScreenshots, SecController, SecTv, SecSteam, SecData }.FirstOrDefault(x => x.Visibility == Visibility.Visible);'''),
('''        if (!SettingsScroll.IsAncestorOf(el)) return;
        if (ReferenceEquals(el, FirstControl())) { SettingsScroll.ScrollToTop(); return; } // the section title comes back too
        el.BringIntoView(new Rect(-16, -24, el.ActualWidth + 32, el.ActualHeight + 48));
    }''', '''        if (!SettingsScroll.IsAncestorOf(el)) return;
        if (ReferenceEquals(el, FirstControl())) { GlideTo(0); return; } // the section title comes back too
        // v1.29: the focused control (with room for its ring) glides fully into view, once: no BringIntoView snap per press, and a
        // new press while gliding retargets the same glide instead of restarting from a jump.
        el.UpdateLayout();
        double top, bottom;
        try
        {
            top = el.TransformToAncestor(SettingsScroll).Transform(new Point()).Y + (_glideOn ? _glideTo : SettingsScroll.VerticalOffset);
            bottom = top + el.ActualHeight;
        }
        catch (InvalidOperationException) { return; }
        double cur = _glideOn ? _glideTo : SettingsScroll.VerticalOffset;
        double target = Core.Input.ScrollLogic.RevealOffset(cur, SettingsScroll.ViewportHeight, SettingsScroll.ScrollableHeight, top, bottom, 26, false);
        if (Math.Abs(target - cur) > 0.5) GlideTo(target);
    }

    // A short eased glide of the settings page (D-pad / arrow focus moves; the right stick scrolls continuously by itself).
    private double _glideFrom, _glideTo;
    private long _glideStart;
    private bool _glideOn;
    public static Func<int>? GlideMs { get; set; }

    private void GlideBy(double delta) => GlideTo((_glideOn ? _glideTo : SettingsScroll.VerticalOffset) + delta);

    private void GlideTo(double target)
    {
        target = Math.Clamp(target, 0, Math.Max(0, SettingsScroll.ScrollableHeight));
        int ms = GlideMs?.Invoke() ?? 140;
        if (ms <= 0) { StopScrollGlide(); SettingsScroll.ScrollToVerticalOffset(target); return; }
        _glideFrom = SettingsScroll.VerticalOffset;
        _glideTo = target;
        _glideStart = Environment.TickCount64;
        if (!_glideOn) { System.Windows.Media.CompositionTarget.Rendering += OnGlideFrame; _glideOn = true; }
    }

    private void OnGlideFrame(object? sender, EventArgs e)
    {
        int ms = Math.Max(1, GlideMs?.Invoke() ?? 140);
        double t = Math.Clamp((Environment.TickCount64 - _glideStart) / (double)ms, 0, 1);
        double k = 1 - Math.Pow(1 - t, 3);
        SettingsScroll.ScrollToVerticalOffset(_glideFrom + (_glideTo - _glideFrom) * k);
        if (t >= 1) StopScrollGlide();
    }

    /// <summary>The right stick took over (or Settings closes): the glide stops where it is.</summary>
    public void StopScrollGlide()
    {
        if (!_glideOn) return;
        System.Windows.Media.CompositionTarget.Rendering -= OnGlideFrame;
        _glideOn = false;
    }'''),
])
