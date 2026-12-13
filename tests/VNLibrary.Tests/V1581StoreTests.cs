using System.Text.Json.Nodes;
using VNLibrary.Core.Steam;
using Xunit;

namespace VNLibrary.Tests;

/// <summary>v1.58.1 Steam store data for an entry VNDB has nothing for (Sakura no Uta's demo 5167480, full game 4818880).</summary>
public class V1581StoreTests
{
    // the shapes of the live answers (2026-12-13), trimmed: the demo's page is empty, the full game has text, media and a date
    private static JsonNode Demo => JsonNode.Parse("""
        {"5167480":{"success":true,"data":{"type":"demo","name":"Sakura no Uta -To Dance Over the Cherry Blossoms- Demo","short_description":"","about_the_game":"",
          "fullgame":{"appid":"4818880","name":"Sakura no Uta"},"release_date":{"coming_soon":false,"date":"14 Oct, 2026"}}}}
        """)!;
    private static JsonNode Full => JsonNode.Parse("""
        {"4818880":{"success":true,"data":{"type":"game","name":"Sakura no Uta","short_description":"What comes after happiness?","about_the_game":"<p>What comes after happiness?</p><p>The multiple award-winning visual novel from Makura is here at last! A long text that is clearly the full description of the game.</p>",
          "developers":["Makura"],"release_date":{"coming_soon":true,"date":"16 Dec, 2026"},
          "screenshots":[{"id":0,"path_thumbnail":"https://shared.akamai.steamstatic.com/a/ss_1.600x338.jpg","path_full":"https://shared.akamai.steamstatic.com/a/ss_1.1920x1080.jpg"},
                         {"id":1,"path_thumbnail":"http://insecure.example/ss_2.600x338.jpg","path_full":"http://insecure.example/ss_2.1920x1080.jpg"}],
          "movies":[{"id":9,"name":"Sakura no Uta Trailer","thumbnail":"https://shared.akamai.steamstatic.com/a/movie.jpg","highlight":true,"hls_h264":"https://video.akamai.steamstatic.com/a/hls.m3u8"}]}}}
        """)!;
    private static JsonNode News => JsonNode.Parse("""
        {"appnews":{"newsitems":[{"title":"Demo out now","url":"https://steamstore-a.akamaihd.net/news/externalpost/steam_community_announcements/1","date":1792000000,"feedlabel":"Community Announcements"}]}}
        """)!;

    [Fact]
    public void Demo_page_empty_is_filled_from_its_full_game_and_keeps_its_own_identity()
    {
        var own = SteamStoreInfo.Data(Demo, 5167480);
        Assert.Equal(4818880, SteamStoreInfo.FullGameOf(own));
        var i = SteamStoreInfo.Merge(5167480, own, 4818880, SteamStoreInfo.Data(Full, 4818880), News);
        Assert.Equal(5167480, i.AppId);
        Assert.Equal("Sakura no Uta -To Dance Over the Cherry Blossoms- Demo", i.Name);
        Assert.Equal(4818880, i.BaseAppId);
        Assert.True(i.DescriptionFromBase);
        Assert.StartsWith("What comes after happiness?", i.Description);
        Assert.True(i.ShotsFromBase);
        Assert.Single(i.Shots); // the http picture is dropped
        Assert.Equal((1920, 1080), (i.Shots[0].Width, i.Shots[0].Height));
        Assert.NotNull(i.Trailer);
        Assert.Single(i.News);
        Assert.Equal("Demo out 14 Oct 2026 · full game coming 16 Dec 2026", i.ReleaseLine());
        Assert.Equal("https://store.steampowered.com/app/4818880/", i.StoreUrl);
    }

    [Fact]
    public void Without_a_known_parent_nothing_is_taken_from_another_app()
    {
        var i = SteamStoreInfo.Merge(5167480, SteamStoreInfo.Data(Demo, 5167480), null, null, null);
        Assert.Null(i.BaseAppId);
        Assert.Null(i.Description);
        Assert.Empty(i.Shots);
        Assert.Equal("Demo out 14 Oct 2026", i.ReleaseLine());
    }

    [Theory]
    [InlineData("https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/4818880/ss_x.1920x1080.jpg", true)]
    [InlineData("https://cdn.fastly.steamstatic.com/x.jpg", true)]
    [InlineData("https://steamcdn-a.akamaihd.net/x.jpg", true)]
    [InlineData("https://t.vndb.org/sf/12/34.jpg", true)]
    [InlineData("http://shared.akamai.steamstatic.com/x.jpg", false)]
    [InlineData("https://steamstatic.com.evil.example/x.jpg", false)]
    [InlineData("https://evil-steamstatic.com/x.jpg", false)]
    [InlineData("https://example.com/x.jpg", false)]
    public void Image_hosts_are_vndb_and_steam_cdns_over_https_only(string url, bool ok) => Assert.Equal(ok, ImageHosts.Allowed(url));

    [Fact]
    public void News_from_outside_Steam_opens_the_games_news_hub()
    {
        Assert.Equal("https://steamstore-a.akamaihd.net/news/externalpost/x/1", SteamStoreInfo.NewsUrl("https://steamstore-a.akamaihd.net/news/externalpost/x/1", 4818880));
        Assert.Equal("https://store.steampowered.com/news/app/4818880", SteamStoreInfo.NewsUrl("https://blog.example.com/post", 4818880));
    }
}
