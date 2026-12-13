using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using VNLibrary.Core.Input;
using VNLibrary.Core.Models;

namespace VNLibrary.Tests;

/// <summary>v1.53: search titles keep punctuation, Wallpaper Abyss (Alpha Coders 4.0) rules, empty provider answers, effect help, repeat marks.</summary>
public class V153Tests
{
    [Theory]
    [InlineData("Alien: Isolation", false, "Alien: Isolation")]
    [InlineData("NieR:Automata™", false, "NieR:Automata")]
    [InlineData("007 First Light", false, "007 First Light")]
    [InlineData("Subarashiki Hibi ~Furenzoku Sonzai~", true, "Subarashiki Hibi")]
    [InlineData("Sakura no Uta -To Dance Over the Cherry Blossoms- Demo", true, "Sakura no Uta")]
    [InlineData("AI: The Somnium Files", true, "AI: The Somnium Files")]
    public void SearchTitle_keeps_the_full_title(string title, bool vn, string want) => Assert.Equal(want, ImageSearch.SearchTitle(title, vn));

    [Fact]
    public void Broader_search_is_separate_and_only_when_different()
    {
        Assert.Equal("Alien", ImageSearch.BroaderTitle("Alien: Isolation", vn: false));
        Assert.Null(ImageSearch.BroaderTitle("007 First Light", vn: false));
        Assert.Equal("alien_isolation", BackgroundSearchRules.TagWords("Alien: Isolation"));
        Assert.Equal("sakura_no_uta", BackgroundSearchRules.TagWords("Sakura no Uta -Sakura no Mori no Ue o Mau-")); // v1.50 expectation unchanged
    }

    private const string Ac = """
    {"contents":[
      {"content_id":1409825,"content_type":"wallpaper","width":3840,"height":2160,"src":"https://images8.alphacoders.com/140/1409825.jpg","thumb":"https://images8.alphacoders.com/140/thumb-1409825.jpg","thumb_350":"https://images8.alphacoders.com/140/thumb-350-1409825.jpg","url_page":"https://wall.alphacoders.com/big.php?i=1409825","file_type":"jpg"},
      {"content_id":2,"content_type":"wallpaper","width":1920,"height":1080,"src":"https://images8.alphacoders.com/1/2.jpg","thumb":"https://images8.alphacoders.com/1/thumb-2.jpg","url_page":"https://wall.alphacoders.com/big.php?i=2"},
      {"content_id":3,"content_type":"wallpaper","width":5000,"height":3000,"src":"http://insecure.example/3.jpg","thumb":"https://images8.alphacoders.com/1/thumb-3.jpg"}
    ],"page":1,"success":true,"tag":{}}
    """;

    [Fact]
    public void AlphaCoders_parse_checks_size_and_https()
    {
        var r = BackgroundSearchRules.ParseAlphaCoders(JsonNode.Parse(Ac), BgSize.P2160, 1);
        Assert.Equal("ok", r.State);
        var h = Assert.Single(r.Hits);
        Assert.Equal((BgSource.AlphaCoders, "1409825", 3840, 2160), (h.Source, h.Id, h.Width, h.Height));
        Assert.Equal("https://images8.alphacoders.com/140/1409825.jpg", h.OriginalUrl);
        Assert.Equal(1, r.SizeFiltered);
        Assert.False(r.More);
        Assert.Equal("badkey", BackgroundSearchRules.ParseAlphaCoders(JsonNode.Parse("""{"error":"invalid_auth","success":false}"""), BgSize.Any, 1).State);
        Assert.Equal("rate_limited", BackgroundSearchRules.ParseAlphaCoders(JsonNode.Parse("""{"error":"rate_limit","success":false,"window":"minute"}"""), BgSize.Any, 1).State);
        Assert.Equal("none", BackgroundSearchRules.ParseAlphaCoders(JsonNode.Parse("""{"contents":[],"page":1,"success":true}"""), BgSize.Any, 1).State);
    }

    [Fact]
    public void AlphaCoders_query_sizes_and_term()
    {
        var q = BackgroundSearchRules.AlphaCodersQuery("https://api.alphacoders.com/4.0", "Alien: Isolation", BgSize.P2160, 2, "k");
        Assert.StartsWith("https://api.alphacoders.com/4.0/search?auth=k&term=Alien%3A%20Isolation&content_type=wallpaper", q);
        Assert.Contains("&page=2", q);
        Assert.EndsWith("&width=3840&height=2160&operator=min", q);
        Assert.DoesNotContain("width=", BackgroundSearchRules.AlphaCodersQuery("https://x/4.0", "a", BgSize.Any, 1, "k"));
    }

    private sealed class Seq(params (HttpStatusCode, string)[] answers) : HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var (code, body) = answers[Math.Min(Calls++, answers.Length - 1)];
            return Task.FromResult(new HttpResponseMessage(code) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    [Fact]
    public async Task Empty_answer_is_retried_once_then_reported_as_empty()
    {
        const string heroes = """{"success":true,"data":[{"id":1,"width":3840,"height":2160,"url":"https://cdn2.steamgriddb.com/hero/a.png","thumb":"https://cdn2.steamgriddb.com/thumb/a.jpg"}]}""";
        var once = new Seq((HttpStatusCode.OK, ""), (HttpStatusCode.OK, heroes));
        var c1 = new BackgroundSearchClient(http: new HttpClient(once)) { SteamGridDbKey = () => "0123456789abcdef0123456789abcdef" };
        var r1 = await c1.SearchSteamGridDbAsync("007 First Light", 3768760, null, BgSize.Any, 1, CancellationToken.None);
        Assert.Equal(("ok", 2), (r1.State, once.Calls));
        var twice = new Seq((HttpStatusCode.OK, ""), (HttpStatusCode.OK, " "));
        var c2 = new BackgroundSearchClient(http: new HttpClient(twice)) { SteamGridDbKey = () => "0123456789abcdef0123456789abcdef" };
        Assert.Equal("empty", (await c2.SearchSteamGridDbAsync("007 First Light", 3768760, null, BgSize.Any, 1, CancellationToken.None)).State);
    }

    [Fact]
    public void Hold_repeat_is_marked()
    {
        var input = new PadNavInput();
        var buf = new List<NavCommand>();
        var rest = GamepadSnapshot.Disconnected with { Connected = true };
        input.Update(rest, 0.01, buf);
        var held = rest with { Buttons = GamepadSnapshot.Bit(PadButton.DpadRight) };
        input.Update(held, 0.01, buf);
        Assert.False(input.LastWasRepeat);
        Assert.Equal([NavCommand.Right], buf);
        buf.Clear(); input.Update(held, 0.45, buf);
        Assert.True(input.LastWasRepeat);
        Assert.Equal([NavCommand.Right], buf);
    }

    [Fact]
    public void Effects_say_what_they_do() =>
        Assert.All(Enum.GetValues<RotationEffect>(), e => Assert.False(string.IsNullOrWhiteSpace(WallpaperSetStore.EffectHelp(e))));
}
