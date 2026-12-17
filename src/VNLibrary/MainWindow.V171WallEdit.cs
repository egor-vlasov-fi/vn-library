using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using VNLibrary.Controls;
using VNLibrary.Core;
using VNLibrary.Core.Input;
using VNLibrary.Core.Models;
using VNLibrary.Services;
using VNLibrary.ViewModels;

namespace VNLibrary;

/// <summary>
/// v1.71 Game menu › Artwork › <b>Edit current wallpaper</b>: the picture the title shows now (the wallpaper set's current picture, its own
/// background, or the automatic background), framed directly in the Library's own viewport (the whole window) with the scene's renderer
/// (FramedImage with its soft-edge fill). Move in both directions, zoom in, or zoom out past covering the screen: the uncovered space
/// becomes a soft extension of the picture in its own colours (Soft extend). The framing is saved for that picture only — the set
/// entry, the title's background, or the automatic picture's key (<see cref="LibraryEntry.AutoBackgroundFraming"/>) — never the file.
/// Controller: D-pad / left stick move, LB / RB zoom, X resets, Y shows the real Library interface over it, A saves, B cancels.
/// Mouse: drag moves, the wheel zooms, the bar's buttons. Rotation holds the shown picture while it is open.
/// </summary>
public partial class MainWindow
{
    private enum WeTarget { Rotation, Background, Auto }

    private Grid? _we;
    private FramedImage? _weImg;
    private Border? _weBar;
    private TextBlock? _weTitle, _weInfo;
    private Button? _weSave, _weUi;
    private bool _weHooked, _weWithUi;
    private EntryViewModel? _weVm;
    private WeTarget _weTarget;
    private WallpaperSet? _weSet;
    private WallpaperSetEntry? _weEntry;
    private string? _wePath, _weAutoKey;
    private ArtFraming _weStart = ArtFraming.Default, _weFraming = ArtFraming.Default;
    private Action? _weBack;
    private bool _weHidDetails;
    private List<FrameworkElement> _weUnhidden = new();

    private bool WallEditOpen => _we is { Visibility: Visibility.Visible };

    private void EnsureWallEditor()
    {
        if (_we is not null) return;
        _we = new Grid { Visibility = Visibility.Collapsed, Background = Brushes.Black, Name = "weRoot" };
        AutomationProperties.SetName(_we, "Edit current wallpaper");
        _weImg = new FramedImage { MaxUpscale = 0, SoftEdges = true, AllowPan = true, Name = "weImg", Tag = "weimg" };
        AutomationProperties.SetName(_weImg, "Wallpaper being framed");
        _weTitle = new TextBlock { FontSize = 24, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 1100 };
        _weInfo = new TextBlock { FontSize = 18, Foreground = new SolidColorBrush(Color.FromRgb(0xEA, 0xDF, 0xD9)), TextWrapping = TextWrapping.Wrap, MaxWidth = 1100, Margin = new Thickness(0, 3, 0, 0) };
        Button B(string text, string pad, string tag, Action run, bool accent = false)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(PadGlyph(pad, 0.8));
            row.Children.Add(new TextBlock { Text = $"  {text}", VerticalAlignment = VerticalAlignment.Center });
            var b = new Button { Style = (Style)FindResource(accent ? "TvAccentButton" : "TvButton"), Tag = tag, Height = 56, FontSize = 20, Padding = new Thickness(16, 0, 20, 0), Margin = new Thickness(10, 4, 0, 4), Content = row };
            AutomationProperties.SetName(b, text);
            b.Click += (_, _) => run();
            return b;
        }
        var zoomOut = B("Zoom out", "LB", "wezoomout", () => WeZoom(1 / ProfileFraming.ZoomStep, "button"));
        var zoomIn = B("Zoom in", "RB", "wezoomin", () => WeZoom(ProfileFraming.ZoomStep, "button"));
        var reset = B("Reset", "X", "wereset", () => WeReset("button"));
        _weUi = B("Show Library", "Y", "weui", () => WeSetUi(!_weWithUi, "button"));
        _weSave = B("Save", "A", "wesave", () => WeSave("Save button"), accent: true);
        var cancel = B("Cancel", "B", "wecancel", () => WeCancel("Cancel button"));
        // the controller has a button for each (LB / RB / X / Y / B), so only Save takes focus: a mouse click on another never leaves
        // focus there (A would press it instead of saving)
        foreach (var mb in new[] { zoomOut, zoomIn, reset, _weUi, cancel }) mb.Focusable = false;
        var info = new StackPanel { Margin = new Thickness(6, 4, 10, 8), Children = { _weTitle, _weInfo } };
        var buttons = new WrapPanel { Orientation = Orientation.Horizontal, Children = { zoomOut, zoomIn, reset, _weUi, _weSave, cancel } };
        _weBar = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 30, 0, 0), Padding = new Thickness(16, 10, 14, 10), CornerRadius = new CornerRadius(20),
            Background = new SolidColorBrush(Color.FromArgb(0xD8, 0x12, 0x0D, 0x0F)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1),
            Child = new StackPanel { Children = { info, buttons } }, LayoutTransform = TvScale, MaxWidth = 1240, Tag = "webar",
        };
        AutomationProperties.SetName(_weBar, "Wallpaper framing controls");
        _we.Children.Add(_weImg); _we.Children.Add(_weBar);
        Panel.SetZIndex(_we, 897);
        Grid.SetRowSpan(_we, 2);
        TvRoot.Children.Add(_we); // unscaled: the picture covers the real window pixels, as the scene does
        // a mouse drag changes the picture's framing itself (FramedImage): keep the pending framing in step
        System.ComponentModel.DependencyPropertyDescriptor.FromProperty(FramedImage.FramingProperty, typeof(FramedImage)).AddValueChanged(_weImg, (_, _) =>
        {
            if (!WallEditOpen || _weImg.Framing is not { } fr || fr == _weFraming) return;
            _weFraming = (fr with { Fit = ArtFit.Extend }).Normalize();
            WePublish("drag");
        });
        _we.PreviewMouseWheel += (_, e) => { if (!WallEditOpen) return; e.Handled = true; WeZoom(e.Delta > 0 ? ProfileFraming.ZoomStep : 1 / ProfileFraming.ZoomStep, "wheel"); };
        if (_weHooked) return;
        _weHooked = true;
        _pad.LeftStickMoved += (x, y, dt) =>
        {
            if (!WallEditOpen) return;
            double k = 0.55 * dt / Math.Sqrt(Math.Max(0.4, _weFraming.Zoom));
            WePan(x * k, y * k, "LS", quiet: true);
        };
    }

    /// <summary>Opens the editor on what the scene shows for <paramref name="vm"/> now; <paramref name="back"/> returns to Edit current wallpaper.</summary>
    private void OpenWallpaperEditor(EntryViewModel vm, Action back)
    {
        EnsureWallEditor();
        RefreshRotationShown(vm.Id);
        var choice = ResolveHeroArt(vm.Model, S.Paths, S.Screenshots, allowDownload: false, screenshotFallback: true);
        if (choice.Path is null || choice.Display != HeroDisplay.Wide || !System.IO.File.Exists(choice.Path))
        {
            ShowTvToast("No wallpaper to edit", ok: false, sub: $"{vm.Title} has no background picture yet");
            Log.Info($"Edit current wallpaper: '{vm.Title}' has no wide background ({choice.Kind}); not opened");
            back();
            return;
        }
        _weVm = vm; _weBack = back; _wePath = choice.Path; _weAutoKey = null; _weSet = null; _weEntry = null;
        var set = Rot.SetOf(vm.Id);
        var cur = set is not null && Rot.Doc.Current.TryGetValue(vm.Id, out var cid) ? set.Entries.FirstOrDefault(e => e.Id == cid) : null;
        if (cur is not null && RotationShown.TryGetValue(vm.Id, out var shown) && string.Equals(shown.Path, choice.Path, StringComparison.OrdinalIgnoreCase)) { _weTarget = WeTarget.Rotation; _weSet = set; _weEntry = cur; }
        else if (choice.Kind == HeroArtKind.Background) _weTarget = WeTarget.Background;
        else { _weTarget = WeTarget.Auto; _weAutoKey = AutoArtKey(choice); }
        // the saved framing as the scene draws it: automatic art without one is the scene's centred Fill (ForceFit), a framed one as saved
        bool custom = choice.Kind == HeroArtKind.Background || IsAutoFramed(vm.Model, choice);
        _weStart = custom ? (choice.Framing ?? ArtFraming.Default).Normalize() : (choice.Framing ?? ArtFraming.Default).Normalize() with { Fit = ArtFit.Fill };
        int decode = (int)Math.Min(3840, Math.Max(1920, TvRoot.ActualWidth * VisualTreeHelperDpi()));
        _weImg!.Source = Art.LoadUpTo(choice.Path, decode);
        _weImg.Framing = _weStart;
        _weWithUi = false;
        _pad.LeftStickCaptured = true; // the stick moves the picture, not the focus
        _we!.Visibility = Visibility.Visible;
        _we.UpdateLayout();
        _weFraming = WeEditable(_weStart); // Fit becomes the same picture in Soft extend (zoom below 1), so it can be moved
        _weImg.Framing = _weFraming;
        // the Details page (if the menu came from there) steps aside so "Show Library" shows the page under it
        _weHidDetails = false;
        if (!GamesActive && TvDetailsOpen)
        {
            TvDetails.Visibility = Visibility.Hidden; TvDetailsBackdrop.Visibility = Visibility.Hidden; _weHidDetails = true;
            _weUnhidden = TvDetailsUnderlay(_tvPage).Where(u => u.Visibility == Visibility.Hidden).ToList();
            foreach (var u in _weUnhidden) u.Visibility = Visibility.Visible;
        }
        // the scene draws the same picture with the pending framing (Show Library); the rotation holds it (RotationPaused)
        BgPreview[vm.Id] = choice.Path;
        BgPreviewFraming[vm.Id] = _weFraming;
        _heroKey = null; UpdateTvArt();
        _weTitle!.Text = $"Edit current wallpaper · {vm.Title}";
        _weUi!.Visibility = Visibility.Visible;
        WeSetUi(false, "open", quiet: true);
        PadNavigator.SetFocus(_weSave!);
        string what = _weTarget switch { WeTarget.Rotation => $"picture {_weSet!.Entries.IndexOf(_weEntry!) + 1} of {_weSet.Entries.Count} in “{_weSet.Name}”", WeTarget.Background => "the title's background", _ => $"the automatic background ({choice.Kind}, key {_weAutoKey})" };
        Log.Info($"Edit current wallpaper: opened for '{vm.Title}': {choice.Path} ({Art.PixelSize(choice.Path)?.Width}x{Art.PixelSize(choice.Path)?.Height}); saves to {what}; start {DescribeBgFraming(_weStart)}; frame {TvRoot.ActualWidth * VisualTreeHelperDpi():0}x{TvRoot.ActualHeight * VisualTreeHelperDpi():0} (the Library viewport)");
        QueueTvHints();
    }

    /// <summary>The framing as an editable Soft extend of the same view (Fit: the zoom that shows the whole picture).</summary>
    private ArtFraming WeEditable(ArtFraming f)
    {
        var n = f.Normalize();
        if (n.Fit == ArtFit.Extend) return n;
        if (n.Fit == ArtFit.Fit && WeImageSize() is { } img && WeFrameSize() is var (fw, fh) && fw > 0 && fh > 0)
        {
            double fit = Math.Min(fw / img.W, fh / img.H), cover = Math.Max(fw / img.W, fh / img.H);
            return (n with { Fit = ArtFit.Extend, Zoom = Math.Max(ArtFraming.MinExtendZoom, fit / cover), FocusX = 0.5, FocusY = 0.5 }).Normalize();
        }
        return n with { Fit = ArtFit.Extend };
    }

    private (double W, double H) WeFrameSize() => _weImg is { ActualWidth: > 0, ActualHeight: > 0 } i ? (i.ActualWidth, i.ActualHeight) : (TvRoot.ActualWidth, TvRoot.ActualHeight);
    private (double W, double H)? WeImageSize() => _weImg?.Drawn is { Width: > 0, Height: > 0 } s ? (s.Width, s.Height) : null;

    /// <summary>The saved form: a Soft extend that leaves nothing uncovered is the plain Fill it looks like (null: the default).</summary>
    private ArtFraming? WeSavedForm()
    {
        var f = _weFraming.Normalize();
        if (WeImageSize() is { } img && WeFrameSize() is var (fw, fh))
        {
            var r = ArtFramingMath.Layout(img.W, img.H, fw, fh, f);
            bool exposed = r.X > 0.5 || r.Y > 0.5 || r.X + r.Width < fw - 0.5 || r.Y + r.Height < fh - 0.5;
            if (!exposed) f = ProfileFraming.Settle(f with { Fit = ArtFit.Fill }, img.W, img.H, fw, fh);
        }
        return f.IsDefault ? null : f;
    }

    private void WePublish(string why)
    {
        if (_weImg is not null && _weImg.Framing != _weFraming) _weImg.Framing = _weFraming;
        if (_weVm is not null) BgPreviewFraming[_weVm.Id] = _weFraming;
        if (_weWithUi) WeSceneFraming();
        bool exposed = WeImageSize() is { } img && WeFrameSize() is var (fw, fh) && ArtFramingMath.Layout(img.W, img.H, fw, fh, _weFraming) is var r
            && (r.X > 0.5 || r.Y > 0.5 || r.X + r.Width < fw - 0.5 || r.Y + r.Height < fh - 0.5);
        _weInfo!.Text = FormattableString.Invariant($"{_weFraming.Zoom * 100:0} %{(exposed ? " · the uncovered space blends into the picture" : "")} · ") +
            (_tvPadPrompts ? "D-pad / left stick move · LB / RB zoom · X reset · Y Show Library · A save · B cancel" : "Drag or arrows move · wheel zooms · Enter saves · Esc cancels");
        if (why is not ("LS" or "drag")) Log.Info($"Edit current wallpaper: framing → {DescribeBgFraming(_weFraming)} ({why}){(exposed ? ", soft edges fill the uncovered space" : "")}");
    }

    /// <summary>Show Library: the scene's own layer takes the pending framing directly (no redraw, no crossfade per move).</summary>
    private void WeSceneFraming()
    {
        foreach (var layer in new[] { TvArtA, TvArtB })
            if (layer.Opacity > 0.5 && layer.Source is not null) { layer.ForceFit = null; layer.SoftEdges = true; layer.Framing = _weFraming; }
    }

    private void WePan(double dx, double dy, string how, bool quiet = false)
    {
        if (!WallEditOpen || WeImageSize() is not { } img) return;
        var (fw, fh) = WeFrameSize();
        var next = ProfileFraming.Pan(_weFraming, img.W, img.H, fw, fh, dx, dy);
        if (next == _weFraming) { if (!quiet) Log.Info($"Edit current wallpaper: {how} at the limit ({DescribeBgFraming(_weFraming)})"); return; }
        _weFraming = next;
        WePublish(quiet ? "LS" : how);
    }

    private void WeZoom(double factor, string how)
    {
        if (!WallEditOpen || WeImageSize() is not { } img) return;
        var (fw, fh) = WeFrameSize();
        _weFraming = ProfileFraming.Zoom(_weFraming, factor, img.W, img.H, fw, fh);
        WePublish($"zoom {how}");
    }

    private void WeReset(string how)
    {
        if (!WallEditOpen) return;
        _weFraming = ArtFraming.Default with { Fit = ArtFit.Extend };
        WePublish($"reset ({how})");
    }

    private void WeSetUi(bool on, string how, bool quiet = false)
    {
        if (_we is null) return;
        _weWithUi = on;
        // the editing surface stays (it takes the drag) but is invisible while the real Library shows through with the same framing
        _weImg!.Opacity = on ? 0 : 1;
        _we.Background = on ? Brushes.Transparent : Brushes.Black;
        if (on) { _heroKey = null; UpdateTvArt(); Dispatcher.BeginInvoke(WeSceneFraming, DispatcherPriority.ApplicationIdle); }
        ((TextBlock)((StackPanel)_weUi!.Content).Children[1]).Text = on ? "  Hide Library" : "  Show Library";
        AutomationProperties.SetName(_weUi, on ? "Hide Library" : "Show Library");
        WePublish(quiet ? "open" : $"interface {(on ? "shown" : "hidden")} ({how})");
        QueueTvHints();
    }

    private void WeSave(string how)
    {
        if (!WallEditOpen || _weVm is not { } vm) return;
        var saved = WeSavedForm();
        var e = vm.Model;
        string where;
        switch (_weTarget)
        {
            case WeTarget.Rotation when _weEntry is { } en && _weSet is { } set:
                en.Framing = saved;
                Rot.Doc.Current[vm.Id] = en.Id;
                Rot.Save();
                foreach (var card in Rot.Doc.Assigned.Where(kv => kv.Value == set.Id).Select(kv => kv.Key).ToList()) RefreshRotationShown(card);
                where = $"picture {set.Entries.IndexOf(en) + 1} of “{set.Name}”";
                break;
            case WeTarget.Background:
                e.BackgroundFraming = saved;
                SaveLibrary();
                where = "the title's background";
                break;
            default:
                e.AutoBackgroundFraming = saved is null || _weAutoKey is null ? null : new AutoArtFraming(_weAutoKey, saved);
                SaveLibrary();
                where = $"the automatic background ({_weAutoKey})";
                break;
        }
        Log.Info($"Edit current wallpaper: saved for '{vm.Title}' to {where}: {(saved is null ? "default (centred Fill)" : $"{DescribeBgFraming(saved)} [{saved.Describe()}]")} ({how}); the image file is unchanged");
        ShowTvToast("Wallpaper framing saved", ok: true, sub: vm.Title);
        CloseWallEditor("saved");
    }

    private void WeCancel(string how)
    {
        if (!WallEditOpen) return;
        Log.Info($"Edit current wallpaper: cancelled ({how}); framing unchanged ({DescribeBgFraming(_weStart)})");
        CloseWallEditor("cancelled");
    }

    private void CloseWallEditor(string why)
    {
        if (_we is null) return;
        var vm = _weVm;
        _we.Visibility = Visibility.Collapsed;
        _pad.LeftStickCaptured = false;
        _weImg!.Source = null;
        if (vm is not null) { BgPreview.TryRemove(vm.Id, out _); BgPreviewFraming.TryRemove(vm.Id, out _); }
        if (_weHidDetails)
        {
            _weHidDetails = false;
            foreach (var u in _weUnhidden) if (u.Visibility == Visibility.Visible) u.Visibility = Visibility.Hidden;
            _weUnhidden.Clear();
            TvDetails.Visibility = Visibility.Visible; TvDetailsBackdrop.Visibility = Visibility.Visible;
        }
        _heroKey = null; UpdateTvArt();
        _weVm = null;
        var back = _weBack; _weBack = null;
        back?.Invoke(); // the Game menu again, on Edit current wallpaper
        QueueTvHints();
    }

    /// <summary>Controller while editing: D-pad moves the picture, LB / RB zoom, X resets, Y shows the Library, A saves, B cancels.</summary>
    private bool HandleWallEditPad(NavCommand cmd)
    {
        if (!WallEditOpen) return false;
        const double step = ProfileFraming.Nudge * 2;
        switch (cmd)
        {
            case NavCommand.Left: WePan(-step, 0, "Left"); break;
            case NavCommand.Right: WePan(step, 0, "Right"); break;
            case NavCommand.Up: WePan(0, -step, "Up"); break;
            case NavCommand.Down: WePan(0, step, "Down"); break;
            case NavCommand.PrevTab: WeZoom(1 / ProfileFraming.ZoomStep, "LB"); break;
            case NavCommand.NextTab: WeZoom(ProfileFraming.ZoomStep, "RB"); break;
            case NavCommand.Menu: WeReset("X"); break;
            case NavCommand.Details: WeSetUi(!_weWithUi, "Y"); break;
            case NavCommand.Accept: WeSave("A"); break;
            case NavCommand.Back: WeCancel("B"); break;
        }
        QueueTvHints();
        return true;
    }

    /// <summary>Keyboard extras (arrows, Enter and Esc arrive as pad commands).</summary>
    private bool WallEditKey(Key key)
    {
        if (!WallEditOpen) return false;
        switch (key)
        {
            case Key.OemPlus or Key.Add: WeZoom(ProfileFraming.ZoomStep, "+"); return true;
            case Key.OemMinus or Key.Subtract: WeZoom(1 / ProfileFraming.ZoomStep, "−"); return true;
            case Key.R: WeReset("R"); return true;
            case Key.I: WeSetUi(!_weWithUi, "I"); return true;
        }
        return false;
    }

    /// <summary>v1.71 verification: the editor's state (target, framing, layer sizes).</summary>
    private string DescribeWallEdit() => !WallEditOpen ? "closed" :
        $"open for '{_weVm?.Title}' → {_weTarget}; framing [{_weFraming.Describe()}]; saved form [{WeSavedForm()?.Describe() ?? "default"}]; image {(WeImageSize() is { } i ? $"{i.W:0}x{i.H:0}" : "-")} in {WeFrameSize().W:0}x{WeFrameSize().H:0}; soft fill {_weImg?.LastSoftFilled}; interface {(_weWithUi ? "shown" : "hidden")}";
}
