namespace VNLibrary.Core.Models;

/// <summary>v1.28 TV Mode interface cues, lowest priority first (one press plays at most one: the highest it asked for).</summary>
public enum UiCue { Navigate = 0, Back = 1, Confirm = 2, Launch = 3 }

/// <summary>
/// v1.28 the original TV Mode interface sounds, synthesised in memory (no sound files): soft sine tones with short attacks and
/// exponential decays, so they read as a quiet console menu at night. Mono 16-bit PCM WAV, 44.1 kHz.
/// <list type="bullet">
/// <item>Navigate: a 30 ms tick (G6 with a faint octave), the quietest.</item>
/// <item>Confirm: two rising notes (E6 → A6), about 0.18 s.</item>
/// <item>Back: two falling, rounder notes (A5 → E5), softer than Confirm.</item>
/// <item>Launch: a C major arpeggio up to C7 with a short shimmering tail, about 0.65 s.</item>
/// </list>
/// </summary>
public static class UiSoundSynth
{
    public const int SampleRate = 44100;

    /// <summary>Peak level of each cue at full volume (fraction of full scale): well below clipping, Navigate the quietest.</summary>
    public static double Peak(UiCue cue) => cue switch
    {
        UiCue.Navigate => 0.16,
        UiCue.Back => 0.22,
        UiCue.Confirm => 0.28,
        _ => 0.30,
    };

    public static int DurationMs(UiCue cue) => cue switch
    {
        UiCue.Navigate => 30,
        UiCue.Back => 160,
        UiCue.Confirm => 180,
        _ => 650,
    };

    /// <summary>Perceived loudness follows the slider better on a curve: 50% ≈ a third of full level. 0 = silent.</summary>
    public static double Gain(int volume) => Math.Pow(Math.Clamp(volume, 0, 100) / 100.0, 1.6);

    /// <summary>The cue's samples at full volume (normalised to <see cref="Peak"/>).</summary>
    public static double[] Render(UiCue cue)
    {
        int n = (int)(SampleRate * DurationMs(cue) / 1000.0);
        var buf = new double[n];
        switch (cue)
        {
            case UiCue.Navigate:
                Note(buf, 0, 1568.0, 0.030, attack: 0.0015, decay: 0.0075, harmonic: 0.22);
                Note(buf, 0, 784.0, 0.030, attack: 0.002, decay: 0.006, harmonic: 0, level: 0.35);
                break;
            case UiCue.Confirm:
                Note(buf, 0.000, 1318.5, 0.090, attack: 0.003, decay: 0.040, harmonic: 0.16);
                Note(buf, 0.055, 1760.0, 0.125, attack: 0.003, decay: 0.050, harmonic: 0.14);
                break;
            case UiCue.Back:
                Note(buf, 0.000, 880.0, 0.090, attack: 0.004, decay: 0.040, harmonic: 0.08);
                Note(buf, 0.050, 659.3, 0.110, attack: 0.004, decay: 0.050, harmonic: 0.06);
                break;
            default:
                Note(buf, 0.000, 1046.5, 0.30, attack: 0.004, decay: 0.090, harmonic: 0.12);
                Note(buf, 0.065, 1318.5, 0.30, attack: 0.004, decay: 0.095, harmonic: 0.12);
                Note(buf, 0.130, 1568.0, 0.32, attack: 0.004, decay: 0.110, harmonic: 0.10);
                Note(buf, 0.195, 2093.0, 0.455, attack: 0.006, decay: 0.150, harmonic: 0.06);
                Note(buf, 0.200, 2099.3, 0.450, attack: 0.020, decay: 0.160, harmonic: 0, level: 0.45); // gentle shimmer (slightly detuned)
                break;
        }
        double max = buf.Max(Math.Abs);
        double k = max > 0 ? Peak(cue) / max : 0;
        int fade = Math.Min(n, SampleRate * 6 / 1000); // the last 6 ms fade to silence: no click at the end
        for (int i = 0; i < n; i++)
        {
            buf[i] *= k;
            int left = n - 1 - i;
            if (left < fade) buf[i] *= left / (double)fade;
        }
        return buf;
    }

    /// <summary>One soft note: sine plus a little second harmonic, a raised-cosine attack and an exponential decay.</summary>
    private static void Note(double[] buf, double start, double freq, double length, double attack, double decay, double harmonic, double level = 1)
    {
        int s0 = (int)(start * SampleRate), len = (int)(length * SampleRate);
        for (int i = 0; i < len && s0 + i < buf.Length; i++)
        {
            double t = (double)i / SampleRate;
            double env = t < attack ? 0.5 - 0.5 * Math.Cos(Math.PI * t / attack) : Math.Exp(-(t - attack) / decay);
            double tail = len - i < SampleRate / 250 ? (len - i) / (SampleRate / 250.0) : 1; // 4 ms release at the note's end
            buf[s0 + i] += level * env * tail * (Math.Sin(2 * Math.PI * freq * t) + harmonic * Math.Sin(4 * Math.PI * freq * t));
        }
    }

    /// <summary>A complete in-memory WAV file of the cue at <paramref name="volume"/> (0–100).</summary>
    public static byte[] Wav(UiCue cue, int volume)
    {
        var samples = Render(cue);
        double g = Gain(volume);
        int data = samples.Length * 2;
        var bytes = new byte[44 + data];
        void Str(int at, string s) { for (int i = 0; i < 4; i++) bytes[at + i] = (byte)s[i]; }
        void I32(int at, int v) => BitConverter.TryWriteBytes(bytes.AsSpan(at, 4), v);
        void I16(int at, short v) => BitConverter.TryWriteBytes(bytes.AsSpan(at, 2), v);
        Str(0, "RIFF"); I32(4, 36 + data); Str(8, "WAVE");
        Str(12, "fmt "); I32(16, 16); I16(20, 1); I16(22, 1); I32(24, SampleRate); I32(28, SampleRate * 2); I16(32, 2); I16(34, 16);
        Str(36, "data"); I32(40, data);
        for (int i = 0; i < samples.Length; i++)
            I16(44 + i * 2, (short)Math.Clamp(Math.Round(samples[i] * g * short.MaxValue), short.MinValue, short.MaxValue));
        return bytes;
    }
}

/// <summary>
/// v1.28 when a requested cue actually plays (pure, clocked by the caller so it is unit-tested).
/// <list type="bullet">
/// <item>Navigate is rate-limited: at most one tick per <see cref="NavGapMs"/>; during a run of fast moves (held D-pad, a
/// flicked stick, quick taps) at most one per <see cref="NavRunGapMs"/>. Dropped ticks are never queued for later.</item>
/// <item>Confirm, Back and Launch always play (an identical cue within <see cref="RepeatMs"/> is the same action), and the
/// ticks that follow wait until they have been heard (<see cref="ProtectMs"/>), so they stay audible while scrolling.</item>
/// </list>
/// </summary>
public sealed class UiSoundGate
{
    public const int NavGapMs = 60, NavRunGapMs = 200, RunWindowMs = 260, RepeatMs = 60;

    private long _lastNavRequest = long.MinValue / 2, _lastNavPlayed = long.MinValue / 2;
    private long _lastCuePlayed = long.MinValue / 2, _protectUntil = long.MinValue / 2;
    private UiCue _lastCue = UiCue.Navigate;

    /// <summary>How long ticks stay quiet after a Confirm / Back / Launch starts (about its audible length).</summary>
    public static int ProtectMs(UiCue cue) => cue switch
    {
        UiCue.Navigate => 0,
        UiCue.Launch => 450,
        _ => 120,
    };

    public bool Decide(UiCue cue, long nowMs)
    {
        if (cue == UiCue.Navigate)
        {
            bool inRun = nowMs - _lastNavRequest < RunWindowMs;
            _lastNavRequest = nowMs;
            if (nowMs < _protectUntil) return false;
            if (nowMs - _lastNavPlayed < (inRun ? NavRunGapMs : NavGapMs)) return false;
            _lastNavPlayed = nowMs;
            return true;
        }
        if (cue == _lastCue && nowMs - _lastCuePlayed < RepeatMs) return false;
        _lastCue = cue;
        _lastCuePlayed = nowMs;
        _protectUntil = nowMs + ProtectMs(cue);
        return true;
    }

    /// <summary>Audio stopped (TV Mode closed, the launcher lost focus): nothing is protected any more.</summary>
    public void Reset() => _protectUntil = long.MinValue / 2;
}

/// <summary>What kind of input a command was, for <see cref="UiCueRules.Classify"/>.</summary>
public enum UiInputKind { Move, Tab, Accept, Back, Menu, Details, Other }

/// <summary>v1.28 what the user sees as "where am I": compared before and after one input.</summary>
/// <param name="Focus">Identity of the focused control (0 = none).</param>
/// <param name="Item">Identity of what it shows (a game, a poster, a tile; 0 = none).</param>
/// <param name="Tab">The TV tab.</param>
/// <param name="Depth">How many layers are open over the page (sheets, menus, Details, a collection opened from its tile…).</param>
/// <param name="Strip">Position of a poster strip that can move without focus moving.</param>
public readonly record struct UiSoundState(int Focus, int Item, int Tab, int Depth, int Strip);

/// <summary>v1.28 the cue an input earns when its own action didn't ask for one (pure).</summary>
public static class UiCueRules
{
    /// <summary>
    /// Back when B (or Y / X toggling their own panel) closed a layer or B returned to the previous tab; Confirm when A / X / Y
    /// opened something or A pressed a control; Navigate when a move, a tab press or B changed what is selected. Nothing when
    /// the selection stayed the same (the end of a row, a refused move).
    /// </summary>
    public static UiCue? Classify(UiInputKind kind, UiSoundState before, UiSoundState after, bool activated)
    {
        bool closed = after.Depth < before.Depth, opened = after.Depth > before.Depth, tab = after.Tab != before.Tab;
        bool moved = after.Focus != before.Focus || after.Item != before.Item || tab || after.Strip != before.Strip;
        switch (kind)
        {
            case UiInputKind.Back:
                if (closed || tab) return UiCue.Back;
                return moved ? UiCue.Navigate : null;
            case UiInputKind.Menu or UiInputKind.Details:
                if (closed) return UiCue.Back;
                if (opened) return UiCue.Confirm;
                return moved ? UiCue.Navigate : null;
            case UiInputKind.Accept:
                if (opened || tab || activated) return UiCue.Confirm;
                return moved ? UiCue.Navigate : null;
            case UiInputKind.Move or UiInputKind.Tab:
                if (closed) return UiCue.Back; // e.g. Left closing a sub-menu
                return moved ? UiCue.Navigate : null;
            default:
                return null;
        }
    }
}

/// <summary>
/// v1.28 one input's cue: actions request cues while the input is handled and the highest one plays once at the end.
/// <see cref="Claim"/> (a launch starting) silences Confirm for this input: Play gives only the launch cue, or nothing when the
/// launch didn't go out. A Back input never also confirms (a sheet's sub-page re-opening its parent page).
/// </summary>
public sealed class UiCueScope(UiInputKind kind)
{
    public UiInputKind Kind { get; } = kind;
    public UiCue? Requested { get; private set; }
    public bool Claimed { get; private set; }

    public void Request(UiCue cue)
    {
        if (cue == UiCue.Confirm && (Claimed || Kind == UiInputKind.Back)) return;
        if (Requested is null || cue > Requested) Requested = cue;
    }

    public void Claim()
    {
        Claimed = true;
        if (Requested == UiCue.Confirm) Requested = null;
    }

    /// <summary>The cue to play: what the actions asked for, else (unless a launch claimed the input) the classified one.</summary>
    public UiCue? Result(UiCue? classified)
    {
        if (Requested is { } r) return r;
        return Claimed ? null : classified;
    }
}
