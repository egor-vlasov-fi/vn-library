using System.Net;
using System.Text.Json.Nodes;
using VNLibrary.Core.Games;
using VNLibrary.Core.Inbox;
using VNLibrary.Core.Models;
using VNLibrary.Core.Steam;

namespace VNLibrary.Tests;

/// <summary>v1.50: background search rules (Wallhaven / Danbooru answers), Steam → IGDB resolve states, larger VN Details covers, the key rule.</summary>
public class V150Tests
{
    // trimmed from live answers (2026-12-11) plus edge cases: an NSFW item and a portrait one must never be offered
    private const string Wallhaven = """
    {"data":[
     {"id":"3kejov","url":"https://wallhaven.cc/w/3kejov","path":"https://w.wallhaven.cc/full/3k/wallhaven-3kejov.jpg","dimension_x":5831,"dimension_y":3280,"purity":"sfw","source":"https://its-midnight-reaper.deviantart.com/art/NieR-692005760","thumbs":{"small":"https://th.wallhaven.cc/small/3k/3kejov.jpg"}},
     {"id":"aaaaaa","url":"https://wallhaven.cc/w/aaaaaa","path":"https://w.wallhaven.cc/full/aa/wallhaven-aaaaaa.png","dimension_x":3840,"dimension_y":2400,"purity":"sfw","source":"","thumbs":{"small":"https://th.wallhaven.cc/small/aa/aaaaaa.jpg"}},
     {"id":"bbbbbb","url":"https://wallhaven.cc/w/bbbbbb","path":"https://w.wallhaven.cc/full/bb/wallhaven-bbbbbb.jpg","dimension_x":3840,"dimension_y":2160,"purity":"sketchy","thumbs":{"small":"https://th.wallhaven.cc/small/bb/bbbbbb.jpg"}},
     {"id":"cccccc","url":"https://wallhaven.cc/w/cccccc","path":"https://w.wallhaven.cc/full/cc/wallhaven-cccccc.jpg","dimension_x":2160,"dimension_y":3840,"purity":"sfw","thumbs":{"small":"https://th.wallhaven.cc/small/cc/cccccc.jpg"}},
     {"id":"dddddd","url":"https://wallhaven.cc/w/dddddd","path":"https://w.wallhaven.cc/full/dd/wallhaven-dddddd.jpg","dimension_x":2560,"dimension_y":1440,"purity":"sfw","thumbs":{"small":"https://th.wallhaven.cc/small/dd/dddddd.jpg"}}
    ],"meta":{"current_page":1,"last_page":11,"total":257}}
    """;

    [Fact]
    public void Wallhaven_keeps_sfw_landscape_originals_of_the_size_16_by_9_first()
    {
        var r = BackgroundSearchRules.ParseWallhaven(JsonNode.Parse(Wallhaven), BgSize.P1440);
        Assert.Equal("ok", r.State);
        Assert.True(r.More);
        Assert.Equal(["3kejov", "dddddd", "aaaaaa"], r.Hits.Select(h => h.Id)); // 16:9 first, then 16:10; sketchy and portrait never
        Assert.Equal("5831×3280", r.Hits[0].Dimensions);
        Assert.Equal("https://w.wallhaven.cc/full/3k/wallhaven-3kejov.jpg", r.Hits[0].OriginalUrl);
        var k4 = BackgroundSearchRules.ParseWallhaven(JsonNode.Parse(Wallhaven), BgSize.P2160);
        Assert.Equal(["3kejov", "aaaaaa"], k4.Hits.Select(h => h.Id)); // 2560×1440 is not 4K
        Assert.Equal("none", BackgroundSearchRules.ParseWallhaven(JsonNode.Parse("""{"data":[],"meta":{"current_page":1,"last_page":1}}"""), BgSize.P1440).State);
        var q = BackgroundSearchRules.WallhavenQuery("https://wallhaven.cc/api/v1", "NieR:Automata", BgSize.P2160, 2);
        Assert.Contains("purity=100", q); Assert.Contains("atleast=3840x2160", q); Assert.Contains("ratios=landscape", q); Assert.Contains("page=2", q);
    }

    [Fact]
    public void Danbooru_picks_the_copyright_tag_and_keeps_general_large_landscape_posts()
    {
        var tags = JsonNode.Parse("""[{"name":"tsui_no_sora","post_count":164,"category":3},{"name":"tsui_no_sora_(remake)","post_count":137,"category":3},{"name":"sora_(x)","post_count":900,"category":4}]""");
        Assert.Equal("tsui_no_sora", BackgroundSearchRules.PickTag(tags, "Tsui no Sora"));
        Assert.Equal("tsui_no_sora_(remake)", BackgroundSearchRules.PickTag(tags, "Tsui no Sora Remake")); // the same words, punctuation aside
        Assert.Equal("tsui_no_sora", BackgroundSearchRules.PickTag(tags, "Tsui")); // otherwise the most used copyright tag
        Assert.Contains("%2Atsui%2Ano%2Asora%2Aremake%2A", BackgroundSearchRules.DanbooruTagsQuery("https://danbooru.donmai.us", "Tsui no Sora Remake"));
        Assert.Null(BackgroundSearchRules.PickTag(JsonNode.Parse("[]"), "x"));
        Assert.Equal("sakura_no_uta", BackgroundSearchRules.TagWords("Sakura no Uta -Sakura no Mori no Ue o Mau-"));
        var posts = JsonNode.Parse("""
        [{"id":1,"rating":"g","image_width":3840,"image_height":2160,"file_url":"https://cdn.donmai.us/original/a.jpg","preview_file_url":"https://cdn.donmai.us/180x180/a.jpg","source":"https://x.com/a"},
         {"id":2,"rating":"s","image_width":3840,"image_height":2160,"file_url":"https://cdn.donmai.us/original/b.jpg","preview_file_url":"https://cdn.donmai.us/180x180/b.jpg"},
         {"id":3,"rating":"g","image_width":1014,"image_height":1546,"file_url":"https://cdn.donmai.us/original/c.jpg","preview_file_url":"https://cdn.donmai.us/180x180/c.jpg"},
         {"id":4,"rating":"g","image_width":2600,"image_height":1500,"file_url":"https://cdn.donmai.us/original/d.png","preview_file_url":"https://cdn.donmai.us/180x180/d.jpg"}]
        """);
        var r = BackgroundSearchRules.ParseDanbooru(posts, BgSize.P1440, "sakura_no_uta");
        Assert.Equal(["1", "4"], r.Hits.Select(h => h.Id));
        Assert.Equal("https://danbooru.donmai.us/posts/1", r.Hits[0].PageUrl);
        Assert.Equal(["1"], BackgroundSearchRules.ParseDanbooru(posts, BgSize.P2160, "sakura_no_uta").Hits.Select(h => h.Id));
        Assert.Contains("rating%3Ag", BackgroundSearchRules.DanbooruPostsQuery("https://danbooru.donmai.us", "sakura_no_uta", 1));
        Assert.StartsWith("https://www.pinterest.com/search/pins/?q=", BackgroundSearchRules.PinterestUrl("Sakura no Uta"));
    }

    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<string> Asked { get; } = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Asked.Add(request.RequestUri!.PathAndQuery);
            return Task.FromResult(answer(request));
        }
    }

    [Fact]
    public async Task Background_search_states_offline_rate_limited_and_none()
    {
        BackgroundSearchClient C(Func<HttpRequestMessage, HttpResponseMessage> a) => new("https://wh.example/api/v1", "https://db.example", new HttpClient(new FakeHandler(a)));
        Assert.Equal("offline", (await C(_ => throw new HttpRequestException("down")).SearchAsync(BgSource.Wallhaven, "x", BgSize.P1440, 1, null, default)).State);
        Assert.Equal("rate_limited", (await C(_ => new HttpResponseMessage((HttpStatusCode)429)).SearchAsync(BgSource.Wallhaven, "x", BgSize.P1440, 1, null, default)).State);
        Assert.Equal("none", (await C(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("[]") }).SearchAsync(BgSource.Danbooru, "x", BgSize.P1440, 1, null, default)).State);
        Assert.Equal("ok", (await C(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Wallhaven) }).SearchAsync(BgSource.Wallhaven, "NieR", BgSize.P1440, 1, null, default)).State);
    }

    private static readonly InboxConnection Conn = new("https://inbox.example.org/", "launcher-token-0123456789abcdef");

    [Fact]
    public async Task Steam_apps_resolve_to_igdb_only_by_the_explicit_mapping()
    {
        async Task<(string?, string)> R(string answer, HttpStatusCode code = HttpStatusCode.OK, string id = "steam:524220")
        {
            using var cat = new GameCatalog(new FakeHandler(_ => new HttpResponseMessage(code) { Content = new StringContent(answer) })) { Remote = () => Conn };
            return await cat.ResolveIgdbAsync(id);
        }
        Assert.Equal(("igdb:11208", "ok"), await R("""{"id":"steam:524220","status":"ok","igdb":"igdb:11208","title":"NieR:Automata","year":2017}"""));
        Assert.Equal((null, "ambiguous"), await R("""{"status":"ambiguous","igdb":null,"candidates":[{"id":"igdb:1"},{"id":"igdb:2"}]}"""));
        Assert.Equal((null, "none"), await R("""{"status":"none","igdb":null}"""));
        Assert.Equal((null, "unsupported"), await R("""{"error":"not found"}""", HttpStatusCode.NotFound));
        Assert.Equal((null, "unavailable"), await R("", HttpStatusCode.BadGateway));
        Assert.Equal((null, "unavailable"), await R("""{"status":"ok","igdb":"steam:5"}""")); // an answer that isn't an IGDB id is never used
        Assert.Equal((null, "not_store"), await R("{}", id: "igdb:11208"));
        using var none = new GameCatalog(new FakeHandler(_ => throw new InvalidOperationException()));
        Assert.Equal((null, "no_service"), await none.ResolveIgdbAsync("steam:220"));
    }

    [Theory]
    [InlineData(0.88, 176)] // Compact
    [InlineData(1.0, 163)]  // Default
    [InlineData(1.14, 143)] // Large
    public void Vn_details_cover_is_about_8_to_9_percent_of_the_screen(double uiScale, double w)
    {
        double layoutH = 1080 / uiScale;
        var (pw, ph) = DetailsPoster.Library(layoutH);
        Assert.Equal(w, pw);
        Assert.Equal(Math.Round(pw * 1.5), ph);
        double share = pw * uiScale / 1920; // on screen
        Assert.InRange(share, 0.078, 0.092);
        Assert.Equal(uiScale > 1.1 ? (136.0, 204.0) : (162.0, 243.0), DetailsPoster.Want(layoutH)); // Want to read unchanged
    }

    [Fact]
    public void Steam_key_rule_accepts_a_pasted_key_with_spaces_around_it()
    {
        Assert.True(SteamOwnedService.LooksLikeKey("  0123456789ABCDEF0123456789ABCDEF \r\n"));
        Assert.False(SteamOwnedService.LooksLikeKey("0123456789ABCDEF0123456789ABCDE"));
    }
}
