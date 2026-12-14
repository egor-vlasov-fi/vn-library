using VNLibrary.Core.Input;
using VNLibrary.Core.Models;
using Xunit;

namespace VNLibrary.Tests;

/// <summary>v1.60.1 the in-game overlay's optional controller shortcut.</summary>
public class V1601OverlayTests
{
    private static ulong B(params PadButton[] bs) { ulong m = 0; foreach (var b in bs) m |= GamepadSnapshot.Bit(b); return m; }

    [Fact]
    public void None_is_the_default_and_unknown_values_are_ignored()
    {
        Assert.Equal("", new AppSettings().FriendsOverlayPad);
        Assert.Null(OverlayChord.Parse(""));
        Assert.Null(OverlayChord.Parse("Nonsense+Start"));
        Assert.Null(OverlayChord.Parse("LeftTrigger")); // triggers aren't buttons here
        foreach (var (v, _) in OverlayChord.Choices.Skip(1)) Assert.NotNull(OverlayChord.Parse(v));
    }

    [Fact]
    public void A_chord_fires_once_per_press_and_holding_never_repeats()
    {
        var c = OverlayChord.Parse("Back+Start")!;
        Assert.False(c.Update(true, 0));
        Assert.False(c.Update(true, B(PadButton.Back)));            // first button: nothing yet
        Assert.True(c.Update(true, B(PadButton.Back, PadButton.Start))); // completed
        for (int i = 0; i < 100; i++) Assert.False(c.Update(true, B(PadButton.Back, PadButton.Start, PadButton.South))); // held
        Assert.False(c.Update(true, B(PadButton.Start)));           // one released: armed again
        Assert.True(c.Update(true, B(PadButton.Back, PadButton.Start)));
    }

    [Fact]
    public void A_chord_already_held_when_watching_starts_must_be_released_first()
    {
        var c = OverlayChord.Parse("Guide")!;
        Assert.False(c.Update(true, B(PadButton.Guide)));
        Assert.False(c.Update(true, B(PadButton.Guide)));
        Assert.False(c.Update(true, 0));
        Assert.True(c.Update(true, B(PadButton.Guide)));
        Assert.False(c.Update(false, B(PadButton.Guide)));          // disconnected: nothing, and re-armed
        Assert.True(c.Update(true, B(PadButton.Guide)));
    }
}

/// <summary>v1.60.1 controller defaults for new titles; existing choices untouched.</summary>
public class V1601ControllerDefaultTests
{
    [Fact]
    public void A_new_VN_Steam_title_starts_in_VN_Input_and_Game_Shelf_keeps_Steam_Input()
    {
        var vn = new LibraryEntry { Source = EntrySource.Steam, SteamAppId = 1 };
        VNLibrary.Core.Steam.SteamImportRules.ApplyNewTitleControllerDefaults(vn, gameShelf: false);
        Assert.Equal(SteamControllerMode.VnLibrary, vn.SteamControllerMode);
        var game = new LibraryEntry { Source = EntrySource.Steam, SteamAppId = 2 };
        VNLibrary.Core.Steam.SteamImportRules.ApplyNewTitleControllerDefaults(game, gameShelf: true);
        Assert.Equal(SteamControllerMode.SteamInput, game.SteamControllerMode);
        Assert.True(new LibraryEntry { Source = EntrySource.Local }.RemapperEnabled); // local VN titles: VN Input already
        Assert.Equal(0x7B, new AppSettings().ScreenshotKey); // F12
    }

    [Fact]
    public void Saved_choices_load_unchanged()
    {
        var json = "{\"entries\":[{\"title\":\"A\",\"source\":\"Steam\",\"steamAppId\":5,\"steamControllerMode\":\"SteamInput\"},{\"title\":\"B\",\"source\":\"Local\",\"remapperEnabled\":false}]}";
        var o = VNLibrary.Core.Storage.JsonFile.Options; // the app's own settings and library format
        var doc = System.Text.Json.JsonDocument.Parse(json).RootElement.GetProperty("entries");
        var a = System.Text.Json.JsonSerializer.Deserialize<LibraryEntry>(doc[0].GetRawText(), o)!; var b = System.Text.Json.JsonSerializer.Deserialize<LibraryEntry>(doc[1].GetRawText(), o)!;
        Assert.Equal(SteamControllerMode.SteamInput, a.SteamControllerMode);
        Assert.False(b.RemapperEnabled);
        var s = System.Text.Json.JsonSerializer.Deserialize<AppSettings>("{\"screenshotKey\":122}", o)!;
        Assert.Equal(122, s.ScreenshotKey); // a customized shortcut (F11) is kept
    }
}
