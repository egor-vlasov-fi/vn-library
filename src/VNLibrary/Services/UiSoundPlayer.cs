using System.Runtime.InteropServices;
using VNLibrary.Core;
using VNLibrary.Core.Models;

namespace VNLibrary.Services;

/// <summary>
/// v1.28 plays the TV interface cues off the UI thread. One worker thread and a single-slot mailbox: a newer cue replaces one
/// that hasn't started, so fast input never builds a backlog. Buffers are pinned (winmm reads them after PlaySound returns) and
/// kept per cue and volume step. PlaySound plays in VN Library's own audio session: games and Windows volumes are untouched.
/// When there is no audio output PlaySound just fails; that is logged once and everything else carries on.
/// <para>Debug (<c>VNLIBRARY_DEBUG_SOUND</c>): "log" records every dispatched cue without making a sound; "play" records and plays; "gate" records without sound and keeps the real rule (only an active launcher makes sounds).</para>
/// </summary>
public sealed class UiSoundPlayer : IDisposable
{
    private const uint SND_ASYNC = 0x0001, SND_NODEFAULT = 0x0002, SND_MEMORY = 0x0004;
    [DllImport("winmm.dll", EntryPoint = "PlaySoundW", SetLastError = true)] private static extern bool PlaySound(nint sound, nint hmod, uint flags);

    public static readonly string? DebugMode = Environment.GetEnvironmentVariable("VNLIBRARY_DEBUG_SOUND") is { Length: > 0 } m ? m.ToLowerInvariant() : null;
    public static bool DebugSilent => DebugMode is "log" or "gate";

    private readonly Dictionary<(UiCue, int), byte[]> _cache = new();
    private readonly object _gate = new();
    private readonly AutoResetEvent _signal = new(false);
    private readonly Thread _worker;
    private (UiCue Cue, int Volume)? _pending;
    private bool _stop, _disposed, _failedOnce;

    /// <summary>Cues handed to the device (for verification); "failed" when PlaySound refused.</summary>
    public int Played { get; private set; }
    public int Failed { get; private set; }

    public UiSoundPlayer()
    {
        _worker = new Thread(Run) { IsBackground = true, Name = "VN Library interface sounds", Priority = ThreadPriority.AboveNormal };
        _worker.Start();
    }

    /// <summary>Volume rounds to 5% steps (the slider's steps), so at most 21 buffers per cue are ever built.</summary>
    public static int Step(int volume) => (int)Math.Round(Math.Clamp(volume, 0, 100) / 5.0) * 5;

    public void Play(UiCue cue, int volume)
    {
        int v = Step(volume);
        if (v <= 0 || _disposed) return;
        lock (_gate) { _pending = (cue, v); _stop = false; }
        _signal.Set();
    }

    /// <summary>Silence now: whatever is playing stops and a cue that hasn't started is dropped.</summary>
    public void Stop()
    {
        if (_disposed) return;
        lock (_gate) { _pending = null; _stop = true; }
        _signal.Set();
    }

    private void Run()
    {
        while (!_disposed)
        {
            _signal.WaitOne();
            (UiCue Cue, int Volume)? next;
            bool stop;
            lock (_gate) { next = _pending; _pending = null; stop = _stop; _stop = false; }
            try
            {
                if (stop && DebugMode != "log") PlaySound(0, 0, 0);
                if (next is not { } n) continue;
                if (DebugSilent) { Played++; continue; }
                var wav = Buffer(n.Cue, n.Volume);
                bool ok = PlaySound(Marshal.UnsafeAddrOfPinnedArrayElement(wav, 0), 0, SND_ASYNC | SND_MEMORY | SND_NODEFAULT);
                if (ok) Played++;
                else
                {
                    Failed++;
                    if (!_failedOnce) { _failedOnce = true; Log.Warn($"Interface sounds: no audio output (PlaySound failed, error {Marshal.GetLastWin32Error()}); navigation and launching carry on silently"); }
                }
            }
            catch (Exception ex) { Failed++; if (!_failedOnce) { _failedOnce = true; Log.Warn($"Interface sounds unavailable: {ex.Message}"); } }
        }
    }

    /// <summary>A pinned WAV (pinned arrays never move, and cached ones are never freed, so an async play can't read freed memory).</summary>
    private byte[] Buffer(UiCue cue, int volume)
    {
        if (_cache.TryGetValue((cue, volume), out var b)) return b;
        var wav = UiSoundSynth.Wav(cue, volume);
        var pinned = GC.AllocateUninitializedArray<byte>(wav.Length, pinned: true);
        wav.CopyTo(pinned, 0);
        _cache[(cue, volume)] = pinned;
        return pinned;
    }

    public void Dispose()
    {
        if (_disposed) return;
        Stop();
        _disposed = true;
        _signal.Set();
    }
}
