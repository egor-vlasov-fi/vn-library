using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Input;
using VNLibrary.Core.Models;
using VNLibrary.Services;
using VNLibrary.ViewModels;

namespace VNLibrary;

/// <summary>
/// v1.44.2 My Profile, two additions.
/// <para><b>Return route.</b> Favorites, Play Next and Want to read opened from My Profile remember the page My Profile was opened
/// over (tab, collection, Play Next open or not, My Collections' state). B / Esc at the destination's top level puts that page back
/// (hidden under My Profile) and opens My Profile again on the same tile, so closing My Profile still lands on the original page.
/// Anything nested (a sheet, Details opened from the collection, a search) goes back one level first, as everywhere. Leaving the
/// destination another way (a tab, LB / RB) ends the route; the destination then keeps its usual Back.</para>
/// <para><b>Framing.</b> "Use this avatar?" and the background preview frame the picture: Fill (covers, never stretched; zoom and
/// move) or Fit (the whole picture; the room left is a soft, dark field made from the picture's own colours). Left stick moves
/// smoothly (it no longer moves focus while framing), D-pad nudges, LB / RB zoom, Y Fill / Fit, X Reset framing, A uses it, B
/// cancels (the picture, framing and colours in use come back). The background preview shows the real page with the colours of
/// the part that shows; the avatar preview updates both circles. Framing is saved (settings) and applied to the original picture
/// (the avatar keeps a copy of its original), so adjusting it later never crops a cropped copy.</para>
/// </summary>
public partial class MainWindow
{
    // =====================================================================================================================
    // Return route: Favorites / Play Next / Want to read opened from My Profile
    // =====================================================================================================================

    private sealed record ProfTrip(string Tile, string Name, FrameworkElement? Opener, TvTab Tab, LibraryPage Page, Guid? Collection, bool ColSub,
        bool ColPage, Guid? ColLast, (Guid? Collection, Guid? Game)? ColPrev, bool QueueOpen, (Guid? Id, string Part)? Focus);

    private ProfTrip? _profTrip;

    /// <summary>Leaves My Profile for one of its tiles' pages; B at that page's top level comes back here (<see cref="ReturnFromProfTrip"/>).</summary>
    private void StartProfTrip(string tile, string name, Action go)
    {
        var trip = new ProfTrip(tile, name, _profFrom, CurrentTvTab, _tvPage, _vm.ActiveCollectionId, _tvColSub, TvCollectionsOpen, _tvColLast,
            _tvCollectionsPrev, _tvQueueOpen, _tvFocus);
        CloseProfile(name, refocus: false);
        // the destination replaces the page that was under My Profile: Discover and My Collections are tabs over the Library page and
        // would otherwise stay in front of it (and take its input)
        if (TvDetailsOpen) CloseTvDetails(name, refocus: false, animate: false);
        if (DiscoverOpen) HideDiscoverPage();
        if (TvCollectionsOpen) CloseTvCollectionsPage(refocus: false);
        UpdateTvEmptyStates(); // the Library / Continue parts a tab had collapsed show again before the destination looks for its buttons
        TvRoot.UpdateLayout();
        go();
        _profTrip = trip;
        UpdateTvTabs();
        Log.Info($"My Profile › {name}: opened from My Profile over {TvTabName(trip.Tab)}; B at its top level returns to My Profile");
    }

    /// <summary>The route is still on its destination (a tab change or LB / RB elsewhere ends it).</summary>
    private bool ProfTripHere(ProfTrip t) => _tv && !DiscoverOpen && !TvCollectionsOpen && !ProfileOpen && t.Tile switch
    {
        "favorites" => _tvPage == LibraryPage.Library && _vm.ActiveCollectionId == SmartCollections.Favorites.Id,
        "queue" => _tvPage == LibraryPage.Continue,
        "want" => _tvPage == LibraryPage.WantToRead,
        _ => false,
    };

    /// <summary>B / Esc on <paramref name="f"/> leaves the destination (its top level) rather than going back inside it.</summary>
    private bool ProfTripTop(ProfTrip t, FrameworkElement? f) => f is not null && t.Tile switch
    {
        "favorites" => f.Tag is "cover" or "allgames" or "noresultsclear",
        "queue" => TvQueueSection.IsAncestorOf(f) || ReferenceEquals(f, TvQueueEntry) || f.Tag is "pick",
        "want" => f.Tag is "wcover" && !WantFiltering,
        _ => false,
    };

    /// <summary>Is a route active here (else it is dropped)? Used by B and by the footer.</summary>
    private ProfTrip? ActiveProfTrip()
    {
        if (_profTrip is not { } t) return null;
        if (ProfTripHere(t)) return t;
        Log.Info($"My Profile › {t.Name}: route ended (left the page another way)");
        _profTrip = null;
        return null;
    }

    /// <summary>B at a destination's top level (or anywhere B would otherwise leave the page): back to My Profile.</summary>
    private bool TryProfTripBack(FrameworkElement? f, bool fallthrough, string how)
    {
        if (ActiveProfTrip() is not { } t || (!fallthrough && !ProfTripTop(t, f))) return false;
        ReturnFromProfTrip(how);
        return true;
    }

    private void ReturnFromProfTrip(string how)
    {
        if (_profTrip is not { } t) return;
        _profTrip = null;
        var sw = Stopwatch.StartNew();
        if (TvDetailsOpen) CloseTvDetails("back to My Profile", refocus: false, animate: false);
        // the page My Profile was opened over comes back first (hidden under My Profile once it has faded in), as it was
        if (_tvQueueOpen && !t.QueueOpen) SetTvQueueOpen(false, "back to My Profile", focus: false);
        if (_vm.ActiveCollectionId != t.Collection) ShowCollection(t.Collection, "back to My Profile");
        // the page under it first (Discover and My Collections are tabs over the Library / Continue page), then the tab itself
        if (DiscoverOpen) HideDiscoverPage();
        if (TvCollectionsOpen) CloseTvCollectionsPage(refocus: false);
        if (_tvPage != t.Page) ShowTvPage(t.Page);
        _tvColSub = t.ColSub;
        if (t.Tab == TvTab.Discover) OpenDiscover(null, "back to My Profile");
        else if (t.Tab == TvTab.Collections && t.ColPage) { OpenTvCollectionsPage(t.ColLast, "back to My Profile"); _tvCollectionsPrev = t.ColPrev; }
        if (t.QueueOpen && !_tvQueueOpen && _tvPage == LibraryPage.Continue) SetTvQueueOpen(true, "back to My Profile", focus: false);
        _tvColLast = t.ColLast;
        _tvFocus = t.Focus;
        UpdateTvTabs();
        UpdateTvEmptyStates();
        OpenProfile(t.Opener ?? TvProfileButton, $"back from {t.Name}, {how}", focusKey: t.Tile);
        Log.Info($"My Profile › {t.Name}: {how} → My Profile on the {t.Tile} tile; under it {TvTabName(CurrentTvTab)} again ({sw.ElapsedMilliseconds} ms)");
        Dispatcher.BeginInvoke(() => Log.Info($"My Profile › {t.Name}: back; focus {PadNavigator.DescribeFocus(this)}"), DispatcherPriority.ContextIdle);
    }

    // =====================================================================================================================
    // Framing: avatar and background
    // =====================================================================================================================

    /// <summary>What a picture offers the framing: a small copy (colours of the part that shows), the soft field Fit leaves around it.</summary>
    private sealed record PicInfo(byte[] Px, int W, int H, BitmapSource Edge, Argb Soft);

    private static readonly ConditionalWeakTable<BitmapSource, PicInfo> _picInfos = new();

    /// <summary>Off the UI thread (the bitmap is frozen): a 96 px copy and a dark, very soft field of the picture's colours. Cached per bitmap.</summary>
    private static PicInfo PicInfoFor(BitmapSource bmp)
    {
        lock (_picInfos) if (_picInfos.TryGetValue(bmp, out var hit)) return hit;
        int tw = Math.Max(1, Math.Min(96, bmp.PixelWidth));
        var small = new FormatConvertedBitmap(new TransformedBitmap(bmp, new ScaleTransform((double)tw / bmp.PixelWidth, (double)tw / bmp.PixelWidth)), PixelFormats.Bgra32, null, 0);
        int w = small.PixelWidth, h = small.PixelHeight;
        var px = new byte[w * h * 4];
        small.CopyPixels(px, w * 4, 0);
        // the field: blurred well past any detail, then darkened toward the page's own night, so it reads as the picture's light
        var edge = (byte[])px.Clone();
        BoxBlur.Apply(edge, w, h, Math.Max(2, w / 10), passes: 3);
        for (int i = 0; i < edge.Length; i += 4) { edge[i] = (byte)(edge[i] * 0.55); edge[i + 1] = (byte)(edge[i + 1] * 0.55); edge[i + 2] = (byte)(edge[i + 2] * 0.55); edge[i + 3] = 255; }
        var eb = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, edge, w * 4);
        eb.Freeze();
        var info = new PicInfo(px, w, h, eb, ProfileFraming.SoftFill(px, w, h));
        lock (_picInfos) _picInfos.AddOrUpdate(bmp, info);
        return info;
    }

    private sealed class ProfFramer
    {
        public required string Kind;            // "avatar" | "background"
        public required BitmapSource Pic;
        public required PicInfo Info;
        public ArtFraming Framing = ArtFraming.Default;
        public ArtFraming Start = ArtFraming.Default;
        public int SheetVer = -1;
        public Action Redraw = () => { };
        public Func<SheetRowsFor> Rows = null!;
        public long LastLog;
    }

    /// <summary>The framing sheet's content: title, subtitle, rows, back action, the picture above the rows (avatar) or none (background).</summary>
    private sealed record SheetRowsFor(string Title, string Sub, List<SheetRow> Rows, Action Back, Action Cancel, FrameworkElement? Preview, bool PreviewPage, string Name);

    private ProfFramer? _framer;
    private bool _framerHooked;

    /// <summary>A framing sheet is the one shown now.</summary>
    private bool FramingActive => _framer is { } fr && TvSheetOpen && fr.SheetVer == _tvSheetVersion && ProfileOpen;

    private string FramerSize => _framer is { } fr ? fr.Framing.Fit == ArtFit.Fit ? "Fit · whole picture" : $"Fill · {fr.Framing.Zoom * 100:0} %" : "";

    private void HookFramer()
    {
        if (_framerHooked) return;
        _framerHooked = true;
        _pad.LeftStickMoved += (x, y, dt) =>
        {
            if (!FramingActive) return;
            // a full push moves 65 % of the frame per second (less when enlarged, so the picture never races past)
            double k = 0.65 * dt / Math.Sqrt(_framer!.Framing.Zoom);
            FramerPan(x * k, y * k, "LS");
        };
        TvSheet.PreviewMouseWheel += (_, e) =>
        {
            if (!FramingActive) return;
            e.Handled = true;
            FramerZoom(e.Delta > 0 ? ProfileFraming.ZoomStep : 1 / ProfileFraming.ZoomStep, "wheel");
        };
        TvSheet.IsVisibleChanged += (_, _) => { if (!TvSheet.IsVisible) _pad.LeftStickCaptured = false; };
    }

    /// <summary>The frame the picture is placed in (background: the page; avatar: a unit circle's square).</summary>
    private (double W, double H) FramerFrame(ProfFramer fr) =>
        fr.Kind == "avatar" ? (1, 1) : _profRoot is { ActualWidth: > 0, ActualHeight: > 0 } r ? (r.ActualWidth, r.ActualHeight) : (1920, 1080);

    private void FramerPan(double dx, double dy, string how)
    {
        if (_framer is not { } fr || fr.Framing.Fit == ArtFit.Fit) return;
        var (fw, fh) = FramerFrame(fr);
        SetFraming(ProfileFraming.Pan(fr.Framing, fr.Pic.PixelWidth, fr.Pic.PixelHeight, fw, fh, dx, dy), how);
    }

    private void FramerZoom(double factor, string how)
    {
        if (_framer is not { } fr) return;
        var (fw, fh) = FramerFrame(fr);
        SetFraming(ProfileFraming.Zoom(fr.Framing, factor, fr.Pic.PixelWidth, fr.Pic.PixelHeight, fw, fh), how, rows: fr.Framing.Fit == ArtFit.Fit);
    }

    private void FramerToggleFit(string how)
    {
        if (_framer is not { } fr) return;
        var (fw, fh) = FramerFrame(fr);
        SetFraming(ProfileFraming.ToggleFit(fr.Framing, fr.Pic.PixelWidth, fr.Pic.PixelHeight, fw, fh), how, rows: true);
    }

    private void FramerReset(string how)
    {
        if (_framer is not { } fr) return;
        var (fw, fh) = FramerFrame(fr);
        SetFraming(ProfileFraming.Settle(fr.Kind == "avatar" ? DefaultAvatarFraming(fr.Pic, fr.Start) : ArtFraming.Default, fr.Pic.PixelWidth, fr.Pic.PixelHeight, fw, fh), how, rows: true);
    }

    private void SetFraming(ArtFraming f, string how, bool rows = false)
    {
        if (_framer is not { } fr) return;
        bool fitChanged = f.Fit != fr.Framing.Fit;
        fr.Framing = f;
        fr.Redraw();
        if (rows || fitChanged) OpenFramerSheet(quiet: true);
        else UpdateFramerReadout();
        long now = Environment.TickCount64;
        if (how != "LS" || now - fr.LastLog > 400) { fr.LastLog = now; Log.Info($"My Profile: {fr.Kind} framing ({how}) → {ProfileFraming.Serialize(f)}"); }
    }

    /// <summary>The avatar's starting framing for a picture: a tall poster keeps its upper part (faces), as before v1.44.2.</summary>
    private static ArtFraming DefaultAvatarFraming(BitmapSource pic, ArtFraming start) =>
        start.Fit == ArtFit.Fill && Math.Abs(start.Zoom - 1) < 1e-6 && Math.Abs(start.FocusX - 0.5) < 1e-6 && start.FocusY < 0.5 ? start with { FocusX = 0.5 } : ArtFraming.Default;

    private TextBlock? _framerReadout;

    private void UpdateFramerReadout() { if (_framerReadout is not null) _framerReadout.Text = FramerSize; }

    /// <summary>The controls, on screen (controller glyphs or keys, whichever was used last) and the current size.</summary>
    private FrameworkElement FramerLegend()
    {
        var wrap = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 2) };
        void Item(string pad, string key, string text)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 6, 12, 6) };
            if (_tvPadPrompts && pad.Length > 0) foreach (var p in pad.Split('/')) { var g = PadGlyph(p, 0.78); g.Margin = new Thickness(0, 0, 6, 0); g.VerticalAlignment = VerticalAlignment.Center; sp.Children.Add(g); }
            else
                sp.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 1, 8, 3), BorderThickness = new Thickness(1.5), Margin = new Thickness(0, 0, 8, 0),
                    BorderBrush = (Brush)FindResource("T_8CF4ECE7"), VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock { Text = key, FontSize = 17, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("T_FFEADFD9") },
                });
            sp.Children.Add(new TextBlock { Text = text, FontSize = 20, VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)FindResource("T_FFEADFD9") });
            wrap.Children.Add(sp);
        }
        bool fit = _framer?.Framing.Fit == ArtFit.Fit;
        if (!fit) { Item("LS", "←↑↓→", "Move"); if (_tvPadPrompts) Item("", "D-pad", "Nudge"); }
        Item("LB/RB", "PgUp/PgDn", fit ? "Fill and zoom" : "Zoom");
        Item("Y", "F", fit ? "Fill" : "Fit");
        Item("X", "C", "Reset framing");
        var col = new StackPanel();
        _framerReadout = new TextBlock { Text = FramerSize, FontSize = 20, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Foreground = (Brush)FindResource("AccentBrush") };
        col.Children.Add(_framerReadout);
        col.Children.Add(wrap);
        System.Windows.Automation.AutomationProperties.SetName(col, "Framing controls");
        return col;
    }

    /// <summary>(Re)opens the framing sheet for the current framer: on Fill ⇄ Fit the rows and controls change; focus stays on Use.</summary>
    private void OpenFramerSheet(bool quiet)
    {
        if (_framer is not { } fr) return;
        HookFramer();
        var s = fr.Rows();
        OpenTvSheet(s.Title, s.Sub, s.Rows, ProfSheetAnchor, s.Name, back: s.Back, focusKey: "use", onCancel: s.Cancel,
            width: s.PreviewPage ? TvMenuWidth + 80 : TvMenuWidth, preview: s.Preview, previewPage: s.PreviewPage, quiet: quiet);
        fr.SheetVer = _tvSheetVersion;
        _pad.LeftStickCaptured = true;
    }

    /// <summary>The rows every framing sheet has: Use, Fill / Fit, Reset framing, Back.</summary>
    private List<SheetRow> FramerRows(string use, string useName, Action apply, string backLabel, Action back)
    {
        bool fit = _framer?.Framing.Fit == ArtFit.Fit;
        return
        [
            new(null, false, use, false, useName, apply) { Glyph = "", Primary = true, Key = "use" },
            new(null, false, fit ? "Fill" : "Fit", false, fit ? "Fill: cover, zoom and move" : "Fit: show the whole picture", () => FramerToggleFit("row"))
                { Glyph = fit ? "" : "", Stay = true, Key = "fit", Sub = fit ? "Cover, then zoom and move" : "The whole picture, soft edges", Shortcut = ("Y", "F") },
            new(null, false, "Reset framing", false, "Reset framing", () => FramerReset("row")) { Glyph = "", Stay = true, Key = "reset", Shortcut = ("X", "C") },
            new(null, false, backLabel, false, backLabel, back) { Glyph = "", Stay = true, Key = "back" },
        ];
    }

    private void CancelFramer(string how)
    {
        if (_framer is not { } fr) return;
        _framer = null;
        _pad.LeftStickCaptured = false;
        Log.Info($"My Profile: {fr.Kind} framing {how}; nothing changed");
    }

    /// <summary>Pad while framing (before the sheet's own rules): D-pad nudges, LB / RB zoom, Y Fill / Fit, X reset, A uses it. B is the
    /// sheet's Back (cancel).</summary>
    private bool HandleFramerPad(NavCommand cmd)
    {
        if (!FramingActive) return false;
        switch (cmd)
        {
            case NavCommand.Left: FramerPan(-ProfileFraming.Nudge, 0, "D-pad"); return true;
            case NavCommand.Right: FramerPan(ProfileFraming.Nudge, 0, "D-pad"); return true;
            case NavCommand.Up: FramerPan(0, -ProfileFraming.Nudge, "D-pad"); return true;
            case NavCommand.Down: FramerPan(0, ProfileFraming.Nudge, "D-pad"); return true;
            case NavCommand.PrevTab: FramerZoom(1 / ProfileFraming.ZoomStep, "LB"); return true;
            case NavCommand.NextTab: FramerZoom(ProfileFraming.ZoomStep, "RB"); return true;
            case NavCommand.Details: FramerToggleFit("Y"); return true;
            case NavCommand.Menu: FramerReset("X"); return true;
            case NavCommand.Accept:
                if (UseRow() is { IsEnabled: true } use) { PadNavigator.SetFocus(use); PadNavigator.Activate(use); }
                return true;
        }
        return false;
    }

    private Button? UseRow() => TvSheetRows.Children.OfType<Button>().FirstOrDefault();

    private bool FramerKey(Key key)
    {
        if (!FramingActive) return false;
        NavCommand? c = key switch
        {
            Key.Left => NavCommand.Left, Key.Right => NavCommand.Right, Key.Up => NavCommand.Up, Key.Down => NavCommand.Down,
            Key.PageUp or Key.OemMinus or Key.Subtract => NavCommand.PrevTab, Key.PageDown or Key.OemPlus or Key.Add => NavCommand.NextTab,
            Key.F => NavCommand.Details, Key.C or Key.R => NavCommand.Menu, Key.Enter => NavCommand.Accept, _ => null,
        };
        if (c is null) return false;
        HandleFramerPad(c.Value);
        QueueTvHints();
        return true;
    }

    private IEnumerable<(string Pad, string Key, string Text, Action Run)> FramerHints()
    {
        bool fit = _framer?.Framing.Fit == ArtFit.Fit;
        if (!fit) yield return ("LS", "←↑↓→", "Move", () => { });
        yield return ("LB", "PgUp", "", () => FramerZoom(1 / ProfileFraming.ZoomStep, "footer"));
        yield return ("RB", "PgDn", "Zoom", () => FramerZoom(ProfileFraming.ZoomStep, "footer"));
        yield return ("Y", "F", fit ? "Fill" : "Fit", () => FramerToggleFit("footer"));
        yield return ("X", "C", "Reset framing", () => FramerReset("footer"));
        yield return ("A", "Enter", _framer?.Kind == "avatar" ? "Use this picture" : "Use this background", () => HandleFramerPad(NavCommand.Accept));
        yield return ("B", "Esc", "Cancel", () => HandleTvSheetPad(NavCommand.Back));
    }

    // ---------- Avatar ----------

    /// <summary>A round preview of the framed picture (size px): the soft field, the picture placed by the framing, the ring.</summary>
    private (FrameworkElement El, Action Redraw) FramedCircle(ProfFramer fr, double size, bool drag)
    {
        var g = new Grid { Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Center, Clip = new EllipseGeometry(new Point(size / 2, size / 2), size / 2, size / 2) };
        var soft = Color.FromRgb(fr.Info.Soft.R, fr.Info.Soft.G, fr.Info.Soft.B);
        var lift = Color.FromRgb((byte)Math.Min(255, soft.R * 1.7 + 10), (byte)Math.Min(255, soft.G * 1.7 + 10), (byte)Math.Min(255, soft.B * 1.7 + 10));
        var field = new RadialGradientBrush(lift, soft) { RadiusX = 0.7, RadiusY = 0.7 };
        field.Freeze();
        g.Children.Add(new Rectangle { Fill = field });
        var canvas = new Canvas { IsHitTestVisible = false };
        var img = new Image { Source = fr.Pic, Stretch = Stretch.Fill, Width = fr.Pic.PixelWidth, Height = fr.Pic.PixelHeight };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        var m = new MatrixTransform();
        img.RenderTransform = m;
        canvas.Children.Add(img);
        g.Children.Add(canvas);
        var ring = new Ellipse { StrokeThickness = size > 100 ? 3 : 2 }; ring.SetResourceReference(Shape.StrokeProperty, "T_40F4ECE7");
        g.Children.Add(ring);
        void Redraw()
        {
            var r = ProfileFraming.PlaceInCircle(fr.Framing, fr.Pic.PixelWidth, fr.Pic.PixelHeight, size);
            double s = r.Width / fr.Pic.PixelWidth;
            m.Matrix = new Matrix(s, 0, 0, s, r.X, r.Y);
        }
        Redraw();
        if (drag)
        {
            // a mouse can drag the picture in the large circle
            Point? last = null;
            g.Cursor = Cursors.SizeAll;
            g.Background = Brushes.Transparent;
            g.MouseLeftButtonDown += (_, e) => { last = e.GetPosition(g); g.CaptureMouse(); e.Handled = true; };
            g.MouseMove += (_, e) => { if (last is not { } l || e.LeftButton != MouseButtonState.Pressed) return; var p = e.GetPosition(g); FramerPan(-(p.X - l.X) / size, -(p.Y - l.Y) / size, "drag"); last = p; };
            g.MouseLeftButtonUp += (_, _) => { last = null; g.ReleaseMouseCapture(); };
        }
        return (g, Redraw);
    }

    /// <summary>
    /// "Use this avatar?" with framing: both circles (My Profile and header size) follow the framing live. Use this picture renders the
    /// round copy from the original picture and keeps a copy of the original; Choose another / B goes back to the list (nothing changed).
    /// </summary>
    private void ConfirmAvatar(Func<Task<string?>> source, string how, bool portrait, Action back, ArtFraming? start = null, bool adjust = false)
    {
        int ver = ++_profPreviewVer;
        var sw = Stopwatch.StartNew();
        Task.Run(async () =>
        {
            var path = await source();
            if (path is null || !File.Exists(path)) return (Pic: (BitmapSource?)null, Info: (PicInfo?)null, Path: (string?)null, Error: (string?)"the picture isn't on this PC any more");
            try
            {
                var bmp = Art.LoadUpTo(path, 1600) ?? throw new IOException("not a picture VN Library can read");
                if (!bmp.IsFrozen) { if (bmp.CanFreeze) bmp.Freeze(); else { bmp = new WriteableBitmap(bmp); bmp.Freeze(); } }
                return (Pic: (BitmapSource?)bmp, Info: (PicInfo?)PicInfoFor(bmp), Path: (string?)path, Error: (string?)null);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or InvalidOperationException)
            { return (Pic: (BitmapSource?)null, Info: (PicInfo?)null, Path: (string?)null, Error: (string?)ex.Message); }
        }).ContinueWith(t =>
        {
            if (ver != _profPreviewVer || !ProfileOpen) return;
            if (!t.IsCompletedSuccessfully || t.Result.Pic is not { } pic || t.Result.Info is not { } info || t.Result.Path is not { } path)
            {
                string why = t.IsCompletedSuccessfully ? t.Result.Error ?? "unknown" : t.Exception?.GetBaseException().Message ?? "unknown";
                Log.Warn($"My Profile: avatar from {how} not shown: {why}");
                _vm.SetStatus($"That picture couldn't be used: {why}.", error: true);
                return;
            }
            var initial = start ?? (portrait && pic.PixelHeight > pic.PixelWidth
                ? new ArtFraming(0.5, ((pic.PixelHeight - pic.PixelWidth) * 0.12 + pic.PixelWidth / 2.0) / pic.PixelHeight) // the upper part, as before
                : ArtFraming.Default);
            initial = ProfileFraming.Settle(initial, pic.PixelWidth, pic.PixelHeight, 1, 1);
            var fr = new ProfFramer { Kind = "avatar", Pic = pic, Info = info, Framing = initial, Start = initial };
            var (big, redrawBig) = FramedCircle(fr, 230, drag: true);
            var (small, redrawSmall) = FramedCircle(fr, 64, drag: false);
            fr.Redraw = () => { redrawBig(); redrawSmall(); };
            void Back() { CancelFramer("closed (back)"); back(); }
            fr.Rows = () =>
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
                foreach (var (el, caption) in new[] { (big, "My Profile"), (small, "Header") })
                {
                    if (el.Parent is Panel old) old.Children.Remove(el);
                    var col = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(ReferenceEquals(el, big) ? 0 : 44, 0, 0, 0) };
                    col.Children.Add(el);
                    var c = new TextBlock { Text = caption, FontSize = 19, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0) };
                    c.SetResourceReference(TextBlock.ForegroundProperty, "T_FFEADFD9");
                    col.Children.Add(c);
                    row.Children.Add(col);
                }
                System.Windows.Automation.AutomationProperties.SetName(row, "Avatar preview");
                var preview = new StackPanel();
                preview.Children.Add(row);
                var legend = FramerLegend(); legend.Margin = new Thickness(0, 14, 0, 0);
                preview.Children.Add(legend);
                return new SheetRowsFor(adjust ? "Adjust your avatar" : "Use this avatar?",
                    "Frame the round crop: it is your avatar on My Profile and in the header.",
                    FramerRows("Use this picture", "Use this picture as your avatar", () => SaveFramedAvatar(fr, path, how, adjust), adjust ? "Back" : "Choose another", Back),
                    Back, () => { CancelFramer("cancelled"); FocusProfile("edit"); }, preview, false, "profile avatar confirm");
            };
            _framer = fr;
            Log.Info($"My Profile: avatar preview of {how} ({pic.PixelWidth}x{pic.PixelHeight}) in {sw.ElapsedMilliseconds} ms; framing {ProfileFraming.Serialize(initial)}");
            OpenFramerSheet(quiet: false);
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    /// <summary>The round copy (320 px) of the framed original: the soft field, then the picture where the framing puts it.</summary>
    private static BitmapSource RenderAvatar(BitmapSource pic, PicInfo info, ArtFraming f, int size = 320)
    {
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            var soft = Color.FromRgb(info.Soft.R, info.Soft.G, info.Soft.B);
            var lift = Color.FromRgb((byte)Math.Min(255, soft.R * 1.7 + 10), (byte)Math.Min(255, soft.G * 1.7 + 10), (byte)Math.Min(255, soft.B * 1.7 + 10));
            dc.DrawRectangle(new RadialGradientBrush(lift, soft) { RadiusX = 0.7, RadiusY = 0.7 }, null, new Rect(0, 0, size, size));
            var r = ProfileFraming.PlaceInCircle(f, pic.PixelWidth, pic.PixelHeight, size);
            dc.DrawImage(pic, new Rect(r.X, r.Y, r.Width, r.Height));
        }
        RenderOptions.SetBitmapScalingMode(dv, BitmapScalingMode.HighQuality);
        var rtb = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        rtb.Freeze();
        return rtb;
    }

    private void SaveFramedAvatar(ProfFramer fr, string sourcePath, string how, bool adjust)
    {
        _framer = null;
        _pad.LeftStickCaptured = false;
        var sw = Stopwatch.StartNew();
        try
        {
            var dir = System.IO.Path.Combine(S.Paths.Root, "profile");
            Directory.CreateDirectory(dir);
            string stamp = $"{DateTime.UtcNow:yyyyMMddHHmmssfff}";
            // the original is kept (a copy in the profile folder) so later framing starts from it, never from the round copy
            string? oldSource = S.Settings.ProfileAvatarSource, oldAvatar = S.Settings.ProfileAvatar;
            string srcRel;
            string full(string rel) => System.IO.Path.Combine(S.Paths.Root, rel);
            if (oldSource is { Length: > 0 } && string.Equals(System.IO.Path.GetFullPath(full(oldSource)), System.IO.Path.GetFullPath(sourcePath), StringComparison.OrdinalIgnoreCase))
                srcRel = oldSource;
            else
            {
                string ext = System.IO.Path.GetExtension(sourcePath).ToLowerInvariant();
                srcRel = System.IO.Path.Combine("profile", $"avatar-src-{stamp}{(ext.Length is > 1 and <= 5 ? ext : ".png")}");
                File.Copy(sourcePath, full(srcRel), overwrite: true);
            }
            var sq = RenderAvatar(fr.Pic, fr.Info, fr.Framing);
            var rel = System.IO.Path.Combine("profile", $"avatar-{stamp}.png");
            var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(sq));
            using (var fs = File.Create(full(rel))) enc.Save(fs);
            S.Settings.ProfileAvatar = rel;
            S.Settings.ProfileAvatarSource = srcRel;
            S.Settings.ProfileAvatarFraming = fr.Framing.IsDefault ? null : ProfileFraming.Serialize(fr.Framing);
            S.SaveSettings();
            DeleteOldAvatar(oldAvatar, rel);
            if (oldSource != srcRel) DeleteOldAvatar(oldSource, srcRel);
            UpdateProfileAvatar();
            NoteAvatarChanged(adjust ? "re-framed" : "set"); // v1.61.2 the account's avatar follows
            Log.Info($"My Profile: avatar {(adjust ? "re-framed" : "set")} from {how} ({fr.Pic.PixelWidth}x{fr.Pic.PixelHeight}, framing {ProfileFraming.Serialize(fr.Framing)} → {rel}; original {srcRel}) in {sw.ElapsedMilliseconds} ms");
            _vm.SetStatus("Avatar saved.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or InvalidOperationException)
        {
            Log.Warn($"My Profile: avatar from {how} not saved: {ex.Message}");
            _vm.SetStatus($"That picture couldn't be used: {ex.Message}", error: true);
        }
        if (ProfileOpen) { BuildProfile(); Dispatcher.BeginInvoke(() => FocusProfile("edit"), DispatcherPriority.Loaded); }
    }

    /// <summary>Adjust framing of the avatar in use: its kept original (avatars from before v1.44.2: the round copy itself, which looks
    /// exactly as it does now until it is moved).</summary>
    private void AdjustAvatar()
    {
        string? rel = S.Settings.ProfileAvatarSource is { Length: > 0 } src && File.Exists(System.IO.Path.Combine(S.Paths.Root, src)) ? src : S.Settings.ProfileAvatar;
        if (rel is null) return;
        var start = S.Settings.ProfileAvatarSource is { Length: > 0 } && ReferenceEquals(rel, S.Settings.ProfileAvatarSource) ? ProfileFraming.Parse(S.Settings.ProfileAvatarFraming) : ArtFraming.Default;
        string path = System.IO.Path.Combine(S.Paths.Root, rel);
        ConfirmAvatar(FileSource(path), "adjust framing", portrait: false, back: () => OpenAvatarSheet("adjust"), start: start, adjust: true);
    }

    // ---------- Background ----------

    private Grid? _profBgLayer;
    private Image? _profBgEdge;
    private Canvas? _profBgCanvas;
    private MatrixTransform? _profBgPlace;
    /// <summary>The framing of what the page shows now (the background in use, or the one being framed).</summary>
    private ArtFraming _profBgShown = ArtFraming.Default;

    private ArtFraming BgFramingInUse => S.Settings.ProfileBackground is { Length: > 0 } ? ProfileFraming.Parse(S.Settings.ProfileBackgroundFraming) : ArtFraming.Default;

    /// <summary>The page's background layers: the soft field (Fit only), and the picture placed by its framing in a canvas (moved by a
    /// transform only, so framing never re-lays out the page).</summary>
    private void BuildProfileBgLayer()
    {
        _profBgLayer = new Grid { Opacity = 0, IsHitTestVisible = false };
        _profBgEdge = new Image { Stretch = Stretch.UniformToFill, Visibility = Visibility.Collapsed };
        RenderOptions.SetBitmapScalingMode(_profBgEdge, BitmapScalingMode.HighQuality);
        _profBgLayer.Children.Add(_profBgEdge);
        _profBgCanvas = new Canvas();
        _profBgImg = new Image { Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(_profBgImg, BitmapScalingMode.HighQuality);
        _profBgPlace = new MatrixTransform();
        _profBgImg.RenderTransform = _profBgPlace;
        _profBgCanvas.Children.Add(_profBgImg);
        _profBgLayer.Children.Add(_profBgCanvas);
        _profRoot!.Children.Add(_profBgLayer);
        _profRoot.SizeChanged += (_, _) => PlaceProfileBg();
    }

    /// <summary>Places the shown picture by <see cref="_profBgShown"/> (Fill: cover/zoom/move; Fit: whole, feathered into the field).</summary>
    private void PlaceProfileBg()
    {
        if (_profBgImg?.Source is not BitmapSource bmp || _profRoot is not { ActualWidth: > 0, ActualHeight: > 0 } root || _profBgPlace is null) return;
        double iw = bmp.PixelWidth, ih = bmp.PixelHeight, fw = root.ActualWidth, fh = root.ActualHeight;
        if (_profBgImg.Width != iw || _profBgImg.Height != ih) { _profBgImg.Width = iw; _profBgImg.Height = ih; }
        var r = ProfileFraming.Place(_profBgShown, iw, ih, fw, fh);
        double s = r.Width / iw;
        _profBgPlace.Matrix = new Matrix(s, 0, 0, s, r.X, r.Y);
        bool fit = _profBgShown.Fit == ArtFit.Fit && (r.Width < fw - 0.5 || r.Height < fh - 0.5);
        if (fit)
        {
            // the bars feather into the field: a soft edge on the sides that leave room
            bool sides = r.Width < fw - 0.5;
            var mask = new LinearGradientBrush(new GradientStopCollection
            {
                new(Color.FromArgb(0, 0, 0, 0), 0), new(Color.FromArgb(0x8C, 0, 0, 0), 0.07), new(Colors.Black, 0.16),
                new(Colors.Black, 0.84), new(Color.FromArgb(0x8C, 0, 0, 0), 0.93), new(Color.FromArgb(0, 0, 0, 0), 1),
            }, new Point(0, 0), sides ? new Point(1, 0) : new Point(0, 1));
            mask.Freeze();
            _profBgImg.OpacityMask = mask;
            if (_profBgEdge!.Source is null || _profBgEdge.Tag != bmp)
            {
                _profBgEdge.Tag = bmp;
                _profBgEdge.Source = null;
                Task.Run(() => PicInfoFor(bmp).Edge).ContinueWith(t => { if (t.IsCompletedSuccessfully && ReferenceEquals(_profBgEdge.Tag, bmp)) _profBgEdge.Source = t.Result; },
                    TaskScheduler.FromCurrentSynchronizationContext());
            }
            _profBgEdge.Visibility = Visibility.Visible;
        }
        else
        {
            _profBgImg.OpacityMask = null;
            if (_profBgEdge is not null) _profBgEdge.Visibility = Visibility.Collapsed;
        }
    }

    /// <summary>The look of what shows: the colours of the framed part (Fit: the whole picture).</summary>
    private static ProfileLook LookFor(PicInfo info, ArtFraming f, double iw, double ih, double fw, double fh)
    {
        if (f.IsDefault) return ProfileLook.From(info.Px, info.W, info.H);
        var region = f.Fit == ArtFit.Fit ? new FrameRect(0, 0, 1, 1) : ProfileFraming.Visible(f, iw, ih, fw, fh);
        var (px, w, h) = ProfileFraming.Crop(info.Px, info.W, info.H, region);
        return ProfileLook.From(px, w, h);
    }

    private DispatcherTimer? _bgLookTimer;
    private long _bgLookAt;

    /// <summary>While the background is framed: the overlays and colours follow the part that shows (at most ~10 times a second),
    /// and the page's own drawn parts are rebuilt once it rests.</summary>
    private void FramerBgLook()
    {
        if (_framer is not { Kind: "background" } fr) return;
        long now = Environment.TickCount64;
        _bgLookTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(260), DispatcherPriority.Background, (_, _) =>
        {
            _bgLookTimer!.Stop();
            if (_framer is not { Kind: "background" } f2 || !ProfileOpen) return;
            var (fw2, fh2) = FramerFrame(f2);
            var settled = LookFor(f2.Info, f2.Framing, f2.Pic.PixelWidth, f2.Pic.PixelHeight, fw2, fh2);
            ShowProfileBackdrop(f2.Pic, settled, fade: false, framing: f2.Framing); // rebuilds the page when the colours changed
        }, Dispatcher);
        _bgLookTimer.Stop(); _bgLookTimer.Start();
        if (now - _bgLookAt < 100) return;
        _bgLookAt = now;
        var (fw, fh) = FramerFrame(fr);
        var look = LookFor(fr.Info, fr.Framing, fr.Pic.PixelWidth, fr.Pic.PixelHeight, fw, fh);
        if (look != _profLook) ApplyProfileLook(look); // brushes and overlays only (cheap); the page is rebuilt when it rests
    }

    /// <summary>
    /// The background preview with framing: the picture on the page itself, with the colours of the part that shows. Use this
    /// background keeps it (and its framing); Back / B / Esc / a click outside bring back the picture, framing and colours in use.
    /// <paramref name="adjust"/>: framing the background already in use (nothing is copied again).
    /// </summary>
    private void PreviewBackground(Func<Task<string?>> source, string label, string how, Action back, ArtFraming? start = null, bool adjust = false)
    {
        int ver = ++_profPreviewVer;
        string dir = ProfileCacheDir;
        var sw = Stopwatch.StartNew();
        Task.Run(async () =>
        {
            string? path = null;
            try { path = await source(); } catch (Exception ex) { Log.Warn($"My Profile: background picture not found: {ex.Message}"); }
            if (path is null || !File.Exists(path)) return (Path: (string?)null, Key: "", Bmp: (BitmapSource?)null, Info: (PicInfo?)null, Error: (string?)"the picture isn't on this PC and couldn't be downloaded");
            string key = ProfileBgKey(path, false);
            var (bmp, _, _) = LoadOrMakeProfileBackdrop(path, dir, key, false);
            return (Path: (string?)path, Key: key, Bmp: bmp, Info: bmp is null ? null : PicInfoFor(bmp), Error: bmp is null ? "it isn't a picture VN Library can read" : null);
        }).ContinueWith(t =>
        {
            if (ver != _profPreviewVer || !ProfileOpen) return;
            if (!t.IsCompletedSuccessfully || t.Result.Bmp is not { } bmp || t.Result.Path is not { } path || t.Result.Info is not { } info)
            {
                string why = t.IsCompletedSuccessfully ? t.Result.Error ?? "unknown" : t.Exception?.GetBaseException().Message ?? "unknown";
                Log.Warn($"My Profile: background preview of {how} not shown: {why}");
                _vm.SetStatus($"That picture couldn't be used: {why}.", error: true);
                return;
            }
            var fr = new ProfFramer { Kind = "background", Pic = bmp, Info = info };
            var (fw, fh) = FramerFrame(fr);
            fr.Framing = fr.Start = ProfileFraming.Settle(start ?? ArtFraming.Default, bmp.PixelWidth, bmp.PixelHeight, fw, fh);
            var look = LookFor(info, fr.Framing, bmp.PixelWidth, bmp.PixelHeight, fw, fh);
            _profPreview = (path, t.Result.Key, bmp, look, label, how);
            ++_profBgVer; // a background refresh still running doesn't replace the preview
            fr.Redraw = () =>
            {
                _profBgShown = fr.Framing;
                PlaceProfileBg();
                FramerBgLook();
            };
            void Back() { EndBgPreview(); back(); }
            fr.Rows = () => new SheetRowsFor(adjust ? "Adjust background" : "Preview", $"{label}. The page's colours follow what shows.",
                FramerRows("Use this background", "Use this background", ApplyBgPreview, "Back", Back), Back, () => { EndBgPreview(); FocusProfile("edit"); },
                FramerLegend(), true, "profile background preview");
            _framer = fr;
            ShowProfileBackdrop(bmp, look, fade: Animate && !adjust, framing: fr.Framing);
            Log.Info($"My Profile: background preview of {how} ({label}) in {sw.ElapsedMilliseconds} ms; look {look.Name}; framing {ProfileFraming.Serialize(fr.Framing)}");
            _bgAdjust = adjust;
            OpenFramerSheet(quiet: false);
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private bool _bgAdjust;

    /// <summary>Use this background: the picture with its framing and the colours of what shows (a new picture is copied once; the
    /// background in use only saves its new framing).</summary>
    private void ApplyBgPreview()
    {
        if (_profPreview is not { } p || _framer is not { Kind: "background" } fr) return;
        var framing = fr.Framing;
        var (fw, fh) = FramerFrame(fr);
        var look = LookFor(fr.Info, framing, fr.Pic.PixelWidth, fr.Pic.PixelHeight, fw, fh);
        _profPreview = null;
        ++_profPreviewVer;
        _framer = null;
        _pad.LeftStickCaptured = false;
        if (_bgAdjust && S.Settings.ProfileBackground is { Length: > 0 })
        {
            S.Settings.ProfileBackgroundFraming = framing.IsDefault ? null : ProfileFraming.Serialize(framing);
            S.SaveSettings();
            _profBgBmp = p.Bmp; _profBgLook = look;
            Log.Info($"My Profile: background framing → {ProfileFraming.Serialize(framing)}; look {look.Name}");
            _vm.SetStatus("Background framing saved.");
            if (ProfileOpen) { ShowProfileBackdrop(p.Bmp, look, fade: false, framing: framing); Dispatcher.BeginInvoke(() => FocusProfile("edit"), DispatcherPriority.Loaded); }
            return;
        }
        SetProfileBackground(p.Path, p.Label, p.How, prepared: (p.Key, p.Bmp, look), framing: framing);
    }

    /// <summary>Adjust framing of the background in use (a chosen picture).</summary>
    private void AdjustBackground()
    {
        if (S.Settings.ProfileBackground is not { Length: > 0 } rel) return;
        string path = System.IO.Path.Combine(S.Paths.Root, rel);
        PreviewBackground(FileSource(path), S.Settings.ProfileBackgroundLabel ?? "Your background", "adjust framing", back: () => OpenBackgroundSheet("adjust"),
            start: BgFramingInUse, adjust: true);
    }
}
