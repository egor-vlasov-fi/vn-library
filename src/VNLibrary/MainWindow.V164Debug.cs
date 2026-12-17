using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using VNLibrary.Core.Input;
using VNLibrary.Services;
using VNLibrary.Core;

namespace VNLibrary;

public partial class MainWindow
{
    private bool _dispWatchOn;
    [System.Runtime.InteropServices.DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint ms);
    [System.Runtime.InteropServices.DllImport("winmm.dll")] private static extern uint timeEndPeriod(uint ms);
    /// <summary>v1.64 verification: 1 ms sleeps for the drag replay thread (no core spinning while frames are measured).</summary>
    private static void DebugTimePeriod(bool on) { if (on) timeBeginPeriod(1); else timeEndPeriod(1); }

    /// <summary>v1.64 verification: logs every dispatcher operation (and the gap between operations) longer than <paramref name="ms"/> for 15 s:
    /// its priority and method, so a UI-thread stall during a carousel drag can be attributed.</summary>
    private void DebugDispatcherWatch(int ms)
    {
        if (_dispWatchOn) return;
        _dispWatchOn = true;
        var hooks = Dispatcher.Hooks;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var started = new Dictionary<DispatcherOperation, double>();
        var posted = new Dictionary<DispatcherOperation, double>();
        var waits = new Dictionary<string, (int N, double Max, double Sum, int Over10)>();
        double lastEnd = 0;
        var lines = new List<string>();
        string NameOf(DispatcherOperation op)
        {
            try
            {
                var f = typeof(DispatcherOperation).GetField("_method", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                if (f?.GetValue(op) is Delegate d) return $"{d.Method.DeclaringType?.Name}.{d.Method.Name}" + (d.Target is { } t ? $" [{t.GetType().Name}]" : "");
            }
            catch { }
            return "?";
        }
        DispatcherHookEventHandler onPost = (_, e) => posted[e.Operation] = clock.Elapsed.TotalMilliseconds;
        DispatcherHookEventHandler onStart = (_, e) =>
        {
            double now = clock.Elapsed.TotalMilliseconds; if (lastEnd > 0 && now - lastEnd > ms) lines.Add($"{now:0}:idle-gap {now - lastEnd:0.0}ms"); started[e.Operation] = now;
            if (posted.Remove(e.Operation, out var tp))
            {
                string k = $"{NameOf(e.Operation)}@{e.Operation.Priority}"; double w = now - tp;
                var c = waits.GetValueOrDefault(k); waits[k] = (c.N + 1, Math.Max(c.Max, w), c.Sum + w, c.Over10 + (w > 10 ? 1 : 0));
                if (w > 12 && lines.Count < 400) lines.Add($"{tp:0}:WAIT {k} {w:0.0}ms");
            }
        };
        DispatcherHookEventHandler onDone = (_, e) =>
        {
            double now = clock.Elapsed.TotalMilliseconds; lastEnd = now;
            if (started.Remove(e.Operation, out var t0) && now - t0 > ms) lines.Add($"{t0:0}:{e.Operation.Priority} {NameOf(e.Operation)} {now - t0:0.0}ms");
        };
        hooks.OperationPosted += onPost; hooks.OperationStarted += onStart; hooks.OperationCompleted += onDone;
        Log.Info($"Debug dispwatch: on for 15 s (operations over {ms} ms)");
        var stop = new DispatcherTimer(TimeSpan.FromSeconds(15), DispatcherPriority.Normal, (s, _) =>
        {
            ((DispatcherTimer)s!).Stop();
            hooks.OperationPosted -= onPost; hooks.OperationStarted -= onStart; hooks.OperationCompleted -= onDone; _dispWatchOn = false;
            Log.Info($"Debug dispwatch: {lines.Count} long — {string.Join(" | ", lines.Where(l => !l.Contains("idle-gap")).Take(200))}");
            Log.Info($"Debug dispwatch waits: {string.Join(" | ", waits.OrderByDescending(w => w.Value.N).Take(25).Select(w => $"{w.Key} n{w.Value.N} avg {w.Value.Sum / w.Value.N:0.0} max {w.Value.Max:0.0} >10ms {w.Value.Over10}"))}");
        }, Dispatcher);
        stop.Start();
    }

    /// <summary>v1.64 verification: the visible layers of TV Mode, bottom to top (TvRoot's children), and the open-state flags.</summary>
    private string DebugLayers()
    {
        var shown = TvRoot.Children.OfType<FrameworkElement>().Where(e => e.Visibility == System.Windows.Visibility.Visible && e.ActualWidth > 0)
            .Select(e => e.Name is { Length: > 0 } n ? n : System.Windows.Automation.AutomationProperties.GetName(e) is { Length: > 0 } an ? an : e.GetType().Name);
        string order = _panel is { } pp && pp.Root.Parent is System.Windows.Controls.Panel ph && ReferenceEquals(ph, TvSheet.Parent) ? (ph.Children.IndexOf(pp.Root) < ph.Children.IndexOf(TvSheet) ? "panel under sheet" : "panel OVER sheet") : _panel is not null ? "panel OVER sheet (other parent)" : "no panel";
        return $"{order}; visible [{string.Join(" < ", shown)}]; sheet {(TvSheetOpen ? $"open '{_tvSheetName}'" : "closed")}; panel {(PanelOpen ? _panel!.Name : "closed")}; dd {TvDdOpen}; tvdetails {TvDetailsOpen}; gsdetails {GsDetailsOpen}; menu {GameMenuOpen}; osk {OskOpen}; media {MediaOpen}; focus {PadNavigator.DescribeFocus(this)}";
    }

    /// <summary>v1.64 verification: the Details page's title and its title card (the rail card's poster: image or the title text).</summary>
    private string DebugDdInfo()
    {
        if (!TvDdOpen || DdRow is not { } r) return "closed";
        var card = TvDdRail.Children.OfType<System.Windows.Controls.Panel>().ElementAtOrDefault(_ddIndex);
        var img = card is null ? null : DebugImages(card).FirstOrDefault(i => i.Source is not null && i.ActualWidth > 40);
        return $"'{r.Title}' {r.Result.Vn.Id}; head '{TvDdRailHead.Text}'; row cover {(r.Cover is { } c ? $"{c.Width:0}x{c.Height:0}" : "none")}; card {(card is null ? "none" : img is not null ? $"poster image {img.ActualWidth:0}x{img.ActualHeight:0}" : "title text (no picture)")}; saved {r.IsSaved}; crumb '{TvDdCrumb.Text}'";
    }

    private static IEnumerable<System.Windows.Controls.Image> DebugImages(DependencyObject d)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var c = VisualTreeHelper.GetChild(d, i);
            if (c is System.Windows.Controls.Image im) yield return im;
            foreach (var x in DebugImages(c)) yield return x;
        }
    }
}
