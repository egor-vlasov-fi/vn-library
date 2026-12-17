using System.Windows;
using VNLibrary.Core;
using VNLibrary.Services;

namespace VNLibrary;

/// <summary>
/// v1.61.2 the control guide (TV Settings › TV Mode › Controller hints, off by default): the bottom A / X / B hints bar and the ≡ glyph
/// beside the power button show only when it is on. Every binding works the same either way. Modes that need their instructions keep
/// them: the artwork framing editor's own hints and the welcome screen; the background framing has its own banner.
/// The bar's state is decided in one place (<see cref="ApplyControlGuide"/>, the end of every hints pass) and synchronously when Details
/// closes, so it never shows the previous screen's hints or a stale state over the caption for a frame.
/// </summary>
public partial class MainWindow
{
    private bool ControlGuide => S.Settings.TvControlGuide;

    /// <summary>Instructions this mode cannot do without (shown even with the guide off).</summary>
    private bool HintsNeeded => FrameEditorOpen || TvWelcomeOpen;

    /// <summary>Muted's Library: the second row stays hidden unless the search row was opened or holds a query.</summary>
    private bool MutedBarHidden => MutedOn && !_mutedSearch && string.IsNullOrWhiteSpace(_vm.SearchText);

    private void UpdateWindowGlyph()
    {
        TvWindowGlyph.Content = _tvPadPrompts && ControlGuide ? PadGlyph("≡", 0.8) : null;
        Vis(TvWindowGlyph, TvWindowGlyph.Content is not null);
    }

    /// <summary>The end of every hints pass: the bar is hidden (its row keeps its height, so no page moves) unless the guide is on.</summary>
    private void ApplyControlGuide()
    {
        if (!_tv) return;
        if (!ControlGuide && !HintsNeeded && TvFooter.Visibility == Visibility.Visible) TvFooter.Visibility = Visibility.Hidden;
        Vis(TvSetHints, ControlGuide);
    }

    private void SetControlGuide(bool on, string how)
    {
        S.Settings.TvControlGuide = on; S.SaveSettings();
        UpdateTvGlyphs();
        if (_wallCaption is not null) WallFooterLift();
        _tvHeaderRoom = -1; FitTvHeader();
        UpdateTvHints();
        Log.Info($"TV Settings: Controller hints → {(on ? "on" : "off")} ({how})");
    }

    /// <summary>Verification: for <paramref name="ms"/> ms, every rendered frame is checked for the old header (app icon, brand, clock,
    /// Desktop Mode button), the second filter row and the hints bar; the result is logged once.</summary>
    private void DebugMutedWatch(int ms)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        int frames = 0; var seen = new Dictionary<string, int>();
        (string, UIElement)[] parts = [("app icon", TvBrandIcon), ("brand", TvBrandText), ("clock", TvClock), ("Desktop Mode button", TvDesktopButton), ("second row", TvFilterBar), ("hints bar", TvFooter), ("≡ glyph", TvWindowGlyph)];
        void OnFrame(object? s, EventArgs e)
        {
            frames++;
            foreach (var (n, el) in parts)
                if (el.IsVisible && el.Opacity > 0.01 && (n != "second row" || TvFilterBar.Children.OfType<FrameworkElement>().Any(c => c.IsVisible && !ReferenceEquals(c, TvSearchBox.Parent))))
                    seen[n] = seen.GetValueOrDefault(n) + 1;
            if (sw.ElapsedMilliseconds < ms) return;
            System.Windows.Media.CompositionTarget.Rendering -= OnFrame;
            Log.Info($"Debug muted watch: {frames} frames in {ms} ms; old chrome {(seen.Count == 0 ? "never seen" : string.Join(", ", seen.Select(kv => $"{kv.Key} in {kv.Value}")))}");
        }
        System.Windows.Media.CompositionTarget.Rendering += OnFrame;
    }
}
