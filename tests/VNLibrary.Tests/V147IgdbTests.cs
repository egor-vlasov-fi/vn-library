using System.Net;
using System.Text.Json.Nodes;
using VNLibrary.Core.Games;
using VNLibrary.Core.Inbox;
using VNLibrary.Core.Models;

namespace VNLibrary.Tests;

/// <summary>v1.47 IGDB as Game Shelf's primary catalog (through the phone inbox service), rematches that keep everything local,
/// and no duplicate of a game the library already has.</summary>
public class V147IgdbTests
{
    // the service's answers, as vnl_inbox.py sends them for the recorded IGDB data (fixtures/igdb_silent_hill.json)
    private const string SearchAnswer = """
        {"query":"Silent Hill 2: Enhanced Edition","source":"IGDB","igdb":"ok","results":[
         {"id":"igdb:481","title":"Silent Hill 2","year":2001,"note":"PS2","cover":"https://images.igdb.com/igdb/image/upload/t_cover_big/co2vyg.jpg","pc":false,"also":[],"status":"none"},
         {"id":"igdb:222341","title":"Silent Hill 2","year":2024,"note":"Remake · Series X|S, PC, PS5","cover":"https://images.igdb.com/igdb/image/upload/t_cover_big/coavaf.jpg","pc":true,"also":["gog:2051029707","steam:2124490"]},
         {"id":"bogus:1","title":"x"},
         {"id":"igdb:22066","title":"Silent Hill 2: Restless Dreams","year":2001,"cover":"https://evil.example/c.jpg","pc":true,"also":[]}]}
        """;
    private const string DetailsAnswer = """
        {"game":{"id":"igdb:482","title":"Silent Hill 3","year":2003,"kind":"Puzzle, Adventure","developer":"Team Silent","description":"Heather Mason…",
         "platforms":["PC","PS2"],"pc":true,"cover":"https://images.igdb.com/igdb/image/upload/t_cover_big_2x/co3kol.jpg",
         "coverLarge":"https://images.igdb.com/igdb/image/upload/t_1080p/co3kol.jpg",
         "shots":["https://images.igdb.com/igdb/image/upload/t_1080p/sc8903.jpg","https://upload.wikimedia.org/wikipedia/en/a/a1/Shot.jpg","https://evil.example/s.jpg"],
         "also":[],"url":"https://www.igdb.com/games/silent-hill-3","source":"IGDB"},"status":"none"}
        """;

    [Theory]
    [InlineData("IGDB:481", "igdb:481")]
    [InlineData("igdb:0", null)]
    [InlineData("igdb:abc", null)]
    public void Igdb_ids(string id, string? expected)
    {
        Assert.Equal(expected, GameIds.Normalize(id));
        if (expected is not null) Assert.Equal("IGDB", GameIds.SourceName(expected));
    }

    [Fact]
    public void Service_answers_parse_and_only_igdb_pictures_are_taken()
    {
        var hits = GameCatalog.ParseRemoteHits(JsonNode.Parse(SearchAnswer));
        Assert.Equal(["igdb:481", "igdb:222341", "igdb:22066"], hits.Select(h => h.Id));
        Assert.Equal("Silent Hill 2 (2001)", hits[0].Label);
        Assert.Equal("Silent Hill 2 (2024)", hits[1].Label);                      // the remake is its own result
        Assert.Equal("https://images.igdb.com/igdb/image/upload/t_cover_big_2x/co2vyg.jpg", hits[0].CoverUrl); // sharper on the PC
        Assert.Contains("steam:2124490", hits[1].AlsoIds);
        Assert.Null(hits[2].CoverUrl);                                             // not IGDB's host: not downloaded
        var info = GameCatalog.ParseRemoteInfo(JsonNode.Parse(DetailsAnswer))!;
        Assert.Equal(("igdb:482", "Silent Hill 3", 2003, "Team Silent"), (info.Id, info.Title, info.Year, info.Developer));
        Assert.Equal(["PC", "PS2"], info.Platforms);
        Assert.Equal("https://images.igdb.com/igdb/image/upload/t_1080p/co3kol.jpg", info.CoverUrl);
        Assert.Equal("https://www.igdb.com/games/silent-hill-3", info.SourceUrl);
        Assert.Equal(["https://images.igdb.com/igdb/image/upload/t_1080p/sc8903.jpg"], info.Shots.Select(s => s.Url)); // no non-free Wikipedia, no other host
        Assert.Null(GameCatalog.FreeImage("https://upload.wikimedia.org/wikipedia/en/c/ca/Sh3_boxart.jpg"));
        Assert.NotNull(GameCatalog.FreeImage("https://upload.wikimedia.org/wikipedia/commons/a/ab/Free.jpg"));
    }

    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Seen { get; } = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) { Seen.Add(r); return Task.FromResult(answer(r)); }
    }

    private static HttpResponseMessage Json(string s, HttpStatusCode code = HttpStatusCode.OK) =>
        new(code) { Content = new StringContent(s, System.Text.Encoding.UTF8, "application/json") };

    [Fact]
    public async Task Search_and_details_go_through_the_service_with_the_launcher_token_only()
    {
        var h = new FakeHandler(r => r.RequestUri!.AbsolutePath switch
        {
            "/v1/games/catalog/search" => Json(SearchAnswer),
            "/v1/games/catalog/game" => Json(DetailsAnswer),
            _ => Json("{}", HttpStatusCode.NotFound),
        });
        using var cat = new GameCatalog(h) { Remote = () => new InboxConnection("https://inbox.example.org/", "launcher-token-0123456789abcdef") };
        var hits = await cat.SearchAsync("Silent Hill 2: Enhanced Edition");
        Assert.Equal("igdb:481", hits[0].Id);
        Assert.Equal(("IGDB", "ok"), (cat.LastSource, cat.LastIgdbState));
        var info = await cat.FetchAsync("igdb:482");
        Assert.Equal("Silent Hill 3", info!.Title);
        Assert.All(h.Seen, r => Assert.Equal("inbox.example.org", r.RequestUri!.Host)); // nothing goes to IGDB or Twitch from the PC
        Assert.All(h.Seen, r => Assert.Equal("Bearer launcher-token-0123456789abcdef", r.Headers.Authorization!.ToString()));
        Assert.Contains("q=Silent%20Hill%202%3A%20Enhanced%20Edition", h.Seen[0].RequestUri!.Query);
    }

    [Fact]
    public async Task Service_down_falls_back_to_this_pcs_keyless_search_and_igdb_details_stay_cached()
    {
        var h = new FakeHandler(r => r.RequestUri!.Host == "inbox.example.org" ? Json("{\"error\":\"down\"}", HttpStatusCode.BadGateway)
            : r.RequestUri.Host == "www.wikidata.org" && r.RequestUri.Query.Contains("wbsearchentities")
                ? Json("""{"search":[{"id":"Q837338","label":"Silent Hill 3","description":"2003 video game"}]}""")
            : r.RequestUri.Host == "www.wikidata.org"
                ? Json("""{"entities":{"Q837338":{"labels":{"en":{"value":"Silent Hill 3"}},"claims":{"P31":[{"mainsnak":{"datavalue":{"value":{"id":"Q7889"}}}}],"P577":[{"mainsnak":{"datavalue":{"value":{"time":"+2003-05-23T00:00:00Z"}}}}]}}}}""")
            : Json("{}"));
        using var cat = new GameCatalog(h) { Remote = () => new InboxConnection("https://inbox.example.org", "t-0123456789abcdef0123456789") };
        var hits = await cat.SearchAsync("Silent Hill 3");
        Assert.Equal(("wd:Q837338", 2003), (hits.Single().Id, hits.Single().Year));
        Assert.Equal(("local", "unavailable"), (cat.LastSource, cat.LastIgdbState));
        Assert.Null(await cat.FetchAsync("igdb:482"));                               // the caller keeps its cached copy
    }

    private static (LibraryEntry Entry, GameEntryMeta Meta) Sh2Card()
    {
        var e = new LibraryEntry
        {
            Title = "Silent Hill 2", Edition = "Enhanced Edition", Source = EntrySource.Local, ExePath = @"C:\Games\SH_2_DC\sh2pc.exe", Arguments = "-w",
            WorkingDirectory = @"C:\Games\SH_2_DC", RemapperEnabled = false, SteamControllerMode = SteamControllerMode.SteamInput,
            LastPlayedUtc = new DateTime(2026, 12, 10, 13, 52, 29, DateTimeKind.Utc), PlayTimeSeconds = 98, LastSessionSeconds = 98,
            CoverFile = @"art\mine\cover.png", BannerFile = @"art\mine\banner.png",
        };
        return (e, new GameEntryMeta { EntryId = e.Id, CatalogId = "wd:Q752835", Year = 2001, CoverManual = true });
    }

    [Fact]
    public void Rematching_to_igdb_keeps_launch_controller_history_and_own_art()
    {
        var (e, m) = Sh2Card();
        var kept = GameShelfRules.Kept(e, m);
        var info = new GameInfo { Id = "igdb:481", Title = "Silent Hill 2", Year = 2001, Description = "The second entry…", AlsoIds = [] };
        GameShelfRules.ApplyMatch(e, m, info, @"cache\games\igdb_481\cover-hd.jpg", keepTitle: false);
        Assert.Equal(kept, GameShelfRules.Kept(e, m));
        Assert.Equal((@"C:\Games\SH_2_DC\sh2pc.exe", "-w", @"C:\Games\SH_2_DC"), (e.ExePath, e.Arguments, e.WorkingDirectory));
        Assert.Equal(("Enhanced Edition", 98L, @"art\mine\cover.png", @"art\mine\banner.png"), (e.Edition, e.PlayTimeSeconds!.Value, e.CoverFile, e.BannerFile));
        Assert.Equal("igdb:481", m.CatalogId);
        Assert.Contains("wd:Q752835", m.AlsoIds);                                   // the earlier match stays known
        Assert.Equal("The second entry…", e.Description);
        // refreshing the same match again changes nothing it must keep, and never lists its own id as another id
        GameShelfRules.ApplyMatch(e, m, info, null, keepTitle: false);
        Assert.Equal(kept, GameShelfRules.Kept(e, m));
        Assert.DoesNotContain("igdb:481", m.AlsoIds);
        // the guard notices anything a match must not touch
        e.PlayTimeSeconds = 99;
        Assert.NotEqual(kept, GameShelfRules.Kept(e, m));
    }

    [Fact]
    public void The_original_and_the_remake_stay_two_games()
    {
        var (e, m) = Sh2Card();
        GameShelfRules.ApplyMatch(e, m, new GameInfo { Id = "igdb:481", Title = "Silent Hill 2", Year = 2001 }, null, false);
        var meta = new[] { m };
        Assert.Same(m, GameShelfRules.LibraryGameFor("igdb:481", [], null, null, meta));
        Assert.Same(m, GameShelfRules.LibraryGameFor("wd:Q752835", [], null, null, meta));            // an older id
        Assert.Same(m, GameShelfRules.LibraryGameFor("wd:Q999", [], "Silent Hill 2", 2001, meta));    // title + year
        Assert.Null(GameShelfRules.LibraryGameFor("igdb:222341", ["steam:2124490"], "Silent Hill 2", 2024, meta)); // the 2024 remake
        Assert.Null(GameShelfRules.LibraryGameFor("igdb:999", [], "Silent Hill 2", null, meta));      // no year: never guessed
        Assert.True(GameShelfRules.SameGame("Silent Hill 2: Enhanced Edition", 2001, "SILENT HILL 2", 2001));
    }

    [Fact]
    public void A_phone_add_of_a_game_already_here_is_present_and_adds_nothing()
    {
        var (e, m) = Sh2Card();
        GameShelfRules.ApplyMatch(e, m, new GameInfo { Id = "igdb:481", Title = "Silent Hill 2", Year = 2001 }, null, false);
        var library = new List<(GameEntryMeta, string)> { (m, e.Title) };
        var want = new List<GameWantItem> { new() { Id = "wd:Q837338", Title = "Silent Hill 3", Year = 2003 } };
        var now = DateTime.UtcNow;
        var r = GameInboxRules.Apply(new GameInboxOp(1, "add", "igdb:481", "Silent Hill 2", 2001, null, null, null), want, now, library);
        Assert.Equal("present", r.Result);
        Assert.Contains("Already in Game Shelf", r.Note);
        Assert.Equal("present", GameInboxRules.Apply(new GameInboxOp(2, "add", "igdb:482", "Silent Hill 3", 2003, null, null, null), want, now, library).Result);
        Assert.Single(want);                                                                       // SH3 saved once, under its first id
        Assert.Equal("applied", GameInboxRules.Apply(new GameInboxOp(3, "add", "igdb:222341", "Silent Hill 2", 2024, null, null, null), want, now, library).Result);
        Assert.Equal(2, want.Count);
        var snap = GameInboxRules.Snapshot(want, _ => false, now, library);
        var lib = snap["library"]!.AsArray().Single()!;
        Assert.Equal(("igdb:481", 2001), (lib["gameId"]!.ToString(), lib["year"]!.GetValue<int>()));
        Assert.Contains("wd:Q752835", lib["also"]!.ToJsonString());
        Assert.DoesNotContain("sh2pc", snap.ToJsonString(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Games", snap.ToJsonString());
    }

    [Fact]
    public void A_want_item_under_an_older_id_links_to_the_rematched_card()
    {
        var e = new LibraryEntry { Title = "Silent Hill 3", Source = EntrySource.Local, ExePath = @"C:\Games\SH3\sh3.exe" };
        var m = new GameEntryMeta { EntryId = e.Id };
        GameShelfRules.ApplyMatch(e, m, new GameInfo { Id = "igdb:482", Title = "Silent Hill 3", Year = 2003 }, null, false);
        var w = new GameWantItem { Id = "wd:Q837338", Title = "Silent Hill 3", Year = 2003 };
        Assert.Equal(e.Id, GameShelfRules.EntryFor(w, [e], [m]));
        Assert.Equal(@"C:\Games\SH3\sh3.exe", e.ExePath);
    }
}
