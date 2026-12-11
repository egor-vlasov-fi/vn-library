using VNLibrary.Core.Input;
using VNLibrary.Core.Models;

namespace VNLibrary.Tests;

/// <summary>v1.17: Y = Details, the status picker, and search combined with a status filter.</summary>
public class V117Tests
{
    [Fact]
    public void Y_is_details()
    {
        var nav = new PadNavInput();
        var o = new List<NavCommand>();
        nav.Update(new GamepadSnapshot(true, 0, 0, 0, 0, 0, 0, 0), 0.004, o); // armed after a neutral frame
        Assert.True(nav.Armed);
        o.Clear();
        nav.Update(new GamepadSnapshot(true, GamepadSnapshot.Bit(PadButton.North), 0, 0, 0, 0, 0, 0), 0.004, o);
        Assert.Equal([NavCommand.Details], o);
        Assert.Equal(9, (int)NavCommand.Details);
    }

    private static LibraryEntry E(string title, ReadingStatus? s, bool fav = false) => new() { Title = title, ReadingStatus = s, Favorite = fav };

    [Fact]
    public void Picker_offers_all_statuses_and_no_status_and_keeps_favorites()
    {
        Assert.Equal(["All statuses", "Reading", "On hold", "Finished", "Plan to read", "No status"], StatusChoice.Picker.Select(c => c.Label));
        var f = new LibraryFilter(FavoritesOnly: true).WithStatus(StatusChoice.Of(ReadingStatus.Reading));
        Assert.True(f.FavoritesOnly);
        Assert.Equal(StatusChoice.Of(ReadingStatus.Reading), f.StatusPick);
        Assert.Equal("Reading", f.StatusLabel);
        Assert.Equal(StatusChoice.All, f.WithStatus(StatusChoice.All).StatusPick);
        Assert.False(f.WithStatus(StatusChoice.All).HasStatusFilter);
        Assert.Equal("No status", LibraryFilter.None.WithStatus(StatusChoice.NoStatus).StatusLabel);
        Assert.Null(new LibraryFilter(Statuses: new HashSet<ReadingStatus?> { ReadingStatus.Reading, null }).StatusPick); // several: shown as text
    }

    [Fact]
    public void Title_query_and_status_filter_combine_without_touching_statuses()
    {
        var list = new[] { E("Sora Reading", ReadingStatus.Reading), E("Sora Hold", ReadingStatus.OnHold), E("Other Reading", ReadingStatus.Reading), E("Sora None", null) };
        var reading = LibraryFilter.None.WithStatus(StatusChoice.Of(ReadingStatus.Reading));
        Assert.Equal(["Sora Reading"], list.Where(e => reading.Matches(e) && LibrarySearch.Matches(e, "sora")).Select(e => e.Title));
        var none = LibraryFilter.None.WithStatus(StatusChoice.NoStatus);
        Assert.Equal(["Sora None"], list.Where(e => none.Matches(e) && LibrarySearch.Matches(e, "sora")).Select(e => e.Title));
        Assert.Equal([ReadingStatus.Reading, ReadingStatus.OnHold, ReadingStatus.Reading, null], list.Select(e => e.ReadingStatus));
    }
}
