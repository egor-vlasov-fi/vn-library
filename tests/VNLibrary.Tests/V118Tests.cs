using System.Text.Json.Nodes;
using VNLibrary.Core.Models;
using VNLibrary.Core.Storage;
using VNLibrary.Core.Vndb;

namespace VNLibrary.Tests;

/// <summary>v1.18 Phase 4A: Play Next queue and "Pick from my library".</summary>
public class V118Tests
{
    private static readonly DateTime Now = new(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);

    private static LibraryEntry E(string title, string edition = "", ReadingStatus? status = null, DateTime? played = null) =>
        new() { Title = title, Edition = edition, ReadingStatus = status, LastPlayedUtc = played };

    // ---------- Queue ----------

    [Fact]
    public void Queue_rejects_duplicates_and_keeps_editions_separate()
    {
        var a = E("Subahibi", "Steam");
        var b = E("Subahibi", "Standalone"); // same title, another edition
        var q = new PlayNextQueue();
        Assert.True(q.Add(a, Now));
        Assert.False(q.Add(a, Now));
        Assert.True(q.Add(b, Now));
        Assert.Equal([a.Id, b.Id], q.Items.Select(i => i.Id));
    }

    [Fact]
    public void Move_clamps_and_remove_reports_nearest()
    {
        var es = Enumerable.Range(1, 4).Select(i => E($"G{i}")).ToList();
        var q = new PlayNextQueue();
        foreach (var e in es) q.Add(e, Now);
        Assert.Equal(0, q.Move(es[2].Id, -5));
        Assert.Equal(["G3", "G1", "G2", "G4"], q.Items.Select(i => i.Title));
        Assert.Equal(3, q.Move(es[0].Id, +9));
        Assert.Equal(["G3", "G2", "G4", "G1"], q.Items.Select(i => i.Title));
        int at = q.Remove(es[3].Id); // G4 at index 2
        Assert.Equal(2, at);
        Assert.Equal(es[0].Id, q.NearestTo(at)); // G1 slid into its place
        at = q.Remove(es[0].Id);
        Assert.Equal(es[1].Id, q.NearestTo(at)); // removed the last one: the one before
        Assert.Equal(-1, q.Remove(Guid.NewGuid()));
    }

    [Fact]
    public void Rows_mark_first_launchable_as_up_next_and_keep_unavailable_and_deleted_in_place()
    {
        var gone = E("Deleted one");
        var missing = E("Not installed");
        var ready1 = E("Ready one");
        var ready2 = E("Ready two");
        var q = new PlayNextQueue();
        foreach (var e in new[] { gone, missing, ready1, ready2 }) q.Add(e, Now);
        var rows = PlayNextRows.Build(q, [missing, ready1, ready2], e => e == missing ? InstallState.NotInstalled : InstallState.Installed);
        Assert.Equal([PlayNextState.Removed, PlayNextState.Unavailable, PlayNextState.Ready, PlayNextState.Ready], rows.Select(r => r.State));
        Assert.Equal([1, 2, 3, 4], rows.Select(r => r.Position));
        Assert.False(rows[0].IsUpNext); Assert.False(rows[1].IsUpNext);
        Assert.True(rows[2].IsUpNext); Assert.False(rows[3].IsUpNext);
        Assert.Equal("Deleted one", rows[0].Item.Title); // the snapshot title survives deletion
        Assert.Contains("Unavailable", rows[1].Label);
    }

    [Fact]
    public void Launching_or_status_changes_do_not_change_rows_order()
    {
        var a = E("A"); var b = E("B");
        var q = new PlayNextQueue();
        q.Add(a, Now); q.Add(b, Now);
        a.LastPlayedUtc = Now; a.ReadingStatus = ReadingStatus.Finished; a.LastSessionSeconds = 3600;
        var rows = PlayNextRows.Build(q, [a, b], _ => InstallState.Installed);
        Assert.Equal(["A", "B"], rows.Select(r => r.Item.Title));
        Assert.True(rows[0].IsUpNext);
    }

    [Fact]
    public void Queue_order_persists_and_survives_a_stable_save()
    {
        using var t = new TempDir();
        var p = new AppPaths(t.Path);
        var a = E("A", status: ReadingStatus.Reading); a.ReadingNote = "Ch. 2";
        var b = E("B", status: ReadingStatus.PlanToRead);
        var c = E("C");
        var store = new LibraryStore(p);
        store.Save([a, b, c]);
        var q = new PlayNextQueue();
        q.Add(c, Now); q.Add(a, Now); q.Add(b, Now);
        store.SavePlayNext(q.Items);

        // What stable 1.2 does on save: rewrite library.json without the fields it doesn't know (it never touches preview-data.json).
        var doc = JsonNode.Parse(File.ReadAllText(p.LibraryFile))!;
        foreach (var e in doc["entries"]!.AsArray().OfType<JsonObject>()) foreach (var f in PreviewSidecar.EntryFields) e.Remove(f);
        File.WriteAllText(p.LibraryFile, doc.ToJsonString());

        var fresh = new LibraryStore(p);
        Assert.Equal(["C", "A", "B"], fresh.LoadPlayNext().Select(i => i.Title));
        var loaded = fresh.Load();
        Assert.Equal("Ch. 2", loaded.Single(e => e.Id == a.Id).ReadingNote);
        Assert.Equal(ReadingStatus.PlanToRead, loaded.Single(e => e.Id == b.Id).ReadingStatus);
        // And saving the library again (this build) keeps the queue.
        fresh.Save(loaded);
        Assert.Equal(["C", "A", "B"], new LibraryStore(p).LoadPlayNext().Select(i => i.Title));
    }

    [Fact]
    public void Deleting_an_entry_keeps_its_queue_row()
    {
        using var t = new TempDir();
        var p = new AppPaths(t.Path);
        var a = E("A"); var b = E("B");
        var store = new LibraryStore(p);
        store.Save([a, b]);
        var q = new PlayNextQueue(); q.Add(a, Now); q.Add(b, Now);
        store.SavePlayNext(q.Items);
        store.DeleteEntryData(a.Id);
        store.Save([b]);
        var items = new LibraryStore(p).LoadPlayNext();
        Assert.Equal(["A", "B"], items.Select(i => i.Title));
        var rows = PlayNextRows.Build(new PlayNextQueue(items), [b], _ => InstallState.Installed);
        Assert.Equal(PlayNextState.Removed, rows[0].State);
    }

    [Fact]
    public void Install_check_local_and_steam()
    {
        using var t = new TempDir();
        var exe = Path.Combine(t.Path, "game.exe");
        File.WriteAllText(exe, "");
        Assert.Equal(InstallState.Installed, InstallCheck.Of(new LibraryEntry { Source = EntrySource.Local, ExePath = exe }));
        Assert.Equal(InstallState.NotInstalled, InstallCheck.Of(new LibraryEntry { Source = EntrySource.Local, ExePath = exe + "x" }));
        var lib = Path.Combine(t.Path, "lib");
        var dir = Path.Combine(lib, "steamapps", "common", "G");
        Directory.CreateDirectory(dir);
        var steam = new LibraryEntry { Source = EntrySource.Steam, SteamAppId = 42, SteamLibraryPath = lib, SteamInstallDir = dir };
        Assert.Equal(InstallState.NotInstalled, InstallCheck.Of(steam)); // no manifest
        File.WriteAllText(Path.Combine(lib, "steamapps", "appmanifest_42.acf"), "");
        Assert.Equal(InstallState.Installed, InstallCheck.Of(steam));
        Assert.Equal(InstallState.Unknown, InstallCheck.Of(new LibraryEntry { Source = EntrySource.Steam, SteamAppId = 42 }));
    }

    // ---------- Picker ----------

    private static LibraryEntry Linked(string title, string vn, int? minutes = null, string[]? tags = null, string[]? work = null,
        string[]? release = null, string[]? overrideLangs = null)
    {
        var e = E(title);
        e.VndbId = vn;
        e.Vndb = new VndbDetails
        {
            Title = title,
            Languages = (release ?? work ?? []).Select(c => new VndbLanguage(c)).ToList(),
            LanguagesFromRelease = release is not null,
        };
        e.LanguageOverride = overrideLangs?.ToList();
        if (minutes is not null || tags is not null || work is not null)
            e.VndbExtra = new VndbExtras { VnId = vn, LengthMinutes = minutes, Tags = tags?.ToList() ?? [], WorkLanguages = work?.ToList() ?? [] };
        return e;
    }

    private static readonly Func<LibraryEntry, InstallState> AllInstalled = _ => InstallState.Installed;

    [Fact]
    public void Never_played_is_independent_of_plan_to_read()
    {
        var planPlayed = E("Plan but played", status: ReadingStatus.PlanToRead, played: Now);
        var planFresh = E("Plan fresh", status: ReadingStatus.PlanToRead);
        var noStatusFresh = E("No status fresh");
        var timed = E("Timed only"); timed.PlayTimeSeconds = 600; // played before launch history existed
        var lib = new[] { planPlayed, planFresh, noStatusFresh, timed };
        var never = LibraryPicker.Run(lib, PickerFilter.None with { NeverPlayed = true }, AllInstalled);
        Assert.Equal(["No status fresh", "Plan fresh"], never.Matches.Select(m => m.Entry.Title));
        var plan = LibraryPicker.Run(lib, PickerFilter.None with { Status = StatusChoice.Of(ReadingStatus.PlanToRead) }, AllInstalled);
        Assert.Equal(["Plan but played", "Plan fresh"], plan.Matches.Select(m => m.Entry.Title));
    }

    [Fact]
    public void Language_distinguishes_installed_edition_from_other_releases_and_explains_missing_data()
    {
        var ruEdition = Linked("A ru release", "v1", release: ["ru"], work: ["ja", "en", "ru"]);
        var jaEditionEnElsewhere = Linked("B ja release", "v2", release: ["ja"], work: ["ja", "en"]);
        var patched = Linked("C patched", "v3", work: ["ja"], overrideLangs: ["en"]); // fan patch set in Edit
        var workOnly = Linked("D work only", "v4", work: ["ja", "en"]); // no release linked: edition languages unknown
        var unlinked = E("E unlinked");
        var lib = new[] { ruEdition, jaEditionEnElsewhere, patched, workOnly, unlinked };

        var edition = LibraryPicker.Run(lib, PickerFilter.None with { Language = "en", LanguageScope = PickLanguageScope.ThisEdition }, AllInstalled);
        Assert.Equal(["C patched"], edition.Matches.Select(m => m.Entry.Title));
        Assert.Contains("in this edition", edition.Matches[0].Reason);
        var miss = Assert.Single(edition.Missing);
        Assert.Equal(PickFilterKind.Language, miss.Kind);
        Assert.Equal(2, miss.Count); // D (work only) and E (unlinked)
        Assert.Contains("any release", miss.Hint);

        var any = LibraryPicker.Run(lib, PickerFilter.None with { Language = "en", LanguageScope = PickLanguageScope.AnyRelease }, AllInstalled);
        Assert.Equal(["A ru release", "B ja release", "C patched", "D work only"], any.Matches.Select(m => m.Entry.Title));
        Assert.Contains("another release, not this edition", any.Matches[0].Reason);
        Assert.Contains("edition not recorded", any.Matches[3].Reason);
        Assert.Equal(1, Assert.Single(any.Missing).Count); // E has no language data at all
    }

    [Fact]
    public void Length_and_tags_exclude_entries_without_cached_data_with_a_hint()
    {
        var shortOne = Linked("Short", "v1", minutes: 300, tags: ["Mystery"]);
        var longOne = Linked("Long", "v2", minutes: 40 * 60, tags: ["Romance", "Mystery"]);
        var noData = Linked("No data", "v3");
        var stale = Linked("Stale", "v4", minutes: 100, tags: ["Mystery"]);
        stale.VndbId = "v99"; // relinked to another work: its cached extras no longer apply
        var lib = new[] { shortOne, longOne, noData, stale };

        var r = LibraryPicker.Run(lib, PickerFilter.None with { Length = PickLength.UnderTen }, AllInstalled);
        Assert.Equal(["Short"], r.Matches.Select(m => m.Entry.Title));
        Assert.Equal("≈ 5 h", r.Matches[0].Reason);
        Assert.Equal(2, Assert.Single(r.Missing).Count);
        Assert.Contains("Any length", r.Missing[0].Hint);

        var t = LibraryPicker.Run(lib, PickerFilter.None with { Tag = "mystery" }, AllInstalled);
        Assert.Equal(["Long", "Short"], t.Matches.Select(m => m.Entry.Title)); // title order
        Assert.Equal("Tagged mystery", t.Matches[0].Reason);
        Assert.Equal([("Mystery", 2), ("Romance", 1)], LibraryPicker.TagChoices(lib));
    }

    [Fact]
    public void Combined_filters_give_one_reason_each_and_zero_results_offer_relax_options()
    {
        var a = Linked("Alpha", "v1", minutes: 20 * 60, tags: ["Mystery"]); a.ReadingStatus = ReadingStatus.PlanToRead;
        var b = Linked("Beta", "v2", minutes: 20 * 60, tags: ["Mystery"]); b.LastPlayedUtc = Now;
        var c = Linked("Gamma", "v3", minutes: 5 * 60, tags: ["Comedy"]);
        var lib = new[] { a, b, c };
        var f = PickerFilter.None with { NeverPlayed = true, Install = PickInstall.Installed, Length = PickLength.TenToThirty, Tag = "Mystery" };
        var r = LibraryPicker.Run(lib, f, e => e == c ? InstallState.NotInstalled : InstallState.Installed);
        var m = Assert.Single(r.Matches);
        Assert.Equal("Alpha", m.Entry.Title);
        Assert.Equal(["Never played", "Installed", "≈ 20 h", "Tagged Mystery"], m.Reasons);

        var none = LibraryPicker.Run(lib, f with { Status = StatusChoice.Of(ReadingStatus.Finished) }, AllInstalled);
        Assert.Empty(none.Matches);
        Assert.Contains(none.Relax, x => x.Kind == PickFilterKind.Status && x.Matches == 1);
        Assert.Equal(none.Relax.Max(x => x.Matches), none.Relax[0].Matches); // most useful first
    }

    [Fact]
    public void No_filter_lists_everything_in_title_order_with_a_summary()
    {
        var lib = new[] { E("b"), E("A", "2"), E("A", "1") };
        var r = LibraryPicker.Run(lib, PickerFilter.None, AllInstalled);
        Assert.Equal(["A", "A", "b"], r.Matches.Select(m => m.Entry.Title));
        Assert.Equal(["1", "2"], r.Matches.Take(2).Select(m => m.Entry.Edition));
        Assert.Contains("No status", r.Matches[0].Reason);
        Assert.Contains("Never played", r.Matches[0].Reason);
    }

    [Fact]
    public void Picker_filter_is_independent_of_the_library_filter()
    {
        var lf = new LibraryFilter(FavoritesOnly: true).WithStatus(StatusChoice.Of(ReadingStatus.Reading));
        var pf = PickerFilter.None with { Status = StatusChoice.Of(ReadingStatus.OnHold) };
        Assert.Equal(StatusChoice.Of(ReadingStatus.Reading), lf.StatusPick); // nothing shared
        Assert.Equal("On hold", pf.StatusLabel);
        Assert.Equal(PickerFilter.None, pf.Without(PickFilterKind.Status));
    }

    [Fact]
    public void Surprise_picks_an_eligible_match_and_avoids_repeating()
    {
        var lib = new[] { E("A"), E("B"), E("C") };
        var r = LibraryPicker.Run(lib, PickerFilter.None, AllInstalled);
        var rng = new Random(7);
        Guid? last = null;
        for (int i = 0; i < 30; i++)
        {
            var m = LibraryPicker.Surprise(r.Matches, rng, last)!;
            Assert.Contains(m, r.Matches);
            Assert.NotEqual(last, m.Entry.Id);
            last = m.Entry.Id;
        }
        Assert.Null(LibraryPicker.Surprise([], rng));
        var one = r.Matches.Take(1).ToList();
        Assert.Same(one[0], LibraryPicker.Surprise(one, rng, one[0].Entry.Id)); // only one: repeating is fine
    }

    // ---------- VNDB extras ----------

    [Fact]
    public void Extras_keep_spoiler_free_content_tags_and_all_languages()
    {
        var vn = new VndbVn("v17", "Ever17", null, null, null, ["ja", "en", "ru"], null, [])
        {
            LengthCategory = 4, LengthMinutes = 1984, LengthVotes = 206,
            Tags =
            [
                new("Mystery", 2.7, 0, "cont", false), new("ESP", 2.6, 2, "cont", false), new("ADV", 2.8, 0, "tech", false),
                new("Some ero tag", 2.9, 0, "ero", false), new("Weak", 1.2, 0, "cont", false), new("Lie", 2.5, 0, "cont", true),
            ],
        };
        var x = VndbMatcher.BuildExtras(vn, Now);
        Assert.Equal(["ADV", "Mystery"], x.Tags);
        Assert.Equal(["ja", "en", "ru"], x.WorkLanguages);
        Assert.Equal(1984, x.LengthMinutes);
        Assert.Equal("v17", x.VnId);
    }

    [Fact]
    public void Vndb_parse_reads_length_and_tags()
    {
        var n = JsonNode.Parse("""{"id":"v17","title":"Ever17","languages":["ja"],"length":4,"length_minutes":1984,"length_votes":206,"tags":[{"name":"Mystery","rating":2.73,"spoiler":0,"category":"cont","lie":false}]}""")!;
        var vn = VndbClient.ParseVn(n);
        Assert.Equal(4, vn.LengthCategory);
        Assert.Equal(1984, vn.LengthMinutes);
        Assert.Equal(206, vn.LengthVotes);
        Assert.Equal("Mystery", Assert.Single(vn.Tags).Name);
    }

    [Fact]
    public void Link_keeps_extras_for_the_same_work_and_drops_them_for_another()
    {
        using var t = new TempDir();
        var store = new LibraryStore(new AppPaths(t.Path));
        var prev = Linked("A", "v1", minutes: 600, tags: ["Mystery"]);
        var same = prev.Clone();
        VndbLink.Apply(same, prev, new VndbLinkResult("v1", null, prev.Vndb!, null, false, false), store);
        Assert.Equal(600, same.VndbExtra?.LengthMinutes);
        var other = prev.Clone();
        VndbLink.Apply(other, prev, new VndbLinkResult("v2", null, prev.Vndb!, null, false, false), store);
        Assert.Null(other.VndbExtra);
    }

    [Fact]
    public void Extras_survive_a_stable_save()
    {
        using var t = new TempDir();
        var p = new AppPaths(t.Path);
        var e = Linked("A", "v1", minutes: 600, tags: ["Mystery"], work: ["ja", "en"]);
        new LibraryStore(p).Save([e]);
        var doc = JsonNode.Parse(File.ReadAllText(p.LibraryFile))!;
        foreach (var o in doc["entries"]!.AsArray().OfType<JsonObject>()) foreach (var f in PreviewSidecar.EntryFields) o.Remove(f);
        File.WriteAllText(p.LibraryFile, doc.ToJsonString());
        Assert.DoesNotContain("vndbExtra", File.ReadAllText(p.LibraryFile));
        var r = new LibraryStore(p).Load().Single();
        Assert.Equal(["Mystery"], r.VndbExtra?.Tags);
        Assert.Equal(["ja", "en"], r.VndbExtra?.WorkLanguages);
    }
}
