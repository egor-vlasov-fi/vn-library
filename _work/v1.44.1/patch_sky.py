import pathlib, sys

root = pathlib.Path(r"C:\Claude Projects\VN\src\VNLibrary")

def patch(name, pairs):
    p = root / name
    s = p.read_text(encoding="utf-8-sig")
    for o, n in pairs:
        if s.count(o) != 1:
            sys.exit(f"{name}: {s.count(o)} of {o[:90]!r}")
        s = s.replace(o, n)
    p.write_text(s, encoding="utf-8-sig")

patch("MainWindow.ProfileSky.cs", [
("""    private ProfileLook _profLook = ProfileLook.Neutral;
    private BitmapSource? _profBgBmp;""", """    private ProfileLook _profLook = ProfileLook.Neutral;
    /// <summary>v1.44.1 the look of the background in use (<see cref="_profLook"/> is what the page shows, a preview included).</summary>
    private ProfileLook _profBgLook = ProfileLook.Neutral;
    private BitmapSource? _profBgBmp;"""),

# ---- Recently played | Collections: the list gets the same width as the tiles' column
("""        low.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.92, GridUnitType.Star) });
        low.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
        low.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.08, GridUnitType.Star) });""",
"""        // v1.44.1 Recently played gets more of the width (long titles were cut early); the tiles keep their size class
        low.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.04, GridUnitType.Star) });
        low.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
        low.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.96, GridUnitType.Star) });"""),

# ---- Recently played: whole rows only, the focus outline always inside the view
("""        else
        {
            var sp = new StackPanel { Margin = new Thickness(14, 12, 14, 12) };
            int i = 0;
            foreach (var (vm, last) in m.Recent)
            {
                var row = new Grid { Margin = _profDense ? new Thickness(18, 8, 20, 8) : new Thickness(20, 12, 22, 12) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var thumb = new Border { Width = _profDense ? 56 : 74, Height = _profDense ? 76 : 100, CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 24, 0) };""",
"""        else
        {
            // v1.44.1 the list shows whole rows only: as many as fit in the room left (the room under the list counts too), and the
            // focused row's whole outline and glow stay inside the view while the controller scrolls it one row at a time
            const double glow = 24;
            double rowH = _profDense ? 92 : 116, gap = _profDense ? 12 : 14, pitch = rowH + gap;
            var sp = new StackPanel { Margin = new Thickness(glow) };
            var sv = new ScrollViewer { Content = sp, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false,
                Margin = new Thickness(-glow, -glow, -glow, 0), VerticalAlignment = VerticalAlignment.Top };
            int shown = 1, first = 0, count = m.Recent.Count;
            void Show(int index)
            {
                if (index < first) first = index; else if (index >= first + shown) first = index - shown + 1;
                first = Math.Clamp(first, 0, Math.Max(0, count - shown));
                sv.ScrollToVerticalOffset(first * pitch);
            }
            sp.RequestBringIntoView += (_, e) => e.Handled = true; // only Show scrolls (whole rows)
            sv.PreviewMouseWheel += (_, e) => { e.Handled = true; first = Math.Clamp(first - Math.Sign(e.Delta), 0, Math.Max(0, count - shown)); sv.ScrollToVerticalOffset(first * pitch); };
            var room = new Grid { ClipToBounds = false };
            room.SizeChanged += (_, e) =>
            {
                // rows + the glow under the last one must fit in the room
                shown = Math.Clamp((int)Math.Floor((e.NewSize.Height - glow + gap) / pitch), 1, Math.Max(1, count));
                sv.Height = glow + shown * pitch - gap + glow;
                Show(Math.Clamp(first, 0, count - 1));
                Log.Info($"My Profile: Recently played shows {shown} of {count} row(s) ({e.NewSize.Height:0} px)");
            };
            room.Children.Add(sv);
            int i = 0;
            foreach (var (vm, last) in m.Recent)
            {
                var row = new Grid { Margin = _profDense ? new Thickness(14, 8, 16, 8) : new Thickness(16, 9, 16, 9) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var thumb = new Border { Width = _profDense ? 54 : 72, Height = _profDense ? 74 : 97, CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 18, 0) };"""),
("""                tx.Children.Add(ProfLine(vm.Title, 30, weight: FontWeights.SemiBold, display: true));""",
 """                tx.Children.Add(ProfLine(vm.Title, _profDense ? 26 : 29, weight: FontWeights.SemiBold, display: true));"""),
("""                var subT = ProfLine(sub, 21, "T_FFEADFD9"); subT.Margin = new Thickness(0, 4, 0, 0);""",
 """                var subT = ProfLine(sub, _profDense ? 19 : 21, "T_FFEADFD9"); subT.Margin = new Thickness(0, 4, 0, 0);"""),
("""                var v = vm; string key = "played" + i;
                var b = ProfTile(key, row, $"Recently played: {vm.Title}, {sub}", "Details", () => OpenProfileEntry(v, key));
                b.Margin = new Thickness(0, 0, 0, 16);
                b.GotFocus += (_, _) => b.BringIntoView(new Rect(0, -26, b.ActualWidth, b.ActualHeight + 52));
                sp.Children.Add(b);
                i++;
            }
            body = new ScrollViewer { Content = sp, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Margin = new Thickness(-14, -12, -14, 0) };
        }""",
"""                var v = vm; string key = "played" + i; int at = i;
                var b = ProfTile(key, row, $"Recently played: {vm.Title}, {sub}", "Details", () => OpenProfileEntry(v, key));
                b.Height = rowH;
                b.Margin = new Thickness(0, 0, 0, i == count - 1 ? 0 : gap);
                b.GotFocus += (_, _) => Show(at);
                sp.Children.Add(b);
                i++;
            }
            body = room;
        }"""),

# ---- Collection tiles: subject-aware crop, proportions kept, even shading
("""        var g = new Grid();
        var img = new Image { Stretch = Stretch.UniformToFill, Opacity = 0 };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        var fill = new Border();""",
"""        var g = new Grid();
        // v1.44.1 the picture is a brush whose Viewbox keeps the subject in the frame (UniformToFill cropped the middle: the
        // Favorites tile showed mostly hair); the Viewbox always has the frame's proportions, so nothing is stretched
        var img = new Border { Opacity = 0 };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        var fill = new Border();"""),
("""        var shade = new Border
        {
            Background = new LinearGradientBrush(new GradientStopCollection { new(Color.FromArgb(0, 0, 0, 0), 0.35), new(Color.FromArgb(0xB8, (byte)(_profLook.Surface.R / 2), (byte)(_profLook.Surface.G / 2), (byte)(_profLook.Surface.B / 2)), 1) }, new Point(0, 0), new Point(0, 1)),
        };""",
"""        // v1.44.1 the same band behind every label: a fixed-height gradient from the bottom (not a share of the picture's
        // brightness), so the label reads the same on a bright sky and a dark scene
        var ink = Color.FromRgb((byte)(_profLook.Surface.R * 0.45), (byte)(_profLook.Surface.G * 0.45), (byte)(_profLook.Surface.B * 0.45));
        var shade = new Border
        {
            Height = 118, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false,
            Background = new LinearGradientBrush(new GradientStopCollection
            {
                new(Color.FromArgb(0, ink.R, ink.G, ink.B), 0), new(Color.FromArgb(0x7A, ink.R, ink.G, ink.B), 0.45), new(Color.FromArgb(0xC4, ink.R, ink.G, ink.B), 1),
            }, new Point(0, 0), new Point(0, 1)),
        };"""),
("""    /// <summary>A tile's artwork (a library or saved title's wide art, else its cover), decoded small off the UI thread; it fades in.</summary>
    private void LoadTileArt(string key, Image target)""",
"""    /// <summary>A tile's artwork (a library or saved title's wide art, else its cover), decoded small off the UI thread; it fades in.
    /// v1.44.1 framed on its subject: the artwork's saved framing, else the automatic subject estimate the banners use; a cover keeps
    /// its upper part.</summary>
    private void LoadTileArt(string key, Border target)"""),
("""        Task.Run(() =>
        {
            string? path = null;
            if (entry is not null)
            {
                var choice = ResolveHeroArt(entry, paths, shots, allowDownload: false);
                path = choice.Display == HeroDisplay.Wide ? choice.Path : null;
                path ??= paths.ResolveArt(entry.EffectiveCoverFile);
            }
            else if (want is not null)
            {
                path = WantPage.ArtCandidates(want).Select(a => shots.TryGet(a.Url)).FirstOrDefault(p => p is not null);
                path ??= paths.ResolveArt(want.CoverFile);
            }
            return path is not null && File.Exists(path) ? Art.Load(path, 520) : null;
        }).ContinueWith(t =>
        {
            if (!t.IsCompletedSuccessfully || t.Result is not { } bmp) return;
            target.Source = bmp;""",
"""        Task.Run(() =>
        {
            string? path = null; ArtFraming? framing = null; bool cover = false;
            if (entry is not null)
            {
                var choice = ResolveHeroArt(entry, paths, shots, allowDownload: false);
                if (choice.Display == HeroDisplay.Wide && choice.Path is not null) { path = choice.Path; framing = choice.Framing; }
                if (path is null) { path = paths.ResolveArt(entry.EffectiveCoverFile); cover = true; }
            }
            else if (want is not null)
            {
                path = WantPage.ArtCandidates(want).Select(a => shots.TryGet(a.Url)).FirstOrDefault(p => p is not null);
                if (path is null) { path = paths.ResolveArt(want.CoverFile); cover = true; }
            }
            if (path is null || !File.Exists(path) || Art.Load(path, 640) is not { } bmp) return null;
            double fx, fy;
            if (framing is { IsCentered: false } f) { fx = f.FocusX; fy = f.FocusY; }
            else if (cover || bmp.PixelHeight > bmp.PixelWidth) { fx = 0.5; fy = 0.18; }
            else { fx = SubjectFor(path) ?? 0.5; fy = 0.4; }
            return (Bmp: bmp, Fx: fx, Fy: fy, Name: System.IO.Path.GetFileName(path));
        }).ContinueWith(t =>
        {
            if (!t.IsCompletedSuccessfully || t.Result is not { } r) return;
            var bmp = r.Bmp;
            var brush = new ImageBrush(bmp) { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.RelativeToBoundingBox };
            void Frame() { if (target.ActualWidth > 0 && target.ActualHeight > 0) brush.Viewbox = TileViewbox(bmp.PixelWidth, bmp.PixelHeight, target.ActualWidth, target.ActualHeight, r.Fx, r.Fy); }
            Frame();
            target.SizeChanged += (_, _) => Frame();
            target.Background = brush;
            Log.Info($"My Profile: {key} tile art {r.Name} ({bmp.PixelWidth}x{bmp.PixelHeight}), subject {r.Fx:0.00},{r.Fy:0.00}");"""),

# ---- Details from the profile: back to the same profile (and from there to the page that opened it)
("""    private void OpenProfileEntry(EntryViewModel vm, string key)
    {
        CloseProfile("Details", refocus: false, quiet: true);
        _detailsFromProfile = true;
        OpenTvDetails(vm, "cover", "My Profile");
        _tvDetailsReturn = () => OpenProfile(TvProfileButton, "back from Details", focusKey: key);
    }""",
"""    private void OpenProfileEntry(EntryViewModel vm, string key)
    {
        var from = _profFrom; // v1.44.1 closing My Profile later still goes back to what opened it
        CloseProfile("Details", refocus: false, quiet: true);
        _detailsFromProfile = true;
        OpenTvDetails(vm, "cover", "My Profile");
        _tvDetailsReturn = () => OpenProfile(from ?? TvProfileButton, "back from Details", focusKey: key);
    }

    /// <summary>v1.44.1 the part of a picture (relative Viewbox) shown in a frame: the frame's proportions, around the subject point,
    /// never past the picture's edges.</summary>
    private static Rect TileViewbox(double iw, double ih, double fw, double fh, double fx, double fy)
    {
        if (iw <= 0 || ih <= 0 || fw <= 0 || fh <= 0) return new Rect(0, 0, 1, 1);
        double ia = iw / ih, fa = fw / fh;
        if (ia > fa) { double vw = fa / ia; return new Rect(Math.Clamp(fx - vw / 2, 0, 1 - vw), 0, vw, 1); }
        double vh = ia / fa;
        return new Rect(0, Math.Clamp(fy - vh / 2, 0, 1 - vh), 1, vh);
    }

    /// <summary>v1.44.1 the cache key of a processed background (one place, so a previewed picture's copy is found again).</summary>
    private static string ProfileBgKey(string path, bool portrait)
    {
        var fi = new FileInfo(path);
        return Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes($"{path}|{fi.Length}|{fi.LastWriteTimeUtc.Ticks}|{portrait}|v1")))[..16].ToLowerInvariant();
    }"""),

# ---- backdrop: one key function, the look in use kept apart from a preview's
("""            var fi = new FileInfo(path);
            string key = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes($"{path}|{fi.Length}|{fi.LastWriteTimeUtc.Ticks}|{portrait}|v1")))[..16].ToLowerInvariant();
            if (key == _profBgKey && _profBgBmp is not null) return (Key: key, Bmp: _profBgBmp, Look: _profLook, Made: false);""",
"""            string key = ProfileBgKey(path, portrait);
            if (key == _profBgKey && _profBgBmp is not null) return (Key: key, Bmp: _profBgBmp, Look: _profBgLook, Made: false);"""),
("""            _profBgKey = key; _profBgBmp = bmp;
            if (!show || _profRoot is null) { _profLook = look; return; }""",
"""            _profBgKey = key; _profBgBmp = bmp; _profBgLook = look;
            if (!show || _profRoot is null) { _profLook = look; return; }
            if (_profPreview is not null) return; // v1.44.1 a preview is on the page: Cancel brings this one back"""),
("""        if (lookChanged && ProfileOpen) { var key = (PadNavigator.FocusOf(this) as FrameworkElement)?.Tag as string; BuildProfile(); if (key is not null) Dispatcher.BeginInvoke(() => FocusProfile(key[4..]), DispatcherPriority.Loaded); }""",
"""        if (lookChanged && ProfileOpen)
        {
            // v1.44.1 only focus that was on the page comes back to its tile; focus in a sheet (a preview) stays there
            var fe = PadNavigator.FocusOf(this) as FrameworkElement;
            var key = fe is not null && _profCard!.IsAncestorOf(fe) ? fe.Tag as string : null;
            BuildProfile();
            if (key is { Length: > 4 } k && k.StartsWith("prof", StringComparison.Ordinal)) Dispatcher.BeginInvoke(() => FocusProfile(k[4..]), DispatcherPriority.Loaded);
        }"""),
(""".OrderByDescending(f => f.LastWriteTimeUtc).Skip(6))""", """.OrderByDescending(f => f.LastWriteTimeUtc).Skip(12)) // v1.44.1 room for previews"""),
])

patch("MainWindow.V143Profile.cs", [
("""        _profCard = new Grid { Margin = new Thickness(64, 30, 64, 100) };""",
 """        _profCard = new Grid { Margin = new Thickness(64, 30, 64, 84) }; // v1.44.1 a little more room for Recently played above the hints"""),
("""        ShowProfileBackdrop(_profBgBmp, _profLook, fade: false);
        BuildProfile();""",
 """        _profPreview = null;
        ShowProfileBackdrop(_profBgBmp, _profBgLook, fade: false);
        BuildProfile();
        PrepareProfileShots(null); // v1.44.1 the avatar and background pickers' screenshots, listed in the background"""),
])
print("ok")
