using System.IO;
using System.Runtime.InteropServices;

namespace VNLibrary.Services;

/// <summary>
/// A short, quiet camera-shutter click after a successful VN Library screenshot (v1.7). Synthesised once in memory
/// (about 110 ms, peak well below full scale) and played asynchronously with winmm, so it never blocks or takes focus.
/// </summary>
public static class Shutter
{
    private const uint SND_ASYNC = 0x0001, SND_NODEFAULT = 0x0002, SND_MEMORY = 0x0004;
    [DllImport("winmm.dll", SetLastError = true)] private static extern bool PlaySound(byte[] sound, nint hmod, uint flags);

    private static readonly Lazy<byte[]> Wave = new(Build);

    public static void Play()
    {
        try { PlaySound(Wave.Value, 0, SND_ASYNC | SND_MEMORY | SND_NODEFAULT); }
        catch (Exception ex) { Core.Log.Warn($"Shutter sound failed: {ex.Message}"); }
    }

    /// <summary>Two soft noise clicks (shutter open/close) with fast decay, 22.05 kHz mono 16-bit PCM WAV.</summary>
    private static byte[] Build()
    {
        const int rate = 22050;
        int n = (int)(rate * 0.11);
        var samples = new short[n];
        var rng = new Random(7);
        double lp = 0;
        for (int i = 0; i < n; i++)
        {
            double t = (double)i / rate;
            double env = Math.Exp(-t / 0.010) * 1.0 + (t > 0.055 ? Math.Exp(-(t - 0.055) / 0.008) * 0.6 : 0);
            double noise = rng.NextDouble() * 2 - 1;
            lp += (noise - lp) * 0.35;                  // soften the hiss
            samples[i] = (short)Math.Clamp(lp * env * 0.22 * short.MaxValue, short.MinValue, short.MaxValue);
        }
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        int data = n * 2;
        w.Write("RIFF"u8); w.Write(36 + data); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(data);
        foreach (var s in samples) w.Write(s);
        return ms.ToArray();
    }
}
