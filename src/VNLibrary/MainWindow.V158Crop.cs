using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using VNLibrary.Core;
using VNLibrary.Core.Input;
using VNLibrary.Core.Models;
using VNLibrary.Services;

namespace VNLibrary;

/// <summary>
/// v1.58 Crop, inside Adjust framing on the background preview (Find a background, My Artwork › Apply as background, a rotation
/// picture's framing). The whole original is shown with a visible frame around the part that is kept (the trimmed parts darkened),
/// and the frame follows every change live. Controller: the D-pad picks an edge button (Trim left / top / right / bottom), the left
/// stick moves that edge, LB / RB trim less / more, A on an edge trims a little more, X resets the crop, B cancels; Done keeps it.
/// Keyboard: arrows move the chosen edge, + / − trim, R reset, Enter Done, Esc Cancel. The crop is part of the picture's framing
/// (<see cref="ArtFraming.CropLeft"/>…), so it is saved with Apply (the title's background) or Save framing (its rotation picture),
/// per image, and the stored file and its source stay as they are; Fill / Fit whole image / Soft extend then apply to the kept part.
/// </summary>
public partial class MainWindow
{
    private StackPanel? _bgCropButtons;
    private Canvas? _bgCropOverlay;
    private Path? _bgCropShade;
    private Rectangle? _bgCropFrame;
    private readonly Dictionary<string, Button> _bgCropEdgeButtons = new();
    private Button? _bgCropDone;
    private const double CropStep = 0.02;

    private void BuildBgCropBar(Func<string, string, string, Action, bool, Button> btn)
    {
        Button Edge(string edge, string label, string glyph)
        {
            var b = btn(label, "bgcrop" + edge, glyph, () => { if (_bgFind is { CropMode: true } f) { f.CropEdge = edge; NudgeBgCrop(f, CropStep, $"{label} button"); } }, false);
            b.GotFocus += (_, _) => { if (_bgFind is { CropMode: true } f && f.CropEdge != edge) { f.CropEdge = edge; PublishBgCrop(f, "edge chosen"); } };
            _bgCropEdgeButtons[edge] = b;
            return b;
        }
        var reset = btn("Reset crop", "bgcropreset", "", () => { if (_bgFind is { CropMode: true } f) ResetBgCrop(f, "button"); }, false);
        _bgCropDone = btn("Done", "bgcropdone", "", () => { if (_bgFind is { CropMode: true } f) EndBgCrop(f, keep: true, "Done"); }, true);
        var cancel = btn("Cancel", "bgcropcancel", MenuGlyphs.Back, () => { if (_bgFind is { CropMode: true } f) EndBgCrop(f, keep: false, "Cancel"); }, false);
        _bgCropButtons = new StackPanel
        {
            Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed,
            Children = { Edge("left", "Trim left", ""), Edge("top", "Trim top", ""), Edge("right", "Trim right", ""), Edge("bottom", "Trim bottom", ""), reset, _bgCropDone, cancel },
        };
        AutomationProperties.SetName(_bgCropButtons, "Crop controls");
    }

    /// <summary>The bar and the frame overlay follow the preview's state (called from UpdateBgPreviewChrome).</summary>
    private void SyncBgCropChrome(BgFind f)
    {
        if (_bgCropButtons is null || _bgPvBar is null || _bgPv is null) return;
        if (_bgCropButtons.Parent is null) { Grid.SetColumn(_bgCropButtons, 1); _bgPvBar.Children.Add(_bgCropButtons); }
        if (_bgCropOverlay is null)
        {
            _bgCropOverlay = new Canvas { IsHitTestVisible = false, Visibility = Visibility.Collapsed, Name = "CropOverlay" };
            AutomationProperties.SetName(_bgCropOverlay, "Crop frame");
            _bgCropShade = new Path { Fill = new SolidColorBrush(Color.FromArgb(0xB0, 0x05, 0x03, 0x04)) };
            _bgCropFrame = new Rectangle { Stroke = Brushes.White, StrokeThickness = 4, StrokeDashArray = null };
            _bgCropFrame.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 8, ShadowDepth = 0, Opacity = 0.9, Color = Colors.Black };
            _bgCropOverlay.Children.Add(_bgCropShade); _bgCropOverlay.Children.Add(_bgCropFrame);
            _bgPv.Children.Insert(_bgPv.Children.IndexOf(_bgPvDim!) + 1, _bgCropOverlay); // above the dim: the kept part reads at full brightness
            _bgPv.SizeChanged += (_, _) => { if (_bgFind is { CropMode: true } cf) DrawBgCropFrame(cf); };
        }
        bool on = f.CropMode;
        _bgCropButtons.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        _bgCropOverlay.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (on) _bgPvDim!.Visibility = Visibility.Collapsed; // Crop judges the picture itself (the trimmed parts carry the shade)
        if (on) { _bgPvImg!.AllowPan = false; _bgPvImg.IsHitTestVisible = false; DrawBgCropFrame(f); _bgPvInfo!.Text = BgCropInfo(f); }
    }

    private void EnterBgCrop(BgFind f, string how)
    {
        if (!f.FramingMode || f.CropMode || BgImageSize() is null) return;
        f.CropBefore = f.Framing;
        f.CropEdge = "right";
        // the whole original, so the frame shows what is kept and what is trimmed
        _bgPvImg!.SoftEdges = false;
        _bgPvImg.Framing = new ArtFraming(Fit: ArtFit.Fit);
        Log.Info($"Crop: opened ({how}) for '{f.Vm.Title}': {DescribeCrop(f.Framing)}");
        UpdateBgPreviewChrome(f);
        PadNavigator.SetFocus(_bgCropEdgeButtons["right"]);
        QueueTvHints();
    }

    private void EndBgCrop(BgFind f, bool keep, string how)
    {
        if (!f.CropMode) return;
        if (!keep) f.Framing = f.CropBefore!;
        f.CropBefore = null;
        _bgPvImg!.SoftEdges = true;
        _bgPvImg.Framing = null; // PublishBgFraming sets the framing (with the crop) again
        PublishBgFraming(f, keep ? "crop kept" : "crop cancelled");
        Log.Info($"Crop: {(keep ? "kept" : "cancelled")} ({how}): {DescribeCrop(f.Framing)}");
        UpdateBgPreviewChrome(f);
        PadNavigator.SetFocus(_bgPvFrameButtons!.Children.OfType<Button>().FirstOrDefault(b => b.Tag is "bgpvcrop") ?? _bgPvFrameDone!);
        QueueTvHints();
    }

    private static string DescribeCrop(ArtFraming fr) => !fr.HasCrop ? "no crop"
        : FormattableString.Invariant($"crop L {fr.CropLeft * 100:0.#}% T {fr.CropTop * 100:0.#}% R {fr.CropRight * 100:0.#}% B {fr.CropBottom * 100:0.#}%");

    private string BgCropInfo(BgFind f)
    {
        var fr = f.Framing;
        string edge = f.CropEdge switch { "left" => "left edge", "top" => "top edge", "bottom" => "bottom edge", _ => "right edge" };
        string kept = BgImageSize() is { } img ? $" · keeps {Math.Round(img.W * (1 - fr.CropLeft - fr.CropRight))}×{Math.Round(img.H * (1 - fr.CropTop - fr.CropBottom))}" : "";
        return $"Crop · {edge}{kept} · " + (_tvPadPrompts ? "D-pad chooses an edge · left stick moves it · LB / RB less / more · X reset · A Done on Done · B Cancel"
            : "arrows move the edge · + / − more / less · R reset · Enter Done · Esc Cancel");
    }

    private void PublishBgCrop(BgFind f, string why)
    {
        DrawBgCropFrame(f);
        if (_bgPvInfo is not null) _bgPvInfo.Text = BgCropInfo(f);
        if (why is not ("LS" or "edge chosen")) Log.Info($"Crop: {DescribeCrop(f.Framing)} ({why})");
        QueueTvHints();
    }

    /// <summary>The frame around the kept part, over the whole picture (Fit) as shown; the trimmed parts are darkened.</summary>
    private void DrawBgCropFrame(BgFind f)
    {
        if (_bgCropOverlay is null || _bgCropFrame is null || _bgCropShade is null || BgImageSize() is not { } img || _bgPvImg is null) return;
        double fw = _bgPvImg.ActualWidth, fh = _bgPvImg.ActualHeight;
        if (fw <= 0 || fh <= 0) return;
        var r = ArtFramingMath.Layout(img.W, img.H, fw, fh, new ArtFraming(Fit: ArtFit.Fit));
        var fr = f.Framing;
        var keep = new Rect(r.X + r.Width * fr.CropLeft, r.Y + r.Height * fr.CropTop, r.Width * (1 - fr.CropLeft - fr.CropRight), r.Height * (1 - fr.CropTop - fr.CropBottom));
        _bgCropOverlay.Width = fw; _bgCropOverlay.Height = fh;
        _bgCropShade.Data = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(r.X, r.Y, r.Width, r.Height)), new RectangleGeometry(keep));
        Canvas.SetLeft(_bgCropFrame, keep.X); Canvas.SetTop(_bgCropFrame, keep.Y);
        _bgCropFrame.Width = Math.Max(1, keep.Width); _bgCropFrame.Height = Math.Max(1, keep.Height);
        // the chosen edge is drawn in the accent colour (a thicker line along it)
        _bgCropFrame.Stroke = Brushes.White;
        AutomationProperties.SetItemStatus(_bgCropFrame, FormattableString.Invariant($"{keep.X:0},{keep.Y:0},{keep.Width:0},{keep.Height:0}"));
        foreach (var (edge, b) in _bgCropEdgeButtons) b.FontWeight = edge == f.CropEdge ? FontWeights.SemiBold : FontWeights.Normal;
    }

    /// <summary>Trims the chosen edge by <paramref name="by"/> (a share of the picture; negative gives it back).</summary>
    private void NudgeBgCrop(BgFind f, double by, string how)
    {
        var fr = f.Framing;
        double l = fr.CropLeft, t = fr.CropTop, r = fr.CropRight, b = fr.CropBottom;
        switch (f.CropEdge) { case "left": l += by; break; case "top": t += by; break; case "bottom": b += by; break; default: r += by; break; }
        var next = fr.WithCrop(l, t, r, b);
        if (next == fr) { if (!how.StartsWith("LS")) Log.Info($"Crop: {how} at the limit ({DescribeCrop(fr)})"); return; }
        f.Framing = next;
        PublishBgCrop(f, how);
    }

    private void ResetBgCrop(BgFind f, string how)
    {
        f.Framing = f.Framing.WithCrop(0, 0, 0, 0);
        PublishBgCrop(f, $"reset ({how})");
    }

    /// <summary>Left stick: the chosen edge follows the stick's direction along its axis.</summary>
    private void StickBgCrop(BgFind f, double x, double y, double dt)
    {
        double k = 0.35 * dt; // a full push moves an edge 35 % of the picture per second
        double by = f.CropEdge switch { "left" => x * k, "right" => -x * k, "top" => y * k, _ => -y * k };
        if (Math.Abs(by) < 1e-5) return;
        NudgeBgCrop(f, by, "LS");
    }

    private bool HandleBgCropPad(BgFind f, NavCommand cmd)
    {
        var focus = PadNavigator.FocusOf(this) as Button;
        switch (cmd)
        {
            case NavCommand.Left or NavCommand.Right when _tvPadPrompts: StepBarFocus(_bgCropButtons!, cmd == NavCommand.Right ? 1 : -1, "crop"); break;
            case NavCommand.Up or NavCommand.Down when _tvPadPrompts: break;
            // keyboard: arrows move the chosen edge along its axis
            case NavCommand.Left: NudgeBgCrop(f, f.CropEdge switch { "left" => -CropStep, "right" => CropStep, _ => 0 }, "arrow"); break;
            case NavCommand.Right: NudgeBgCrop(f, f.CropEdge switch { "left" => CropStep, "right" => -CropStep, _ => 0 }, "arrow"); break;
            case NavCommand.Up: NudgeBgCrop(f, f.CropEdge switch { "top" => -CropStep, "bottom" => CropStep, _ => 0 }, "arrow"); break;
            case NavCommand.Down: NudgeBgCrop(f, f.CropEdge switch { "top" => CropStep, "bottom" => -CropStep, _ => 0 }, "arrow"); break;
            case NavCommand.PrevTab: NudgeBgCrop(f, -CropStep, "LB"); break;
            case NavCommand.NextTab: NudgeBgCrop(f, CropStep, "RB"); break;
            case NavCommand.Menu: ResetBgCrop(f, "X"); break;
            case NavCommand.Accept:
                if (focus is not null && _bgCropButtons!.IsAncestorOf(focus)) PadNavigator.Activate(focus);
                else EndBgCrop(f, keep: true, "A");
                break;
            case NavCommand.Back: EndBgCrop(f, keep: false, "B"); break;
        }
        QueueTvHints();
        return true;
    }

    /// <summary>Keyboard extras in Crop (+ / − trim the chosen edge, R resets, C opens Crop from framing is not bound).</summary>
    private bool HandleBgCropKey(System.Windows.Input.Key key)
    {
        if (_bgFind is not { CropMode: true } f || !BgPreviewOpen) return false;
        switch (key)
        {
            case System.Windows.Input.Key.OemPlus or System.Windows.Input.Key.Add: NudgeBgCrop(f, CropStep, "+"); return true;
            case System.Windows.Input.Key.OemMinus or System.Windows.Input.Key.Subtract: NudgeBgCrop(f, -CropStep, "−"); return true;
            case System.Windows.Input.Key.R: ResetBgCrop(f, "R"); return true;
        }
        return false;
    }

    private IEnumerable<(string Pad, string Key, string Text, Action Run)> BgCropHints(BgFind f)
    {
        var focus = PadNavigator.FocusOf(this) as Button;
        bool onEdge = focus?.Tag is string t && t.StartsWith("bgcrop") && t is not ("bgcropreset" or "bgcropdone" or "bgcropcancel");
        yield return ("◀▶", "", "Buttons", () => { });
        yield return ("LS", "Arrows", "Move edge", () => { });
        yield return ("LB", "−", "Less", () => HandleBgPreviewPad(NavCommand.PrevTab));
        yield return ("RB", "+", "More", () => HandleBgPreviewPad(NavCommand.NextTab));
        yield return ("X", "R", "Reset crop", () => HandleBgPreviewPad(NavCommand.Menu));
        yield return ("A", "Enter", onEdge ? "Trim more" : focus is not null && _bgCropButtons?.IsAncestorOf(focus) == true ? AutomationProperties.GetName(focus) : "Done", () => HandleBgPreviewPad(NavCommand.Accept));
        yield return ("B", "Esc", "Cancel", () => HandleBgPreviewPad(NavCommand.Back));
    }

    /// <summary>v1.58 the D-pad along a one-line button bar (visible, enabled buttons; the ends stop).</summary>
    private void StepBarFocus(Panel bar, int dir, string what)
    {
        var items = PadNavigator.Collect(bar, null).Where(x => x.IsVisible && x.IsEnabled).ToList();
        if (items.Count == 0) return;
        var cur = PadNavigator.FocusOf(this) as FrameworkElement;
        int at = cur is null ? -1 : items.IndexOf(cur);
        int to = at < 0 ? 0 : Math.Clamp(at + dir, 0, items.Count - 1);
        if (to == at) return;
        PadNavigator.SetFocus(items[to]);
        Log.Info($"{(what == "crop" ? "Crop" : "Find a background")}: D-pad → {AutomationProperties.GetName(items[to])} ({what} bar)");
    }
}
