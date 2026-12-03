using VNLibrary.Core.Models;

namespace VNLibrary.Tests;

public class V122WantRefreshTests
{
    private static WantToReadItem Saved() => new()
    {
        VnId = "v4", Title = "CLANNAD", Description = "Synopsis", Languages = new() { "ja", "en" }, Developers = new() { "Key" },
        Rating = 88.5, VoteCount = 1000, CoverFile = "art/wishlist/v4.jpg", DetailsUtc = new DateTime(2026, 11, 30, 0, 0, 0, DateTimeKind.Utc),
        Releases = new() { new WantRelease { Id = "r1", Title = "CLANNAD", Released = "2004-04-28", SteamAppIds = new() { 324160 } } },
    };

    [Fact]
    public void Same_details_with_a_new_fetch_time_are_already_up_to_date()
    {
        var a = Saved();
        // Fresh lists and a later fetch time: equal content still counts as "already up to date".
        var b = a with
        {
            DetailsUtc = DateTime.UtcNow, Languages = new() { "ja", "en" }, Developers = new() { "Key" },
            Releases = new() { new WantRelease { Id = "r1", Title = "CLANNAD", Released = "2004-04-28", SteamAppIds = new() { 324160 } } },
        };
        Assert.False(WantRefresh.Differs(a, b));
    }

    [Fact]
    public void Any_shown_change_is_an_update()
    {
        var a = Saved();
        Assert.True(WantRefresh.Differs(a, a with { Description = "New synopsis" }));
        Assert.True(WantRefresh.Differs(a, a with { VoteCount = 1001 }));
        Assert.True(WantRefresh.Differs(a, a with { Releases = new() }));
        Assert.True(WantRefresh.Differs(a, a with { Releases = new() { a.Releases[0] with { Released = "2004-04-29" } } }));
        Assert.True(WantRefresh.Differs(a, a with { CoverFile = null }));
    }

    [Fact]
    public void The_first_fetch_always_counts_as_an_update()
    {
        var a = Saved() with { DetailsUtc = null };
        Assert.True(WantRefresh.Differs(a, a with { DetailsUtc = DateTime.UtcNow }));
    }

    [Fact]
    public void Button_and_status_say_what_happened()
    {
        Assert.Equal("Update from VNDB", WantRefresh.ButtonText(null));
        Assert.Equal("Updating…", WantRefresh.ButtonText(WantRefreshOutcome.Busy));
        Assert.Equal("Updated", WantRefresh.ButtonText(WantRefreshOutcome.Updated));
        Assert.Equal("Already up to date", WantRefresh.ButtonText(WantRefreshOutcome.AlreadyUpToDate));
        Assert.Equal("Retry update", WantRefresh.ButtonText(WantRefreshOutcome.Failed));
        var failed = WantRefresh.StatusText(WantRefreshOutcome.Failed, "CLANNAD", "The request timed out.");
        Assert.Contains("Couldn't update “CLANNAD”: The request timed out.", failed);
        Assert.Contains("still here", failed);   // saved details are kept
        Assert.Contains("Retry update", failed); // and the way to try again is named
        Assert.Contains("VNDB couldn't be reached", WantRefresh.StatusText(WantRefreshOutcome.Failed, "X", null));
        Assert.Contains("already up to date", WantRefresh.StatusText(WantRefreshOutcome.AlreadyUpToDate, "X", null));
    }
}
