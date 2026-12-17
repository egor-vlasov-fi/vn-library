using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VNLibrary.Core;
using VNLibrary.Services;

namespace VNLibrary;

/// <summary>v1.62 verification hooks (DebugHooks builds only reach them through the test window's WM_COPYDATA).</summary>
public partial class MainWindow
{
    /// <summary>The overlay as a frame would show it: closed (Details uncovered) / hub / trailer (video, fullscreen) / news.</summary>
    private string DescribeMedia()
    {
        if (_media is null || !MediaOpen) return $"closed (Details {(TvDetailsOpen ? "open" : GsDetailsOpen ? "Game Details open" : TvDdOpen ? "Want/Discover Details open" : "closed")})";
        string content = _mContent?.Child switch { null => "none", ScrollViewer sv when ReferenceEquals(sv, _mNewsScroll) => "article", ScrollViewer => "page", TextBlock => "message", var o => o.GetType().Name };
        return $"open {_mediaKind}{(_mFullscreen ? " fullscreen" : "")}; content {content}; video {(_mVideo?.Child is null ? "none" : "shown")}; header {(_mHeader!.Visibility == Visibility.Visible ? "on" : "off")}; "
            + $"stash {(_hubStash is null ? "none" : _hubStash.Opener)}; focus {PadNavigator.DescribeFocus(this)}";
    }

    /// <summary>Every rendered frame for <paramref name="ms"/>: the overlay state when it changes, and how many frames showed Details
    /// uncovered while Trailer &amp; news was still meant to be up (the B flash).</summary>
    private void DebugMediaWatch(int ms)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        int frames = 0, exposed = 0, blank = 0; string last = "";
        bool sawHub = false;
        void OnFrame(object? s, EventArgs e)
        {
            frames++;
            string state = !MediaOpen ? "closed" : $"{_mediaKind}{(_mFullscreen ? "/full" : "")}{(_mContent?.Child is null && _mVideo?.Child is null ? "/EMPTY" : "")}";
            if (state.EndsWith("/EMPTY", StringComparison.Ordinal)) blank++;
            if (state == "hub") sawHub = true;
            if (state != last)
            {
                // closed between two overlay states = Details was presented in between
                if (last is not "" and not "closed" && state == "closed") exposed++;
                if (last == "closed" && state != "closed" && exposed > 0) Log.Info($"Debug mediawatch: overlay came back after a closed frame (flash)");
                Log.Info($"Debug mediawatch +{sw.ElapsedMilliseconds} ms frame {frames}: {state}");
                last = state;
            }
            if (sw.ElapsedMilliseconds < ms) return;
            CompositionTarget.Rendering -= OnFrame;
            Log.Info($"Debug mediawatch done: {frames} frames, {blank} empty overlay frame(s), hub seen {sawHub}, final {last}");
        }
        CompositionTarget.Rendering += OnFrame;
        Log.Info($"Debug mediawatch: watching {ms} ms");
    }

    /// <summary>"path|frames": each rendered frame of the window (laid out as it will be drawn), a quarter size, saved as path-NN.png.</summary>
    private void DebugFrameRecord(string arg)
    {
        var parts = arg.Split('|');
        string basePath = parts[0];
        int count = parts.Length > 1 && int.TryParse(parts[1], out var c) ? Math.Clamp(c, 1, 90) : 30;
        var root = (FrameworkElement)Content;
        var frames = new List<(long Ms, string State, RenderTargetBitmap Bmp)>();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        TimeSpan lastT = TimeSpan.Zero;
        void OnFrame(object? s, EventArgs e)
        {
            if (e is RenderingEventArgs re) { if (re.RenderingTime == lastT) return; lastT = re.RenderingTime; }
            root.UpdateLayout();
            int w = (int)(root.ActualWidth / 3), h = (int)(root.ActualHeight / 3);
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen()) dc.DrawRectangle(new VisualBrush(root), null, new Rect(0, 0, w, h));
            var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(dv);
            frames.Add((sw.ElapsedMilliseconds, MediaOpen ? $"{_mediaKind}{(_mFullscreen ? "/full" : "")}{(_mVideo?.Child is null ? "" : "+video")}" : "closed", bmp));
            if (frames.Count < count) return;
            CompositionTarget.Rendering -= OnFrame;
            for (int k = 0; k < frames.Count; k++)
            {
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(frames[k].Bmp));
                using var fs = System.IO.File.Create(basePath.Replace(".png", $"-{k:00}.png"));
                enc.Save(fs);
            }
            Log.Info($"Debug framerec: {frames.Count} frames: {string.Join(", ", frames.Select((f, i) => $"{i}@{f.Ms}ms {f.State}"))}");
        }
        CompositionTarget.Rendering += OnFrame;
    }

    /// <summary>The open overlay: its field, chips, rows (tag, name, item status) and focus.</summary>
    private string DescribePanel()
    {
        if (_panel is not { } p || !PanelOpen) return "closed";
        var rows = p.List.Children.OfType<Button>().Select(b => $"[{b.Tag}] {System.Windows.Automation.AutomationProperties.GetName(b)}{(System.Windows.Automation.AutomationProperties.GetItemStatus(b) is { Length: > 0 } st ? $" ({st})" : "")}");
        var chips = p.Chips.Children.OfType<Button>().Select(b => $"{b.Content}{(System.Windows.Automation.AutomationProperties.GetItemStatus(b) == "selected" ? "*" : "")}");
        var foot = p.Buttons.Children.OfType<Button>().Select(b => $"{System.Windows.Automation.AutomationProperties.GetName(b)}{(b.IsEnabled ? "" : " (off)")}");
        var head = p.Head.Children.OfType<Button>().Select(b => $"{b.Content}{(System.Windows.Automation.AutomationProperties.GetItemStatus(b) == "selected" ? "*" : "")}"); // v1.64 destination
        int fi = PadNavigator.FocusOf(this) is Button fr ? p.List.Children.OfType<Button>().ToList().IndexOf(fr) : -1;
        return $"{p.Name}; sub '{p.Sub.Text}' head [{string.Join(" | ", head)}]; scroll {p.Scroll.VerticalOffset:0}; focus row #{fi + 1}; field '{p.Box.Text}'; chips [{string.Join(" | ", chips)}]; status '{p.Status.Text}'; {p.List.Children.OfType<Button>().Count()} row(s): {string.Join(" || ", rows.Take(14))}; footer [{string.Join(" | ", foot)}]; result '{p.Result.Text}'; focus {PadNavigator.DescribeFocus(this)}";
    }
}
