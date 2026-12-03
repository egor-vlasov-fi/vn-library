using VNLibrary.Core.Input;

namespace VNLibrary.Tests;

/// <summary>v1.33: Up / Down in the TV Want to read grid by place in the whole grid (offscreen rows included).</summary>
public class V133Tests
{
    // 4 columns of 232×412 cells (poster + caption) with 40 gaps; rows start at a negative Y when scrolled (offscreen above).
    private static List<NavRect> Grid(int count, int cols = 4, double scrolled = 0) =>
        Enumerable.Range(0, count).Select(i => new NavRect(i % cols * 272, i / cols * 452 - scrolled, 232, 412)).ToList();

    [Fact]
    public void Up_goes_to_the_row_above_in_the_same_column_even_when_it_is_offscreen()
    {
        var g = Grid(30, scrolled: 2000); // rows 1–4 are above the viewport (negative Y)
        Assert.Equal(17, GridNav.Step(g, 21, up: true)); // row 6 col 2 → row 5 col 2
        Assert.Equal(1, GridNav.Step(g, 5, up: true));   // row 2 → row 1, far offscreen
    }

    [Fact]
    public void Only_the_first_row_goes_above_and_the_last_row_stays()
    {
        var g = Grid(30);
        for (int i = 0; i < 4; i++) Assert.Equal(GridNav.AboveFirst, GridNav.Step(g, i, up: true));
        Assert.Equal(GridNav.BelowLast, GridNav.Step(g, 28, up: false));
        Assert.Equal(GridNav.BelowLast, GridNav.Step(g, 29, up: false));
    }

    [Fact]
    public void A_shorter_row_gives_its_nearest_cell()
    {
        var g = Grid(30); // last row: 28, 29 (columns 1–2)
        Assert.Equal(29, GridNav.Step(g, 26, up: false)); // column 3 → column 2 (nearest)
        Assert.Equal(29, GridNav.Step(g, 27, up: false)); // column 4 → column 2
        Assert.Equal(24, GridNav.Step(g, 28, up: true));  // and back up in the same column
        Assert.Equal((8, 8), GridNav.RowInfo(g, 29));
    }

    [Fact]
    public void Down_walks_every_row_in_order()
    {
        var g = Grid(30);
        int at = 2;
        for (int row = 1; row < 7; row++) { int n = GridNav.Step(g, at, up: false); Assert.Equal(at + 4, n); at = n; } // rows 1 → 7, column 3
        Assert.Equal(29, GridNav.Step(g, at, up: false)); // row 8 has no column 3: its nearest cell
        Assert.Equal(GridNav.BelowLast, GridNav.Step(g, 29, up: false));
    }
}
