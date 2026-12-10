using System.Net;
using System.Text.Json.Nodes;
using VNLibrary.Core.Games;
using VNLibrary.Core.Inbox;
using VNLibrary.Core.Models;
using VNLibrary.Core.Storage;

namespace VNLibrary.Tests;

/// <summary>v1.49: Game Shelf Series (the service's answer, cards, cache, an older service) and the larger VN Details covers.</summary>
public class V149Tests
{
    // a trimmed copy of the service's live answer for Silent Hill 4 (2026-12-10)
    private const string Sh4 = """
    {"id":"igdb:483","series":{"name":"Silent Hill","collections":[63]},"source":"IGDB","games":[
     {"id":"igdb:480","title":"Silent Hill","year":1999,"label":"Original","of":null,"status":"released","cover":"https://images.igdb.com/igdb/image/upload/t_cover_big/co1.jpg","pc":false,"platforms":["PS1"],"also":[],"url":"https://www.igdb.com/games/silent-hill","current":false},
     {"id":"igdb:481","title":"Silent Hill 2","year":2001,"label":"Original","of":null,"status":"released","cover":"https://images.igdb.com/igdb/image/upload/t_cover_big/co2.jpg","pc":false,"platforms":["PS2"],"also":[],"url":"https://www.igdb.com/games/silent-hill-2","current":false},
     {"id":"igdb:22066","title":"Silent Hill 2: Restless Dreams","year":2001,"label":"Expanded edition","of":{"id":"igdb:481","title":"Silent Hill 2","year":2001},"status":"released","cover":null,"pc":true,"platforms":["PC"],"also":["steam:0"],"url":null,"current":false},
     {"id":"igdb:483","title":"Silent Hill 4: The Room","year":2004,"label":null,"of":null,"status":"released","cover":"https://evil.example/x.jpg","pc":true,"platforms":["PC"],"also":[],"url":"https://www.igdb.com/games/silent-hill-4-the-room","current":true},
     {"id":"igdb:483","title":"Silent Hill 4: The Room (again)","year":2004,"label":null,"of":null,"status":"released","cover":null,"pc":true,"platforms":[],"also":[],"url":null,"current":true},
     {"id":"igdb:222341","title":"Silent Hill 2","year":2024,"label":"Remake","of":{"id":"igdb:481","title":"Silent Hill 2","year":2001},"status":"released","cover":"https://images.igdb.com/igdb/image/upload/t_cover_big/co3.jpg","pc":true,"platforms":["PC","PS5"],"also":["steam:2124490"],"url":"https://www.igdb.com/games/silent-hill-2--1","current":false},
     {"id":"igdb:349441","title":"Silent Hill","year":null,"label":"Remake","of":{"id":"igdb:480","title":"Silent Hill","year":1999},"status":"upcoming","cover":null,"pc":false,"platforms":[],"also":[],"url":null,"current":false},
     {"id":"not-an-id","title":"x","year":1,"current":false}
    ]}
    """;

    [Fact]
    public void Series_answer_parses_with_labels_and_one_card_per_game()
    {
        var s = GameSeriesRules.Parse(JsonNode.Parse(Sh4), "IGDB:483")!;
        Assert.Equal("igdb:483", s.Id);
        Assert.Equal("Silent Hill", s.Name);
        Assert.Equal([63], s.Collections);
        Assert.Equal(["igdb:480", "igdb:481", "igdb:22066", "igdb:483", "igdb:222341", "igdb:349441"], s.Games.Select(g => g.Id)); // duplicate and bad id dropped
        Assert.Single(s.Games, g => g.Current);
        Assert.True(s.HasOthers);
        var original = s.Games.Single(g => g.Id == "igdb:481");
        var remake = s.Games.Single(g => g.Id == "igdb:222341");
        // the original Silent Hill 2 and the 2024 remake share a title but never a card line or a relation
        Assert.Equal(original.Title, remake.Title);
        Assert.Equal("2001 · Original", GameSeriesRules.CardLine(original));
        Assert.Equal("2024 · Remake", GameSeriesRules.CardLine(remake));
        Assert.Equal("Remake of Silent Hill 2 (2001)", GameSeriesRules.Relation(remake));
        Assert.Equal("The original release", GameSeriesRules.Relation(original));
        Assert.Equal("Expanded edition of Silent Hill 2 (2001)", GameSeriesRules.Relation(s.Games.Single(g => g.Id == "igdb:22066")));
        Assert.Equal("TBA · Remake", GameSeriesRules.CardLine(s.Games.Single(g => g.Id == "igdb:349441")));
        Assert.Null(GameSeriesRules.Relation(s.Games.Single(g => g.Current)));
        // covers only from IGDB's picture host, at the sharper size; IGDB pages only
        Assert.Equal("https://images.igdb.com/igdb/image/upload/t_cover_big_2x/co3.jpg", remake.CoverUrl);
        Assert.Null(s.Games.Single(g => g.Current).CoverUrl);
        Assert.Equal(["steam:2124490"], remake.AlsoIds);
    }

    [Fact]
    public void Standalone_or_foreign_answers_have_no_series()
    {
        Assert.False(GameSeriesRules.Parse(JsonNode.Parse("""{"id":"igdb:9643","series":null,"games":[],"source":"IGDB"}"""), "igdb:9643")!.HasOthers);
        // only the game itself
        var one = GameSeriesRules.Parse(JsonNode.Parse("""{"games":[{"id":"igdb:9643","title":"Return of the Obra Dinn","year":2018,"current":true}]}"""), "igdb:9643")!;
        Assert.Empty(one.Games);
        // an answer about another game is never shown for this one
        Assert.Empty(GameSeriesRules.Parse(JsonNode.Parse(Sh4), "igdb:482")!.Games);
        Assert.Null(GameSeriesRules.Parse(null, "igdb:483"));
    }

    [Fact]
    public void Card_lines_for_plain_entries_and_statuses()
    {
        Assert.Equal("2004", GameSeriesRules.CardLine(new GameSeriesMember { Year = 2004 }));
        Assert.Equal("2014 · Delisted", GameSeriesRules.CardLine(new GameSeriesMember { Year = 2014, Status = "delisted" }));
        Assert.Equal("2027 · Upcoming", GameSeriesRules.CardLine(new GameSeriesMember { Year = 2027, Status = "upcoming" }));
        Assert.Equal("TBA", GameSeriesRules.CardLine(new GameSeriesMember { Status = "upcoming" }));
    }

    [Fact]
    public void Cache_is_fresh_for_a_week_and_round_trips()
    {
        var now = new DateTime(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);
        Assert.True(GameSeriesRules.IsFresh(new GameSeries { FetchedUtc = now.AddDays(-6) }, now));
        Assert.False(GameSeriesRules.IsFresh(new GameSeries { FetchedUtc = now.AddDays(-8) }, now));
        Assert.False(GameSeriesRules.IsFresh(new GameSeries { FetchedUtc = now.AddDays(2) }, now)); // a clock jump never pins it
        Assert.False(GameSeriesRules.IsFresh(null, now));
        var dir = Path.Combine(Path.GetTempPath(), "vnl-v149-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new GameShelfStore(new AppPaths(dir));
            Assert.Null(store.ReadSeries("igdb:483"));
            var s = GameSeriesRules.Parse(JsonNode.Parse(Sh4), "igdb:483")!;
            store.WriteSeries(s);
            var back = store.ReadSeries("igdb:483")!;
            Assert.Equal(s.Games.Select(g => (g.Id, g.Label, g.Year, g.Of?.Id)), back.Games.Select(g => (g.Id, g.Label, g.Year, g.Of?.Id)));
            Assert.True(File.Exists(Path.Combine(dir, "cache", "games", "igdb_483", "series.json")));
            File.WriteAllText(Path.Combine(dir, "cache", "games", "igdb_483", "series.json"), "{ not json");
            Assert.Null(store.ReadSeries("igdb:483")); // unreadable cache: no Series, no crash
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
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

    private static readonly InboxConnection Conn = new("https://inbox.example.org/", "launcher-token-0123456789abcdef");

    [Fact]
    public async Task SeriesAsync_states()
    {
        var ok = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Sh4) });
        using (var cat = new GameCatalog(ok) { Remote = () => Conn })
        {
            var (s, state) = await cat.SeriesAsync("igdb:483");
            Assert.Equal("ok", state);
            Assert.Equal(6, s!.Games.Count);
            Assert.Equal("/v1/games/catalog/series?id=igdb%3A483", ok.Asked.Single());
            Assert.Equal("not_igdb", (await cat.SeriesAsync("steam:2124490")).State);   // other catalogs: never asked
            Assert.Single(ok.Asked);
        }
        // a service before 1.49 has no such route: 404 → no Series (Details keep working)
        var old = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("""{"error":"not found"}""") });
        using (var cat = new GameCatalog(old) { Remote = () => Conn })
            Assert.Equal((null, "unsupported"), await cat.SeriesAsync("igdb:483"));
        var down = new FakeHandler(_ => throw new HttpRequestException("refused"));
        using (var cat = new GameCatalog(down) { Remote = () => Conn })
            Assert.Equal((null, "unavailable"), await cat.SeriesAsync("igdb:483"));
        var bad = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.BadGateway));
        using (var cat = new GameCatalog(bad) { Remote = () => Conn })
            Assert.Equal((null, "unavailable"), await cat.SeriesAsync("igdb:483"));
        using (var cat = new GameCatalog(ok))
            Assert.Equal((null, "no_service"), await cat.SeriesAsync("igdb:483")); // Add from phone not set up
    }

    // ---------- VN Details covers ----------

    [Theory]
    [InlineData(0.88, 144, 216, 162, 243)]  // Compact
    [InlineData(1.0, 144, 216, 162, 243)]   // Default
    [InlineData(1.14, 128, 192, 136, 204)]  // Large
    public void Details_covers_are_a_little_larger_and_keep_2_by_3(double uiScale, double lw, double lh, double ww, double wh)
    {
        double layoutH = 1080 / uiScale;
        Assert.Equal((lw, lh), DetailsPoster.Library(layoutH));
        Assert.Equal((ww, wh), DetailsPoster.Want(layoutH));
        Assert.Equal(2.0 / 3, lw / lh, 3);
        Assert.Equal(2.0 / 3, ww / wh, 3);
        Assert.True(lw > 104 && lw / 104 <= 1.4);                    // was 104×156: moderately larger
        Assert.True(ww >= 136 && ww / (uiScale > 1.1 ? 124 : 150) <= 1.12);
        Assert.Equal(lw - 104, DetailsPoster.LibraryExtraWidth(layoutH)); // the title row takes exactly the extra width
    }
}
