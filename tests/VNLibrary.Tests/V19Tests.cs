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
