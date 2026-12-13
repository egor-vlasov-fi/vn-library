using VNLibrary.Core.Steam;
using Xunit;

namespace VNLibrary.Tests;

public class V151SteamEditionTests
{
    private static readonly SteamOwnedGame[] Owned =
    [
        new(508290, "$1 Ride"), new(3768760, "007 First Light"), new(793460, "112 Operator"), new(410110, "12 is Better Than 6"),
        new(271590, "Grand Theft Auto V Legacy"), new(3240220, "Grand Theft Auto V Enhanced"), new(220, "Half-Life 2"),
    ];

    [Fact]
    public void Both_editions_sit_together_above_unrelated_games()
    {
        var list = SteamEditions.Arrange(Owned, [271590]);
        Assert.Equal([3240220, 271590], list.Take(2).Select(g => g.AppId));
        Assert.Equal("$1 Ride", list[2].Name);
    }

    [Fact]
    public void Each_edition_alone_is_suggested_and_nothing_is_invented()
    {
        var legacyOnly = Owned.Where(g => g.AppId != 3240220).ToArray();
        Assert.Equal(271590, SteamEditions.Arrange(legacyOnly, [271590])[0].AppId);
        Assert.Equal([3240220], SteamEditions.MissingSiblings(legacyOnly, [271590]).Select(e => e.AppId));
        var enhancedOnly = Owned.Where(g => g.AppId != 271590).ToArray();
        Assert.Equal(3240220, SteamEditions.Arrange(enhancedOnly, [271590])[0].AppId);
        Assert.DoesNotContain(SteamEditions.Arrange(enhancedOnly, [271590]), g => g.AppId == 271590);
    }

    [Fact]
    public void Search_by_exact_appid_and_by_edition_word()
    {
        Assert.Equal(3240220, SteamEditions.Arrange(Owned, [], "3240220")[0].AppId);
        Assert.Equal([3240220], SteamEditions.Arrange(Owned, [], "enhanced").Select(g => g.AppId));
    }

    [Fact]
    public void Unknown_games_have_no_siblings_and_keep_alphabetical_order()
    {
        Assert.Equal([220], SteamEditions.Expand([220]));
        Assert.Empty(SteamEditions.MissingSiblings(Owned, [220]));
        var list = SteamEditions.Arrange(Owned, [220]);
        Assert.Equal(220, list[0].AppId);
        Assert.Equal("$1 Ride", list[1].Name);
    }
}

public class V151BackgroundSearchTests
{
    [Fact]
    public void Any_size_drops_the_wallhaven_minimum_and_cycles()
    {
        var q = VNLibrary.Core.Models.BackgroundSearchRules.WallhavenQuery("https://wallhaven.cc/api/v1", "Silent Hill 2 remake fog street", VNLibrary.Core.Models.BgSize.Any, 1);
        Assert.DoesNotContain("atleast", q);
        Assert.Contains("purity=100", q);
        Assert.Equal(VNLibrary.Core.Models.BgSize.P2160, VNLibrary.Core.Models.BackgroundSearchRules.NextSize(VNLibrary.Core.Models.BgSize.P1440));
        Assert.Equal(VNLibrary.Core.Models.BgSize.Any, VNLibrary.Core.Models.BackgroundSearchRules.NextSize(VNLibrary.Core.Models.BgSize.P2160));
        Assert.True(VNLibrary.Core.Models.BackgroundSearchRules.Fits(1600, 900, VNLibrary.Core.Models.BgSize.Any));
    }

    [Fact]
    public void Steamgriddb_heroes_skip_nsfw_and_apply_the_size_filter_on_both_dimensions()
    {
        var json = System.Text.Json.Nodes.JsonNode.Parse("""
            {"success":true,"data":[
              {"id":1,"width":3840,"height":1240,"nsfw":false,"humor":false,"url":"https://cdn2.steamgriddb.com/hero/a.png","thumb":"https://cdn2.steamgriddb.com/hero_thumb/a.jpg","author":{"name":"x"}},
              {"id":2,"width":1920,"height":620,"nsfw":false,"humor":false,"url":"https://cdn2.steamgriddb.com/hero/b.png","thumb":"https://cdn2.steamgriddb.com/hero_thumb/b.jpg"},
              {"id":3,"width":3840,"height":1240,"nsfw":true,"humor":false,"url":"https://cdn2.steamgriddb.com/hero/c.png","thumb":"https://cdn2.steamgriddb.com/hero_thumb/c.jpg"}]}
            """);
        // v1.58 (was v1.52 both dimensions): a wide hero qualifies by its original width, so 3840×1240 is in 1440p+; 1920×620 is not
        var r = VNLibrary.Core.Models.BackgroundSearchRules.ParseSgdbHeroes(json, VNLibrary.Core.Models.BgSize.P1440, 1);
        Assert.Single(r.Hits);
        Assert.Equal(1, r.SizeFiltered);
        Assert.Equal(2, VNLibrary.Core.Models.BackgroundSearchRules.ParseSgdbHeroes(json, VNLibrary.Core.Models.BgSize.Any, 1).Hits.Count);
        Assert.Contains("heroes/steam/3240220", VNLibrary.Core.Models.BackgroundSearchRules.SgdbHeroesQuery("https://www.steamgriddb.com/api/v2", 3240220, null, 1));
        Assert.Contains("nsfw=false", VNLibrary.Core.Models.BackgroundSearchRules.SgdbHeroesQuery("https://www.steamgriddb.com/api/v2", null, 5, 1));
    }

    [Fact]
    public void Ambiguous_steamgriddb_titles_need_a_choice()
    {
        var games = new List<VNLibrary.Core.Models.SgdbGame> { new(1, "Grand Theft Auto V", 2013), new(2, "Grand Theft Auto V Enhanced", 2025) };
        Assert.Equal(1, VNLibrary.Core.Models.BackgroundSearchRules.PickSgdbGame(games, "grand theft auto v")!.Id);
        Assert.Null(VNLibrary.Core.Models.BackgroundSearchRules.PickSgdbGame(games, "GTA V"));
    }

    [Fact]
    public void Links_and_thumbnails_are_recognised()
    {
        Assert.Equal("https://example.org/a.png", VNLibrary.Core.Models.BackgroundSearchRules.ImageLink("  \"https://example.org/a.png\" "));
        Assert.Null(VNLibrary.Core.Models.BackgroundSearchRules.ImageLink("file:///C:/x.png"));
        Assert.Null(VNLibrary.Core.Models.BackgroundSearchRules.ImageLink("not a link"));
        Assert.NotNull(VNLibrary.Core.Models.BackgroundSearchRules.ImageLink("data:image/jpeg;base64,AAAA"));
        Assert.NotNull(VNLibrary.Core.Models.BackgroundSearchRules.ThumbnailWarning(246, 138, 0, 0));
        Assert.NotNull(VNLibrary.Core.Models.BackgroundSearchRules.ThumbnailWarning(1280, 720, 3840, 2160));
        Assert.Null(VNLibrary.Core.Models.BackgroundSearchRules.ThumbnailWarning(3840, 2160, 3840, 2160));
        Assert.Contains("q=Subarashiki%20Hibi", VNLibrary.Core.Models.BackgroundSearchRules.GoogleImagesUrl("Subarashiki Hibi"));
    }

    [Fact]
    public void A_chosen_background_is_always_a_wallpaper_whatever_its_shape()
    {
        var c = VNLibrary.Core.Models.HeroArt.Pick("bg.png", new VNLibrary.Core.Models.ImageSize(4500, 3500), null, null, null, null, null, null, null);
        Assert.Equal(VNLibrary.Core.Models.HeroDisplay.Wide, c.Display);
        Assert.Equal(VNLibrary.Core.Models.HeroArtKind.Background, c.Kind);
    }
}
