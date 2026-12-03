using VNLibrary.Core.Input;
using VNLibrary.Core.Models;

namespace VNLibrary.Tests;

public class V17Tests
{
    private static GamepadSnapshot Pad(params PadButton[] b) => new(true, b.Aggregate(0UL, (m, x) => m | GamepadSnapshot.Bit(x)), 0, 0, 0, 0, 0, 0);

    [Fact]
    public void B_sends_one_right_click_per_press_and_menu_stays_escape()
    {
        var sink = new FakeSink();
        var e = new RemapEngine(sink, ControllerProfile.CreateStarter());
        e.Update(Pad(), true, 0.004);
        for (int press = 0; press < 3; press++)
        {
            for (int i = 0; i < 20; i++) e.Update(Pad(PadButton.East), true, 0.004); // held: still one click
            e.Update(Pad(), true, 0.004);
        }
        Assert.Equal(Enumerable.Repeat(new[] { "mouse Right down", "mouse Right up" }, 3).SelectMany(x => x), sink.Events);
        Assert.Equal(BindingAction.KeyTap, ControllerProfile.CreateStarter().Bindings.Single(b => b.Button == PadButton.Start).Action);
    }

    [Fact]
    public void Banner_subject_lands_at_the_target_without_stretching()
    {
        // SubaHibi-like: 1920x620 banner, Fit (full height), 960x478 artwork column, subject at 62 %, target 74 %.
        var (r, pillar) = ArtFramingMath.BannerLayout(1920, 620, 960, 478, new ArtFraming(Fit: ArtFit.Fit), 0.62, 0.74);
        Assert.False(pillar);
        Assert.Equal(478, r.Height, 3);                                // full height kept
        Assert.Equal(1920.0 / 620, r.Width / r.Height, 3);            // aspect kept
        Assert.True(r.X <= 0 && r.X + r.Width >= 960);                // column covered
        Assert.InRange(r.X + 0.62 * r.Width, 0.74 * 960 - 1, 0.74 * 960 + 1);
    }

    [Fact]
    public void Saved_focus_wins_over_the_automatic_subject()
    {
        var f = new ArtFraming(0.3, 0.5);
        Assert.Equal(0.3, ArtFramingMath.SubjectX(f, 0.62));
        Assert.Equal(0.62, ArtFramingMath.SubjectX(ArtFraming.Default, 0.62));
        Assert.Equal(0.5, ArtFramingMath.SubjectX(ArtFraming.Default, null));
    }

    [Fact]
    public void Dragging_the_preview_stores_the_point_shown_at_the_target()
    {
        var f = ArtFramingMath.BannerPan(ArtFraming.Default, 1920, 620, 960, 478, -40, 0, 0.62, 0.74);
        Assert.False(f.IsCentered);
        var (r, _) = ArtFramingMath.BannerLayout(1920, 620, 960, 478, f, 0.62, 0.74);
        Assert.InRange(r.X + f.FocusX * r.Width, 0.74 * 960 - 1, 0.74 * 960 + 1);
        Assert.True(f.FocusX > 0.62); // dragged left: a point further right now sits at the target
    }

    [Fact]
    public void Fit_banner_in_a_wide_short_frame_is_shown_whole()
    {
        var (r, pillar) = ArtFramingMath.BannerLayout(800, 600, 1200, 300, new ArtFraming(Fit: ArtFit.Fit), null, 0.7);
        Assert.True(pillar);
        Assert.Equal(300, r.Height, 3);
        Assert.True(r.X >= 0 && r.X + r.Width <= 1200);
    }

    [Fact]
    public void Subject_estimate_finds_detail_on_the_right_of_a_blank_banner()
    {
        // White left half, a detailed warm figure around 70 % of the width.
        int w = 96, h = 32;
        var px = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4;
                bool figure = x > 60 && x < 75;
                byte v = figure ? (byte)(((x + y) % 2 == 0) ? 120 : 220) : (byte)250;
                px[i] = figure ? (byte)(v * 0.7) : v; px[i + 1] = figure ? (byte)(v * 0.85) : v; px[i + 2] = v; px[i + 3] = 255;
            }
        var est = ArtSubject.EstimateX(px, w, h);
        Assert.NotNull(est);
        Assert.InRange(est!.Value, 0.6, 0.8);
    }

    [Fact]
    public void Users_updated_tsui_profile_view_screenshots_and_b_right_clicks()
    {
        // The exact bindings now saved for Tsui no Sora Remake (v1.7 fix: B = right click, View added; Share kept).
        const string json = """
        {"version":2,"bindings":[{"button":"South","action":"MouseLeft","virtualKey":0},{"button":"East","action":"MouseRight","virtualKey":0},
        {"button":"DpadUp","action":"KeyHold","virtualKey":38},{"button":"DpadDown","action":"KeyHold","virtualKey":40},{"button":"DpadLeft","action":"KeyHold","virtualKey":37},
        {"button":"DpadRight","action":"KeyHold","virtualKey":39},{"button":"LeftShoulder","action":"WheelUp","virtualKey":0},{"button":"RightShoulder","action":"WheelDown","virtualKey":0},
        {"button":"Start","action":"KeyTap","virtualKey":27},{"button":"Misc1","action":"TakeScreenshot","virtualKey":0},{"button":"Back","action":"TakeScreenshot","virtualKey":0}],
        "rightStickMouse":true,"leftStickMouse":true,"stickDeadZone":0.18,"stickSpeed":1400,"triggerThreshold":0.5}
        """;
        using var t = new TempDir();
        var store = new VNLibrary.Core.Storage.LibraryStore(new VNLibrary.Core.Storage.AppPaths(t.Path));
        var id = Guid.NewGuid();
        Directory.CreateDirectory(Path.GetDirectoryName(store.ProfilePath(id))!);
        File.WriteAllText(store.ProfilePath(id), json);
        var profile = store.LoadProfile(id); // what GameSession gets at launch
        var sink = new FakeSink();
        var e = new RemapEngine(sink, profile);
        int shots = 0;
        e.ScreenshotRequested += () => shots++;
        e.Update(Pad(), true, 0.004);
        for (int i = 0; i < 25; i++) e.Update(Pad(PadButton.Back), true, 0.004); // View held
        e.Update(Pad(), true, 0.004);
        Assert.Equal(1, shots);
        Assert.Empty(sink.Events);                    // no synthetic F12 or any key
        e.Update(Pad(PadButton.East), true, 0.004);  // B
        e.Update(Pad(), true, 0.004);
        Assert.Equal(["mouse Right down", "mouse Right up"], sink.Events);
        Assert.Equal(BindingAction.TakeScreenshot, e.BindingFor(PadButton.Back)!.Action);
    }
}
