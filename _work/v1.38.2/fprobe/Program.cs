// v1.38.2 frame probe: records every update of ONE monitor's desktop image (DXGI Desktop Duplication: the frames DWM actually
// put on that display, with their present QPC) while posting VN Library's nav hook (WM_APP+0x54) to its window at scripted
// times, so frame cadence and input response line up exactly. No global input; only PostMessage to the given window.
// usage: fprobe <\\.\DISPLAYn> <hwnd> <out.csv> <script>   script = "code@ms,code@ms,...,end@ms" (ms from start)
using System.Diagnostics;
using System.Runtime.InteropServices;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

static class P
{
    [DllImport("user32.dll")] static extern bool PostMessage(nint h, int msg, nint w, nint l);
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(nint v);

    static int Main(string[] a)
    {
        SetProcessDpiAwarenessContext(-4);
        if (a[0] == "list") { using var f0 = DXGI.CreateDXGIFactory1<IDXGIFactory1>(); for (uint i = 0; f0.EnumAdapters1(i, out var ad).Success; i++) { Console.WriteLine($"adapter {i}: {ad.Description1.Description} luid {ad.Description1.Luid} flags {ad.Description1.Flags} vram {ad.Description1.DedicatedVideoMemory / 1048576} MB"); for (uint j = 0; ad.EnumOutputs(j, out var o).Success; j++) { using var o6 = o.QueryInterface<IDXGIOutput6>(); var d1 = o6.Description1; Console.WriteLine($"   output {o.Description.DeviceName} {o.Description.DesktopCoordinates} colorspace {d1.ColorSpace} bits {d1.BitsPerColor} maxnits {d1.MaxLuminance}"); o.Dispose(); } ad.Dispose(); } return 0; }
        string display = a[0]; nint hwnd = (nint)long.Parse(a[1]); string outCsv = a[2];
        var steps = a[3].Split(',').Select(s => s.Split('@')).Select(x => (Cmd: x[0], At: double.Parse(x[1]))).OrderBy(x => x.At).ToList();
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
        using var o1 = output.QueryInterface<IDXGIOutput1>();
        using var dup = o1.DuplicateOutput(device!);
        var frames = new List<string>();
        var events = new List<string>();
        double freq = Stopwatch.Frequency;
        long t0 = Stopwatch.GetTimestamp();
        double Ms(long q) => (q - t0) * 1000.0 / freq;
        int next = 0; double end = steps.Last().At;
        // drain anything pending
        while (true)
        {
            double now = Ms(Stopwatch.GetTimestamp());
            while (next < steps.Count && steps[next].At <= now)
            {
                var s = steps[next++];
                if (s.Cmd != "end") { PostMessage(hwnd, 0x8054, int.Parse(s.Cmd), 0); events.Add($"E,{Ms(Stopwatch.GetTimestamp()):0.000},{s.Cmd}"); }
            }
            if (now > end) break;
            double wait = next < steps.Count ? steps[next].At - now : 50;
            uint timeout = (uint)Math.Clamp(wait, 1, 50);
            var r = dup.AcquireNextFrame(timeout, out var info, out var res);
            if (r.Code == Vortice.DXGI.ResultCode.WaitTimeout.Code) continue;
            if (r.Failure) { events.Add($"X,{now:0.000},{r.Code:X}"); Thread.Sleep(5); continue; }
            if (info.LastPresentTime != 0) { double area = -1; if (info.TotalMetadataBufferSize > 0) { var rects = new Vortice.RawRect[info.TotalMetadataBufferSize / 16 + 1]; if (dup.GetFrameDirtyRects((uint)(rects.Length * 16), rects, out uint used).Success) { double s = 0; for (int k = 0; k < used / 16; k++) s += (double)(rects[k].Right - rects[k].Left) * (rects[k].Bottom - rects[k].Top); area = s / ((double)(output.Description.DesktopCoordinates.Right - output.Description.DesktopCoordinates.Left) * (output.Description.DesktopCoordinates.Bottom - output.Description.DesktopCoordinates.Top)); } } frames.Add($"F,{Ms(info.LastPresentTime):0.000},{info.AccumulatedFrames},{area:0.000}"); }
            res?.Dispose();
            dup.ReleaseFrame();
        }
        File.WriteAllLines(outCsv, events.Concat(frames));
        Console.WriteLine($"{frames.Count} frames, {events.Count} events on {display} ({output.Description.DesktopCoordinates})");
        return 0;
    }
}



