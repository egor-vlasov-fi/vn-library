import pathlib, sys
p = pathlib.Path(r"C:\Claude Projects\VN\src\VNLibrary\MainWindow.TvSheet.cs")
s = p.read_text(encoding="utf-8-sig")

def rep(old, new, count=1):
    global s
    if s.count(old) != count:
        sys.exit(f"expected {count} of: {old[:80]!r}, found {s.count(old)}")
    s = s.replace(old, new)

rep("""        public (string Pad, string Key)? Shortcut { get; init; }
    }
""", """        public (string Pad, string Key)? Shortcut { get; init; }
        /// <summary>v1.44.1 a second, muted line under the label (the label itself is never cut short for it).</summary>
        public string? Sub { get; init; }
        /// <summary>v1.44.1 a picture instead of the icon: its file (found or downloaded off the UI thread), decoded small and cached.</summary>
        public Func<Task<string?>>? Thumb { get; init; }
        public SheetThumb ThumbShape { get; init; } = SheetThumb.Wide;
    }

    private enum SheetThumb { Wide, Poster, Round }
""")

rep("""    private void OpenTvSheet(string title, string subtitle, IReadOnlyList<SheetRow> rows, FrameworkElement anchor, string name, Action? back = null, string? focusKey = null, Action? onCancel = null, double width = 660)
    {
        Cue(UiCue.Confirm, $"sheet '{name}' opened"); // v1.28 (inside a B input this is dropped: B plays Back)
        TvSheetCard.Width = width;""", """    private void OpenTvSheet(string title, string subtitle, IReadOnlyList<SheetRow> rows, FrameworkElement anchor, string name, Action? back = null, string? focusKey = null, Action? onCancel = null, double width = 660,
        FrameworkElement? preview = null, bool previewPage = false)
    {
        Cue(UiCue.Confirm, $"sheet '{name}' opened"); // v1.28 (inside a B input this is dropped: B plays Back)
        int sheetVer = ++_tvSheetVersion;
        TvSheetCard.Width = width;
        // v1.44.1 a picture above the rows (the avatar's round crop), and the page preview: the card sits low over a light scrim so
        // the page behind it (the background being tried, with its colours) is what you judge
        TvSheetPreview.Content = preview;
        TvSheetPreview.Visibility = preview is null ? Visibility.Collapsed : Visibility.Visible;
        _tvSheetPreviewPage = previewPage;
        TvSheetCard.VerticalAlignment = previewPage ? VerticalAlignment.Bottom : VerticalAlignment.Center;
        TvSheetCard.Margin = previewPage ? new Thickness(0, 0, 0, 96) : new Thickness(0);
        TvSheetScrim.Background = previewPage ? PreviewScrim : SheetScrim;""")

rep("""            FrameworkElement icon = r.Glyph is { } g
                ? new TextBlock""", """            FrameworkElement icon = r.Thumb is { } thumbSrc ? SheetThumbBox(r.ThumbShape, thumbSrc, sheetVer)
                : r.Glyph is { } g
                ? new TextBlock""")

rep("""            Grid.SetColumn(label, 1);
            grid.Children.Add(label);
""", """            if (r.Sub is { Length: > 0 } subText)
            {
                // v1.44.1 two lines: the label keeps its full width, the detail (an artwork's title, a date) goes under it
                label.Margin = new Thickness(0);
                var lines = new StackPanel { Margin = new Thickness(22, 0, 12, 2), VerticalAlignment = VerticalAlignment.Center };
                lines.Children.Add(label);
                lines.Children.Add(new TextBlock { Text = subText, FontSize = 21, Margin = new Thickness(0, 2, 0, 0), Foreground = (Brush)FindResource("T_FFEADFD9"), TextTrimming = TextTrimming.CharacterEllipsis });
                Grid.SetColumn(lines, 1);
                grid.Children.Add(lines);
                row.Height = 100;
            }
            else
            {
                Grid.SetColumn(label, 1);
                grid.Children.Add(label);
            }
            if (r.Thumb is not null) row.Height = r.ThumbShape == SheetThumb.Wide ? 100 : 104;
""")

rep("""    private void FadeTvSheetScrim()
    {
        if (!Animate) return;""", """    private void FadeTvSheetScrim()
    {
        if (!Animate || _tvSheetPreviewPage) return; // v1.44.1 the preview's scrim is nearly clear: nothing to fade""")

rep("""    /// <summary>v1.25 rows that show a controller badge""", """    // ---------- v1.44.1 thumbnails and the preview placement ----------

    private int _tvSheetVersion;
    private bool _tvSheetPreviewPage;
    private static readonly Brush SheetScrim = Frozen(new SolidColorBrush(Color.FromArgb(0xB3, 0x08, 0x05, 0x06)));
    private static readonly Brush PreviewScrim = Frozen(new SolidColorBrush(Color.FromArgb(0x1A, 0x08, 0x05, 0x06)));
    private static Brush Frozen(Brush b) { b.Freeze(); return b; }

    /// <summary>Decoded sheet thumbnails (path|width), most recent first; shared by every sheet so reopening a list is instant.</summary>
    private readonly Dictionary<string, BitmapSource> _sheetThumbs = new();
    private readonly LinkedList<string> _sheetThumbOrder = new();

    private FrameworkElement SheetThumbBox(SheetThumb shape, Func<Task<string?>> source, int sheetVer)
    {
        (double w, double h) = shape switch { SheetThumb.Poster => (58.0, 82.0), SheetThumb.Round => (76.0, 76.0), _ => (132.0, 74.0) };
        var box = new Border
        {
            Width = w, Height = h, CornerRadius = new CornerRadius(shape == SheetThumb.Round ? h / 2 : 8), VerticalAlignment = VerticalAlignment.Center,
            Background = (Brush)FindResource("T_40F4ECE7"), Margin = new Thickness(0, 0, shape == SheetThumb.Wide ? 2 : 0, 0),
        };
        if (shape == SheetThumb.Round) box.Clip = new EllipseGeometry(new Point(w / 2, h / 2), w / 2, h / 2);
        int decode = shape == SheetThumb.Wide ? 264 : 160;
        Task.Run(async () =>
        {
            string? path = null;
            try { path = await source(); } catch (Exception ex) { Log.Warn($"TV sheet thumbnail not found: {ex.Message}"); }
            if (path is null || !System.IO.File.Exists(path)) return (Key: (string?)null, Bmp: (BitmapSource?)null);
            string key = $"{path}|{decode}";
            lock (_sheetThumbs) if (_sheetThumbs.TryGetValue(key, out var hit)) return (Key: key, Bmp: hit);
            var bmp = Art.Load(path, decode);
            if (bmp is { IsFrozen: false, CanFreeze: true }) bmp.Freeze();
            return (Key: key, Bmp: bmp);
        }).ContinueWith(t =>
        {
            if (!t.IsCompletedSuccessfully || t.Result.Bmp is not { } bmp || sheetVer != _tvSheetVersion) return;
            lock (_sheetThumbs)
            {
                if (!_sheetThumbs.ContainsKey(t.Result.Key!)) { _sheetThumbs[t.Result.Key!] = bmp; _sheetThumbOrder.AddFirst(t.Result.Key!); }
                while (_sheetThumbOrder.Count > 120) { _sheetThumbs.Remove(_sheetThumbOrder.Last!.Value); _sheetThumbOrder.RemoveLast(); }
            }
            // a tall poster shows its upper part (faces), as the avatar crop does; everything else is centred
            var brush = new ImageBrush(bmp) { Stretch = Stretch.UniformToFill, AlignmentY = shape == SheetThumb.Wide ? AlignmentY.Center : AlignmentY.Top };
            brush.Freeze();
            box.Background = brush;
        }, TaskScheduler.FromCurrentSynchronizationContext());
        return box;
    }

    /// <summary>v1.25 rows that show a controller badge""")

if "using System.Windows.Media.Imaging;" not in s:
    s = s.replace("using System.Windows.Media;\n", "using System.Windows.Media;\nusing System.Windows.Media.Imaging;\n", 1)
p.write_text(s, encoding="utf-8-sig")
print("ok")
