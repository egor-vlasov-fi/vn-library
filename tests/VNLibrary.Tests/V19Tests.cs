using VNLibrary.Core.Models;

namespace VNLibrary.Tests;

public class V19Tests
{
    [Fact]
    public void Banner_shows_a_standard_banner_whole_across_the_full_width()
    {
        // 1712×1134 window: content 1082 tall; a 1920×620 banner at 1712 wide is 553 tall.
        Assert.Equal(553, LibraryLayout.BannerHeight(1712, 1054));
        Assert.Equal(Math.Round(1440 / LibraryLayout.BannerAspect), LibraryLayout.BannerHeight(1440, 800));
    }

    [Fact]
    public void Banner_height_is_bounded_by_the_minimum_and_the_visible_height()
    {
        Assert.Equal(LibraryLayout.MinBanner, LibraryLayout.BannerHeight(700, 900));
        // Short, very wide window: never more than MaxBannerFraction of what is visible, so the Library still shows.
        Assert.Equal(Math.Round(500 * LibraryLayout.MaxBannerFraction), LibraryLayout.BannerHeight(2560, 500));
        Assert.True(LibraryLayout.BannerHeight(3840, 2000) <= LibraryLayout.MaxBanner);
    }

    [Fact]
    public void Details_sit_directly_beside_the_last_cover_on_desktop_widths()
    {
        // The user's window: 1712 wide, 40 px page margins, 185 px posters, 3 novels + Add tile.
        var r = LibraryLayout.Compute(1632, 1054, 1712, 185, 4);
        Assert.False(r.Stacked);
        Assert.Equal(4, r.Columns);
        Assert.Equal(4 * (185 + LibraryLayout.TileSpacing) + LibraryLayout.ShelfPadding, r.LibraryWidth);
        Assert.Equal(1632, r.LibraryWidth + LibraryLayout.ColumnGap + r.DetailsWidth);
        // Two clear gallery previews.
        Assert.Equal(2, r.Tiles);
        Assert.True(r.TileWidth >= 300, $"tile {r.TileWidth}");
    }

    [Fact]
    public void Large_libraries_wrap_and_keep_the_details_column_readable()
    {
        var r = LibraryLayout.Compute(1632, 1054, 1712, 185, 24);
        Assert.False(r.Stacked);
        Assert.True(r.DetailsWidth >= LibraryLayout.MinDetails);
        Assert.True(r.Columns * (185 + LibraryLayout.TileSpacing) + LibraryLayout.ShelfPadding <= r.LibraryWidth + 0.5);
        // A small library does not reserve empty cover columns: the details take that room (up to their maximum).
        var small = LibraryLayout.Compute(2400, 1300, 2480, 185, 2);
        Assert.Equal(2, small.Columns);
        Assert.Equal(LibraryLayout.MaxDetails, small.DetailsWidth);
    }

    [Fact]
    public void Narrow_windows_stack_the_details_below_the_covers()
    {
        // Minimum window (1000 wide): 920 inside the margins.
        var r = LibraryLayout.Compute(920, 560, 1000, 185, 4);
        Assert.True(r.Stacked);
        Assert.Equal(920, r.LibraryWidth);
        Assert.Equal(4, r.Columns);
        Assert.Equal(2, r.Tiles);
        Assert.True(r.TileWidth <= LibraryLayout.MaxTileWidth);
    }

    [Theory]
    [InlineData(600, 2)]
    [InlineData(412, 2)]
    [InlineData(380, 1)]
    public void Gallery_shows_two_previews_unless_they_would_be_too_small(double width, int tiles)
    {
        var (w, n) = LibraryLayout.Gallery(width);
        Assert.Equal(tiles, n);
        Assert.True(w * n + LibraryLayout.TileGap * (n - 1) <= width + 0.5);
    }
}
