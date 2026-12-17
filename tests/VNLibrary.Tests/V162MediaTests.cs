using System.Text.Json.Nodes;
using VNLibrary.Core.Steam;
using Xunit;

namespace VNLibrary.Tests;

/// <summary>v1.62 Trailer &amp; news for any confirmed Steam edition: a demo's own media first, the full game's only as a marked
/// fallback, and a failed request never read as "nothing on Steam".</summary>
public class V162MediaTests
{
    private static JsonObject Demo(bool movie = false) => new()
    {
        ["type"] = "demo", ["name"] = "Demo", ["fullgame"] = new JsonObject { ["appid"] = "4818880" },
        ["movies"] = movie ? new JsonArray(new JsonObject { ["name"] = "Demo trailer", ["hls_h264"] = "https://video.akamai.steamstatic.com/d/hls.m3u8" }) : null,
    };
    private static JsonObject Full => new()
    {
        ["type"] = "game", ["name"] = "Sakura no Uta",
        ["movies"] = new JsonArray(new JsonObject { ["name"] = "Full trailer", ["hls_h264"] = "https://video.akamai.steamstatic.com/f/hls.m3u8" }),
    };
    private static JsonObject News(string title) => new() { ["appnews"] = new JsonObject { ["newsitems"] = new JsonArray(new JsonObject
        { ["title"] = title, ["url"] = "https://store.steampowered.com/news/app/1/view/2", ["date"] = 1792000000L, ["feedname"] = "steam_community_announcements" }) } };
    private static JsonObject NoNews => new() { ["appnews"] = new JsonObject { ["newsitems"] = new JsonArray() } };

    [Fact]
    public void A_demos_own_trailer_and_news_come_first()
    {
        var i = SteamStoreInfo.Merge(5167480, Demo(movie: true), 4818880, Full, News("Demo news"), News("Full game news"));
        Assert.Equal("Demo trailer", i.Trailer!.Name);
        Assert.False(i.Trailer.FromFullGame);
        Assert.Equal("Demo news", i.News[0].Title);
        Assert.False(i.NewsFromBase);
        Assert.Equal(5167480, i.NewsAppId);
        Assert.Equal("https://store.steampowered.com/app/5167480/", i.OwnStoreUrl);
    }

    [Fact]
    public void An_empty_demo_section_borrows_the_full_games_marked_with_its_source()
    {
        var i = SteamStoreInfo.Merge(5167480, Demo(), 4818880, Full, NoNews, News("Full game news"));
        Assert.True(i.Trailer!.FromFullGame);
        Assert.Equal("https://store.steampowered.com/app/4818880/", i.Trailer.StoreUrl); // Watch on Steam opens the source
        Assert.True(i.NewsFromBase);
        Assert.Equal(4818880, i.NewsAppId);
        Assert.Equal("https://store.steampowered.com/news/app/4818880", i.NewsHubUrl);
    }

    [Fact]
    public void Trailer_only_news_only_and_confirmed_empty()
    {
        var trailerOnly = SteamStoreInfo.Merge(10, Full, null, null, NoNews, null);
        Assert.True(trailerOnly.HasMedia); Assert.Empty(trailerOnly.News);
        var newsOnly = SteamStoreInfo.Merge(11, new JsonObject { ["type"] = "game", ["name"] = "N" }, null, null, News("Only news"), null);
        Assert.True(newsOnly.HasMedia); Assert.Null(newsOnly.Trailer);
        var empty = SteamStoreInfo.Merge(12, new JsonObject { ["type"] = "game", ["name"] = "E" }, null, null, NoNews, null);
        Assert.False(empty.HasMedia); Assert.True(empty.MediaConfirmedEmpty);
    }

    [Fact]
    public void A_failed_news_request_is_not_empty_and_is_never_fresh()
    {
        var i = SteamStoreInfo.Merge(12, new JsonObject { ["type"] = "game", ["name"] = "E" }, null, null, null, null);
        i.NewsFailed = true;
        Assert.False(i.MediaConfirmedEmpty);
        Assert.False(SteamStoreReader.Fresh(i, i.FetchedUtc.AddMinutes(1)));
    }

    [Fact]
    public void The_legacy_shape_still_reads_news_as_the_full_games()
    {
        var i = SteamStoreInfo.Merge(5167480, Demo(), 4818880, Full, News("Full game news"));
        Assert.True(i.NewsFromBase);
        Assert.Equal(4818880, i.BaseAppId);
    }

    [Fact]
    public void Steam_dynamiclink_tags_become_link_lines()
    {
        var blocks = SteamNewsText.Blocks("Sale now!\n[dynamiclink href=\"https://store.steampowered.com/app/658620/Wonderful_Everyday/\"]And wishlist COCORO");
        Assert.Contains(blocks, b => b.Kind == NewsBlockKind.Link && b.Url!.Contains("/app/658620/"));
        Assert.DoesNotContain(blocks, b => b.Text.Contains("dynamiclink"));
    }
}

public class V162TitleMatchTests
{
    [Theory]
    [InlineData("ef - the latter tale. (All Ages)", "ef latter", 2)]
    [InlineData("ef - the latter tale. (All Ages)", "EF LATTER", 2)]
    [InlineData("ef - the latter tale. (All Ages)", "ef - the", 1)]
    [InlineData("ef - the first tale. (All Ages)", "ef latter", -1)]
    [InlineData("Alien: Isolation", "alien isolation", 0)]
    [InlineData("Alien: Isolation", "lation", 3)]
    [InlineData("Silent Hill 3", "", 5)]
    public void Words_in_any_order_of_appearance_match(string title, string q, int rank) => Assert.Equal(rank, VNLibrary.Core.Models.TitleMatch.Rank(title, q));

    [Fact]
    public void An_appid_or_a_store_link_is_an_exact_lookup()
    {
        Assert.Equal(0, VNLibrary.Core.Models.TitleMatch.Rank("Anything", "1011220", 1011220));
        Assert.Equal(1011220, VNLibrary.Core.Models.TitleMatch.SteamAppIdOf("https://store.steampowered.com/app/1011220/ef__the_latter_tale/"));
        Assert.Equal(1011220, VNLibrary.Core.Models.TitleMatch.SteamAppIdOf(" 1011220 "));
        Assert.Null(VNLibrary.Core.Models.TitleMatch.SteamAppIdOf("ef latter"));
        Assert.Equal("v1234", VNLibrary.Core.Models.TitleMatch.VndbIdOf("https://vndb.org/v1234"));
        Assert.Equal("v1234", VNLibrary.Core.Models.TitleMatch.VndbIdOf("V1234"));
    }
}
