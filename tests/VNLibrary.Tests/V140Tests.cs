using System.Text;
using System.Text.Json.Nodes;
using VNLibrary.Core.Inbox;
using VNLibrary.Core.Models;
using VNLibrary.Core.Vndb;

namespace VNLibrary.Tests;

/// <summary>v1.40: start mode, Want to read › Search saved / Search VNDB, Add from phone (link queue import).</summary>
public class V140StartupTests
{
    [Theory]
    [InlineData(new string[0], null, true)]
    [InlineData(new string[0], "Desktop", false)]
    [InlineData(new string[0], "desktop", false)]
    [InlineData(new string[0], "Tv", true)]
    [InlineData(new string[0], "nonsense", true)]
    [InlineData(new[] { "--tv" }, "Desktop", true)]
    [InlineData(new[] { "--desktop" }, null, false)]
    [InlineData(new[] { "--desktop" }, "Tv", false)]
    [InlineData(new[] { "--data-dir", "x", "--TV" }, "Desktop", true)]
    public void Argument_then_setting_then_TV_default(string[] args, string? saved, bool tv) => Assert.Equal(tv, StartupMode.Resolve(args, saved).Tv);

    [Fact]
    public void Start_mode_is_a_preview_sidecar_setting() => Assert.Contains("startupMode", VNLibrary.Core.Storage.PreviewSidecar.SettingsFields);
}

public class V140WantSearchTests
{
    private static WantToReadItem Item(string id, string title, string? alt = null, params string[] releases) => new()
    {
        VnId = id, Title = title, AltTitle = alt, Releases = releases.Select(r => new WantRelease { Id = "r" + r.Length, Title = r }).ToList(),
    };

    [Theory]
    [InlineData("Fata Morgana")]
    [InlineData("fata morgana")]
    [InlineData("  FATA   morgana ")]
    [InlineData("morgana fata")]
    [InlineData("ファタモルガーナ")]
    [InlineData("House in Fata")]
    [InlineData("v12402")]
    public void Partial_title_alternative_and_release_names_find_the_saved_title(string q)
    {
        var fm = Item("v12402", "Fata Morgana no Yakata", "ファタモルガーナの館", "The House in Fata Morgana");
        Assert.True(WantSearch.Matches(fm, q));
    }

    [Fact]
    public void Punctuation_accents_and_width_are_ignored()
    {
        Assert.True(WantSearch.Matches(Item("v2002", "STEINS;GATE"), "steins gate"));
        Assert.True(WantSearch.Matches(Item("v2002", "STEINS;GATE"), "steinsgate"));
        Assert.True(WantSearch.Matches(Item("v1", "Café Stella"), "cafe"));
        Assert.True(WantSearch.Matches(Item("v1", "ＡＢＣ　Ｄｅｆ"), "abc def"));
        Assert.False(WantSearch.Matches(Item("v1", "Saya no Uta"), "sakura"));
    }

    [Fact]
    public void Linked_editions_names_count_as_known_titles()
    {
        var i = Item("v7", "Tsukihime");
        Assert.False(WantSearch.Matches(i, "moon princess"));
        Assert.True(WantSearch.Matches(i, "moon princess", ["Tsukihime -A piece of blue glass moon-", "Moon Princess"]));
    }

    [Fact]
    public void Filter_keeps_the_given_order_and_an_empty_query_keeps_everything()
    {
        var list = new[] { Item("v3", "Umineko no Naku Koro ni Chiru"), Item("v2", "Saya no Uta"), Item("v1", "Umineko no Naku Koro ni") };
        Assert.Equal(["v3", "v1"], WantSearch.Filter(list, "umineko").Select(i => i.VnId));
        Assert.Equal(3, WantSearch.Filter(list, "   ").Count);
        Assert.Empty(WantSearch.Filter(list, "zzz"));
    }
}

public class V140VndbSearchTests
{
    [Theory]
    [InlineData("v12402", "v12402")]
    [InlineData("V12402", "v12402")]
    [InlineData("https://vndb.org/v12402", "v12402")]
    [InlineData("https://vndb.org/v12402/chars", "v12402")]
    [InlineData("vndb.org/v97", "v97")]
    [InlineData("v2 something", null)]
    [InlineData("saya no uta", null)]
    public void Ids_and_links_are_looked_up_directly(string q, string? id) => Assert.Equal(id, VndbTitleSearch.IdIn(q));

    [Fact]
    public void Text_uses_vndb_title_search_ranked_by_relevance()
    {
        var (f, sort) = VndbTitleSearch.Request("fata morgana");
        Assert.Equal("""["search","=","fata morgana"]""", f.ToJsonString());
        Assert.Equal("searchrank", sort);
        var (g, s2) = VndbTitleSearch.Request("https://vndb.org/v562");
        Assert.Equal("""["id","=","v562"]""", g.ToJsonString());
        Assert.Null(s2);
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("a", false)]
    [InlineData(" ;; ", false)]
    [InlineData("ab", true)]
    [InlineData("v5", true)]
    public void Only_meaningful_queries_are_sent(string q, bool ok) => Assert.Equal(ok, VndbTitleSearch.Searchable(q));

    [Fact]
    public void A_result_line_tells_similar_titles_apart()
    {
        var a = new DiscoverVn("v12402", "Fata Morgana no Yakata") { Released = "2012-12-31", Developers = [("p1", "NOVECT")], Languages = ["ja", "en", "ru", "es", "zh-Hans"], LengthMinutes = 2117, LengthVotes = 50, Rating = 88.2, VoteCount = 7933 };
        var b = new DiscoverVn("v28264", "Fata Morgana no Yakata: Gendai-hen") { Released = "2017-03-16", Developers = [("p1", "NOVECT")], LengthCategory = 3 };
        var la = VndbTitleSearch.Describe(a);
        Assert.StartsWith("2012  ·  NOVECT  ·  English", la);
        Assert.Contains("+2", la);
        Assert.Contains("★ 8.8 (7,933)", la);
        Assert.Contains("2017", VndbTitleSearch.Describe(b));
        Assert.Contains("Medium", VndbTitleSearch.Describe(b));
        Assert.Contains("unreleased", VndbTitleSearch.Describe(new DiscoverVn("v9", "X") { Released = "TBA" }));
    }

    [Fact]
    public void Only_the_newest_query_is_current()
    {
        var l = new LatestOnly();
        int first = l.Next(), second = l.Next();
        Assert.False(l.IsCurrent(first)); // a slow answer to the first query is dropped
        Assert.True(l.IsCurrent(second));
        l.Cancel();
        Assert.False(l.IsCurrent(second));
    }

    [Fact]
    public async Task Concurrent_answers_arriving_out_of_order_never_replace_the_newest()
    {
        var l = new LatestOnly();
        string shown = "";
        async Task Run(string q, int delay)
        {
            int t = l.Next();
            await Task.Delay(delay);
            if (l.IsCurrent(t)) shown = q;
        }
        var slow = Run("fata", 120);
        await Task.Delay(10);
        var fast = Run("fata morgana", 5);
        await Task.WhenAll(slow, fast);
        Assert.Equal("fata morgana", shown);
    }
}

public class V140InboxTests
{
    private static string Code(string url, string token) =>
        InboxConnection.CodePrefix + Convert.ToBase64String(Encoding.UTF8.GetBytes(new JsonObject { ["url"] = url, ["token"] = token }.ToJsonString())).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private const string Tok = "abcdefghijklmnopqrstuvwxyz0123456789";

    [Fact]
    public void Connection_codes_need_https_except_on_this_pc_and_a_real_token()
    {
        Assert.Equal("https://inbox.example.org", InboxConnection.FromCode(Code("https://inbox.example.org/", Tok))!.Url);
        Assert.NotNull(InboxConnection.FromCode(Code("http://127.0.0.1:8787", Tok)));
        Assert.Null(InboxConnection.FromCode(Code("http://inbox.example.org", Tok)));
        Assert.Null(InboxConnection.FromCode(Code("https://inbox.example.org", "short")));
        Assert.Null(InboxConnection.FromCode("vnlinbox1:!!!"));
        Assert.Null(InboxConnection.FromCode("hello"));
        var c = InboxConnection.FromCode(Code("https://inbox.example.org", Tok))!;
        Assert.DoesNotContain(Tok, c.ToString());
        Assert.DoesNotContain(Tok, c.Display);
    }

    [Theory]
    [InlineData("https://vndb.org/v4", "v4", null)]
    [InlineData("vndb.org/V17/chars", "v17", null)]
    [InlineData("vndb:v562", "v562", null)]
    [InlineData("https://store.steampowered.com/app/5167480/Sakura_no_Uta_Demo/", null, 5167480)]
    [InlineData("https://steamcommunity.com/app/4818880", null, 4818880)]
    [InlineData("https://s.team/a/2739630", null, 2739630)]
    [InlineData("steam:123", null, 123)]
    [InlineData("https://example.org/app/5", null, null)]
    [InlineData("hello", null, null)]
    public void Links_parse_to_a_work_or_a_steam_app(string link, string? vn, int? app)
    {
        var t = InboxTarget.Parse(link);
        Assert.Equal(vn, t?.VnId);
        Assert.Equal(app, t?.SteamAppId);
    }

    [Fact]
    public void Steam_candidates_are_works_not_releases()
    {
        var rel = (string id, string vn, string rtype) => new VndbRelease(id, "t", null, "2020-01-01", [], [], [500], [(vn, vn == "v1" ? "One" : "Two")], RTypes: new Dictionary<string, string> { [vn] = rtype });
        var one = InboxSteam.Candidates(500, [rel("r1", "v1", "complete"), rel("r2", "v1", "partial")]);
        Assert.Single(one);
        Assert.False(one[0].Trial);
        var two = InboxSteam.Candidates(500, [rel("r1", "v1", "complete"), rel("r3", "v2", "complete")]);
        Assert.Equal(2, two.Count);
        Assert.True(InboxSteam.Candidates(500, [rel("r4", "v1", "trial")])[0].Trial);
    }

    // ---------- the sync engine against fakes ----------

    private sealed class FakeApi : IInboxApi
    {
        public List<InboxItem> Open = new();
        public List<(long Id, string Result)> Acks = new();
        public List<(long Id, string Note)> Notes = new();
        public int FailAcks, FailList;
        public Task<List<InboxItem>> OpenItemsAsync(CancellationToken ct) =>
            FailList-- > 0 ? throw new HttpRequestException("offline") : Task.FromResult(Open.ToList());
        public Task AckAsync(long id, string result, string? vnId, string? title, string? note, CancellationToken ct)
        {
            if (FailAcks-- > 0) throw new HttpRequestException("connection reset");
            Acks.Add((id, result));
            Open.RemoveAll(i => i.Id == id);
            return Task.CompletedTask;
        }
        public Task NoteAsync(long id, string note, CancellationToken ct) { Notes.Add((id, note)); return Task.CompletedTask; }
        public void Add(long id, string url) => Open.Add(new InboxItem(id, "", "", url, "2026-12-09T10:00:00Z", null, 0));
    }

    private sealed class FakeWant : IWantSaver
    {
        public Dictionary<string, string> Saved = new();
        public int Saves;
        public bool Contains(string vnId) => Saved.ContainsKey(vnId);
        public string? TitleOf(string vnId) => Saved.GetValueOrDefault(vnId);
        public bool Save(DiscoverVn vn, string reason) { Saves++; return Saved.TryAdd(vn.Id, vn.Title); }
    }

    private sealed class FakeResolver : IInboxResolver
    {
        public bool Offline;
        public Dictionary<int, InboxResolution> Steam = new();
        public Task<InboxResolution> VndbAsync(string vnId, CancellationToken ct) =>
            Offline ? throw new HttpRequestException("VNDB unreachable") : Task.FromResult(InboxResolution.One(new DiscoverVn(vnId, "Title " + vnId)));
        public Task<InboxResolution> SteamAsync(int appId, CancellationToken ct) =>
            Offline ? throw new HttpRequestException("VNDB unreachable") : Task.FromResult(Steam.TryGetValue(appId, out var r) ? r : InboxResolution.None($"No VNDB work lists Steam app {appId}."));
    }

    [Fact]
    public async Task Imports_acknowledge_only_after_the_save_and_deduplicate_by_work()
    {
        var api = new FakeApi(); var want = new FakeWant(); var res = new FakeResolver(); var st = new InboxState();
        res.Steam[4818880] = InboxResolution.One(new DiscoverVn("v562", "Sakura no Uta"));
        api.Add(1, "https://vndb.org/v562");
        api.Add(2, "https://store.steampowered.com/app/4818880/"); // the same work by its Steam page
        api.Add(3, "https://vndb.org/v4");
        want.Saved["v4"] = "CLANNAD"; // already in Want to read
        var r = await new InboxSync(api, res, want, st).RunAsync(default);
        Assert.Equal((1, 2, 0), (r.Imported, r.Present, r.Attention));
        Assert.Equal(1, want.Saves); // the Steam link of the same work wasn't saved again
        Assert.Equal([(1L, "imported"), (2L, "present"), (3L, "present")], api.Acks);
        Assert.Equal("CLANNAD", st.Get(3)!.Title);
        Assert.All(st.Records, x => Assert.False(x.AckPending));
    }

    [Fact]
    public async Task A_lost_acknowledgement_is_retried_without_saving_twice()
    {
        var api = new FakeApi { FailAcks = 1 }; var want = new FakeWant(); var res = new FakeResolver(); var st = new InboxState();
        api.Add(7, "https://vndb.org/v97");
        var first = await new InboxSync(api, res, want, st).RunAsync(default);
        Assert.Equal(1, first.Imported);
        Assert.True(st.Get(7)!.AckPending);
        Assert.Single(want.Saved);
        Assert.Empty(api.Acks);
        // the next start: still open on the service, already saved here → acknowledged, not saved again
        var second = await new InboxSync(api, res, want, st).RunAsync(default);
        Assert.Equal([(7L, "imported")], api.Acks);
        Assert.Equal(1, want.Saves);
        Assert.False(st.Get(7)!.AckPending);
        Assert.Equal(1, second.Imported);
    }

    [Fact]
    public async Task A_state_file_lost_after_a_save_still_never_duplicates()
    {
        var api = new FakeApi { FailAcks = 1 }; var want = new FakeWant(); var res = new FakeResolver();
        api.Add(8, "https://vndb.org/v11");
        await new InboxSync(api, res, want, new InboxState()).RunAsync(default);
        var r = await new InboxSync(api, res, want, new InboxState()).RunAsync(default); // phone-inbox.json gone
        Assert.Equal(1, want.Saves);
        Assert.Equal([(8L, "present")], api.Acks);
        Assert.Equal(1, r.Present);
    }

    [Fact]
    public async Task Ambiguous_and_unknown_links_stay_open_with_a_note_until_resolved_or_dismissed()
    {
        var api = new FakeApi(); var want = new FakeWant(); var res = new FakeResolver(); var st = new InboxState();
        res.Steam[500] = InboxResolution.Many([new("v1", "One", "2001", false), new("v2", "Two", "2002", false)], "Steam app 500 matches 2 works on VNDB. Choose one.");
        api.Add(1, "https://store.steampowered.com/app/500/");
        api.Add(2, "https://store.steampowered.com/app/1/");
        var r = await new InboxSync(api, res, want, st).RunAsync(default);
        Assert.Equal(2, r.Attention);
        Assert.Empty(api.Acks);
        Assert.Equal(2, api.Notes.Count);
        Assert.Equal(2, st.Get(1)!.Candidates.Count);
        // a second start doesn't repeat the note
        await new InboxSync(api, res, want, st).RunAsync(default);
        Assert.Equal(2, api.Notes.Count);
        // the user chooses v2 for the bundle and dismisses the unknown link
        var sync = new InboxSync(api, res, want, st);
        Assert.Equal(InboxStatus.Imported, await sync.ImportAsync(api.Open.First(i => i.Id == 1), st.Get(1)!, default, chosenVnId: "v2"));
        Assert.True(await sync.DismissAsync(st.Get(2)!, default));
        Assert.Equal([(1L, "imported"), (2L, "dismissed")], api.Acks);
        Assert.True(want.Contains("v2"));
        Assert.False(want.Contains("v1"));
        Assert.Empty(st.NeedsAttention);
    }

    [Fact]
    public async Task Network_problems_leave_everything_for_the_next_start()
    {
        var api = new FakeApi { FailList = 1 }; var want = new FakeWant(); var res = new FakeResolver(); var st = new InboxState();
        api.Add(1, "https://vndb.org/v5");
        var r = await new InboxSync(api, res, want, st).RunAsync(default);
        Assert.NotNull(r.Error);
        Assert.Contains("couldn't sync", r.Summary);
        res.Offline = true;
        var r2 = await new InboxSync(api, res, want, st).RunAsync(default);
        Assert.Equal(1, r2.Waiting);
        Assert.Empty(api.Acks);
        Assert.Empty(want.Saved);
        res.Offline = false;
        var r3 = await new InboxSync(api, res, want, st).RunAsync(default);
        Assert.Equal(1, r3.Imported);
    }

    [Fact]
    public async Task A_demo_store_page_saves_the_work_with_a_note()
    {
        var api = new FakeApi(); var want = new FakeWant(); var res = new FakeResolver(); var st = new InboxState();
        res.Steam[5167480] = InboxResolution.One(new DiscoverVn("v562", "Sakura no Uta"), "from a demo's store page (the demo isn't counted as owned)");
        api.Add(1, "https://store.steampowered.com/app/5167480/");
        await new InboxSync(api, res, want, st).RunAsync(default);
        Assert.Equal(InboxStatus.Imported, st.Get(1)!.Status);
        Assert.Contains("demo", st.Get(1)!.Note);
    }

    [Fact]
    public void State_keeps_every_problem_and_a_bounded_history()
    {
        var st = new InboxState();
        for (int i = 1; i <= 100; i++) st.Put(new InboxRecord { Id = i, Status = i % 10 == 0 ? InboxStatus.Attention : InboxStatus.Imported });
        Assert.Equal(10, st.NeedsAttention.Count());
        Assert.Equal(70, st.Records.Count);
        Assert.Equal(100, st.Records[0].Id);
    }

    [Fact]
    public void Summary_says_what_happened()
    {
        Assert.Equal("Add from phone: 2 added to Want to read, 1 needs attention.", new InboxSyncResult(2, 0, 1, 0, null).Summary);
        Assert.Equal("Add from phone: nothing new.", new InboxSyncResult(0, 0, 0, 0, null).Summary);
    }
}
