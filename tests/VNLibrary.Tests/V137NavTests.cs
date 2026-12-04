using VNLibrary.Core.Input;

namespace VNLibrary.Tests;

/// <summary>
/// v1.37 TV Library Grid, Up between rows. The page scrolls the grid under a fixed filter bar, so on the page the bar can be nearer
/// than the row above (that row is partly hidden under it): page-wide picking jumped to the bar and skipped row 1. MainWindow now
/// picks Up / Down among the grid's own covers first (grid coordinates) and leaves the grid only when no row is that way.
/// </summary>
public class V137NavTests
{
    // page coordinates (4K Default, 5 columns): bar at y 190–275; the grid scrolled so row 1 (cover 324–830 unscrolled) is at -276..230
    private static readonly NavRect Search = new(140, 190, 670, 85), Status = new(848, 190, 310, 85);
    private static NavRect Cover(int col, double top) => new(140 + col * 416, top, 354, 506);

    [Fact]
    public void Page_wide_pick_skips_a_row_scrolled_under_the_bar()
    {
        double scroll = 600;
        var row1 = Enumerable.Range(0, 5).Select(c => Cover(c, 324 - scroll)).ToList();
        var from = Cover(0, 324 + 846 - scroll); // row 2, column 1
        var page = new List<NavRect> { Search, Status };
        page.AddRange(row1);
        Assert.Equal(0, SpatialNav.Pick(from, NavCommand.Up, page)); // the search box: row 1 skipped (the v1.36 behaviour)

        // in the grid's own coordinates nothing scrolls: the cover above wins
        var grid = Enumerable.Range(0, 5).Select(c => Cover(c, 0)).ToList();
        Assert.Equal(0, SpatialNav.Pick(Cover(0, 846), NavCommand.Up, grid));
        Assert.Equal(3, SpatialNav.Pick(Cover(3, 846), NavCommand.Up, grid)); // same column, not a neighbour
        // first row: nothing above inside the grid → the caller falls back to the page (the bar)
        Assert.Equal(-1, SpatialNav.Pick(Cover(1, 0), NavCommand.Up, grid));
    }
}
