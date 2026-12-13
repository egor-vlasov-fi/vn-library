using System.Text.Json.Nodes;
using VNLibrary.Core.Steam;

namespace VNLibrary.Tests;

/// <summary>v1.59 Trailer &amp; News: the news reader's blocks, the trailer's origin and playable streams, news contents in the cache.</summary>
public class V159MediaTests
{
    // Sakura no Uta (4818880), Steam community announcement 18379550, as GetNewsForApp returns it (maxlength=0)
    private const string Sakura = "[h1]Wishlist now ➡[/h1]\n\nhttps://store.steampowered.com/app/4818880\n[img]{STEAM_CLAN_IMAGE}/46204712/75d7a377a08e71407f41baf62a27531abacc6ad3.png[/img]\n\n" +
        "[h2]Wishlist Upcoming Games from Shiravune and Co-FUN Games➡[/h2]\nhttps://store.steampowered.com/app/4264270\nhttps://store.steampowered.com/app/3397100/Eye_of_the_Incubus/?curator_clanid=35756289\n\n\n" +
        "[hr][/hr]\nFollow Shiravune for our latest news:\n[url=https://store.steampowered.com/publisher/shiravune/]Steam Publisher Page[/url]\n[url=https://twitter.com/shiravune]Twitter[/url]\n";

    [Fact]
    public void Sakura_announcement_reads_as_headings_links_a_picture_and_text()
    {
        var b = SteamNewsText.Blocks(Sakura);
        Assert.Equal(NewsBlockKind.Heading, b[0].Kind); Assert.Equal("Wishlist now ➡", b[0].Text); Assert.Equal(1, b[0].Level);
        Assert.Contains(b, x => x.Kind == NewsBlockKind.Image && x.Url == "https://clan.akamai.steamstatic.com/images/46204712/75d7a377a08e71407f41baf62a27531abacc6ad3.png");
        var links = b.Where(x => x.Kind == NewsBlockKind.Link).ToList();
        Assert.Contains(links, l => l.Text == "store.steampowered.com/app/4818880" && l.Url == "https://store.steampowered.com/app/4818880");
        Assert.Contains(links, l => l.Text == "Steam Publisher Page" && l.Url == "https://store.steampowered.com/publisher/shiravune/");
        Assert.Contains(b, x => x.Kind == NewsBlockKind.Rule);
        Assert.Contains(b, x => x.Kind == NewsBlockKind.Paragraph && x.Text == "Follow Shiravune for our latest news:");
        Assert.DoesNotContain(b, x => x.Text.Contains('[') || x.Text.Contains("STEAM_CLAN_IMAGE"));
        Assert.Equal("https://clan.akamai.steamstatic.com/images/46204712/75d7a377a08e71407f41baf62a27531abacc6ad3.png", SteamNewsText.FirstImage(Sakura));
    }

    [Fact]
    public void Paragraphs_lists_and_inline_markup()
    {
        var b = SteamNewsText.Blocks("Patch [b]1.2[/b] is out.\nIt fixes things.\n\n[list][*]Saves load [i]faster[/i][*]Typo fixed[/list]\n[previewyoutube=dQw4w9WgXcQ;full][/previewyoutube]");
        Assert.Equal(new NewsBlock(NewsBlockKind.Paragraph, "Patch 1.2 is out. It fixes things."), b[0]);
        Assert.Equal(["Saves load faster", "Typo fixed"], b.Where(x => x.Kind == NewsBlockKind.Bullet).Select(x => x.Text));
        Assert.Contains(b, x => x.Kind == NewsBlockKind.Video && x.Url == "https://www.youtube.com/watch?v=dQw4w9WgXcQ");
    }

    [Fact]
    public void Html_posts_lose_scripts_and_foreign_pictures()
    {
        var b = SteamNewsText.Blocks("<h2>Big update</h2><p>Hello &amp; welcome.<br>Second line</p><script>alert(1)</script><img src=\"https://evil.example/x.png\"><img src=\"https://cdn.akamai.steamstatic.com/a.jpg\"><ul><li>One</li><li>Two</li></ul>");
        Assert.Equal("Big update", b.First(x => x.Kind == NewsBlockKind.Heading).Text);
        Assert.Contains(b, x => x.Text == "Hello & welcome.");
        Assert.DoesNotContain(b, x => x.Text.Contains("alert"));
        Assert.Equal(["https://cdn.akamai.steamstatic.com/a.jpg"], b.Where(x => x.Kind == NewsBlockKind.Image).Select(x => x.Url));
        Assert.Equal(["One", "Two"], b.Where(x => x.Kind == NewsBlockKind.Bullet).Select(x => x.Text));
        Assert.Empty(SteamNewsText.Blocks(null));
    }

    [Fact]
    public void Only_steam_video_or_a_loopback_test_stream_is_playable()
    {
        Assert.True(SteamStoreTrailer.PlayableUrl("https://video.akamai.steamstatic.com/store_trailers/4818880/x/hls_264_master.m3u8?t=1"));
        Assert.True(SteamStoreTrailer.PlayableUrl("http://127.0.0.1:8877/hls/master.m3u8"));
        Assert.False(SteamStoreTrailer.PlayableUrl("http://video.akamai.steamstatic.com/x.m3u8"));
        Assert.False(SteamStoreTrailer.PlayableUrl("https://evil.example/x.m3u8"));
        Assert.False(SteamStoreTrailer.PlayableUrl(null));
    }

    [Fact]
    public void A_demos_trailer_from_the_full_game_is_marked_and_news_keep_their_text()
    {
        var own = new JsonObject { ["type"] = "demo", ["name"] = "Demo", ["fullgame"] = new JsonObject { ["appid"] = "4818880" } };
        var full = new JsonObject
        {
            ["type"] = "game", ["name"] = "Sakura no Uta", ["short_description"] = "x",
            ["movies"] = new JsonArray(new JsonObject { ["name"] = "OP (English)", ["thumbnail"] = "https://shared.akamai.steamstatic.com/t.jpg", ["hls_h264"] = "https://video.akamai.steamstatic.com/a/hls_264_master.m3u8", ["highlight"] = true }),
        };
        var news = new JsonObject { ["appnews"] = new JsonObject { ["newsitems"] = new JsonArray(new JsonObject
        {
            ["title"] = "Wishlist now", ["url"] = "https://steamstore-a.akamaihd.net/news/externalpost/steam_community_announcements/18379550", ["date"] = 1783646809L,
            ["feedlabel"] = "Community Announcements", ["feedname"] = "steam_community_announcements", ["is_external_url"] = true, ["contents"] = Sakura, ["author"] = "Shiravune",
        }) } };
        var info = SteamStoreInfo.Merge(5167480, own, 4818880, full, news);
        Assert.True(info.Trailer!.FromFullGame);
        Assert.Equal("https://video.akamai.steamstatic.com/a/hls_264_master.m3u8", info.Trailer.Hls);
        Assert.Equal(Sakura, info.News[0].Contents);
        Assert.False(info.News[0].External); // a Steam announcement, even with is_external_url
        Assert.Equal(SteamStoreInfo.CurrentVersion, info.Version);
    }
}
