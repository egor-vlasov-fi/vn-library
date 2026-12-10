using System.Windows;
using VNLibrary.Core;
using VNLibrary.Core.Input;
using VNLibrary.Services;

namespace VNLibrary;

/// <summary>
/// v1.30 header path: the TV header is one ordered row (the five tabs, Settings, Window menu, Desktop Mode). Up from any page lands
/// on the active tab; Left / Right walk the row in order and stop at its ends; Down (or B) goes back to where the page was. The
/// spatial search used before could leave the row (on Want to read, Right from Discover dropped into the page), so Settings and
/// Desktop Mode were reachable only through the Window menu.
/// </summary>
public partial class MainWindow
{
    /// <summary>The visible header controls, left to right.</summary>
    private List<FrameworkElement> TvHeaderRow()
    {
        var row = new List<FrameworkElement>();
        if (TvShelfSwitch.IsVisible) row.Add(TvShelfSwitch); // v1.45
        foreach (var t in TvTabOrder) { var b = TvTabButton(t); if (b.IsVisible && b.IsEnabled) row.Add(b); }
        foreach (var b in new FrameworkElement[] { TvProfileButton, TvSettingsButton, TvWindowButton, TvDesktopButton }) // v1.43 avatar first
            if (b.IsVisible && b.IsEnabled) row.Add(b);
        return row;
    }

    /// <summary>Something covers the five pages (a sheet, a viewer, Settings, Details…): the header row isn't reachable.</summary>
    private bool TvPageCovered => TvVsOpen || SeriesOpen || GsDetailsOpen || ProfileOpen || TvControllerOpen || TvSettingsOpen || TvRefineOpen || TvDdOpen || TvSheetOpen || TvDetailsOpen || ShuffleOpen
        || NoteOverlay.Visibility == Visibility.Visible || DetailsOverlay.Visibility == Visibility.Visible || DescriptionOverlay.Visibility == Visibility.Visible
        || ViewerOverlay.Visibility == Visibility.Visible || PickerOverlay.Visibility == Visibility.Visible || OwnedWindows.OfType<Window>().Any(w => w.IsVisible);

    private bool InTvHeader(FrameworkElement? f) => f is not null && f.IsVisible && TvHeader.IsAncestorOf(f);

    /// <summary>Every TV controller command passes here: the header row first, then the page; Up that leaves a page lands on the active tab.</summary>
    private bool HandleTvPadRouted(NavCommand cmd)
    {
        var before = PadNavigator.FocusOf(this) as FrameworkElement;
        bool overlay = TvPageCovered;
        if (!overlay && InTvHeader(before) && cmd is NavCommand.Up or NavCommand.Down or NavCommand.Left or NavCommand.Right)
        {
            if (_tvTransition) return true;
            HandleTvHeaderMove(before!, cmd);
            return true;
        }
        bool handled = HandleTvPad(cmd);
        if (!overlay && cmd == NavCommand.Up && !InTvHeader(before) && PadNavigator.FocusOf(this) is FrameworkElement now && InTvHeader(now))
        {
            var tab = TvTabButton(CurrentTvTab);
            if (!ReferenceEquals(now, tab) && tab.IsVisible) { PadNavigator.SetFocus(tab); OnTvFocus(tab); }
            Log.Info($"TV header: Up from the page → {PadNavigator.DescribeFocus(this)}");
            QueueTvHints();
        }
        return handled;
    }

    private void HandleTvHeaderMove(FrameworkElement f, NavCommand cmd)
    {
        switch (cmd)
        {
            case NavCommand.Left or NavCommand.Right:
                var row = TvHeaderRow();
                int i = row.IndexOf(f);
                int to = i < 0 ? row.IndexOf(TvTabButton(CurrentTvTab)) : Math.Clamp(i + (cmd == NavCommand.Right ? 1 : -1), 0, row.Count - 1);
                if (to >= 0 && to != i) { PadNavigator.SetFocus(row[to]); OnTvFocus(row[to]); }
                break;
            case NavCommand.Down:
                LeaveTvHeader("Down");
                break;
        }
        QueueTvHints();
    }

    /// <summary>Back from the header to the page, where it was.</summary>
    private void LeaveTvHeader(string how)
    {
        RestoreTvFocus(_tvFocus is { Part: "settings" or "desktop" or "window" or "profile" or "phonesync" } ? null : _tvFocus);
        if (PadNavigator.FocusOf(this) is FrameworkElement f && InTvHeader(f)) FocusTvGame(null, "cover");
        Log.Info($"TV header: {how} → {PadNavigator.DescribeFocus(this)}");
        QueueTvHints();
    }

    // ---------- v1.30 frame watch (the Continue hitch) ----------

#if DEBUG
    private static readonly string[] _noFx = (Environment.GetEnvironmentVariable("VNLIBRARY_DEBUG_NOFX") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
#else
    private static readonly string[] _noFx = [];
#endif
    /// <summary>Verification only: switch one kind of motion off to see what a transition costs.</summary>
    private static bool DebugNoFx(string what) => _noFx.Contains(what);

    private EventHandler? _frameWatch;

    /// <summary>Logs how long a page change kept the UI thread (handler), when the first frame came and the longest gap between
    /// frames over the next ~900 ms. A hitch shows as a long first frame or a gap well above ~33 ms.</summary>
    private void WatchTvFrames(string what, System.Diagnostics.Stopwatch sw)
    {
        long handler = sw.ElapsedMilliseconds;
        if (_frameWatch is not null) System.Windows.Media.CompositionTarget.Rendering -= _frameWatch;
        long last = -1, first = -1, maxGap = 0; int frames = 0, slow = 0;
        var gaps = new System.Text.StringBuilder();
        _frameWatch = (_, _) =>
        {
            long t = sw.ElapsedMilliseconds;
            if (first < 0) first = t;
            else { long g = t - last; if (g > maxGap) maxGap = g; if (g > 50) { slow++; gaps.Append($" {last}+{g}"); } }
            last = t; frames++;
            if (t < 900) return;
            System.Windows.Media.CompositionTarget.Rendering -= _frameWatch;
            _frameWatch = null;
            Log.Info($"Frames: {what}: handler {handler} ms, first frame {first} ms, longest gap {maxGap} ms, {slow} gap(s) over 50 ms ({gaps.ToString().Trim()}), {frames} frames, render tier {System.Windows.Media.RenderCapability.Tier >> 16}");
        };
        System.Windows.Media.CompositionTarget.Rendering += _frameWatch;
    }
}
