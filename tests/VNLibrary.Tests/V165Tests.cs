using VNLibrary.Core.Models;
using Xunit;

namespace VNLibrary.Tests;

/// <summary>v1.65 Game Shelf wording for statuses and the built-in status collections; VN Library unchanged.</summary>
public class V165Tests
{
    [Fact]
    public void GameShelf_names_the_in_progress_collection_Playing_with_game_rules()
    {
        var p = SmartCollections.For(SmartCollections.Reading, games: true);
        Assert.Equal("Playing", p.Name);
        Assert.Contains("Playing", p.Rule);
        Assert.Equal(SmartCollections.Reading.Id, p.Id); // the shown collection and its matches are the same
        var e = new LibraryEntry { Title = "x", ReadingStatus = ReadingStatus.Reading };
        Assert.True(p.Match(e, DateTime.UtcNow));
        var h = SmartCollections.For(SmartCollections.OnHold, games: true);
        Assert.Equal("On hold", h.Name);
        Assert.DoesNotContain("Reading", h.Rule);
        Assert.All(SmartCollections.All, s => Assert.DoesNotContain("Reading", SmartCollections.For(s, true).Rule));
    }

    [Fact]
    public void VnLibrary_keeps_Reading()
    {
        Assert.Same(SmartCollections.Reading, SmartCollections.For(SmartCollections.Reading, games: false));
        Assert.Equal("Reading", SmartCollections.Get(SmartCollections.Reading.Id, false)!.Name);
        Assert.Equal("Reading", ReadingStatusText.Name(ReadingStatus.Reading, games: false));
        Assert.Equal("Plan to read", ReadingStatusText.Name(ReadingStatus.PlanToRead, games: false));
    }

    [Fact]
    public void GameShelf_status_names()
    {
        Assert.Equal("Playing", ReadingStatusText.Name(ReadingStatus.Reading, games: true));
        Assert.Equal("Plan to play", ReadingStatusText.Name(ReadingStatus.PlanToRead, games: true));
        Assert.Equal("On hold", ReadingStatusText.Name(ReadingStatus.OnHold, games: true));
        Assert.Equal("Finished", ReadingStatusText.Name(ReadingStatus.Finished, games: true));
        Assert.Equal("No status", ReadingStatusText.Name(null, games: true));
    }
}
