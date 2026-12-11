using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using VNLibrary.Controls;
using VNLibrary.Core;
using VNLibrary.Core.Input;
using VNLibrary.Core.Models;
using VNLibrary.Services;
using VNLibrary.ViewModels;

namespace VNLibrary;

public partial class MainWindow
{
    /// <summary>
    /// v1.33 TV Want to read: Up / Down between saved-title rows by the poster's place in the whole grid. Before, Up used the
    /// spatial pick over the TV root: once the row above had scrolled out of view its rect lay above the fixed header, so the
    /// active tab (a short hop up) beat the real previous row and Up jumped to the header. Now Up goes to the previous row in the
    /// same column (the nearest poster when that row is shorter) and is revealed whole; only the first row goes up to the header.
    /// Down goes to the next row the same way and stays on the last row (v1.32 fell through to the spatial pick there, which
    /// could land in the side panel).
    /// </summary>
    private bool WantGridMove(FrameworkElement f, NavCommand cmd)
    {
        var cells = new List<(FrameworkElement Cover, Rect R)>();
        foreach (var c in _wantCards)
            if (TvWantPart(c, "wcover") is { IsVisible: true } cover && TvWantList.IsAncestorOf(cover))
                cells.Add((cover, cover.TransformToAncestor(TvWantList).TransformBounds(new Rect(cover.RenderSize))));
        int me = cells.FindIndex(x => ReferenceEquals(x.Cover, f));
        if (me < 0) return false;
        var rects = cells.Select(x => new NavRect(x.R.X, x.R.Y, x.R.Width, x.R.Height)).ToList();
        int to = GridNav.Step(rects, me, up: cmd == NavCommand.Up);
        if (to == GridNav.AboveFirst && TvWantSortButton.IsVisible)
        {
            // v1.36 the Sort button sits between the first row and the tabs
            Log.Info("TV Want to read: Up from the first row → Sort");
            PadNavigator.SetFocus(TvWantSortButton); OnTvFocus(TvWantSortButton);
            TvWantScroll.ScrollToVerticalOffset(0);
            return true;
        }
        if (to == GridNav.AboveFirst)
        {
            var tab = TvTabButton(CurrentTvTab);
            Log.Info($"TV Want to read: Up from the first row → {TvTabName(CurrentTvTab)} tab");
            PadNavigator.SetFocus(tab); OnTvFocus(tab);
            TvWantScroll.ScrollToVerticalOffset(0);
            return true;
        }
        if (to == GridNav.BelowLast) { TvReveal(f); return true; } // the last row: stay (the side panel is reached with Right)
        var (row, rows) = GridNav.RowInfo(rects, me);
        Log.Info($"TV Want to read: {cmd} row {row} → row {GridNav.RowInfo(rects, to).Row} of {rows}");
        var target = cells[to].Cover;
        PadNavigator.SetFocus(target); OnTvFocus(target); TvReveal(target);
        return true;
    }

    // ---------- v1.33 Gallery View: LB / RB choose the screenshot source inside Details ----------

    /// <summary>Each source's last picture while this title's Details is open (cleared when another title opens).</summary>
    private readonly Dictionary<ShotSource, int> _galPos = new();

    private bool TvBothShotSources => TvDetails.DataContext is EntryViewModel vm && vm.Gallery.Count > 0 && vm.Personal.Count > 0;

    /// <summary>LB / RB glyphs beside My screenshots / VNDB: Gallery View, controller prompts, and only when both have pictures.</summary>
    private void UpdateTvShotTabGlyphs()
    {
        bool on = _tv && _tvPadPrompts && _tvGallery && TvBothShotSources;
        TvShotTabMineLb.Content = on ? PadGlyph("LB", 0.8) : null;
        TvShotTabVndbRb.Content = on ? PadGlyph("RB", 0.8) : null;
        TvShotTabMineLb.Visibility = TvShotTabMineLb.Content is null ? Visibility.Collapsed : Visibility.Visible;
        TvShotTabVndbRb.Visibility = TvShotTabVndbRb.Content is null ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>
    /// Gallery View Details: LB selects My screenshots and RB selects VNDB (each returns to its own last picture); focus stays in
    /// Details (on the same kind of control: a thumbnail → the source's current thumbnail, a source tab → the selected tab).
    /// With one source, it stays selected and the bumpers do nothing here. Legacy View keeps LB / RB as tab switches (false).
    /// </summary>
    private bool TvGallerySourceKey(NavCommand cmd)
    {
        if (!_tvGallery) return false;
        string key = cmd == NavCommand.PrevTab ? "LB" : "RB";
        if (_tvReadMore) { Log.Info($"TV Gallery: {key} ignored (full synopsis open)"); return true; }
        if (!TvBothShotSources) { Log.Info($"TV Gallery: {key} ignored (one screenshot source: {(_tvShotSource == ShotSource.Mine ? "My screenshots" : "VNDB")} stays)"); return true; }
        var src = cmd == NavCommand.PrevTab ? ShotSource.Mine : ShotSource.Vndb;
        if (src == _tvShotSource) { Log.Info($"TV Gallery: {key} → source already {(src == ShotSource.Mine ? "My screenshots" : "VNDB")}"); return true; }
        var f = PadNavigator.FocusOf(this) as FrameworkElement;
        bool inStrip = f is { DataContext: TvShot } && TvDetailsShots.IsAncestorOf(f);
        bool onTab = ReferenceEquals(f, TvShotTabMine) || ReferenceEquals(f, TvShotTabVndb);
        var tab = src == ShotSource.Mine ? TvShotTabMine : TvShotTabVndb;
        tab.IsChecked = true; // TvShotTab_Checked loads the source at its remembered picture
        Cue(UiCue.Navigate, "screenshot source");
        Dispatcher.BeginInvoke(() =>
        {
            if (!TvDetailsOpen) return;
            if (inStrip && !FocusTvFrame(_galIndex < 0 ? 0 : _galIndex)) PadNavigator.SetFocus(tab);
            else if (onTab) PadNavigator.SetFocus(tab);
            Log.Info($"TV Gallery: {key} → {(src == ShotSource.Mine ? "My screenshots" : "VNDB")} at {(_galIndex < 0 ? "none" : $"{_galIndex + 1} / {_tvFrames.Count}")}; focus {PadNavigator.DescribeFocus(this)}");
            QueueTvHints();
        }, DispatcherPriority.Loaded);
        return true;
    }

    // ---------- v1.33 Discover: opaque posters and the focused suggestion's own backdrop ----------

    /// <summary>An opaque poster face in the theme's dark tone (the T_B30E0A0B colour without its transparency).</summary>
    private Brush DiscoverFaceBrush
    {
        get
        {
            var c = (TryFindResource("T_B30E0A0B") as SolidColorBrush)?.Color ?? Color.FromRgb(0x0E, 0x0A, 0x0B);
            var b = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B)); b.Freeze();
            return b;
        }
    }

    private string? _dArtId;
    private bool _dArtHooked;

    /// <summary>The suggestion the Discover backdrop belongs to: the focused (selected) poster's title.</summary>
    private Views.DiscoverRow? DiscoverArtRow => _dSeq.Count > 0 && _dFocus >= 0 && _dFocus < _dSeq.Count && _dSeq[_dFocus] < _dPool.Count ? _dPool[_dSeq[_dFocus]] : null;

    /// <summary>Called when the Discover selection may have changed: a new title gets its own backdrop at once.</summary>
    private void NoteTvDiscoverArt()
    {
        if (!_tv || !DiscoverOpen) return;
        ShowDiscoverPreview(); // v1.34 the preview follows the selection (its own versions)
        string? id = DiscoverArtRow?.Result.Vn.Id;
        if (id == _dArtId) return;
        UpdateTvArt();
    }

    /// <summary>
    /// v1.33 the TV backdrop while Discover shows (Artwork background setting only; a fixed image or the theme background are
    /// handled before this). Before, Discover kept whatever the Library or Continue page had shown last (often a screenshot
    /// with its text box), which read as if it belonged to the focused suggestion and showed through the faded posters.
    /// Now every selection change drops the previous picture at once (neutral dark), then shows the focused suggestion's own
    /// cover, reduced to a tiny size and blurred, stretched over the screen under a strong dim: its colours and shapes, never
    /// readable text or detail behind the posters and labels. VNDB screenshots aren't used here: most carry a text box that the
    /// game-UI check doesn't always catch. No cover (or a hidden one): neutral dark. Every step is checked against the backdrop
    /// version, so a late answer never lands on another title.
    /// </summary>
    private bool ShowTvDiscoverArt(int v)
    {
        if (!_dArtHooked)
        {
            _dArtHooked = true;
            TvDiscoverPage.IsVisibleChanged += (_, _) => { if (_tv) { _dArtId = null; Dispatcher.BeginInvoke(UpdateTvArt, DispatcherPriority.Loaded); } };
        }
        if (!TvDiscoverPage.IsVisible) return false;
        var r = DiscoverArtRow;
        _dArtId = r?.Result.Vn.Id;
        // Drop the previous picture now (a short fade), so nothing from another title lingers.
        foreach (var layer in new[] { TvArtA, TvArtB }) FadeArt(layer, 0, 160);
        ApplyTvDim(); // v1.53 (Discover's blurred cover below keeps its own stronger dim: it is a colour field, not a wallpaper)
        SetDiscoverGradient(null);
        if (r is null) { Log.Info("TV Discover backdrop: no suggestion selected → neutral dark"); return true; }
        string id = r.Result.Vn.Id, title = r.Title;
        var shots = S.Screenshots;
        string? coverUrl = r.CoverUrl;
        Task.Run(async () =>
        {
            string? path = coverUrl is null ? null : await shots.GetAsync(coverUrl).ConfigureAwait(false);
            if (path is null) return (Soft: (BitmapSource?)null, Lum: 0.0);
            var soft = Art.LoadSoft(path, 48, 5);
            return (Soft: soft, Lum: soft is null ? 0 : Luminance(soft));
        }).ContinueWith(t =>
        {
            if (v != _tvArtVersion || !_tv || !TvDiscoverPage.IsVisible) return; // another title by now: dropped
            if (!t.IsCompletedSuccessfully || t.Result.Soft is not { } soft) { Log.Info($"TV Discover backdrop: '{title}' ({id}) → neutral dark (no cover)"); return; }
            var brush = new ImageBrush(soft) { Stretch = Stretch.UniformToFill }; brush.Freeze();
            TvArtGradient.Background = brush;
            // A strong dim (stronger again for a light cover) keeps posters, titles and reasons readable.
            byte a = t.Result.Lum > 0.45 ? (byte)0xE0 : (byte)0xC8;
            TvArtDim.Background = new SolidColorBrush(Color.FromArgb(a, 0x15, 0x0F, 0x11));
            Log.Info($"TV Discover backdrop: '{title}' ({id}) → its own cover, blurred (brightness {t.Result.Lum:0.00}, dim {a * 100 / 255}%)");
        }, TaskScheduler.FromCurrentSynchronizationContext());
        return true;
    }

    private static double Luminance(BitmapSource b)
    {
        var bgra = new FormatConvertedBitmap(b, PixelFormats.Bgra32, null, 0);
        int w = bgra.PixelWidth, h = bgra.PixelHeight;
        var px = new byte[w * h * 4];
        bgra.CopyPixels(px, w * 4, 0);
        double sum = 0;
        for (int i = 0; i < px.Length; i += 4) sum += TvAppearance.Luminance((px[i + 2], px[i + 1], px[i]));
        return sum / Math.Max(1, w * h);
    }

    /// <summary>The theme's neutral dark gradient (while a cover loads, or when there is none).</summary>
    private void SetDiscoverGradient((Color L, Color M, Color R)? pal)
    {
        var n = HeroVisual.Neutral;
        var (l, m, r) = pal ?? (n.Left, n.Mid, n.Right);
        TvArtGradient.Background = new LinearGradientBrush(new GradientStopCollection
        {
            new(ThemeService.Map(l), 0), new(ThemeService.Map(m), 0.55), new(ThemeService.Map(r), 1),
        }, 20);
    }

    private void FadeArt(UIElement e, double to, int ms)
    {
        if (!Animate || DebugNoFx("art")) { e.BeginAnimation(OpacityProperty, null); e.Opacity = to; return; }
        e.BeginAnimation(OpacityProperty, new DoubleAnimation(to, Ms(ms)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseInOut } });
    }
}
