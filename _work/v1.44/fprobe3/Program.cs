// v1.38.3 frame probe 2: like v1.38.2's fprobe (DXGI Desktop Duplication of ONE output: every frame DWM put on that display,
// with its present QPC; posts VN Library's nav hook WM_APP+0x54 at scripted times), plus the CONTENT of each frame: the
// desktop image is reduced on the GPU (mip chain) to a small grey image and stored, so the analysis can tell frames that
// actually changed (distinct frames) from re-presents, and how far the picture moved between them.
// usage: fprobe2 <\\.\DISPLAYn> <hwnd> <out.csv> <script> [mip=4]    script = "code@ms,...,end@ms"   (writes out.csv + out.bin)
//        fprobe2 analyze <out.csv> <hz> <x,y,w,h in output pixels> [labels: 9=open,5=back,3=next,2=prev] [window ms]
using System.Diagnostics;
using System.Runtime.InteropServices;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

static class P
{
    [DllImport("user32.dll")] static extern bool PostMessage(nint h, int msg, nint w, nint l);
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(nint v);
    [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint p);
    [DllImport("user32.dll")] static extern nint SendMessageTimeout(nint h, int msg, nint w, nint l, int flags, int timeout, out nint res);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern nint SendMessage(nint h, int msg, nint w, ref CDS l);
    [StructLayout(LayoutKind.Sequential)] struct CDS { public nint dwData; public int cbData; public nint lpData; }
    static void CopyData(nint h, string text)
    {
        var c = new CDS { dwData = 4, cbData = text.Length * 2, lpData = Marshal.StringToHGlobalUni(text) };
        try { SendMessage(h, 0x4A, 0, ref c); } finally { Marshal.FreeHGlobal(c.lpData); }
    }

    static int Main(string[] a)
    {
        SetProcessDpiAwarenessContext(-4);
        if (a[0] == "analyze") return Analyze(a);
        timeBeginPeriod(1);
        string display = a[0]; nint hwnd = (nint)long.Parse(a[1]); string outCsv = a[2];
        int mip = a.Length > 4 ? int.Parse(a[4]) : 3; bool crop = !(a.Length > 5 && a[5] == "full"); // v1.38.3 default: the central half (4x less GPU work per frame)
        var steps = a[3].Split('|').Select(s => (Cmd: s[..s.LastIndexOf('@')], At: double.Parse(s[(s.LastIndexOf('@') + 1)..]))).OrderBy(x => x.At).ToList();
        using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
        IDXGIAdapter1? adapter = null; IDXGIOutput? output = null;
        for (uint i = 0; factory.EnumAdapters1(i, out var ad).Success; i++)
        {
            for (uint j = 0; ad.EnumOutputs(j, out var o).Success; j++)
            {
                if (o.Description.DeviceName.Equals(display, StringComparison.OrdinalIgnoreCase)) { adapter = ad; output = o; break; }
                o.Dispose();
            }
            if (output is not null) break;
            ad.Dispose();
        }
        if (output is null || adapter is null) { Console.Error.WriteLine("output not found"); return 2; }
        D3D11.D3D11CreateDevice(adapter, DriverType.Unknown, DeviceCreationFlags.None, null, out ID3D11Device? device).CheckError();
        var ctx = device!.ImmediateContext;
        using var o1 = output.QueryInterface<IDXGIOutput1>();
        using var dup = o1.DuplicateOutput(device);
        var dc = output.Description.DesktopCoordinates;
        uint FW = (uint)(dc.Right - dc.Left), FH = (uint)(dc.Bottom - dc.Top);
        uint W = crop ? FW / 2 : FW, H = crop ? FH / 2 : FH, OX = crop ? FW / 4 : 0, OY = crop ? FH / 4 : 0;
        var mipTex = device.CreateTexture2D(new Texture2DDescription
        {
            Width = W, Height = H, MipLevels = 0, ArraySize = 1, Format = Format.B8G8R8A8_UNorm, SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Default, BindFlags = BindFlags.RenderTarget | BindFlags.ShaderResource, MiscFlags = ResourceOptionFlags.GenerateMips,
        });
        var srv = device.CreateShaderResourceView(mipTex);
        uint mw = Math.Max(1, W >> mip), mh = Math.Max(1, H >> mip);
        const int Ring = 8;
        var staging = Enumerable.Range(0, Ring).Select(_ => device.CreateTexture2D(new Texture2DDescription
        {
            Width = mw, Height = mh, MipLevels = 1, ArraySize = 1, Format = Format.B8G8R8A8_UNorm, SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Staging, CPUAccessFlags = CpuAccessFlags.Read,
        })).ToArray();
        uint mipLevels = mipTex.Description.MipLevels;
        var frames = new List<string>();
        var events = new List<string>();
        var grey = new List<byte[]>();
        var pending = new Queue<int>(); // ring slots copied, not yet read
        double freq = Stopwatch.Frequency;
        long t0 = Stopwatch.GetTimestamp();
        double Ms(long q) => (q - t0) * 1000.0 / freq;
        int next = 0, slot = 0; double end = steps.Last().At;
        // v1.44: UI-thread ping (a sent WM_NULL is answered only when the app's UI thread pumps messages): every ~4 ms
        var pings = new System.Collections.Concurrent.ConcurrentQueue<string>();
        bool stop = false;
        var pt = new Thread(() =>
        {
            while (!Volatile.Read(ref stop))
            {
                long a0 = Stopwatch.GetTimestamp();
                SendMessageTimeout(hwnd, 0, 0, 0, 0x0002 /*ABORTIFHUNG*/, 3000, out _);
                long a1 = Stopwatch.GetTimestamp();
                pings.Enqueue($"P,{Ms(a0):0.000},{(a1 - a0) * 1000.0 / freq:0.000}");
                while ((Stopwatch.GetTimestamp() - a0) * 1000.0 / freq < 4) Thread.Sleep(1);
            }
        }) { IsBackground = true, Priority = ThreadPriority.AboveNormal };
        pt.Start();
        unsafe void ReadOne()
        {
            int s = pending.Dequeue();
            var m = ctx.Map(staging[s], 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
            var g = new byte[mw * mh];
            byte* p = (byte*)m.DataPointer;
            for (int y = 0; y < mh; y++) { byte* r = p + y * m.RowPitch; for (int x = 0; x < mw; x++) { byte* px = r + x * 4; g[y * mw + x] = (byte)((px[0] * 29 + px[1] * 150 + px[2] * 77) >> 8); } }
            ctx.Unmap(staging[s], 0);
            grey.Add(g);
        }
        while (true)
        {
            double now = Ms(Stopwatch.GetTimestamp());
            while (next < steps.Count && steps[next].At <= now)
            {
                var s = steps[next++];
                if (s.Cmd.StartsWith("c:")) { CopyData(hwnd, s.Cmd[2..]); events.Add($"C,{Ms(Stopwatch.GetTimestamp()):0.000},{s.Cmd[2..]}"); }
                else if (s.Cmd != "end") { PostMessage(hwnd, 0x8054, int.Parse(s.Cmd), 0); events.Add($"E,{Ms(Stopwatch.GetTimestamp()):0.000},{s.Cmd}"); }
            }
            if (now > end) break;
            double wait = next < steps.Count ? steps[next].At - now : 50;
            uint timeout = (uint)Math.Clamp(wait, 1, 50);
            var r = dup.AcquireNextFrame(timeout, out var info, out var res);
            if (r.Code == Vortice.DXGI.ResultCode.WaitTimeout.Code) continue;
            if (r.Failure) { events.Add($"X,{now:0.000},{r.Code:X}"); Thread.Sleep(5); continue; }
            if (info.LastPresentTime != 0 && res is not null)
            {
                double area = -1;
                if (info.TotalMetadataBufferSize > 0)
                {
                    var rects = new Vortice.RawRect[info.TotalMetadataBufferSize / 16 + 1];
                    if (dup.GetFrameDirtyRects((uint)(rects.Length * 16), rects, out uint used).Success)
                    { double sum = 0; for (int k = 0; k < used / 16; k++) sum += (double)(rects[k].Right - rects[k].Left) * (rects[k].Bottom - rects[k].Top); area = sum / ((double)FW * FH); }
                }
                using (var tex = res.QueryInterface<ID3D11Texture2D>())
                {
                    ctx.CopySubresourceRegion(mipTex, 0, 0, 0, 0, tex, 0, new Vortice.Mathematics.Box((int)OX, (int)OY, 0, (int)(OX + W), (int)(OY + H), 1));
                }
                ctx.GenerateMips(srv);
                if (pending.Count == Ring) ReadOne();
                ctx.CopySubresourceRegion(staging[slot], 0, 0, 0, 0, mipTex, (uint)mip, null);
                pending.Enqueue(slot); slot = (slot + 1) % Ring;
                if (pending.Count > 4) ReadOne(); // read 4 frames behind: the copy is done by then, no stall
                frames.Add($"F,{Ms(info.LastPresentTime):0.000},{info.AccumulatedFrames},{area:0.000}");
            }
            res?.Dispose();
            dup.ReleaseFrame();
        }
        while (pending.Count > 0) ReadOne();
        Volatile.Write(ref stop, true); pt.Join(4000);
        File.WriteAllLines(outCsv, events.Concat(frames).Concat(pings).Append($"M,{W},{H},{mw},{mh},{mip},{OX},{OY}"));
        using (var fs = File.Create(Path.ChangeExtension(outCsv, ".bin"))) foreach (var g in grey) fs.Write(g);
        Console.WriteLine($"{frames.Count} frames ({grey.Count} images {mw}x{mh}), {events.Count} events on {display} ({dc})");
        return 0;
    }

    // ---------- analysis ----------
    // Per event: frames in [t, t+window]; a frame is DISTINCT when its image (inside the app rect) differs from the previous
    // distinct one (mean abs diff > eps). Reports the intervals between distinct frames (in ms and in display periods), the
    // step size of each (how much of the total change happened in that frame) and stalls.
    static int Analyze(string[] a)
    {
        string csv = a[1]; double hz = double.Parse(a[2]); var rc = a[3].Split(',').Select(int.Parse).ToArray();
        var labels = new Dictionary<string, string> { ["9"] = "open", ["5"] = "back", ["3"] = "next", ["2"] = "prev", ["4"] = "A" };
        string[]? seq = a.Length > 4 && a[4].StartsWith("seq:") ? a[4][4..].Split(',') : null; // v1.44 one label per press, in order ("-" = skip)
        if (seq is null && a.Length > 4 && a[4] != "-") foreach (var kv in a[4].Split(',')) { var p = kv.Split('='); labels[p[0]] = p[1]; }
        double winMs = a.Length > 5 ? double.Parse(a[5]) : 750;
        bool verbose = a.Length > 6 && a[6] == "v";
        double period = 1000.0 / hz;
        var lines = File.ReadAllLines(csv);
        var m = lines.Last(l => l.StartsWith("M,")).Split(',').Skip(1).Select(int.Parse).ToArray();
        int W = m[0], mw = m[2], mh = m[3]; double f = (double)mw / W; int ox = m.Length > 5 ? m[5] : 0, oy = m.Length > 6 ? m[6] : 0;
        rc[0] -= ox; rc[1] -= oy;
        int x0 = Math.Max(0, (int)(rc[0] * f)), y0 = Math.Max(0, (int)(rc[1] * f)), x1 = Math.Min(mw, (int)((rc[0] + rc[2]) * f)), y1 = Math.Min(mh, (int)((rc[1] + rc[3]) * f));
        var ev = lines.Where(l => l.StartsWith("E,")).Select(l => l.Split(',')).Select(p => (T: double.Parse(p[1]), C: p[2])).ToList();
        var ft = lines.Where(l => l.StartsWith("F,")).Select(l => double.Parse(l.Split(',')[1])).ToList();
        var fa = lines.Where(l => l.StartsWith("F,")).Select(l => int.Parse(l.Split(',')[2])).ToList(); // AccumulatedFrames: >1 = the probe missed presents
        var bin = File.ReadAllBytes(Path.ChangeExtension(csv, ".bin"));
        var pg = lines.Where(l => l.StartsWith("P,")).Select(l => l.Split(',')).Select(p => (T: double.Parse(p[1]), L: double.Parse(p[2]))).ToList();
        // UI thread for one event: worst wait for a sent message in [t, t+win]; "ready" = when the last wait >= 20 ms ended
        // (a press after that is handled within ~20 ms); n>=33 = waits of two 60 Hz frames or more
        (double max, double ready, int n33) Ui(double t, double win)
        {
            var w = pg.Where(p => p.T + p.L >= t && p.T <= t + win).ToList();
            if (w.Count == 0) return (-1, -1, 0);
            var slow = w.Where(p => p.L >= 20).ToList();
            return (w.Max(p => p.L), slow.Count == 0 ? 0 : slow.Max(p => p.T + p.L) - t, w.Count(p => p.L >= 33));
        }
        int n = Math.Min(ft.Count, bin.Length / (mw * mh));
        byte[] Img(int i) => bin.AsSpan(i * mw * mh, mw * mh).ToArray();
        double Diff(byte[] p, byte[] q) { long s = 0; for (int y = y0; y < y1; y++) for (int x = x0; x < x1; x++) s += Math.Abs(p[y * mw + x] - q[y * mw + x]); return (double)s / ((x1 - x0) * (y1 - y0)); }
        var order = Enumerable.Range(0, n).OrderBy(i => ft[i]).ToList();
        const double eps = 0.02;
        var summary = new Dictionary<string, List<(double fps, double med, double p95, double max, int stalls, int frames, double first, double span, double unevenSteps, double cfps, double cmax, int cst, double ui, double ready, int g33)>>();
        int idx = 0;
        int evi = -1;
        double winAll = winMs;
        foreach (var (t, c) in ev)
        {
            evi++;
            string? name;
            if (seq is not null) { name = evi < seq.Length ? seq[evi] : null; if (name is null or "-") continue; }
            else if (!labels.TryGetValue(c, out name)) continue;
            idx++;
            winMs = evi + 1 < ev.Count ? Math.Min(winAll, ev[evi + 1].T - t) : winAll; // v1.44 a window never runs into the next press
            var fs = order.Where(i => ft[i] >= t - 0.5 && ft[i] <= t + winMs).ToList();
            // reference: the last frame before the event
            int before = order.LastOrDefault(i => ft[i] < t, -1);
            int missed = fs.Count(i => fa[i] > 1);
            var ui = Ui(t, winMs);
            if (fs.Count < 2 || before < 0) { Console.WriteLine($"{name,-5} #{idx}: {fs.Count} frames | UI max {ui.max:0} ready {ui.ready:0}"); continue; }
            var distinct = new List<(double T, double Step)>();
            var prev = Img(before);
            var endImg = Img(fs.Last());
            foreach (var i in fs)
            {
                var im = Img(i); double d = Diff(prev, im);
                if (d > eps) { distinct.Add((ft[i], d)); prev = im; }
            }
            if (distinct.Count < 2)
            {
                double f1 = distinct.Count == 1 ? distinct[0].T - t : -1;
                Console.WriteLine($"{name,-5} #{idx}: {distinct.Count} distinct frames, first {f1:0.0} ms | UI max {ui.max:0} ready {ui.ready:0}");
                if (!summary.TryGetValue(name, out var l1)) summary[name] = l1 = new();
                if (distinct.Count == 1 && missed == 0) l1.Add((0, 0, 0, 0, 0, 1, f1, 0, 0, 0, 0, 0, ui.max, ui.ready, 0));
                continue;
            }
            // the motion: from the first distinct frame to the last one with a meaningful step (ignore a late lone update
            // after the transition ends, e.g. a picture arriving)
            double total = distinct.Sum(x => x.Step);
            var gaps = distinct.Zip(distinct.Skip(1), (p, q) => q.T - p.T).ToList();
            var sorted = gaps.OrderBy(x => x).ToList();
            double med = sorted[sorted.Count / 2], p95 = sorted[Math.Max(0, (int)Math.Ceiling(sorted.Count * 0.95) - 1)], max = sorted.Last();
            double span = distinct.Last().T - distinct[0].T;
            double fps = gaps.Count / span * 1000;
            int stalls = gaps.Count(g => g > period * 1.5);
            var hist = new SortedDictionary<int, int>();
            foreach (var g in gaps) { int k = Math.Max(1, (int)Math.Round(g / period)); hist[k] = hist.GetValueOrDefault(k) + 1; }
            // uneven steps: step size relative to the neighbours' average (a frame that carries 2x the motion of its neighbours
            // = skipped animation time even if the present interval looks regular)
            int uneven = 0;
            for (int k = 1; k < distinct.Count - 1; k++) { double nb = (distinct[k - 1].Step + distinct[k + 1].Step) / 2; if (nb > 0.2 && distinct[k].Step > 1.8 * nb) uneven++; }
            string hs = string.Join(" ", hist.Select(kv => $"{kv.Key}v:{kv.Value}"));
            // the motion core: from 1 % to 97 % of the total change (the tail of an ease or a late faint fade is left out)
            double cum = 0; int c0 = -1, c1 = -1;
            for (int k = 0; k < distinct.Count; k++) { cum += distinct[k].Step; if (c0 < 0 && cum >= total * 0.01) c0 = k; if (c1 < 0 && cum >= total * 0.97) c1 = k; }
            var core = Enumerable.Range(Math.Max(1, c0), Math.Max(0, c1 - Math.Max(1, c0) + 1)).Select(k => distinct[k].T - distinct[k - 1].T).ToList();
            double cMax = core.Count > 0 ? core.Max() : 0, cMed = core.Count > 0 ? core.OrderBy(x => x).ElementAt(core.Count / 2) : 0;
            double cFps = core.Count > 0 ? core.Count / core.Sum() * 1000 : 0; int cSt = core.Count(g => g > period * 1.5 && g > 12.5);
            Console.WriteLine($"{name,-5} #{idx,2}: first {distinct[0].T - t,5:0.0} ms | {distinct.Count,3} distinct over {span,4:0} ms = {fps,5:0.0} fps | interval med {med,5:0.0} p95 {p95,5:0.0} max {max,5:0.0} | >1.5p: {stalls,2} | {hs} | step-jumps {uneven} || CORE {core.Count + 1} fr {cFps:0} fps med {cMed:0.0} max {cMax:0.0} gaps>12.5ms&>1.5p {cSt} | gaps>=33 {gaps.Count(g => g >= 33)} | UI max {ui.max:0} ready {ui.ready:0} n33 {ui.n33}{(missed > 0 ? $" !! PROBE MISSED {missed}/{fs.Count} (invalid sample)" : "")}");
            if (verbose) Console.WriteLine("        gaps: " + string.Join(" ", gaps.Select(g => g.ToString("0.0"))) + "\n        steps%: " + string.Join(" ", distinct.Select(x => (x.Step / total * 100).ToString("0.0"))));
            if (!summary.TryGetValue(name, out var l)) summary[name] = l = new();
            if (missed == 0) l.Add((fps, med, p95, max, stalls, distinct.Count, distinct[0].T - t, span, uneven, cFps, cMax, cSt, ui.max, ui.ready, gaps.Count(g => g >= 33))); else Console.WriteLine($"        (left out of SUM: probe missed {missed} presents)");
        }
        // v1.44 every UI-thread stall >= 20 ms in the run, with the press it followed
        var named = ev.Select((e, i) => (e.T, N: seq is not null ? (i < seq.Length ? seq[i] : "?") : labels.GetValueOrDefault(e.C, e.C))).ToList();
        var uiStalls = pg.Where(p => p.L >= 20).ToList();
        Console.WriteLine($"UI stalls >= 20 ms: {uiStalls.Count}" + string.Concat(uiStalls.Select(p => { var e = named.LastOrDefault(x => x.T <= p.T); return Environment.NewLine + $"  at {p.T:0} ms: {p.L:0} ms (after {e.N} +{p.T - e.T:0} ms)"; })));
        foreach (var (name, l) in summary)
            Console.WriteLine($"SUM {name}: n={l.Count} fps {string.Join("/", l.Select(x => x.fps.ToString("0")))} | med {string.Join("/", l.Select(x => x.med.ToString("0.0")))} | p95 {string.Join("/", l.Select(x => x.p95.ToString("0.0")))} | max {string.Join("/", l.Select(x => x.max.ToString("0")))} | stalls {string.Join("/", l.Select(x => x.stalls))} || CORE fps {string.Join("/", l.Select(x => x.cfps.ToString("0")))} max {string.Join("/", l.Select(x => x.cmax.ToString("0")))} slow {string.Join("/", l.Select(x => x.cst))} || first {string.Join("/", l.Select(x => x.first.ToString("0")))} | gaps>=33 {string.Join("/", l.Select(x => x.g33))} | UI max {string.Join("/", l.Select(x => x.ui.ToString("0")))} ready {string.Join("/", l.Select(x => x.ready.ToString("0")))}");
        return 0;
    }
}
