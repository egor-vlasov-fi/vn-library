using System.Text.Json;
using VNLibrary.Core.Models;
using VNLibrary.Core.Storage;
using Xunit;

namespace VNLibrary.Tests;

/// <summary>v1.73 Show original titles (the secondary original-language line) and Continue's recent plays.</summary>
public class V173Tests
{
    [Fact]
    public void Line_shows_the_original_when_on() => Assert.Equal("終ノ空 remake", OriginalTitleLine.For("終ノ空 remake", "Tsui no Sora Remake", show: true));

    [Fact]
    public void Line_collapses_when_off() => Assert.Equal("", OriginalTitleLine.For("終ノ空 remake", "Tsui no Sora Remake", show: false));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("CLANNAD")]
    [InlineData("clannad ")]
    public void Line_is_empty_without_a_distinct_original(string? original) => Assert.Equal("", OriginalTitleLine.For(original, "CLANNAD", show: true));

    [Fact]
    public void A_Japanese_primary_title_is_never_hidden_by_the_setting()
    {
        // the setting only drives the secondary line; the primary title is whatever the entry's title is
        Assert.Equal("", OriginalTitleLine.For("サクラノ詩", "サクラノ詩", show: true));
        Assert.Equal("", OriginalTitleLine.For("サクラノ詩", "サクラノ詩", show: false));
    }

    [Fact]
    public void Existing_profiles_keep_the_line()
    {
        Assert.True(new AppSettings().ShowOriginalTitles);
        Assert.True(JsonSerializer.Deserialize<AppSettings>("{\"tiltEnabled\":true}", JsonFile.Options)!.ShowOriginalTitles);
    }

    [Fact]
    public void Turning_it_off_round_trips()
    {
        var json = JsonSerializer.Serialize(new AppSettings { ShowOriginalTitles = false }, JsonFile.Options);
        Assert.Contains("showOriginalTitles", json);
        Assert.False(JsonSerializer.Deserialize<AppSettings>(json, JsonFile.Options)!.ShowOriginalTitles);
    }

    [Fact]
    public void Original_names_stay_searchable_with_the_line_off()
    {
        var e = new LibraryEntry { Title = "Tsui no Sora Remake", Vndb = new VNLibrary.Core.Vndb.VndbDetails { Title = "Tsui no Sora Remake", OriginalTitle = "終ノ空 remake" } };
        Assert.Contains("終ノ空 remake", LibrarySearchNames(e));
        Assert.True(LibrarySearch.Matches(e, "終ノ空"));
    }

    private static IEnumerable<string> LibrarySearchNames(LibraryEntry e) => LibrarySearch.Names(e);

    [Fact]
    public void Continue_puts_a_title_played_today_with_no_status_ahead_of_an_older_reading_title()
    {
        var now = new DateTime(2026, 12, 17, 11, 0, 0, DateTimeKind.Utc);
        var tsui = new LibraryEntry { Title = "Tsui no Sora Remake", ReadingStatus = ReadingStatus.Reading, LastPlayedUtc = now.AddDays(-3) };
        var sakura = new LibraryEntry { Title = "Sakura no Uta -To Dance Over the Cherry Blossoms-", ReadingStatus = null, LastPlayedUtc = now.AddMinutes(-5) };
        var demo = new LibraryEntry { Title = "Sakura no Uta Demo", LastPlayedUtc = now.AddDays(-5) };
        var never = new LibraryEntry { Title = "CLANNAD" };
        var list = RecentPlays.Pick([tsui, demo, never, sakura]);
        Assert.Equal(new[] { sakura.Id, tsui.Id, demo.Id }, list.Select(x => x.Id));
        Assert.Null(sakura.ReadingStatus); // picking never changes a status
    }
}
