using VNLibrary.Core.Input;
using VNLibrary.Core.Models;
using VNLibrary.Core.Vndb;

namespace VNLibrary.Tests;

public class V16Tests
{
    private static GamepadSnapshot Pad(params PadButton[] b) => new(true, b.Aggregate(0UL, (m, x) => m | GamepadSnapshot.Bit(x)), 0, 0, 0, 0, 0, 0);

    // ---------- Controller defaults ----------

    [Fact]
    public void Starter_profile_v3_defaults()
    {
        var p = ControllerProfile.CreateStarter();
        Assert.Equal(3, p.Version);
        ButtonBinding? B(PadButton b) => p.Bindings.LastOrDefault(x => x.Button == b);
        Assert.Equal(BindingAction.MouseLeft, B(PadButton.South)!.Action);
        Assert.Equal((BindingAction.KeyTap, ControllerProfile.VK_ESCAPE), (B(PadButton.East)!.Action, B(PadButton.East)!.VirtualKey));
        Assert.Equal((BindingAction.KeyTap, ControllerProfile.VK_ESCAPE), (B(PadButton.Start)!.Action, B(PadButton.Start)!.VirtualKey)); // Menu
        Assert.Equal(BindingAction.TakeScreenshot, B(PadButton.Back)!.Action);                                                           // View
        Assert.Null(B(PadButton.West));   // X unbound
        Assert.Null(B(PadButton.North));  // Y unbound
        Assert.Null(B(PadButton.Misc1));  // Share is not part of the defaults
        // D-pad Up keeps its existing default (Up arrow, held); the other directions and both sticks are unchanged.
        Assert.Equal((BindingAction.KeyHold, ControllerProfile.VK_UP), (B(PadButton.DpadUp)!.Action, B(PadButton.DpadUp)!.VirtualKey));
        Assert.Equal(ControllerProfile.VK_DOWN, B(PadButton.DpadDown)!.VirtualKey);
        Assert.Equal(ControllerProfile.VK_LEFT, B(PadButton.DpadLeft)!.VirtualKey);
        Assert.Equal(ControllerProfile.VK_RIGHT, B(PadButton.DpadRight)!.VirtualKey);
        Assert.True(p.LeftStickMouse && p.RightStickMouse);
    }

    [Fact]
    public void Menu_and_B_send_the_identical_escape_tap_held_long_enough_for_polling_games()
    {
        foreach (var button in new[] { PadButton.East, PadButton.Start })
        {
            var sink = new FakeSink();
            var e = new RemapEngine(sink, ControllerProfile.CreateStarter());
            e.Update(Pad(), true, 0.004);
            e.Update(Pad(button), true, 0.004);
            Assert.Contains(ControllerProfile.VK_ESCAPE, sink.KeysDown);
            // A game polling the keyboard once per 33 ms frame still sees Esc down (GetAsyncKeyState / DirectInput state).
            for (int i = 0; i < 8; i++) e.Update(Pad(button), true, 0.004);
            Assert.Contains(ControllerProfile.VK_ESCAPE, sink.KeysDown);
            // Released after the fixed tap time, whether or not the button is still held: exactly one tap.
            for (int i = 0; i < 30; i++) e.Update(Pad(button), true, 0.004);
            Assert.Equal(["key 1B down", "key 1B up"], sink.Events);
        }
    }

    [Fact]
    public void Tap_is_released_on_focus_loss_and_shutdown()
    {
        var sink = new FakeSink();
        var e = new RemapEngine(sink, ControllerProfile.CreateStarter());
        e.Update(Pad(), true, 0.004);
        e.Update(Pad(PadButton.Start), true, 0.004);
        e.Update(Pad(PadButton.Start), false, 0.004); // Alt+Tab mid-tap
        Assert.True(sink.NothingHeld);
        e.Update(Pad(), true, 0.004);
        e.Update(Pad(PadButton.East), true, 0.004);
        e.Shutdown();
        Assert.True(sink.NothingHeld);
    }

    [Fact]
    public void View_requests_a_screenshot_once_and_injects_no_key()
    {
        var sink = new FakeSink();
        var e = new RemapEngine(sink, ControllerProfile.CreateStarter());
        int shots = 0;
        e.ScreenshotRequested += () => shots++;
        e.Update(Pad(), true, 0.004);
        for (int i = 0; i < 40; i++) e.Update(Pad(PadButton.Back), true, 0.004);
        Assert.Equal(1, shots);
        Assert.Empty(sink.Events); // no synthetic F12
        e.Update(Pad(), true, 0.004);
        e.Update(Pad(PadButton.Back), false, 0.004);
        Assert.Equal(1, shots); // not in front: ignored
    }

    [Fact]
    public void Xbox_labels_distinguish_menu_view_and_share()
    {
        Assert.Equal("Menu", PadNames.Label(PadButton.Start, PadLayout.Xbox));
        Assert.Equal("View", PadNames.Label(PadButton.Back, PadLayout.Xbox));
        Assert.Equal("Share", PadNames.Label(PadButton.Misc1, PadLayout.Xbox));
        Assert.Contains("three lines", PadNames.Position(PadButton.Start, PadLayout.Xbox));
        Assert.Contains("two rectangles", PadNames.Position(PadButton.Back, PadLayout.Xbox));
        Assert.Contains("below the Xbox button", PadNames.Position(PadButton.Misc1, PadLayout.Xbox));
        Assert.Equal(6, (int)PadButton.Start); // SDL_GAMEPAD_BUTTON_START
        Assert.Equal(4, (int)PadButton.Back);  // SDL_GAMEPAD_BUTTON_BACK
        Assert.Equal(15, (int)PadButton.Misc1); // SDL_GAMEPAD_BUTTON_MISC1 (Xbox Series Share)
    }

    // ---------- Language row ----------

    [Fact]
    public void Language_row_leads_with_english_and_russian()
    {
        var (lead, rest) = LanguageRow.Split(["ja", "es", "ru", "en", "ko", "zh-Hans"]);
        Assert.Equal(["en", "ru"], lead);
        Assert.Equal(["ja", "es", "ko", "zh-Hans"], rest);
    }

    [Fact]
    public void Language_row_with_only_one_preferred_language()
    {
        var (lead, rest) = LanguageRow.Split(["ja", "ru", "zh-Hans"]);
        Assert.Equal(["ru"], lead);
        Assert.Equal(["ja", "zh-Hans"], rest);
    }

    [Fact]
    public void Language_row_without_english_or_russian_shows_the_first_available()
    {
        var (lead, rest) = LanguageRow.Split(["ja", "zh-Hans", "ko"]);
        Assert.Equal(["ja", "zh-Hans"], lead);
        Assert.Equal(["ko"], rest);
        Assert.Equal("Chinese (Simplified)", LanguageNames.Display("zh-Hans"));
    }

    // ---------- Artwork theme ----------

    private static byte[] Solid(int w, int h, byte r, byte g, byte b)
    {
        var px = new byte[w * h * 4];
        for (int i = 0; i < w * h; i++) { px[i * 4] = b; px[i * 4 + 1] = g; px[i * 4 + 2] = r; px[i * 4 + 3] = 255; }
        return px;
    }

    [Fact]
    public void Warm_theme_is_the_identity()
    {
        var c = Argb.Parse("#26F2A488");
        Assert.Equal(c, ThemeColors.Map(c, ThemePalette.Warm));
    }

    [Fact]
    public void Grey_art_gives_the_neutral_palette()
    {
        Assert.Equal(ThemePalette.Neutral, ThemeColors.Extract(Solid(32, 32, 128, 128, 128), 32, 32));
    }

    [Fact]
    public void Blue_art_gives_a_blue_restrained_accent()
    {
        var p = ThemeColors.Extract(Solid(32, 32, 40, 90, 200), 32, 32);
        Assert.InRange(p.AccentHue, 205, 235);
        Assert.InRange(p.AccentSaturation, ThemeColors.MinAccentSaturation, ThemeColors.MaxAccentSaturation);
        var accent = ThemeColors.Map(Argb.Parse("#F2A488"), p);
        var (h, _, _) = ThemeColors.ToHsl(accent.R, accent.G, accent.B);
        Assert.InRange(h, 200, 240);
    }

    [Theory]
    [InlineData(40, 90, 200)]   // blue
    [InlineData(210, 40, 60)]   // red
    [InlineData(230, 220, 40)]  // yellow
    [InlineData(60, 200, 90)]   // green
    [InlineData(150, 60, 200)]  // violet
    public void Mapped_palettes_keep_text_contrast(byte r, byte g, byte b)
    {
        var p = ThemeColors.Extract(Solid(32, 32, r, g, b), 32, 32);
        Argb M(string hex) => ThemeColors.Map(Argb.Parse(hex), p);
        // Each pair keeps (about) the warm theme's own contrast, and body text stays at WCAG AA or better.
        foreach (var (fg, bg) in new[] { ("#F4ECE7", "#150F11"), ("#AC9C96", "#150F11"), ("#2A140D", "#F2A488"), ("#F4ECE7", "#261C1F"), ("#F2A488", "#150F11") })
        {
            double warm = ThemeColors.Contrast(Argb.Parse(fg), Argb.Parse(bg));
            double mapped = ThemeColors.Contrast(M(fg), M(bg));
            Assert.InRange(mapped, warm * 0.9, warm * 1.1);
            Assert.True(mapped >= 4.5, $"{fg} on {bg}: {mapped:0.0}");
        }
    }

    [Fact]
    public void Mapping_keeps_alpha()
    {
        var p = ThemeColors.Extract(Solid(8, 8, 40, 90, 200), 8, 8);
        Assert.Equal(0x26, ThemeColors.Map(Argb.Parse("#26F2A488"), p).A);
    }

    // ---------- Wide art framing ----------

    [Fact]
    public void Wide_art_focus_moves_toward_the_open_middle_without_gaps()
    {
        // 1920x620 banner in a 1440x465 area (same shape), focus point centred, open middle at x = 640.
        var r = ArtFramingMath.LayoutAt(1920, 620, 1440, 465, ArtFraming.Default, 640);
        Assert.True(r.X <= 0 && r.X + r.Width >= 1440 && r.Y <= 0 && r.Y + r.Height >= 465);
        double focusX = r.X + 0.5 * r.Width;
        Assert.True(focusX < 720, $"focus at {focusX}");                              // moved left of centre
        Assert.True(r.Width <= 1440 * ArtFramingMath.MaxFocusZoom + 0.5); // at most 12 % zoom
    }
}
