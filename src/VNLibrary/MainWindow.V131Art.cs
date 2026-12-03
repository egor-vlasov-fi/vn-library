using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Input;
using VNLibrary.Core.Models;
using VNLibrary.Services;

namespace VNLibrary;

/// <summary>
/// v1.31 the user's own artwork for a saved title (Want to read): Use as background / Use as poster in the screenshot viewer, or
/// Choose background / poster in Manage saved title, then a framing screen that works from the pad — live preview in the slot's
/// shape, D-pad / left stick to move, LB / RB to zoom, Y Fit / Fill, X centre, A apply, B cancel. Each slot keeps its own image
/// and framing (WantArtOverride), survives restarts and Update from VNDB, and Reset returns it to automatic art. The image is
/// always applied to the title that opened the viewer (<see cref="_viewerWantId"/>), never to whatever is selected later.
/// </summary>
public partial class MainWindow
{
    /// <summary>The saved title whose screenshots the viewer shows (null: a library edition or an unsaved suggestion).</summary>
    private string? _viewerWantId;

    private sealed record FrameJob(string VnId, string Title, WantArtSlot Slot, string Path, string? Url, BitmapSource Image, FrameworkElement? ReturnTo, Action? After);
    private FrameJob? _frameJob;
    private ArtFraming _frame = ArtFraming.Default;
    private bool FrameEditorOpen => FrameEditor.Visibility == Visibility.Visible;

    /// <summary>The viewer's artwork actions show only for a saved title (they would have nowhere to go otherwise).</summary>
    private void UpdateViewerArtActions()
    {
        bool want = _viewerWantId is { } id && Wishlist.Contains(id);
        ViewerUseBg.Visibility = ViewerUsePoster.Visibility = want ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ViewerUseBg_Click(object sender, RoutedEventArgs e) => UseViewerShotAs(WantArtSlot.Background, sender as FrameworkElement);
    private void ViewerUsePoster_Click(object sender, RoutedEventArgs e) => UseViewerShotAs(WantArtSlot.Poster, sender as FrameworkElement);

    private async void UseViewerShotAs(WantArtSlot slot, FrameworkElement? from)
    {
        if (_viewerWantId is not { } id || Wishlist.Get(id) is not { } item || CurrentViewerItem is not { } shot) return;
        int version = _viewerVersion;
        var path = await ShotFile(shot, msg => _vm.SetStatus(msg)); // the full-size picture (cached, else fetched now)
        if (version != _viewerVersion) return; // the viewer closed meanwhile
        if (path is null) { _vm.SetStatus("Couldn't get this picture. You may be offline: try again when you're connected.", error: true); return; }
        OpenFrameEditor(item, slot, path, shot.Vndb?.Url, from, null, "viewer");
    }

    /// <summary>Manage saved title → Choose background / poster: the title's screenshots in the viewer, on the matching action.</summary>
    private void ChooseWantArt(WantToReadItem item, WantArtSlot slot)
    {
        var shots = Core.Vndb.ScreenshotPicker.Gallery(item.Screenshots).ToList();
        if (shots.Count == 0) { _vm.SetStatus(item.DetailsUtc is null ? "Update from VNDB first: its screenshots aren't known yet." : "VNDB has no screenshots for this title that pass your artwork filters."); return; }
        // back on Manage saved title (the sheet row is gone): in Details its button, else the shelf panel's
        _focusBeforeOverlay = TvDdOpen && TvDdActions.Children.OfType<Button>().FirstOrDefault(b => b.Tag as string == "ddmanage") is { } dm ? dm : _tv ? TvWantMore : WantMoreButton;
        _viewerEntryId = Guid.Empty;
        _viewerWantId = item.VnId;
        _viewerItems = shots.Select(g => new ViewerItem(g, null)).ToList();
        _viewerIndex = 0;
        ViewerOverlay.Visibility = Visibility.Visible;
        if (Animate) PanelEntrance(ViewerOverlay, 150, 0);
        ResetViewerChrome();
        ViewerSetBanner.Visibility = Visibility.Collapsed;
        UpdateViewerArtActions();
        ShowViewerImage();
        var target = slot == WantArtSlot.Background ? ViewerUseBg : ViewerUsePoster;
        Dispatcher.BeginInvoke(() => { PadNavigator.SetFocus(target); QueueTvHints(); }, DispatcherPriority.Loaded);
        Log.Info($"Want to read: choose {slot} for {item.VnId} ({shots.Count} screenshot(s))");
    }

    private void OpenFrameEditor(WantToReadItem item, WantArtSlot slot, string path, string? url, FrameworkElement? returnTo, Action? after, string how)
    {
        var img = Art.Load(path, 2400);
        if (img is null) { _vm.SetStatus("Couldn't read this picture.", error: true); return; }
        var current = slot == WantArtSlot.Background ? item.BackgroundArt : item.PosterArt;
        // The same picture again: start from its saved framing; a new one starts centred (filling the slot).
        _frame = current is not null && current.SourceUrl is not null && current.SourceUrl == url ? current.Framing.Normalize() : ArtFraming.Default;
        _frameJob = new FrameJob(item.VnId, item.Title, slot, path, url, img, returnTo, after);
        FrameCrumb.Text = $"Want to read  /  {item.Title}";
        FrameTitle.Text = slot == WantArtSlot.Background ? "Frame the background" : "Frame the poster";
        FrameImage.Source = img;
        FrameShade.Visibility = slot == WantArtSlot.Background ? Visibility.Visible : Visibility.Collapsed;
        FrameEditor.LayoutTransform = _tv ? TvScale.Clone() : Transform.Identity;
        FrameEditor.Visibility = Visibility.Visible;
        Dispatcher.BeginInvoke(() => { LayoutFrame(); PadNavigator.SetFocus(FrameApplyButton); QueueTvHints(); }, DispatcherPriority.Loaded);
        if (!_frameHooked) { _frameHooked = true; FrameArea.SizeChanged += (_, _) => { if (FrameEditorOpen) LayoutFrame(); }; }
        Cue(UiCue.Confirm, "frame editor");
        Log.Info($"Frame editor: {slot} for {item.VnId} from {url ?? path} ({img.PixelWidth}x{img.PixelHeight}; {how})");
    }
    private bool _frameHooked;

    /// <summary>The slot's shape: the TV page for a background, the shelf poster for a poster; as large as fits.</summary>
    private void LayoutFrame()
    {
        if (_frameJob is not { } job) return;
        double aspect = job.Slot == WantArtSlot.Poster ? Wishlist.PosterAspect
            : TvRoot.ActualWidth > 0 && TvRoot.ActualHeight > 0 ? TvRoot.ActualWidth / TvRoot.ActualHeight : 16.0 / 9.0;
        double aw = Math.Max(100, FrameArea.ActualWidth), ah = Math.Max(100, FrameArea.ActualHeight);
        double w = Math.Min(aw, ah * aspect), h = w / aspect;
        FrameCanvas.Width = w; FrameCanvas.Height = h;
        FrameShade.Width = w; FrameShade.Height = h;
        var r = ArtFramingMath.Layout(job.Image.PixelWidth, job.Image.PixelHeight, w, h, _frame);
        Canvas.SetLeft(FrameImage, r.X); Canvas.SetTop(FrameImage, r.Y);
        FrameImage.Width = r.Width; FrameImage.Height = r.Height;
        FrameFitButton.Content = _frame.Fit == ArtFit.Fit ? "Fill the frame" : "Fit whole picture";
        bool pan = ArtFramingMath.CanPan(job.Image.PixelWidth, job.Image.PixelHeight, w, h, _frame);
        FrameState.Text = _frame.Fit == ArtFit.Fit ? "Whole picture (Fit)" : $"Fill · zoom {_frame.Zoom:0.0}×{(pan ? " · move to choose what shows" : "")}";
    }

    private void PanFrame(double fx, double fy)
    {
        if (_frameJob is not { } job || _frame.Fit == ArtFit.Fit) return;
        double w = FrameCanvas.Width, h = FrameCanvas.Height;
        _frame = ArtFramingMath.Pan(_frame, job.Image.PixelWidth, job.Image.PixelHeight, w, h, -fx * w, -fy * h);
        LayoutFrame();
    }

    private void ZoomFrame(double by)
    {
        double z = Math.Clamp(Math.Round(_frame.Zoom + by, 2), 1, ArtFraming.MaxZoom);
        _frame = _frame with { Fit = ArtFit.Fill, Zoom = z };
        LayoutFrame();
        Log.Info($"Frame editor: zoom {z:0.0}");
    }

    private void FrameFit_Click(object sender, RoutedEventArgs e) { _frame = _frame with { Fit = _frame.Fit == ArtFit.Fit ? ArtFit.Fill : ArtFit.Fit }; LayoutFrame(); Log.Info($"Frame editor: {_frame.Fit}"); }
    private void FrameZoomIn_Click(object sender, RoutedEventArgs e) => ZoomFrame(+0.1);
    private void FrameZoomOut_Click(object sender, RoutedEventArgs e) => ZoomFrame(-0.1);
    private void FrameCenter_Click(object sender, RoutedEventArgs e) { _frame = ArtFraming.Default with { Fit = _frame.Fit }; LayoutFrame(); }
    private void FrameApply_Click(object sender, RoutedEventArgs e) => CloseFrameEditor(apply: true, "Apply");
    private void FrameCancel_Click(object sender, RoutedEventArgs e) => CloseFrameEditor(apply: false, "Cancel");

    private void CloseFrameEditor(bool apply, string how)
    {
        if (_frameJob is not { } job) return;
        _frameJob = null;
        FrameEditor.Visibility = Visibility.Collapsed;
        FrameImage.Source = null;
        if (apply)
        {
            bool ok = Wishlist.SetArt(job.VnId, job.Slot, job.Path, job.Url, _frame);
            _vm.SetStatus(ok ? $"{(job.Slot == WantArtSlot.Background ? "Background" : "Poster")} set for “{job.Title}”." : "Couldn't save the picture.", error: !ok);
            Cue(ok ? UiCue.Confirm : UiCue.Back, "artwork applied");
            if (ok && _want?.VnId == job.VnId && WantPageShown) { _heroKey = null; if (_tv) UpdateTvArt(); else UpdateHero(); }
        }
        else Cue(UiCue.Back, "frame editor cancelled");
        Log.Info($"Frame editor: {(apply ? "applied" : "cancelled")} ({how}) {job.Slot} for {job.VnId}");
        job.After?.Invoke();
        Dispatcher.BeginInvoke(() =>
        {
            if (job.ReturnTo is { IsVisible: true } r) PadNavigator.SetFocus(r);
            QueueTvHints();
        }, DispatcherPriority.Loaded);
    }

    /// <summary>Pad in the framing screen. Held stick / D-pad repeat moves smoothly in small steps.</summary>
    private void HandleFramePad(NavCommand cmd)
    {
        switch (cmd)
        {
            case NavCommand.Left: PanFrame(-0.04, 0); break;
            case NavCommand.Right: PanFrame(0.04, 0); break;
            case NavCommand.Up: PanFrame(0, -0.04); break;
            case NavCommand.Down: PanFrame(0, 0.04); break;
            case NavCommand.PrevTab: ZoomFrame(-0.1); break;
            case NavCommand.NextTab: ZoomFrame(+0.1); break;
            case NavCommand.Details: FrameFit_Click(this, new RoutedEventArgs()); break;
            case NavCommand.Menu: FrameCenter_Click(this, new RoutedEventArgs()); break;
            case NavCommand.Accept: CloseFrameEditor(apply: true, "A"); return;
            case NavCommand.Back: CloseFrameEditor(apply: false, "B"); return;
        }
        QueueTvHints();
    }

    private bool FrameKey(KeyEventArgs e)
    {
        NavCommand? c = e.Key switch
        {
            Key.Left => NavCommand.Left, Key.Right => NavCommand.Right, Key.Up => NavCommand.Up, Key.Down => NavCommand.Down,
            Key.PageUp or Key.OemMinus or Key.Subtract => NavCommand.PrevTab, Key.PageDown or Key.OemPlus or Key.Add => NavCommand.NextTab,
            Key.F => NavCommand.Details, Key.C => NavCommand.Menu, Key.Enter => NavCommand.Accept, Key.Escape or Key.Back => NavCommand.Back, _ => null,
        };
        if (c is null) return false;
        HandleFramePad(c.Value);
        return true;
    }

    private IEnumerable<(string Pad, string Key, string Text, Action Run)> FrameHints()
    {
        yield return ("", "←↑↓→", "Move", () => { });
        yield return ("LB", "PgUp", "", () => HandleFramePad(NavCommand.PrevTab));
        yield return ("RB", "PgDn", "Zoom", () => HandleFramePad(NavCommand.NextTab));
        yield return ("Y", "F", _frame.Fit == ArtFit.Fit ? "Fill" : "Fit", () => HandleFramePad(NavCommand.Details));
        yield return ("X", "C", "Centre", () => HandleFramePad(NavCommand.Menu));
        yield return ("A", "Enter", "Apply", () => HandleFramePad(NavCommand.Accept));
        yield return ("B", "Esc", "Cancel", () => HandleFramePad(NavCommand.Back));
    }
}
