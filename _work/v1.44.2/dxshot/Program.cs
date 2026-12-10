// v1.44.2 dxshot: the frames DWM actually sends to ONE display (DXGI Desktop Duplication), saved as PNG at the output's native
// resolution, plus that monitor's DPI. Read-only: no input of any kind.
// usage: dxshot <\.\DISPLAYn> <out.png> [count=1] [intervalMs=0] [postHwnd postCode postAtMs]
//        dxshot dpi   (lists every monitor with its effective DPI)
using System.IO.Compression;
using System.Runtime.InteropServices;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

static class P
{
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(nint v);
    [DllImport("user32.dll")] static extern bool PostMessage(nint h, int msg, nint w, nint l);
    [DllImport("user32.dll")] static extern nint MonitorFromPoint(POINT pt, uint flags);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(nint hmon, int type, out uint x, out uint y);
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }

    static int Main(string[] a)
    {
        SetProcessDpiAwarenessContext(-4);
        using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
        if (a[0] == "dpi")
        {
            for (uint i = 0; factory.EnumAdapters1(i, out var ad).Success; i++)
                for (uint j = 0; ad.EnumOutputs(j, out var o).Success; j++)
                {
                    var r = o.Description.DesktopCoordinates;
                    var hm = MonitorFromPoint(new POINT { X = r.Left + 10, Y = r.Top + 10 }, 2);
                    GetDpiForMonitor(hm, 0, out var dx, out _);
                    Console.WriteLine($"{o.Description.DeviceName} {r.Right - r.Left}x{r.Bottom - r.Top} at {r.Left},{r.Top}: DPI {dx} ({dx / 96.0 * 100:0}%) rotation {o.Description.Rotation}");
                }
            return 0;
        }
        if (a[0] == "settle") return Settle(factory, a[1], a[2], (nint)long.Parse(a[3]), int.Parse(a[4]), a.Length > 5 ? int.Parse(a[5]) : 1500);
        string display = a[0], outPng = a[1];
        int count = a.Length > 2 ? int.Parse(a[2]) : 1, every = a.Length > 3 ? int.Parse(a[3]) : 0;
        nint postH = a.Length > 6 ? (nint)long.Parse(a[4]) : 0; int postCode = a.Length > 6 ? int.Parse(a[5]) : 0, postAt = a.Length > 6 ? int.Parse(a[6]) : 0;
        IDXGIAdapter1? adapter = null; IDXGIOutput? output = null;
        for (uint i = 0; factory.EnumAdapters1(i, out var ad).Success && output is null; i++)
        {
            for (uint j = 0; ad.EnumOutputs(j, out var o).Success; j++)
            {
                if (o.Description.DeviceName.Equals(display, StringComparison.OrdinalIgnoreCase)) { adapter = ad; output = o; break; }
                o.Dispose();
            }
        }
        if (output is null || adapter is null) { Console.Error.WriteLine("output not found"); return 2; }
        D3D11.D3D11CreateDevice(adapter, DriverType.Unknown, DeviceCreationFlags.None, null, out ID3D11Device? device).CheckError();
        using var o1 = output.QueryInterface<IDXGIOutput1>();
        using var dup = o1.DuplicateOutput(device!);
        var ctx = device!.ImmediateContext;
        ID3D11Texture2D? staging = null;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        bool posted = postH == 0;
        int saved = 0; long lastSave = -100000; bool first = true;
        var pending = new List<(string, byte[], int, int, long, string)>(); // frames are encoded after the run (PNG at 4K takes ~100 ms)
        while (saved < count && sw.ElapsedMilliseconds < 20000 + count * Math.Max(every, 50))
        {
            if (!posted && sw.ElapsedMilliseconds >= postAt) { PostMessage(postH, 0x8054, postCode, 0); posted = true; }
            var r = dup.AcquireNextFrame(first ? 500u : 30u, out var info, out var res);
            if (r.Failure && !first) { if (sw.ElapsedMilliseconds - lastSave >= every && saved > 0 && every > 0) { } continue; }
            if (r.Failure) { first = false; continue; }
            first = false;
            using (res)
            {
                if (info.LastPresentTime == 0 && saved > 0) { dup.ReleaseFrame(); continue; }
                using var tex = res!.QueryInterface<ID3D11Texture2D>();
                var d = tex.Description;
                staging ??= device.CreateTexture2D(new Texture2DDescription { Width = d.Width, Height = d.Height, MipLevels = 1, ArraySize = 1, Format = d.Format, SampleDescription = new(1, 0), Usage = ResourceUsage.Staging, CPUAccessFlags = CpuAccessFlags.Read });
                if (sw.ElapsedMilliseconds - lastSave >= every)
                {
                    ctx.CopyResource(staging, tex);
                    var map = ctx.Map(staging, 0, MapMode.Read);
                    int w = (int)d.Width, h = (int)d.Height;
                    var px = new byte[w * h * 4];
                    for (int y = 0; y < h; y++) Marshal.Copy(map.DataPointer + y * (int)map.RowPitch, px, y * w * 4, w * 4);
                    ctx.Unmap(staging, 0);
                    string path = count == 1 ? outPng : outPng.Replace(".png", $"-{saved:00}.png");
                    pending.Add((path, px, w, h, sw.ElapsedMilliseconds, $"{d.Format}"));
                    saved++; lastSave = sw.ElapsedMilliseconds;
                }
            }
            dup.ReleaseFrame();
        }
        foreach (var (path, px, w, h, ms, fmt) in pending) { WritePng(path, px, w, h); Console.WriteLine($"{path} {w}x{h} {fmt} at {ms} ms"); }
        return saved > 0 ? 0 : 3;
    }

    /// <summary>dxshot settle DISPLAY out.png hwnd navCode settleMs: posts the command, then saves the LAST frame shown within settleMs
    /// (the state once it has settled). navCode -1 = post nothing (some other change is expected).</summary>
    static int Settle(IDXGIFactory1 factory, string display, string outPng, nint hwnd, int code, int settleMs)
    {
        IDXGIAdapter1? adapter = null; IDXGIOutput? output = null;
        for (uint i = 0; factory.EnumAdapters1(i, out var ad).Success && output is null; i++)
            for (uint j = 0; ad.EnumOutputs(j, out var o).Success; j++)
            { if (o.Description.DeviceName.Equals(display, StringComparison.OrdinalIgnoreCase)) { adapter = ad; output = o; break; } o.Dispose(); }
        if (output is null || adapter is null) { Console.Error.WriteLine("output not found"); return 2; }
        D3D11.D3D11CreateDevice(adapter, DriverType.Unknown, DeviceCreationFlags.None, null, out ID3D11Device? device).CheckError();
        using var o1 = output.QueryInterface<IDXGIOutput1>();
        using var dup = o1.DuplicateOutput(device!);
        var ctx = device!.ImmediateContext;
        ID3D11Texture2D? staging = null; int w = 0, h = 0; int frames = 0;
        // drop what is pending (the first, imageless frame), then post
        if (dup.AcquireNextFrame(200, out _, out var r0).Success) { r0?.Dispose(); dup.ReleaseFrame(); }
        if (code >= 0) PostMessage(hwnd, 0x8054, code, 0);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < settleMs)
        {
            if (dup.AcquireNextFrame(50, out var info, out var res).Failure) continue;
            using (res)
            {
                if (info.LastPresentTime != 0)
                {
                    using var tex = res!.QueryInterface<ID3D11Texture2D>();
                    var d = tex.Description; w = (int)d.Width; h = (int)d.Height;
                    staging ??= device.CreateTexture2D(new Texture2DDescription { Width = d.Width, Height = d.Height, MipLevels = 1, ArraySize = 1, Format = d.Format, SampleDescription = new(1, 0), Usage = ResourceUsage.Staging, CPUAccessFlags = CpuAccessFlags.Read });
                    ctx.CopyResource(staging, tex); frames++;
                }
            }
            dup.ReleaseFrame();
        }
        if (staging is null) { Console.Error.WriteLine("no frame after the command"); return 3; }
        var map = ctx.Map(staging, 0, MapMode.Read);
        var px = new byte[w * h * 4];
        for (int y = 0; y < h; y++) Marshal.Copy(map.DataPointer + y * (int)map.RowPitch, px, y * w * 4, w * 4);
        ctx.Unmap(staging, 0);
        WritePng(outPng, px, w, h);
        Console.WriteLine($"{outPng} {w}x{h}: last of {frames} frame(s) within {settleMs} ms");
        return 0;
    }

    static void WritePng(string path, byte[] bgra, int w, int h)
    {
        var raw = new byte[(w * 3 + 1) * h];
        for (int y = 0; y < h; y++)
        {
            int o = y * (w * 3 + 1); raw[o] = 0;
            for (int x = 0; x < w; x++) { int s = (y * w + x) * 4, t = o + 1 + x * 3; raw[t] = bgra[s + 2]; raw[t + 1] = bgra[s + 1]; raw[t + 2] = bgra[s]; }
        }
        using var fs = File.Create(path);
        fs.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        void Chunk(string type, byte[] data)
        {
            var len = BitConverter.GetBytes(data.Length); Array.Reverse(len); fs.Write(len);
            var td = System.Text.Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
            fs.Write(td);
            var crc = BitConverter.GetBytes(System.IO.Hashing.Crc32.HashToUInt32(td)); Array.Reverse(crc); fs.Write(crc);
        }
        var ihdr = new byte[13];
        void Be(int v, int at) { ihdr[at] = (byte)(v >> 24); ihdr[at + 1] = (byte)(v >> 16); ihdr[at + 2] = (byte)(v >> 8); ihdr[at + 3] = (byte)v; }
        Be(w, 0); Be(h, 4); ihdr[8] = 8; ihdr[9] = 2;
        Chunk("IHDR", ihdr);
        using (var ms = new MemoryStream())
        {
            using (var z = new ZLibStream(ms, CompressionLevel.Fastest, true)) z.Write(raw);
            Chunk("IDAT", ms.ToArray());
        }
        Chunk("IEND", []);
    }
}
