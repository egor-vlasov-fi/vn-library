using VNLibrary.Core.Models;
using VNLibrary.Core.Storage;
using Xunit;

namespace VNLibrary.Tests;

/// <summary>v1.63: Muted is the default TV theme.</summary>
public class V163Tests
{
    [Theory]
    [InlineData("", false, TvAppearance.ThemeMuted)]       // fresh profile and the old Default
    [InlineData(null, false, TvAppearance.ThemeMuted)]
    [InlineData("Muted", false, TvAppearance.ThemeMuted)]  // already Muted: unchanged
    [InlineData("muted", false, TvAppearance.ThemeMuted)]
    [InlineData("Something", false, TvAppearance.ThemeMuted)]
    [InlineData("", true, TvAppearance.ThemeOledBlack)]    // OLED Black keeps its explicit choice
    [InlineData("Muted", true, TvAppearance.ThemeOledBlack)]
    public void Effective_theme_is_Muted_unless_OLED_Black(string? saved, bool oled, string expected)
        => Assert.Equal(expected, TvAppearance.EffectiveTheme(saved, oled));

    [Fact]
    public void Fresh_settings_default_to_Muted()
    {
        var s = new AppSettings();
        Assert.Equal(TvAppearance.ThemeMuted, s.TvTheme);
        Assert.False(s.TvOledBlack);
    }

    // ---------- news links ----------

    private static readonly (string, int?, string)[] Lib =
    [
        ("sakura-demo", 5167480, "Sakura no Uta -To Dance Over the Cherry Blossoms- Demo"),
        ("bokuten", 668360, "Bokuten - Why I Became an Angel"),
        ("local", null, "ef - the first tale."),
    ];
    private static readonly (string, IReadOnlyList<int>, string)[] Want =
    [
        ("v8213", new[] { 4818880 }, "Sakura no Uta -Sakura no Mori no Ue o Mau-"),
        ("v2002", new[] { 412830 }, "STEINS;GATE"),
    ];
    private static readonly (string, string)[] Play = [("steam:220", "Half-Life 2"), ("igdb:481", "Silent Hill 2")];

    [Theory]
    [InlineData(668360, NewsLinkKind.Library, "bokuten")]
    [InlineData(5167480, NewsLinkKind.Library, "sakura-demo")]   // the demo's own AppID: the demo's entry
    [InlineData(4818880, NewsLinkKind.WantToRead, "v8213")]      // the full game: the saved title, never the demo in the library
    [InlineData(412830, NewsLinkKind.WantToRead, "v2002")]
    [InlineData(220, NewsLinkKind.WantToPlay, "steam:220")]
    [InlineData(1144300, NewsLinkKind.External, null)]           // a title in the library without that AppID: external
    [InlineData(481, NewsLinkKind.External, null)]               // an IGDB number is not a Steam AppID
    [InlineData(0, NewsLinkKind.External, null)]
    public void News_link_resolves_by_exact_AppID(int app, NewsLinkKind kind, string? key)
    {
        var t = NewsLinks.Resolve(app, Lib, Want, Play);
        Assert.Equal(kind, t.Kind);
        Assert.Equal(key, t.Key);
        Assert.Equal(kind != NewsLinkKind.External, t.Internal);
    }

    [Fact]
    public void News_link_prefers_the_library_edition_over_a_saved_title()
    {
        var t = NewsLinks.Resolve(4818880, [("full", 4818880, "Sakura no Uta")], Want, Play);
        Assert.Equal((NewsLinkKind.Library, "full"), (t.Kind, t.Key));
    }

    [Fact]
    public void News_link_labels()
    {
        Assert.Equal("View Details", NewsLinks.ActionLabel(new(NewsLinkKind.Library, 1, "a", "A")));
        Assert.StartsWith("View Details", NewsLinks.ActionLabel(new(NewsLinkKind.WantToPlay, 1, "a", "A")));
        Assert.Equal("Opens in Steam", NewsLinks.ActionLabel(new(NewsLinkKind.External, 1, null, null)));
    }
}
