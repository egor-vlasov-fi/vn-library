using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using VNLibrary.Core.Models;
using VNLibrary.Core.Storage;
using VNLibrary.Core.Vndb;

namespace VNLibrary.Tests;

/// <summary>Answers VNDB requests from a script; records what was asked.</summary>
public sealed class FakeVndb : HttpMessageHandler
{
    public List<(string Path, JsonNode? Body)> Requests { get; } = new();
    public Func<string, JsonNode?, HttpResponseMessage> Respond { get; set; } = (_, _) => Json("""{"results":[],"more":false}""");
    public TimeSpan Delay { get; set; }

    public static HttpResponseMessage Json(string json, HttpStatusCode code = HttpStatusCode.OK) =>
        new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = request.Content is null ? null : JsonNode.Parse(await request.Content.ReadAsStringAsync(ct));
        lock (Requests) Requests.Add((request.RequestUri!.AbsolutePath, body));
        if (Delay > TimeSpan.Zero) await Task.Delay(Delay, ct);
        return Respond(request.RequestUri!.AbsolutePath, body);
    }
}

public class VndbTests
{
    // Shapes copied from real Kana responses (SubaHibi Steam release r21416 -> v3144).
    private const string SubaSteamRelease = """
        {"more":false,"results":[{"alttitle":null,"extlinks":[{"id":"658620","name":"steam"},{"id":"658620","name":"steamdb"}],
         "id":"r21416","languages":[{"lang":"en","mtl":false}],"platforms":["win"],"released":"2017-08-30",
         "title":"Wonderful Everyday Down the Rabbit-Hole","vns":[{"id":"v3144","title":"Subarashiki Hibi ~Furenzoku Sonzai~"}]}]}
        """;
    private const string SubaVn = """
        {"more":false,"results":[{"id":"v3144","title":"Subarashiki Hibi ~Furenzoku Sonzai~","alttitle":"素晴らしき日々～不連続存在～",
         "released":"2010-03-26","languages":["en","ja","zh-Hans"],
         "description":"Summer [url=https://x]story[/url].\n\n[spoiler]Big twist[/spoiler]\n[b]End[/b]",
         "image":{"url":"https://t.vndb.org/cv/1/1.jpg","dims":[256,362],"sexual":0,"violence":0},
         "screenshots":[{"url":"https://t.vndb.org/sf/1/1.jpg","dims":[1920,1080],"sexual":0,"violence":0,"thumbnail":"https://t.vndb.org/sf.t/1/1.jpg","release":{"id":"r21416"}},
                        {"url":"https://t.vndb.org/sf/1/2.jpg","dims":[800,600],"sexual":2,"violence":0,"thumbnail":"https://t.vndb.org/sf.t/1/2.jpg","release":{"id":"r1"}}]}]}
        """;

    private static VndbClient Client(FakeVndb h, TimeSpan? timeout = null) => new(h, "https://api.vndb.org/kana/", timeout, TimeSpan.Zero);

    [Fact]
    public async Task Steam_appid_matches_release_steam_link_first()
    {
        var h = new FakeVndb { Respond = (_, _) => FakeVndb.Json(SubaSteamRelease) };
        using var c = Client(h);
        var releases = await c.ReleasesBySteamAppIdAsync(658620);
        var (path, body) = Assert.Single(h.Requests);
        Assert.Equal("/kana/release", path);
        Assert.Equal("""["extlink","=",["steam",658620]]""", body!["filters"]!.ToJsonString());
        var m = VndbMatcher.ClassifySteam(658620, releases);
        Assert.Equal(SteamMatchStatus.Unique, m.Status);
        Assert.Equal("v3144", m.Candidates[0].VnId);
        Assert.Equal("r21416", m.Candidates[0].Release.Id);
        Assert.Equal([658620], m.Candidates[0].Release.SteamAppIds);
    }

    [Fact]
    public void Several_releases_or_bundles_are_ambiguous_and_none_means_manual()
    {
        var a = new VndbRelease("r1", "A", null, "2020", [new("en")], ["win"], [42], [("v1", "One")]);
        var b = new VndbRelease("r2", "B", null, "2021", [new("en")], ["win"], [42], [("v1", "One")]);
        var bundle = new VndbRelease("r3", "Bundle", null, "2021", [new("en")], ["win"], [42], [("v1", "One"), ("v2", "Two")]);
        Assert.Equal(SteamMatchStatus.Ambiguous, VndbMatcher.ClassifySteam(42, [a, b]).Status);
        var m = VndbMatcher.ClassifySteam(42, [bundle]);
        Assert.Equal(SteamMatchStatus.Ambiguous, m.Status);
        Assert.Equal(2, m.Candidates.Count);
        Assert.Equal(SteamMatchStatus.None, VndbMatcher.ClassifySteam(42, []).Status);
    }

    [Fact]
    public async Task Details_use_release_languages_and_strip_spoilers_and_markup()
    {
        var h = new FakeVndb { Respond = (p, _) => FakeVndb.Json(p.EndsWith("/vn") ? SubaVn : SubaSteamRelease) };
        using var c = Client(h);
        var vn = (await c.GetVnAsync("v3144"))!;
        var rel = (await c.GetReleaseAsync("r21416"))!;
        var d = VndbMatcher.BuildDetails(vn, rel, "art\\x\\vndbcover-1.jpg", DateTime.UtcNow);
        Assert.Equal("素晴らしき日々～不連続存在～", d.OriginalTitle);
        Assert.Equal("Summer story.\n\nEnd", d.Description);
        Assert.DoesNotContain("twist", d.Description);
        Assert.Equal("2017-08-30", d.Released);           // release date wins over the work's
        Assert.True(d.LanguagesFromRelease);
        Assert.Equal(["en"], d.Languages.Select(l => l.Code));
        Assert.Equal(2, d.Screenshots.Count);
        Assert.True(d.Screenshots[0].IsFullWindowSize && !d.Screenshots[0].IsSensitive);
        Assert.True(!d.Screenshots[1].IsFullWindowSize && d.Screenshots[1].IsSensitive);

        var workOnly = VndbMatcher.BuildDetails(vn, null, null, DateTime.UtcNow);
        Assert.False(workOnly.LanguagesFromRelease);       // labelled as work-level availability in the UI
        Assert.Equal(["en", "ja", "zh-Hans"], workOnly.Languages.Select(l => l.Code));
        Assert.Equal("2010-03-26", workOnly.Released);
    }

    [Fact]
    public async Task Search_uses_searchrank_and_id_lookup()
    {
        var h = new FakeVndb();
        using var c = Client(h);
        await c.SearchVnsAsync("subarashiki");
        await c.SearchVnsAsync("v3144");
        Assert.Equal("""["search","=","subarashiki"]""", h.Requests[0].Body!["filters"]!.ToJsonString());
        Assert.Equal("searchrank", h.Requests[0].Body!["sort"]!.GetValue<string>());
        Assert.Equal("""["id","=","v3144"]""", h.Requests[1].Body!["filters"]!.ToJsonString());
        Assert.Empty(await c.SearchVnsAsync("   "));
    }

    [Fact]
    public async Task Rate_limit_is_reported_with_retry_after()
    {
        var h = new FakeVndb { Respond = (_, _) => { var r = FakeVndb.Json("Throttled", (HttpStatusCode)429); r.Headers.RetryAfter = new(TimeSpan.FromSeconds(30)); return r; } };
        using var c = Client(h);
        var ex = await Assert.ThrowsAsync<VndbException>(() => c.SearchVnsAsync("x"));
        Assert.Equal(VndbErrorKind.RateLimited, ex.Kind);
        Assert.Equal(TimeSpan.FromSeconds(30), ex.RetryAfter);
        Assert.Contains("30 seconds", ex.Message);
    }

    [Fact]
    public async Task Timeout_and_offline_become_friendly_errors_and_cancel_passes_through()
    {
        using (var c = Client(new FakeVndb { Delay = TimeSpan.FromSeconds(5) }, TimeSpan.FromMilliseconds(200)))
        {
            var ex = await Assert.ThrowsAsync<VndbException>(() => c.SearchVnsAsync("x"));
            Assert.Equal(VndbErrorKind.Timeout, ex.Kind);
        }
        using (var c = Client(new FakeVndb { Respond = (_, _) => throw new HttpRequestException("No such host") }))
        {
            var ex = await Assert.ThrowsAsync<VndbException>(() => c.SearchVnsAsync("x"));
            Assert.Equal(VndbErrorKind.Offline, ex.Kind);
        }
        using (var c = Client(new FakeVndb { Respond = (_, _) => FakeVndb.Json("oops", HttpStatusCode.BadGateway) }))
            Assert.Equal(VndbErrorKind.Server, (await Assert.ThrowsAsync<VndbException>(() => c.SearchVnsAsync("x"))).Kind);
        using (var c = Client(new FakeVndb { Delay = TimeSpan.FromSeconds(5) }))
        {
            using var cts = new CancellationTokenSource(100);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => c.SearchVnsAsync("x", cts.Token));
        }
    }

    [Fact]
    public async Task Missing_results_return_empty_not_errors()
    {
        using var c = Client(new FakeVndb());
        Assert.Null(await c.GetVnAsync("v999999"));
        Assert.Empty(await c.ReleasesBySteamAppIdAsync(1));
    }

    [Fact]
    public async Task Downloads_only_from_vndb()
    {
        using var c = Client(new FakeVndb());
        await Assert.ThrowsAsync<VndbException>(() => c.DownloadAsync("https://example.com/a.jpg", Path.GetTempFileName()));
    }

    [Fact]
    public void Language_names_and_parsing()
    {
        Assert.Equal("English", LanguageNames.Display("en"));
        Assert.Equal("Russian", LanguageNames.Display("ru"));
        Assert.Equal("Chinese (Simplified)", LanguageNames.Display("zh-Hans"));
        Assert.Equal(["en", "ru"], LanguageNames.ParseList("English, ru"));
    }
}

public class VndbStorageTests
{
    [Fact]
    public void Two_editions_of_one_work_keep_distinct_metadata_offline()
    {
        using var t = new TempDir();
        var store = new LibraryStore(new AppPaths(t.Path));
        var steam = new LibraryEntry
        {
            Title = "Wonderful Everyday", Edition = "Steam", Source = EntrySource.Steam, SteamAppId = 658620,
            VndbId = "v3144", VndbReleaseId = "r21416",
            Vndb = new VndbDetails { Title = "Subarashiki Hibi", Description = "From VNDB", Released = "2017-08-30", Languages = [new("en")], LanguagesFromRelease = true },
        };
        var local = new LibraryEntry
        {
            Title = "Subarashiki Hibi", Edition = "10th Anniversary", Source = EntrySource.Local, ExePath = @"D:\VN\x.exe",
            VndbId = "v3144", Description = "My own words",
            Vndb = new VndbDetails { Title = "Subarashiki Hibi", Description = "From VNDB", Languages = [new("ja"), new("en")], LanguagesFromRelease = false },
            LanguageOverride = ["ja", "ru"], LanguageNote = "Russian fan patch",
        };
        store.Save([steam, local]);
        var all = new LibraryStore(new AppPaths(t.Path)).Load(); // no network involved
        var s = all.Single(e => e.Id == steam.Id);
        var l = all.Single(e => e.Id == local.Id);
        Assert.Equal("r21416", s.VndbReleaseId);
        Assert.Null(l.VndbReleaseId);
        Assert.True(s.Vndb!.LanguagesFromRelease);
        Assert.False(l.Vndb!.LanguagesFromRelease);
        Assert.Equal("From VNDB", s.EffectiveDescription);
        Assert.Equal("My own words", l.EffectiveDescription);   // manual text wins
        Assert.Equal(["ja", "ru"], l.LanguageOverride);
        Assert.Equal("Russian fan patch", l.LanguageNote);
        Assert.Equal(["en"], s.Vndb.Languages.Select(x => x.Code));
    }

    [Fact]
    public void Refresh_replaces_only_the_cache_and_clone_does_not_share_lists()
    {
        var e = new LibraryEntry { Title = "Mine", Description = "Mine too", CoverFile = "art\\a\\cover-1.png", BannerFile = "art\\a\\banner-1.png", LanguageOverride = ["en"] };
        var c = e.Clone();
        c.LanguageOverride!.Add("ru");
        Assert.Equal(["en"], e.LanguageOverride);

        // A refresh writes a new VndbDetails; user fields stay.
        c.Vndb = new VndbDetails { Title = "VNDB title", Description = "VNDB text", CoverFile = "art\\a\\vndbcover-2.jpg" };
        Assert.Equal("Mine", c.Title);
        Assert.Equal("Mine too", c.EffectiveDescription);
        Assert.Equal("art\\a\\cover-1.png", c.EffectiveCoverFile);
        c.CoverFile = null;
        Assert.Equal("art\\a\\vndbcover-2.jpg", c.EffectiveCoverFile);
    }

    [Fact]
    public void V1_library_loads_with_no_vndb_data()
    {
        using var t = new TempDir();
        var paths = new AppPaths(t.Path);
        File.WriteAllText(paths.LibraryFile, """{ "version": 1, "entries": [ { "id": "6ed23067-706d-4170-927b-5188259b4311", "title": "tsuinosora", "edition": "Standalone", "source": "Local", "exePath": "C:\\Games\\t.exe", "remapperEnabled": true, "coverFile": "art\\x\\cover-1.jpg" } ] }""");
        var e = Assert.Single(new LibraryStore(paths).Load());
        Assert.Null(e.VndbId);
        Assert.Null(e.Vndb);
        Assert.Null(e.BackgroundFile);
        Assert.Equal("art\\x\\cover-1.jpg", e.EffectiveCoverFile);
        Assert.True(e.UsesRemapper);
    }
}
