using System.Text;
using System.Text.Json.Nodes;
using VNLibrary.Core.Models;
using VNLibrary.Core.Steam;
using VNLibrary.Core.Storage;
using VNLibrary.Core.Vndb;

namespace VNLibrary.Tests;

/// <summary>v1.39: demos (classification, ownership, store page), Unlink from library, the opt-in artwork filter.</summary>
public class V139DemoTests
{
    [Theory]
    [InlineData("Sakura no Uta -To Dance Over the Cherry Blossoms- Demo", true)]
    [InlineData("Sakura no Uta -Sakura no Mori no Ue o Mau- Trial Edition", true)]
    [InlineData("Some Title (Demo)", true)]
    [InlineData("サクラノ詩 体験版", true)]
    [InlineData("of the Devil - Episode 0", false)]
    [InlineData("Demon Hunter", false)]
    [InlineData("The Demonstration Room", false)]
    [InlineData("of the Devil", false)]
    public void Title_hint_only_recognises_a_demo_suffix(string title, bool hint) => Assert.Equal(hint, DemoRules.TitleHint(title));

    [Fact]
    public void Steam_app_type_wins_over_vndb_and_the_title_and_keeps_the_parent()
    {
        var steamDemo = DemoRules.Classify(null, "Demo", 4818880, "complete", "Full Title", "steam:5167480", DateTime.UtcNow);
        Assert.True(steamDemo.IsDemo);
        Assert.Equal(DemoSource.Steam, steamDemo.Source);
        Assert.Equal(4818880, steamDemo.FullSteamAppId);
        // Steam says it's a game although the title says Demo: metadata decides
        var steamGame = DemoRules.Classify(null, "Game", null, null, "Something Demo", "steam:1", DateTime.UtcNow);
        Assert.False(steamGame.IsDemo);
        Assert.Equal(DemoSource.Steam, steamGame.Source);
    }

    [Fact]
    public void Vndb_release_type_is_used_without_steam_and_the_title_only_as_a_last_hint()
    {
        Assert.True(DemoRules.Classify(null, null, null, "trial", "Plain", "vndb:r1", DateTime.UtcNow) is { IsDemo: true, Source: DemoSource.Vndb });
        Assert.True(DemoRules.Classify(null, null, null, "partial", "X Demo", "vndb:r1", DateTime.UtcNow) is { IsDemo: false, Source: DemoSource.Vndb });
        Assert.True(DemoRules.Classify(null, null, null, null, "X Demo", null, DateTime.UtcNow) is { IsDemo: true, Source: DemoSource.Title });
        Assert.True(DemoRules.Classify(null, null, null, null, "X", null, DateTime.UtcNow) is { IsDemo: false, Source: null });
    }

    [Fact]
    public void The_users_correction_wins_and_survives_a_new_check()
    {
        var marked = DemoRules.WithManual(null, true);
        Assert.True(marked.IsDemo);
        var rechecked = DemoRules.Classify(marked, "Game", null, null, "Full", "steam:2", DateTime.UtcNow);
        Assert.True(rechecked.IsDemo); // manual kept
        var full = DemoRules.Classify(DemoRules.WithManual(null, false), "Demo", 9, null, "x Demo", "steam:3", DateTime.UtcNow);
        Assert.False(full.IsDemo);
        Assert.Null(DemoRules.WithManual(full, null).Manual);
        Assert.True(DemoRules.WithManual(full, null).IsDemo); // back to what Steam says
    }

    [Fact]
    public void Entry_key_prefers_the_steam_app_then_the_vndb_release()
    {
        Assert.Equal("steam:5167480", DemoRules.KeyFor(new LibraryEntry { SteamAppId = 5167480, VndbReleaseId = "r1" }));
        Assert.Equal("vndb:r167628", DemoRules.KeyFor(new LibraryEntry { VndbReleaseId = "R167628" }));
        Assert.Null(DemoRules.KeyFor(new LibraryEntry()));
    }

    [Fact]
    public void Demo_is_a_preview_sidecar_field_and_hide_nsfw_a_preview_setting()
    {
        Assert.Contains("demo", PreviewSidecar.EntryFields);
        Assert.Contains("hideNsfwArtwork", PreviewSidecar.SettingsFields);
        Assert.False(new AppSettings().HideNsfwArtwork); // opt-in
    }

    // ---------- Steam's local app cache ----------

    /// <summary>A minimal appinfo.vdf (format 29: key names in a string table at the end).</summary>
    private static byte[] AppInfo29(params (int App, string Type, string? Parent, string Name)[] apps)
    {
        var strings = new List<string> { "appinfo", "appid", "common", "name", "type", "parent" };
        int S(string s) { int i = strings.IndexOf(s); if (i < 0) { strings.Add(s); i = strings.Count - 1; } return i; }
        var body = new MemoryStream();
        var w = new BinaryWriter(body);
        foreach (var (app, type, parent, name) in apps)
        {
            var kv = new MemoryStream(); var k = new BinaryWriter(kv);
            void Str(string key, string val) { k.Write((byte)1); k.Write(S(key)); k.Write(Encoding.UTF8.GetBytes(val)); k.Write((byte)0); }
            k.Write((byte)0); k.Write(S("appinfo"));
            k.Write((byte)2); k.Write(S("appid")); k.Write(app);
            k.Write((byte)0); k.Write(S("common"));
            Str("name", name); Str("type", type); if (parent is not null) Str("parent", parent);
            k.Write((byte)8); k.Write((byte)8); k.Write((byte)8);
            var payload = kv.ToArray();
            w.Write(app); w.Write(60 + payload.Length); w.Write(new byte[60]); w.Write(payload);
        }
        w.Write(0); // end of apps
        var bodyBytes = body.ToArray();
        var file = new MemoryStream(); var f = new BinaryWriter(file);
        f.Write(0x07564429u); f.Write(1u); f.Write((long)(16 + bodyBytes.Length));
        f.Write(bodyBytes);
        f.Write(strings.Count);
        foreach (var s in strings) { f.Write(Encoding.UTF8.GetBytes(s)); f.Write((byte)0); }
        return file.ToArray();
    }

    [Fact]
    public void Appinfo_reader_finds_a_demo_and_its_full_game()
    {
        var bytes = AppInfo29((658620, "Game", null, "Wonderful Everyday"), (5167480, "Demo", "4818880", "Sakura no Uta Demo"), (4818880, "Game", null, "Sakura no Uta"));
        var got = new Dictionary<int, SteamAppKind>();
        SteamAppInfo.Parse(bytes, [5167480, 4818880, 999], got);
        Assert.True(got[5167480].IsDemo);
        Assert.Equal(4818880, got[5167480].ParentAppId);
        Assert.False(got[4818880].IsDemo);
        Assert.False(got.ContainsKey(999));
    }

    [Fact]
    public void Appinfo_reader_refuses_an_unknown_format()
    {
        var got = new Dictionary<int, SteamAppKind>();
        Assert.Throws<InvalidDataException>(() => SteamAppInfo.Parse(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9 }, [1], got));
    }

    // ---------- VNDB release type ----------

    [Fact]
    public void Release_type_is_read_per_work()
    {
        var n = JsonNode.Parse("""{"id":"r119876","title":"of the Devil - Episode 0","vns":[{"id":"v37866","rtype":"trial","title":"of the Devil"}],"extlinks":[{"name":"steam","id":"2850050"}],"official":true,"patch":false}""")!;
        var r = VndbClient.ParseRelease(n);
        Assert.True(r.IsTrialOf("V37866"));
        Assert.Equal("trial", r.RTypeFor("v37866"));
        Assert.Null(r.RTypeFor("v1"));
    }

    // ---------- Want to read: store page, ownership, unlink ----------

    private static WantToReadItem OfTheDevil(bool types) => new()
    {
        VnId = "v37866", Title = "of the Devil", DetailsUtc = DateTime.UtcNow,
        Releases =
        [
            new() { Id = "r94983", Title = "of the Devil - Demo", RType = types ? "trial" : null },
            new() { Id = "r119876", Title = "of the Devil - Episode 0", SteamAppIds = [2850050], RType = types ? "trial" : null },
            new() { Id = "r99396", Title = "of the Devil", SteamAppIds = [2739630], RType = types ? "partial" : null },
            new() { Id = "r131266", Title = "of the Devil - Episode 1", SteamAppIds = [3124580], Patch = true, RType = types ? "partial" : null },
        ],
    };

    [Fact]
    public void Store_page_is_the_full_release_not_the_demo_listed_first()
    {
        Assert.Equal(2739630, WantToRead.StoreAppId(OfTheDevil(types: true)));
        Assert.Equal([2850050], OfTheDevil(types: true).TrialSteamAppIds);
        // saved before v1.39 (no release types): the release named like the work comes first, and an update is asked for
        Assert.Equal(2739630, WantToRead.StoreAppId(OfTheDevil(types: false)));
        Assert.True(OfTheDevil(types: false).NeedsReleaseTypes);
        Assert.False(OfTheDevil(types: true).NeedsReleaseTypes);
    }

    [Fact]
    public void A_work_with_only_a_demo_on_steam_uses_steams_parent_or_none()
    {
        var item = new WantToReadItem { VnId = "v562", Title = "Sakura no Uta", Releases = [new() { Id = "r167628", Title = "Sakura no Uta Demo", SteamAppIds = [5167480], RType = "trial" }] };
        Assert.Null(WantToRead.StoreAppId(item));
        Assert.Equal(4818880, WantToRead.StoreAppId(item, new Dictionary<int, int> { [5167480] = 4818880 }));
        Assert.Equal(4818880, WantToRead.StoreAppId(item, null, [0, 4818880]));
        Assert.Empty(WantToRead.InstalledNotImported(item, [5167480], [])); // the demo isn't offered as the work's import
    }

    [Fact]
    public void A_demo_matches_as_a_demo_and_a_full_edition_as_owned()
    {
        var demo = new LibraryEntry { Title = "Sakura no Uta Demo", Source = EntrySource.Steam, SteamAppId = 5167480, Demo = new DemoInfo { Detected = true, Source = DemoSource.Steam } };
        var full = new LibraryEntry { Title = "Sakura no Uta", Source = EntrySource.Local, VndbId = "v562" };
        var item = new WantToReadItem { VnId = "v562", Title = "Sakura no Uta", LinkedEntries = [demo.Id] };
        var m = WantToRead.Match(item, [demo, full]);
        Assert.True(m.Single(x => x.EntryId == demo.Id).Demo);
        Assert.False(m.Single(x => x.EntryId == full.Id).Demo);
        // a Steam AppID VNDB lists only for a trial release counts as a demo even before the edition was classified
        var trialOnly = new WantToReadItem { VnId = "v37866", Title = "of the Devil", Releases = OfTheDevil(types: true).Releases };
        var unclassified = new LibraryEntry { Title = "of the Devil - Episode 0", Source = EntrySource.Steam, SteamAppId = 2850050 };
        Assert.True(WantToRead.Match(trialOnly, [unclassified]).Single().Demo);
        // Mark as full game overrides it
        unclassified.Demo = DemoRules.WithManual(null, false);
        Assert.False(WantToRead.Match(trialOnly, [unclassified]).Single().Demo);
    }

    [Fact]
    public void Unlink_detaches_one_entry_and_survives_updates_until_relinked()
    {
        var e = new LibraryEntry { Title = "Sakura no Uta Demo", Source = EntrySource.Steam, SteamAppId = 5167480, VndbId = "v562" };
        var saved = new WantToReadItem { VnId = "v562", Title = "Sakura no Uta", LinkedEntries = [e.Id], AddedUtc = DateTime.UtcNow };
        var list = WantToRead.Unlink([saved], "v562", e.Id);
        Assert.Empty(WantToRead.Match(list[0], [e])); // linked explicitly and by VNDB id: both no longer count
        Assert.Contains(e.Id, list[0].UnlinkedEntries);
        // Update from VNDB (an upsert of fetched details) keeps the unlink
        var fetched = saved with { LinkedEntries = [], UnlinkedEntries = [], Description = "new" };
        var after = WantToRead.Upsert(list, fetched, out _);
        Assert.Contains(e.Id, after[0].UnlinkedEntries);
        Assert.DoesNotContain(e.Id, after[0].LinkedEntries);
        // relink
        var back = WantToRead.Relink(after, "v562", e.Id);
        Assert.Empty(back[0].UnlinkedEntries);
        Assert.Single(WantToRead.Match(back[0], [e]));
        // an explicit link through an upsert also undoes it
        var linked = WantToRead.Upsert(list, list[0] with { LinkedEntries = [e.Id] }, out _);
        Assert.DoesNotContain(e.Id, linked[0].UnlinkedEntries);
    }

    [Fact]
    public void Release_type_counts_as_a_change_for_update_from_vndb()
    {
        var a = OfTheDevil(types: false);
        var b = OfTheDevil(types: true) with { DetailsUtc = a.DetailsUtc };
        Assert.True(WantRefresh.Differs(a, b));
    }
}

public class V139ArtFilterTests
{
    private static readonly VndbImage Safe = new("https://t.vndb.org/sf/1.jpg", 1920, 1080, 0, 0);
    private static readonly VndbImage Flagged = new("https://t.vndb.org/sf/2.jpg", 1920, 1080, 1.6, 0);

    [Fact]
    public void Flagged_artwork_is_shown_unless_hide_nsfw_is_on()
    {
        using (ArtFilter.Override(false))
        {
            Assert.Equal([Safe, Flagged], ScreenshotPicker.Gallery([Flagged, Safe]));
            Assert.False(Flagged.IsHidden);
            Assert.True(Flagged.IsSensitive); // still known as flagged
            Assert.False(new WantToReadItem { ImageSexual = 2 }.CoverHidden);
            Assert.Equal(Flagged, ScreenshotPicker.HeroCandidate([Flagged])); // a backdrop when it's the only wide picture
            Assert.Equal(Safe, ScreenshotPicker.HeroCandidate([Flagged, Safe])); // the safest still first
        }
        using (ArtFilter.Override(true))
        {
            Assert.Equal([Safe], ScreenshotPicker.Gallery([Flagged, Safe]));
            Assert.True(Flagged.IsHidden);
            Assert.True(new WantToReadItem { ImageSexual = 2 }.CoverHidden);
            Assert.Null(ScreenshotPicker.HeroCandidate([Flagged]));
        }
    }

    [Fact]
    public void A_test_override_only_affects_its_own_thread()
    {
        bool before = ArtFilter.HideNsfw;
        using (ArtFilter.Override(!before))
        {
            bool other = !before;
            var t = new Thread(() => other = ArtFilter.HideNsfw); // a real other thread (a waited Task may run inline)
            t.Start(); t.Join();
            Assert.Equal(before, other);
            Assert.Equal(!before, ArtFilter.HideNsfw);
        }
        Assert.Equal(before, ArtFilter.HideNsfw);
    }
}
