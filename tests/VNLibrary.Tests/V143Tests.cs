using VNLibrary.Core.Inbox;
using VNLibrary.Core.Models;

namespace VNLibrary.Tests;

/// <summary>v1.43: Want to read poster action, Details' Play / Play demo, My Profile numbers, one Recently removed history.</summary>
public class V143PosterActionTests
{
    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("Details", true)]
    [InlineData("details", true)]
    [InlineData("Actions", false)]
    [InlineData(" actions ", false)]
    [InlineData("nonsense", true)]
    public void Details_is_the_default(string? saved, bool details) => Assert.Equal(details, WantPosterAction.OpensDetails(saved));

    [Fact]
    public void New_settings_live_in_the_preview_sidecar()
    {
        foreach (var f in new[] { "tvWantPosterAction", "profileName", "profileAvatar" })
            Assert.Contains(f, VNLibrary.Core.Storage.PreviewSidecar.SettingsFields);
        Assert.Equal(WantPosterAction.Details, new AppSettings().TvWantPosterAction);
    }
}

public class V143WantPlayTests
{
    private static LibraryEntry E(string title, bool demo = false, DateTime? last = null) =>
        new() { Title = title, Demo = demo ? new DemoInfo { Manual = true } : null, LastPlayedUtc = last };

    [Fact]
    public void Installed_full_game_plays()
    {
        var full = E("Full"); var demo = E("Demo", demo: true);
        Assert.Same(full, WantPlay.Pick([demo, full], _ => InstallState.Installed));
    }

    [Fact]
    public void Demo_only_when_no_full_edition_is_owned()
    {
        var demo = E("Demo", demo: true);
        Assert.Same(demo, WantPlay.Pick([demo], _ => InstallState.Installed));
        Assert.Null(WantPlay.Pick([demo], _ => InstallState.NotInstalled));
    }

    [Fact]
    public void Owned_but_uninstalled_full_game_is_not_replaced_by_its_demo()
    {
        var full = E("Full"); var demo = E("Demo", demo: true);
        Assert.Null(WantPlay.Pick([full, demo], e => e == full ? InstallState.NotInstalled : InstallState.Installed));
    }

    [Fact]
    public void Steam_edition_with_unknown_install_state_can_start() => Assert.NotNull(WantPlay.Pick([E("Steam")], _ => InstallState.Unknown));

    [Fact]
    public void Most_recently_played_launchable_full_edition_wins()
    {
        var a = E("A", last: new DateTime(2026, 1, 1)); var b = E("B", last: new DateTime(2026, 6, 1));
        Assert.Same(b, WantPlay.Pick([a, b], _ => InstallState.Installed));
        Assert.Same(a, WantPlay.Pick([a, b], e => e == b ? InstallState.NotInstalled : InstallState.Installed));
    }

    [Fact]
    public void Nothing_in_the_library_means_no_play() => Assert.Null(WantPlay.Pick([], _ => InstallState.Installed));
}

public class V143ProfileStatsTests
{
    private static LibraryEntry E(string? vn, ReadingStatus? st = null, bool demo = false, long? play = null, int? steam = null, DateTime? last = null) => new()
    {
        Title = vn ?? "local", VndbId = vn, ReadingStatus = st, Demo = demo ? new DemoInfo { Manual = true } : null, PlayTimeSeconds = play,
        Source = steam is null ? EntrySource.Local : EntrySource.Steam, SteamAppId = steam, LastPlayedUtc = last,
    };

    [Fact]
    public void Editions_of_one_work_count_once()
    {
        var lib = new[] { E("v1", ReadingStatus.Finished), E("v1", ReadingStatus.Finished), E("v2", ReadingStatus.Reading), E("v2") };
        var s = ProfileStats.Compute(lib, [], e => e.PlayTimeSeconds);
        Assert.Equal(1, s.Completed);
        Assert.Equal(1, s.Reading);
        Assert.Equal(2, s.Works);
        Assert.Equal(4, s.Editions);
    }

    [Fact]
    public void Completed_only_when_marked_and_wins_over_reading()
    {
        var lib = new[] { E("v1", ReadingStatus.Reading), E("v1", ReadingStatus.Finished), E("v3", ReadingStatus.OnHold), E("v4", play: 99999) };
        var s = ProfileStats.Compute(lib, [], e => e.PlayTimeSeconds);
        Assert.Equal(1, s.Completed);
        Assert.Equal(0, s.Reading); // v1 is completed; on hold and a long play time are not "completed"
    }

    [Fact]
    public void A_demo_never_counts_as_the_title_but_its_time_does()
    {
        var lib = new[] { E("v9", ReadingStatus.Finished, demo: true, play: 600), E("v1", ReadingStatus.Finished, demo: true, play: 60), E("v1", ReadingStatus.Reading, play: 100) };
        var s = ProfileStats.Compute(lib, [], e => e.PlayTimeSeconds);
        Assert.Equal(0, s.Completed);
        Assert.Equal(1, s.Reading);
        Assert.Equal(1, s.DemoOnly);
        Assert.Equal(1, s.Works);
        Assert.Equal(760, s.PlaySeconds);
    }

    [Fact]
    public void Unlinked_editions_are_their_own_titles() =>
        Assert.Equal(2, ProfileStats.Compute([E(null, ReadingStatus.Finished), E(null, ReadingStatus.Finished)], [], _ => 0).Completed);

    [Fact]
    public void Two_editions_on_one_Steam_app_share_Steams_total()
    {
        var lib = new[] { E("v1", steam: 100, play: 3600), E("v1", steam: 100, play: 3600), E("v2", play: 60) };
        Assert.Equal(3660, ProfileStats.Compute(lib, [], e => e.PlayTimeSeconds).PlaySeconds);
    }

    [Fact]
    public void Want_to_read_counts_distinct_saved_works()
    {
        var want = new[] { new WantToReadItem { VnId = "v5" }, new WantToReadItem { VnId = "V5" }, new WantToReadItem { VnId = "v6" } };
        Assert.Equal(2, ProfileStats.Compute([], want, _ => 0).WantToRead);
    }

    [Fact]
    public void Recently_played_is_one_row_per_work_newest_first()
    {
        var a1 = E("v1", last: new DateTime(2026, 3, 1)); var a2 = E("v1", last: new DateTime(2026, 5, 1)); var b = E("v2", last: new DateTime(2026, 4, 1)); var c = E("v3");
        var rows = ProfileStats.RecentlyPlayed([a1, a2, b, c], e => e.LastPlayedUtc);
        Assert.Equal([a2, b], rows.Select(r => r.Entry).ToArray());
    }
}

public class V143RecentlyRemovedTests
{
    private static readonly DateTime Now = new(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);
    private static WantToReadItem W(string id) => new() { VnId = id, Title = "T" + id, CoverFile = $"want\\{id}.jpg" };

    [Fact]
    public void Local_removals_join_the_phone_history_with_their_own_ids()
    {
        var st = new InboxState();
        st.PutRemoval(new InboxRemoval { Id = 1001, VnId = "v1", Result = "applied", Stash = W("v1"), UpdatedUtc = Now.AddDays(-2) });
        var a = RecentlyRemoved.Local(st, W("v2"), Now.AddDays(-1));
        var b = RecentlyRemoved.Local(st, W("v3"), Now);
        Assert.True(a.Id < 0 && b.Id < 0 && a.Id != b.Id);
        Assert.True(RecentlyRemoved.IsFromPc(a));
        Assert.False(RecentlyRemoved.IsFromPc(st.GetRemoval(1001)!));
        Assert.Equal(["v3", "v2", "v1"], RecentlyRemoved.List(st, _ => false, Now).Select(r => r.VnId).ToArray());
    }

    [Fact]
    public void Restore_takes_the_kept_entry_once_from_either_origin()
    {
        var st = new InboxState();
        RecentlyRemoved.Local(st, W("v2") with { Reason = "route 2" }, Now);
        var kept = st.TakeStash("v2");
        Assert.Equal("route 2", kept!.Reason);
        Assert.Null(st.TakeStash("v2"));
        Assert.Empty(RecentlyRemoved.List(st, _ => false, Now));
    }

    [Fact]
    public void Saved_again_or_expired_entries_are_not_listed()
    {
        var st = new InboxState();
        RecentlyRemoved.Local(st, W("v1"), Now.AddDays(-31));
        RecentlyRemoved.Local(st, W("v2"), Now);
        Assert.Empty(RecentlyRemoved.List(st, id => id == "v2", Now));
        Assert.Single(st.ExpireStashes(Now)); // the old one goes (its files can be deleted)
    }

    [Fact]
    public void Newest_removal_of_a_work_is_the_one_shown()
    {
        var st = new InboxState();
        st.PutRemoval(new InboxRemoval { Id = 1001, VnId = "v1", Result = "applied", Stash = W("v1"), UpdatedUtc = Now.AddDays(-3) });
        RecentlyRemoved.Local(st, W("v1"), Now);
        var list = RecentlyRemoved.List(st, _ => false, Now);
        Assert.Single(list);
        Assert.True(RecentlyRemoved.IsFromPc(list[0]));
    }

    [Theory]
    [InlineData(0, "30 days left")]
    [InlineData(0.01, "30 days left")]
    [InlineData(28.5, "2 days left")]
    [InlineData(28.9, "2 days left")]
    [InlineData(29.5, "less than a day left")]
    public void Time_left(double daysAgo, string text) =>
        Assert.Equal(text, RecentlyRemoved.TimeLeft(new InboxRemoval { UpdatedUtc = Now.AddDays(-daysAgo) }, Now));

    [Fact]
    public void Origin_survives_a_save_and_load()
    {
        var dir = Path.Combine(Path.GetTempPath(), "vnl-v143-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var st = new InboxState();
            RecentlyRemoved.Local(st, W("v7"), Now);
            st.Save(dir);
            var back = InboxState.Load(dir);
            Assert.True(RecentlyRemoved.IsFromPc(back.Removals.Single()));
            Assert.Equal("Tv7", back.Removals.Single().Stash!.Title);
        }
        finally { Directory.Delete(dir, true); }
    }
}
