using VNLibrary.Core.Models;
using VNLibrary.Core.Steam;
using VNLibrary.Core.Vndb;
using VNLibrary.Core.Storage;
using System.Text.Json.Nodes;

namespace VNLibrary.Tests;

/// <summary>v1.19: TV backdrop placement, play information wording, edition labels.</summary>
public class V119Tests
{
    private static readonly DateTime Now = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

    // ---------- TV backdrop ----------

    [Fact]
    public void Backdrop_fills_when_the_source_is_large_enough()
    {
        var (r, limited) = ArtFramingMath.BackdropLayout(1920, 1080, 1920, 1920, 1080, 1, null, 1.6, 1.35);
        Assert.False(limited);
        Assert.Equal(new FrameRect(0, 0, 1920, 1080), r);
    }

    [Fact]
    public void Backdrop_small_source_is_not_enlarged_past_the_limit_and_keeps_its_aspect()
    {
        // 960x540 on a 4K screen (1920 DIPs at 2 device pixels each) would be enlarged 4x to fill.
        var (r, limited) = ArtFramingMath.BackdropLayout(960, 540, 960, 1920, 1080, 2, null, 1.6);
        Assert.True(limited);
        Assert.Equal(960 * 1.6 / 2, r.Width, 3);
        Assert.Equal(r.Width / r.Height, 960.0 / 540, 3);
        Assert.InRange(r.X, 0, 1920 - r.Width);
        Assert.InRange(r.Y, 0, 1080 - r.Height);
    }

    [Fact]
    public void Backdrop_keeps_the_focus_point_where_the_full_placement_puts_it()
    {
        var focus = new ArtFraming(0.8, 0.5);
        var full = ArtFramingMath.Layout(1200, 400, 1920, 1080, focus);
        var (r, limited) = ArtFramingMath.BackdropLayout(1200, 400, 1200, 1920, 1080, 1, focus, 1.6, 1.35);
        Assert.True(limited);
        double fullFx = full.X + 0.8 * full.Width, fx = r.X + 0.8 * r.Width;
        Assert.True(Math.Abs(fx - fullFx) < 1 || r.X <= 0 || r.X + r.Width >= 1920 - 0.5);
    }

    [Fact]
    public void Backdrop_very_wide_banner_is_not_cropped_to_a_sliver()
    {
        // 3840x1240 banner: filling 1920x1080 would draw it 3345 wide (crop 43%).
        var (r, limited) = ArtFramingMath.BackdropLayout(3840, 1240, 3840, 1920, 1080, 1, null, 1.6, 1.35);
        Assert.True(limited);
        Assert.True(r.Width <= 1920 * 1.35 + 0.5);
        Assert.True(r.Height < 1080);
    }

    [Fact]
    public void Backdrop_without_limits_matches_layout()
    {
        var (r, limited) = ArtFramingMath.BackdropLayout(800, 600, 0, 1920, 1080, 1, null, 1.6);
        Assert.False(limited);
        Assert.Equal(ArtFramingMath.Layout(800, 600, 1920, 1080, null), r);
    }

    // ---------- Play information ----------

    [Fact]
    public void Play_info_combines_cumulative_time_and_last_played()
    {
        Assert.Equal("12 h 40 min · Last played yesterday", PlayTimeText.Info(12 * 3600 + 40 * 60, Now.AddDays(-1), Now));
        Assert.Equal("45 min · Last played today", PlayTimeText.Info(45 * 60, Now.AddMinutes(-5), Now));
        Assert.Equal("Last played 3 days ago", PlayTimeText.Info(null, Now.AddDays(-3), Now));
        Assert.Equal("2 h", PlayTimeText.Info(7200, null, Now));
        Assert.Null(PlayTimeText.Info(0, null, Now));
    }

    [Fact]
    public void Play_info_uses_a_readable_date_for_older_activity()
    {
        var then = new DateTime(2026, 3, 3, 12, 0, 0, DateTimeKind.Utc);
        Assert.StartsWith("Last played on 3", PlayTimeText.Info(null, then, Now));
        var older = new DateTime(2025, 3, 3, 12, 0, 0, DateTimeKind.Utc);
        Assert.EndsWith("2025", PlayTimeText.Info(null, older, Now));
    }

    // ---------- Edition labels ----------

    [Theory]
    [InlineData("Steam", true)]
    [InlineData("standalone", true)]
    [InlineData("", true)]
    [InlineData(null, true)]
    [InlineData("Full Voice", false)]
    [InlineData("Remake", false)]
    public void Generic_editions_are_platform_only(string? edition, bool generic) => Assert.Equal(generic, EditionLabels.IsGeneric(edition));

    // ---------- Steam import duplicates ----------

    private static LibraryEntry Steam(int app, string title = "T") => new() { Title = title, Source = EntrySource.Steam, SteamAppId = app, Edition = "Steam" };

    [Fact]
    public void Import_skips_appids_already_in_the_library_and_repeats_in_the_batch()
    {
        var library = new[] { Steam(324160, "CLANNAD"), new LibraryEntry { Title = "CLANNAD", Source = EntrySource.Local, Edition = "Standalone" } };
        var batch = new[] { Steam(324160, "CLANNAD"), Steam(658620), Steam(658620) };
        var keep = SteamImportRules.WithoutDuplicates(library, batch, out var skipped);
        Assert.Equal([658620], keep.Select(e => e.SteamAppId!.Value));
        Assert.Equal(2, skipped.Count);
    }

    [Fact]
    public void Import_keeps_local_copies_of_the_same_title()
    {
        var library = new[] { Steam(324160, "CLANNAD") };
        var local = new LibraryEntry { Title = "CLANNAD", Source = EntrySource.Local, Edition = "Full Voice", ExePath = @"C:\x.exe" };
        var keep = SteamImportRules.WithoutDuplicates(library, [local], out var skipped);
        Assert.Single(keep);
        Assert.Empty(skipped);
    }

    // ---------- Steam play time ----------

    private const string LocalConfig = """
        "UserLocalConfigStore"
        {
            "Software"
            {
                "Valve"
                {
                    "Steam"
                    {
                        "apps"
                        {
                            "324160"
                            {
                                "LastPlayed"		"1796056435"
                                "Playtime"		"496"
                                "Playtime2wks"		"92"
                            }
                            "1388880"
                            {
                                "LastPlayed"		"1795390007"
                            }
                            "7"
                            {
                                "cloud" { "quota" "1" }
                            }
                        }
                    }
                }
            }
        }
        """;

    [Fact]
    public void Steam_localconfig_play_records_are_parsed()
    {
        var apps = SteamPlaytime.Parse(LocalConfig);
        Assert.Equal(496, apps[324160].Minutes);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1796056435).UtcDateTime, apps[324160].LastPlayedUtc);
        Assert.Null(apps[1388880].Minutes);
        Assert.False(apps.ContainsKey(7)); // no play figures
    }

    [Fact]
    public void Steam_total_replaces_tracked_time_instead_of_adding()
    {
        var steam = new SteamAppPlay(1, 496, Now.AddDays(-2));
        var (sec, last, fromSteam) = SteamPlaytime.Effective(3600, Now.AddDays(-1), steam);
        Assert.True(fromSteam);
        Assert.Equal(496 * 60, sec);          // not 496 min + 1 h
        Assert.Equal(Now.AddDays(-1), last);  // the later of the two
    }

    [Fact]
    public void Steam_total_never_shows_less_than_vn_library_counted()
    {
        var (sec, _, _) = SteamPlaytime.Effective(4000, null, new SteamAppPlay(1, 10, null));
        Assert.Equal(4000, sec);
    }

    [Fact]
    public void Without_steam_figures_the_tracked_values_are_used()
    {
        var (sec, last, fromSteam) = SteamPlaytime.Effective(120, Now, null);
        Assert.False(fromSteam);
        Assert.Equal(120, sec);
        Assert.Equal(Now, last);
    }

    [Fact]
    public void Steam_account_is_the_most_recent_or_the_only_one()
    {
        var root = Path.Combine(Path.GetTempPath(), "vnl-steam-" + Guid.NewGuid().ToString("N"));
        try
        {
            void Account(uint acc) { Directory.CreateDirectory(Path.Combine(root, "userdata", acc.ToString(), "config")); File.WriteAllText(Path.Combine(root, "userdata", acc.ToString(), "config", "localconfig.vdf"), LocalConfig); }
            Account(111);
            Assert.Equal(111u, SteamPlaytime.ResolveAccount(root));
            Account(222);
            Assert.Null(SteamPlaytime.ResolveAccount(root)); // two accounts, none marked: don't guess
            Directory.CreateDirectory(Path.Combine(root, "config"));
            ulong sid = SteamPlaytime.SteamId64Base + 222;
            File.WriteAllText(Path.Combine(root, "config", "loginusers.vdf"), $"\"users\"\n{{\n \"{sid}\"\n {{\n  \"AccountName\" \"x\"\n  \"MostRecent\" \"1\"\n }}\n}}\n");
            Assert.Equal(222u, SteamPlaytime.ResolveAccount(root));
            var snap = SteamPlaytime.Read(root);
            Assert.NotNull(snap);
            Assert.Equal(496, snap!.For(324160)!.Minutes);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public void Cover_play_line_is_short()
    {
        Assert.Equal("12 h 40 min · Yesterday", PlayTimeText.Short(12 * 3600 + 40 * 60, Now.AddDays(-1), Now));
        Assert.Equal("< 1 min · Today", PlayTimeText.Short(44, Now, Now));
    }

    // ---------- Collections ----------

    [Fact]
    public void Collections_create_rename_add_remove_delete()
    {
        var set = new CollectionSet();
        var a = Guid.NewGuid(); var b = Guid.NewGuid();
        var fav = set.Create("  Favourites  ")!;
        Assert.Equal("Favourites", fav.Name);
        Assert.Equal("favourites 2", set.Create("favourites")!.Name); // unique, case-insensitive
        Assert.True(set.Add(fav.Id, a));
        Assert.False(set.Add(fav.Id, a));                             // no duplicates
        var other = set.Create("Kinetic")!;
        Assert.True(set.Add(other.Id, a));                            // a game in several collections
        Assert.Equal(2, set.Of(a).Count());
        Assert.True(set.Toggle(fav.Id, b));
        Assert.False(set.Toggle(fav.Id, b));
        Assert.True(set.Rename(fav.Id, "Top"));
        Assert.Equal("Top", set.Get(fav.Id)!.Name);
        Assert.True(set.Delete(fav.Id));
        Assert.Null(set.Get(fav.Id));
        Assert.Single(set.Of(a));                                     // still in the other one
        Assert.Null(set.Create("   "));
    }

    [Fact]
    public void Collections_prune_only_removed_editions()
    {
        var set = new CollectionSet();
        var c = set.Create("X")!;
        var keep = Guid.NewGuid(); var gone = Guid.NewGuid();
        set.Add(c.Id, keep); set.Add(c.Id, gone);
        Assert.Equal(1, set.Prune([keep]));
        Assert.Equal([keep], set.Get(c.Id)!.Entries);
    }

    [Fact]
    public void Collections_persist_and_survive_library_saves()
    {
        var dir = Path.Combine(Path.GetTempPath(), "vnl-coll-" + Guid.NewGuid().ToString("N"));
        try
        {
            var p = new AppPaths(dir);
            var a = new LibraryEntry { Title = "A" }; var b = new LibraryEntry { Title = "B", Source = EntrySource.Steam, SteamAppId = 1 };
            var store = new LibraryStore(p);
            store.Save([a, b]);
            var set = new CollectionSet();
            var c = set.Create("Mixed")!;
            set.Add(c.Id, a.Id); set.Add(c.Id, b.Id);                   // Steam and local together
            store.SaveCollections(set.Items, c.Id);
            store.Save([a, b]);                                          // a later preview save of the library

            // What stable 1.2 does: rewrite library.json without the fields it doesn't know; it never opens preview-data.json.
            var doc = JsonNode.Parse(File.ReadAllText(p.LibraryFile))!;
            foreach (var e in doc["entries"]!.AsArray().OfType<JsonObject>()) foreach (var f in PreviewSidecar.EntryFields) e.Remove(f);
            File.WriteAllText(p.LibraryFile, doc.ToJsonString());

            var (items, active) = new LibraryStore(p).LoadCollections();
            Assert.Equal(c.Id, active);
            Assert.Equal("Mixed", items.Single().Name);
            Assert.Equal([a.Id, b.Id], items.Single().Entries);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    // ---------- Discovery ----------

    private static DiscoverTag T(string id, string name, double rating, int spoiler = 0, string cat = "cont", bool lie = false) => new(id, name, rating, spoiler, lie, cat);

    private static readonly DiscoverVn Ref = new("v1", "Reference")
    {
        Tags = [T("g1", "Mystery", 2.8), T("g2", "Philosophy", 2.5), T("g3", "2010s", 3, cat: "tech"), T("g4", "Big twist", 3, spoiler: 2), T("g5", "Ero", 3, cat: "ero")],
        Developers = [("p1", "KeroQ")],
        Relations = [("v9", "Prequel game", "preq", true)],
    };

    [Fact]
    public void Meaningful_tags_skip_spoilers_lies_and_sexual_content_and_prefer_content()
    {
        var tags = VndbDiscovery.MeaningfulTags(Ref, contentOnly: true).Select(t => t.Name).ToList();
        Assert.Equal(["Mystery", "Philosophy"], tags);
        Assert.DoesNotContain("Big twist", VndbDiscovery.MeaningfulTags(Ref).Select(t => t.Name));
    }

    [Fact]
    public void Candidate_filter_combines_tags_language_length_and_excludes_the_reference()
    {
        var json = VndbDiscovery.CandidateFilter([T("g1", "Mystery", 2), T("g2", "Philosophy", 2)], "en", 4, ["v1"]).ToJsonString();
        Assert.Contains("[\"or\",[\"tag\",\"=\",[\"g1\",0,1.2]],[\"tag\",\"=\",[\"g2\",0,1.2]]]", json);
        Assert.Contains("[\"lang\",\"=\",\"en\"]", json);
        Assert.Contains("[\"length\",\"=\",4]", json);
        Assert.Contains("[\"id\",\"!=\",\"v1\"]", json);
    }

    [Fact]
    public void Ranking_explains_with_metadata_dedupes_and_hides_owned()
    {
        var shared = new DiscoverVn("v2", "Shares tags") { Tags = [T("g1", "Mystery", 2.5), T("g2", "Philosophy", 2.2)], Rating = 80 };
        var dev = new DiscoverVn("v3", "Same studio") { Tags = [T("g1", "Mystery", 1.5)], Developers = [("p1", "KeroQ")] };
        var related = new DiscoverVn("v9", "Prequel game");
        var owned = new DiscoverVn("v4", "Owned one") { Tags = [T("g1", "Mystery", 3)] };
        var unrelated = new DiscoverVn("v5", "Unrelated") { Tags = [T("g7", "Sports", 3)] };
        var req = new DiscoverRequest { ReferenceIds = ["v1"], OwnedIds = new HashSet<string> { "v4" } };
        var res = VndbDiscovery.Rank([Ref], [shared, dev, related, owned, unrelated, shared, Ref], req);
        Assert.Equal(["v9", "v2", "v3"], res.Select(r => r.Vn.Id));           // related first; unrelated, owned, the reference and the duplicate gone
        Assert.Equal("Prequel", res[0].Reason);
        Assert.Equal("Shares Mystery, Philosophy", res[1].Reason);
        Assert.StartsWith("Same developer (KeroQ)", res[2].Reason);
        var withOwned = VndbDiscovery.Rank([Ref], [owned], req with { IncludeOwned = true });
        Assert.True(withOwned.Single().Owned);
    }

    [Fact]
    public void Technical_tags_count_less_than_content_tags()
    {
        var tech = new DiscoverVn("v6", "Tech only") { Tags = [T("g3", "2010s", 3, cat: "tech")] };
        var content = new DiscoverVn("v7", "Content") { Tags = [T("g2", "Philosophy", 1.5)] };
        var res = VndbDiscovery.Rank([Ref], [tech, content], new DiscoverRequest());
        Assert.Equal("v7", res[0].Vn.Id);
    }

    [Fact]
    public void Filters_apply_to_related_and_developer_results_too()
    {
        var v = new DiscoverVn("v8", "x") { Languages = ["ja"], LengthCategory = 3 };
        Assert.False(VndbDiscovery.PassesFilters(v, "en", null));
        Assert.True(VndbDiscovery.PassesFilters(v, "ja", 3));
        Assert.False(VndbDiscovery.PassesFilters(v, null, 5));
        Assert.Equal("Length unknown", VndbDiscovery.LengthName(null));
    }
}
