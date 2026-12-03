using System.Text.Json.Nodes;
using VNLibrary.Core.Models;
using VNLibrary.Core.Storage;
using Xunit;

namespace VNLibrary.Tests;

/// <summary>v1.28 TV Mode interface sounds: synthesis, rate limiting, input → cue mapping, one cue per action, persistence.</summary>
public class V128Tests
{
    // ---------- synthesis ----------

    [Theory]
    [InlineData(UiCue.Navigate)]
    [InlineData(UiCue.Confirm)]
    [InlineData(UiCue.Back)]
    [InlineData(UiCue.Launch)]
    public void Cues_are_short_quiet_and_click_free(UiCue cue)
    {
        var s = UiSoundSynth.Render(cue);
        Assert.Equal(UiSoundSynth.SampleRate * UiSoundSynth.DurationMs(cue) / 1000, s.Length);
        Assert.True(UiSoundSynth.DurationMs(cue) <= 700);
        double peak = s.Max(Math.Abs);
        Assert.InRange(peak, UiSoundSynth.Peak(cue) * 0.99, UiSoundSynth.Peak(cue) * 1.001); // normalised, well below full scale
        Assert.True(peak <= 0.3 + 1e-9);
        Assert.True(Math.Abs(s[0]) < 0.01);   // soft attack
        Assert.True(Math.Abs(s[^1]) < 0.001); // faded tail
    }

    [Fact]
    public void Navigate_is_the_quietest_and_shortest_and_Back_is_softer_than_Confirm()
    {
        Assert.True(UiSoundSynth.Peak(UiCue.Navigate) < UiSoundSynth.Peak(UiCue.Back));
        Assert.True(UiSoundSynth.Peak(UiCue.Back) < UiSoundSynth.Peak(UiCue.Confirm));
        Assert.True(UiSoundSynth.DurationMs(UiCue.Navigate) < UiSoundSynth.DurationMs(UiCue.Back));
        Assert.True(UiSoundSynth.DurationMs(UiCue.Launch) > UiSoundSynth.DurationMs(UiCue.Confirm));
    }

    [Fact]
    public void Wav_is_valid_pcm_and_volume_scales_it()
    {
        var full = UiSoundSynth.Wav(UiCue.Confirm, 100);
        Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(full, 0, 4));
        Assert.Equal("WAVE", System.Text.Encoding.ASCII.GetString(full, 8, 4));
        Assert.Equal(44100, BitConverter.ToInt32(full, 24));
        Assert.Equal(full.Length - 44, BitConverter.ToInt32(full, 40));
        static int Peak(byte[] w) { int m = 0; for (int i = 44; i < w.Length; i += 2) m = Math.Max(m, Math.Abs((int)BitConverter.ToInt16(w, i))); return m; }
        int p100 = Peak(full), p50 = Peak(UiSoundSynth.Wav(UiCue.Confirm, 50)), p10 = Peak(UiSoundSynth.Wav(UiCue.Confirm, 10));
        Assert.True(p100 > p50 && p50 > p10 && p10 > 0);
        Assert.Equal(0, Peak(UiSoundSynth.Wav(UiCue.Confirm, 0)));
        Assert.Equal(0.0, UiSoundSynth.Gain(-5));
        Assert.Equal(1.0, UiSoundSynth.Gain(250));
    }

    [Fact]
    public void The_four_cues_sound_different()
    {
        var all = Enum.GetValues<UiCue>().Select(UiSoundSynth.Render).ToList();
        for (int i = 0; i < all.Count; i++)
            for (int j = i + 1; j < all.Count; j++)
                Assert.False(all[i].Length == all[j].Length && all[i].SequenceEqual(all[j]));
    }

    // ---------- rate limiting ----------

    [Fact]
    public void Held_dpad_ticks_are_thinned_and_never_queued()
    {
        var g = new UiSoundGate();
        // PadNav: first move, then 400 ms, then repeats every 120 ms for 2.4 s.
        var times = new List<long> { 0 };
        for (long t = 400; t <= 2800; t += 120) times.Add(t);
        int played = times.Count(t => g.Decide(UiCue.Navigate, 1000 + t));
        Assert.InRange(played, 8, 14);       // about one tick per 240 ms instead of 22
        Assert.True(played < times.Count / 2 + 2);
        // the moment the hold ends nothing extra plays (dropped ticks are not queued)
        Assert.False(g.Decide(UiCue.Navigate, 1000 + 2800 + 10));
    }

    [Fact]
    public void Separate_presses_each_tick()
    {
        var g = new UiSoundGate();
        Assert.True(g.Decide(UiCue.Navigate, 0));
        Assert.True(g.Decide(UiCue.Navigate, 400));
        Assert.True(g.Decide(UiCue.Navigate, 800));
    }

    [Fact]
    public void Confirm_and_Back_always_play_during_rapid_navigation_and_ticks_wait_for_them()
    {
        var g = new UiSoundGate();
        for (long t = 0; t < 600; t += 30) g.Decide(UiCue.Navigate, t);
        Assert.True(g.Decide(UiCue.Confirm, 610));
        Assert.False(g.Decide(UiCue.Navigate, 640)); // protected while Confirm is heard
        Assert.True(g.Decide(UiCue.Back, 650));       // a different cue still plays
        Assert.False(g.Decide(UiCue.Back, 680));      // same cue again within 60 ms = the same action
        Assert.True(g.Decide(UiCue.Back, 800));
        Assert.True(g.Decide(UiCue.Navigate, 1300));
    }

    [Fact]
    public void Launch_protects_its_tail_and_Reset_releases_it()
    {
        var g = new UiSoundGate();
        Assert.True(g.Decide(UiCue.Launch, 0));
        Assert.False(g.Decide(UiCue.Navigate, 300));
        g.Reset();
        Assert.True(g.Decide(UiCue.Navigate, 1000));
    }

    // ---------- input → cue ----------

    private static UiSoundState S(int focus = 1, int item = 1, int tab = 0, int depth = 0, int strip = 0) => new(focus, item, tab, depth, strip);

    [Fact]
    public void Moves_tick_only_when_the_selection_changes()
    {
        Assert.Equal(UiCue.Navigate, UiCueRules.Classify(UiInputKind.Move, S(), S(focus: 2, item: 2), false));
        Assert.Equal(UiCue.Navigate, UiCueRules.Classify(UiInputKind.Move, S(), S(strip: 1), false));      // strip glided under focus
        Assert.Null(UiCueRules.Classify(UiInputKind.Move, S(), S(), false));                                 // end of a row
        Assert.Equal(UiCue.Navigate, UiCueRules.Classify(UiInputKind.Tab, S(), S(tab: 1, focus: 3), false));
        Assert.Null(UiCueRules.Classify(UiInputKind.Tab, S(), S(), false));                                  // already the last tab
    }

    [Fact]
    public void Back_plays_only_when_something_closed_or_the_screen_went_back()
    {
        Assert.Equal(UiCue.Back, UiCueRules.Classify(UiInputKind.Back, S(depth: 1), S(focus: 5), false));
        Assert.Equal(UiCue.Back, UiCueRules.Classify(UiInputKind.Back, S(tab: 3), S(tab: 4), false));    // Want to read → Discover
        Assert.Equal(UiCue.Navigate, UiCueRules.Classify(UiInputKind.Back, S(), S(focus: 9), false));    // B to the header: a move
        Assert.Null(UiCueRules.Classify(UiInputKind.Back, S(), S(), false));                              // nothing to go back from
        Assert.Null(UiCueRules.Classify(UiInputKind.Back, S(), S(), activated: true));
    }

    [Fact]
    public void Accept_confirms_what_it_did_and_is_silent_when_nothing_happened()
    {
        Assert.Equal(UiCue.Confirm, UiCueRules.Classify(UiInputKind.Accept, S(), S(depth: 1), false));
        Assert.Equal(UiCue.Confirm, UiCueRules.Classify(UiInputKind.Accept, S(), S(), activated: true));
        Assert.Equal(UiCue.Navigate, UiCueRules.Classify(UiInputKind.Accept, S(), S(focus: 4), false)); // A on a poster → its action
        Assert.Null(UiCueRules.Classify(UiInputKind.Accept, S(), S(), false));
        Assert.Equal(UiCue.Confirm, UiCueRules.Classify(UiInputKind.Details, S(), S(depth: 1), false));
        Assert.Equal(UiCue.Back, UiCueRules.Classify(UiInputKind.Details, S(depth: 1), S(), false));    // Y closes Details
        Assert.Null(UiCueRules.Classify(UiInputKind.Other, S(), S(focus: 2, depth: 1), false));
    }

    [Fact]
    public void One_cue_per_action_the_highest_wins()
    {
        var s = new UiCueScope(UiInputKind.Accept);
        s.Request(UiCue.Confirm); // sheet choice
        s.Request(UiCue.Confirm); // Details opened by it
        s.Request(UiCue.Navigate);
        Assert.Equal(UiCue.Confirm, s.Result(UiCue.Navigate));
        var none = new UiCueScope(UiInputKind.Move);
        Assert.Equal(UiCue.Navigate, none.Result(UiCue.Navigate));
    }

    [Fact]
    public void Play_gives_the_launch_cue_or_nothing_never_Confirm()
    {
        var s = new UiCueScope(UiInputKind.Accept);
        s.Request(UiCue.Confirm); // A pressed Play in the launch menu
        s.Claim();                // the launch flow starts
        s.Request(UiCue.Confirm); // anything later in the same press
        Assert.Null(s.Result(UiCue.Confirm)); // launch failed / dry run: silence
        s.Request(UiCue.Launch);
        Assert.Equal(UiCue.Launch, s.Result(UiCue.Confirm));
    }

    [Fact]
    public void B_never_confirms_even_when_it_reopens_a_parent_sheet()
    {
        var s = new UiCueScope(UiInputKind.Back);
        s.Request(UiCue.Confirm); // parent page re-opened
        s.Request(UiCue.Back);
        Assert.Equal(UiCue.Back, s.Result(null));
    }

    // ---------- settings ----------

    [Fact]
    public void Sounds_default_off_for_fresh_and_existing_profiles()
    {
        Assert.False(new AppSettings().TvSounds);
        Assert.Equal(50, new AppSettings().TvSoundVolume);
        using var t = new TempDir();
        var p = new AppPaths(t.Path);
        File.WriteAllText(p.SettingsFile, "{\"tiltEnabled\":true,\"tvMotion\":\"Full\"}"); // a v1.27 profile
        var r = new LibraryStore(p).LoadSettings();
        Assert.False(r.TvSounds);
        Assert.Equal(50, r.TvSoundVolume);
    }

    [Fact]
    public void Sound_settings_persist_and_survive_a_stable_settings_save()
    {
        Assert.Contains("tvSounds", PreviewSidecar.SettingsFields);
        Assert.Contains("tvSoundVolume", PreviewSidecar.SettingsFields);
        using var t = new TempDir();
        var p = new AppPaths(t.Path);
        new LibraryStore(p).SaveSettings(new AppSettings { TvSounds = true, TvSoundVolume = 35 });
        var plain = new LibraryStore(p).LoadSettings();
        Assert.True(plain.TvSounds);
        Assert.Equal(35, plain.TvSoundVolume);
        var node = JsonNode.Parse(File.ReadAllText(p.SettingsFile))!.AsObject();
        node.Remove("tvSounds"); node.Remove("tvSoundVolume"); // the stable build drops fields it doesn't know
        File.WriteAllText(p.SettingsFile, node.ToJsonString());
        var r = new LibraryStore(p).LoadSettings();
        Assert.True(r.TvSounds);
        Assert.Equal(35, r.TvSoundVolume);
    }
}
