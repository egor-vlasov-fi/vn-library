using System.Net;
using System.Text.Json.Nodes;
using VNLibrary.Core.Vndb;

namespace VNLibrary.Tests;

/// <summary>v1.31 Discover search: the chosen tags are a requirement (any / all), not one more similarity hint.</summary>
public class V131Tests
{
    private static DiscoverTag T(string id, string name, double rating, int spoiler = 0, string cat = "cont") => new(id, name, rating, spoiler, false, cat);
    private static readonly DiscoverTag Mystery = T("g19", "Mystery", 0), Romance = T("g96", "Romance", 0);

    private static readonly DiscoverVn Ref = new("v4", "CLANNAD")
    {
        Tags = [T("g96", "Romance", 2.6), T("g147", "Drama", 2.9), T("g215", "High School", 2.8)],
        Developers = [("p24", "Key")],
        Relations = [("v12", "Tomoyo After", "side", true)],
    };

    [Fact]
    public void Tag_constraint_is_any_or_all()
    {
        Assert.Null(VndbDiscovery.TagConstraint([], TagMatch.All));
        Assert.Equal("""["tag","=",["g19",0,1.2]]""", VndbDiscovery.TagConstraint([Mystery], TagMatch.All)!.ToJsonString());
        Assert.Equal("""["or",["tag","=",["g19",0,1.2]],["tag","=",["g96",0,1.2]]]""", VndbDiscovery.TagConstraint([Mystery, Romance], TagMatch.Any)!.ToJsonString());
        Assert.Equal("""["and",["tag","=",["g19",0,1.2]],["tag","=",["g96",0,1.2]]]""", VndbDiscovery.TagConstraint([Mystery, Romance], TagMatch.All)!.ToJsonString());
    }

    [Fact]
    public void Candidate_filter_requires_the_chosen_tags_beside_similarity()
    {
        var need = VndbDiscovery.TagConstraint([Mystery], TagMatch.Any);
        var json = VndbDiscovery.CandidateFilter([T("g147", "Drama", 2)], "en", null, ["v4"], need).ToJsonString();
        Assert.StartsWith("""["and",["tag","=",["g19",0,1.2]],["tag","=",["g147",0,1.2]]""", json);
        // Without a requirement the query is what it always was.
        Assert.Equal(VndbDiscovery.CandidateFilter([T("g147", "Drama", 2)], "en", null, ["v4"]).ToJsonString(),
            VndbDiscovery.CandidateFilter([T("g147", "Drama", 2)], "en", null, ["v4"], null).ToJsonString());
    }

    [Fact]
    public void Similarity_tags_never_include_the_users_own_picks()
    {
        var sim = VndbDiscovery.SimilarityTags([Ref], [Romance]);
        Assert.DoesNotContain(sim, t => t.Id == "g96");
        Assert.Contains(sim, t => t.Id == "g147");
    }

    [Fact]
    public void Key_separates_any_and_all_but_not_for_one_tag()
    {
        var any = new DiscoverRequest { Tags = [Mystery, Romance] };
        Assert.NotEqual(any.Key, (any with { TagMode = TagMatch.All }).Key);
        var one = new DiscoverRequest { Tags = [Mystery] };
        Assert.Equal(one.Key, (one with { TagMode = TagMatch.All }).Key);
        Assert.NotEqual(new DiscoverRequest { Tags = [Mystery] }.Key, new DiscoverRequest { Tags = [Romance] }.Key);
    }

    [Fact]
    public void Stronger_chosen_tag_ranks_first_and_unshared_matches_are_kept()
    {
        var weak = new DiscoverVn("v20", "Weak mystery") { Tags = [T("g19", "Mystery", 1.3)], Rating = 85 };
        var strong = new DiscoverVn("v21", "Strong mystery") { Tags = [T("g19", "Mystery", 2.9)], Rating = 70 };
        var childOnly = new DiscoverVn("v22", "Murder mystery (child tag)") { Tags = [T("g999", "Murder Mystery", 2.5)] };
        var res = VndbDiscovery.Rank([], [weak, strong], new DiscoverRequest { Tags = [Mystery] });
        Assert.Equal(["v21", "v20"], res.Select(r => r.Vn.Id));
        Assert.StartsWith("Tagged Mystery", res[0].Reason);
        // From a reference: a VNDB match that shares nothing with it stays (it satisfied the tag filter), ranked last.
        var fromRef = VndbDiscovery.Rank([Ref], [childOnly, strong], new DiscoverRequest { ReferenceIds = ["v4"], Tags = [Mystery] });
        Assert.Equal(["v21", "v22"], fromRef.Select(r => r.Vn.Id));
        Assert.StartsWith("Matches your tags", fromRef[1].Reason);
        Assert.Equal(["Mystery"], fromRef[0].MatchedTags);
    }

    [Fact]
    public void Hidden_want_to_read_titles_leave_room_for_others()
    {
        var many = Enumerable.Range(0, 40).Select(i => new DiscoverVn($"v{100 + i}", $"W{i}") { Tags = [T("g19", "Mystery", 2)], Rating = 90 - i }).ToList();
        var req = new DiscoverRequest { Tags = [Mystery] };
        var all = VndbDiscovery.Rank([], many, req);
        Assert.Equal(30, all.Count);
        var hidden = all.Take(3).Select(r => r.Vn.Id).ToHashSet();
        var res = VndbDiscovery.Rank([], many, req with { HiddenIds = hidden });
        Assert.Equal(30, res.Count);
        Assert.DoesNotContain(res, r => hidden.Contains(r.Vn.Id));
        // Owned and hidden are independent.
        var owned = new DiscoverRequest { Tags = [Mystery], OwnedIds = new HashSet<string> { "v110" }, HiddenIds = hidden };
        Assert.DoesNotContain(VndbDiscovery.Rank([], many, owned), r => r.Vn.Id == "v110");
        Assert.Contains(VndbDiscovery.Rank([], many, owned with { IncludeOwned = true }), r => r.Vn.Id == "v110");
    }

    // ---------- the service, against a scripted VNDB ----------

    private static string Vn(string id, params (string Tag, double Rating)[] tags) =>
        $$"""{"id":"{{id}}","title":"{{id}}","languages":["en"],"rating":80,"votecount":100,"tags":[{{string.Join(",", tags.Select(t => $$"""{"id":"{{t.Tag}}","name":"{{t.Tag}}","rating":{{t.Rating}},"spoiler":0,"lie":false,"category":"cont"}"""))}}]}""";

    private static VndbClient Client(FakeVndb h) => new(h, "https://api.vndb.org/kana/", null, TimeSpan.Zero);

    private static FakeVndb Scripted() => new()
    {
        Respond = (_, body) =>
        {
            string f = body!["filters"]!.ToJsonString();
            if (f.StartsWith("""["id","=","v4"]""")) // the reference
                return FakeVndb.Json($$"""{"results":[{"id":"v4","title":"CLANNAD","tags":[{"id":"g96","name":"Romance","rating":2.6,"spoiler":0,"lie":false,"category":"cont"},{"id":"g147","name":"Drama","rating":2.9,"spoiler":0,"lie":false,"category":"cont"}],"developers":[{"id":"p24","name":"Key"}],"relations":[{"id":"v12","title":"Tomoyo After","relation":"side","relation_official":true}]}],"more":false}""");
            return FakeVndb.Json($$"""{"results":[{{Vn("v50", ("g19", 2.5))}}],"more":false}""");
        },
    };

    [Fact]
    public async Task Every_candidate_query_carries_the_chosen_tags()
    {
        var h = Scripted();
        using var c = Client(h);
        var svc = new VndbDiscoveryService(c);
        var trace = new List<string>();
        var (_, res, cached) = await svc.RunAsync(new DiscoverRequest { ReferenceIds = ["v4"], Tags = [Mystery, Romance], TagMode = TagMatch.All }, CancellationToken.None, null, trace.Add);
        Assert.False(cached);
        var queries = h.Requests.Skip(1).Select(r => r.Body!["filters"]!.ToJsonString()).ToList(); // after reading the reference
        Assert.Equal(4, queries.Count); // similar+tags, tags, related, developer
        const string all = """["and",["tag","=",["g19",0,1.2]],["tag","=",["g96",0,1.2]]]""";
        Assert.All(queries, q => Assert.Contains(all, q));
        Assert.Single(res);
        // Without tags the old queries run, with no requirement.
        h.Requests.Clear();
        await svc.RunAsync(new DiscoverRequest { ReferenceIds = ["v4"] }, CancellationToken.None);
        Assert.DoesNotContain(h.Requests.Skip(1), r => r.Body!["filters"]!.ToJsonString().Contains("g19"));
    }

    [Fact]
    public async Task Cache_is_per_query_and_an_empty_answer_is_not_relaxed()
    {
        var h = new FakeVndb(); // every query answers nothing
        using var c = Client(h);
        var svc = new VndbDiscoveryService(c);
        var req = new DiscoverRequest { Tags = [Mystery, Romance], TagMode = TagMatch.All };
        var (_, res, _) = await svc.RunAsync(req, CancellationToken.None);
        Assert.Empty(res);
        Assert.Single(h.Requests); // one query; no second try without a tag or with "any"
        Assert.Contains("""["and",["tag","=",["g19",0,1.2]],["tag","=",["g96",0,1.2]]]""", h.Requests[0].Body!["filters"]!.ToJsonString());
        var (_, _, cached) = await svc.RunAsync(req, CancellationToken.None);
        Assert.True(cached);
        Assert.Single(h.Requests);
        var (_, _, cachedAny) = await svc.RunAsync(req with { TagMode = TagMatch.Any }, CancellationToken.None);
        Assert.False(cachedAny); // a different query: asked again, never served from the "all" answer
        Assert.Equal(2, h.Requests.Count);
    }

    [Fact]
    public async Task A_failed_search_throws_and_caches_nothing()
    {
        var h = new FakeVndb { Respond = (_, _) => FakeVndb.Json("{}", HttpStatusCode.InternalServerError) };
        using var c = Client(h);
        var svc = new VndbDiscoveryService(c);
        var req = new DiscoverRequest { Tags = [Mystery] };
        await Assert.ThrowsAsync<VndbException>(() => svc.RunAsync(req, CancellationToken.None));
        h.Respond = (_, _) => FakeVndb.Json($$"""{"results":[{{Vn("v60", ("g19", 2))}}],"more":false}""");
        var (_, res, cached) = await svc.RunAsync(req, CancellationToken.None);
        Assert.False(cached);
        Assert.Single(res);
    }

    [Fact]
    public async Task A_cancelled_search_ends_without_results()
    {
        var h = new FakeVndb { Delay = TimeSpan.FromSeconds(5) };
        using var c = Client(h);
        var svc = new VndbDiscoveryService(c);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => svc.RunAsync(new DiscoverRequest { Tags = [Mystery] }, cts.Token));
    }
}

/// <summary>v1.31 the user's own artwork for saved titles, and zoom in framing.</summary>
public class V131ArtTests
{
    private static VNLibrary.Core.Models.WantToReadItem Item(string id) => new() { VnId = id, Title = id };

    [Fact]
    public void Art_survives_a_details_update_and_resets_per_slot()
    {
        var art = new VNLibrary.Core.Models.WantArtOverride("art/wishlist/v1-background.jpg", "https://t.vndb.org/sf/1/1.jpg", new VNLibrary.Core.Models.ArtFraming(0.3, 0.6, VNLibrary.Core.Models.ArtFit.Fill, 1.4), DateTime.UtcNow);
        var list = VNLibrary.Core.Models.WantToRead.SetArt([Item("v1"), Item("v2")], "v1", VNLibrary.Core.Models.WantArtSlot.Background, art);
        Assert.Equal(art, list[0].BackgroundArt);
        Assert.Null(list[0].PosterArt);
        Assert.Null(list[1].BackgroundArt);
        // Update from VNDB: fresh details (no artwork) replace the saved ones; the user's art stays.
        var updated = VNLibrary.Core.Models.WantToRead.Upsert(list, Item("v1") with { Description = "new" }, out bool added);
        Assert.False(added);
        Assert.Equal("new", updated.First(i => i.VnId == "v1").Description);
        Assert.Equal(art, updated.First(i => i.VnId == "v1").BackgroundArt);
        var poster = art with { File = "art/wishlist/v1-poster.jpg" };
        var both = VNLibrary.Core.Models.WantToRead.SetArt(updated, "v1", VNLibrary.Core.Models.WantArtSlot.Poster, poster);
        var reset = VNLibrary.Core.Models.WantToRead.SetArt(both, "v1", VNLibrary.Core.Models.WantArtSlot.Background, null);
        Assert.Null(reset.First(i => i.VnId == "v1").BackgroundArt);
        Assert.Equal(poster, reset.First(i => i.VnId == "v1").PosterArt); // independent slots
    }

    [Fact]
    public void Art_round_trips_through_json_and_old_framing_has_no_zoom()
    {
        var item = Item("v3") with { PosterArt = new("p.jpg", null, new VNLibrary.Core.Models.ArtFraming(0.2, 0.8, VNLibrary.Core.Models.ArtFit.Fill, 2), new DateTime(2026, 12, 3, 0, 0, 0, DateTimeKind.Utc)) };
        var json = System.Text.Json.JsonSerializer.Serialize(item);
        var back = System.Text.Json.JsonSerializer.Deserialize<VNLibrary.Core.Models.WantToReadItem>(json)!;
        Assert.Equal(item.PosterArt, back.PosterArt);
        var old = System.Text.Json.JsonSerializer.Deserialize<VNLibrary.Core.Models.ArtFraming>("""{"FocusX":0.3,"FocusY":0.5,"Fit":0}""")!;
        Assert.Equal(1, old.Normalize().Zoom);
        Assert.True(VNLibrary.Core.Models.ArtFraming.Default.IsDefault);
    }

    [Fact]
    public void Zoom_enlarges_fill_and_pan_reaches_further()
    {
        var f1 = VNLibrary.Core.Models.ArtFraming.Default;
        var f2 = f1 with { Zoom = 2 };
        var r1 = VNLibrary.Core.Models.ArtFramingMath.Layout(1600, 900, 400, 600, f1);
        var r2 = VNLibrary.Core.Models.ArtFramingMath.Layout(1600, 900, 400, 600, f2);
        Assert.Equal(r1.Width * 2, r2.Width, 3);
        Assert.Equal(600 * 2, r2.Height, 3); // a wide picture in the poster slot: twice the height of the frame
        Assert.Equal(3, (f1 with { Zoom = 9 }).Normalize().Zoom);
        // Zoom only applies to Fill: Fit still shows the whole picture.
        var fit = VNLibrary.Core.Models.ArtFramingMath.Layout(1600, 900, 400, 600, f2 with { Fit = VNLibrary.Core.Models.ArtFit.Fit });
        Assert.Equal(400, fit.Width, 3);
        var panned = VNLibrary.Core.Models.ArtFramingMath.Pan(f2, 1600, 900, 400, 600, 0, -150);
        Assert.True(panned.FocusY > 0.5); // zoomed in, there is vertical room to move
        Assert.True(VNLibrary.Core.Models.ArtFramingMath.CanPan(1600, 900, 400, 600, f2));
    }
}
