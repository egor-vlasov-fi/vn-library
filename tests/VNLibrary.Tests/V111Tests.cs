using VNLibrary.Core.Models;
using VNLibrary.Core.Storage;

namespace VNLibrary.Tests;

/// <summary>v1.11: centred Library column (4K), stacking, text size setting.</summary>
public class V111Tests
{
    // DIP sizes of a full-screen window: 4K at 125 % and 150 %, and 1080p at 100 %. Inner width = window − 2 × 40 margins.
    [Theory]
    [InlineData(3072, 1680)]
    [InlineData(2560, 1392)]
    [InlineData(1920, 1032)]
    public void Three_games_keep_the_details_right_beside_the_covers(double windowW, double windowH)
    {
        var r = LibraryLayout.Compute(windowW - 80, windowH, windowW, 185, 4); // 3 covers + Add tile
        Assert.False(r.Stacked);
        Assert.Equal(4 * (185 + LibraryLayout.TileSpacing) + LibraryLayout.ShelfPadding, r.LibraryWidth);
        Assert.Equal(LibraryLayout.MaxDetails, r.DetailsWidth);
        // One compact centred column, not stretched to the screen edge.
        Assert.Equal(r.LibraryWidth + LibraryLayout.ColumnGap + r.DetailsWidth, r.ContentWidth);
        Assert.True(r.ContentWidth <= LibraryLayout.MaxContentWidth);
        Assert.True(r.ContentWidth < windowW - 80 || windowW <= 1920);
    }

    [Fact]
    public void Content_column_never_exceeds_the_maximum_width()
    {
        var many = LibraryLayout.Compute(3072 - 80, 1680, 3072, 185, 60);
        Assert.True(many.ContentWidth <= LibraryLayout.MaxContentWidth + 0.5);
        Assert.True(many.DetailsWidth >= LibraryLayout.MinDetails);
    }

    [Fact]
    public void Narrow_windows_stack_the_details_below_the_grid()
    {
        var r = LibraryLayout.Compute(1000 - 80, 600, 1000, 185, 4);
        Assert.True(r.Stacked);
        Assert.Equal(r.LibraryWidth, r.ContentWidth);
    }

    [Fact]
    public void Banner_height_stays_in_check_on_4K()
    {
        Assert.Equal(LibraryLayout.MaxBanner, LibraryLayout.BannerHeight(3072, 1680));
        Assert.Equal(LibraryLayout.MaxBanner, LibraryLayout.BannerHeight(2560, 1392));
    }

    [Fact]
    public void Text_size_and_continue_setting_survive_a_restart()
    {
        using var t = new TempDir();
        var store = new LibraryStore(new AppPaths(t.Path));
        Assert.Equal(1.0, new AppSettings().TextScale);
        store.SaveSettings(new AppSettings { TextScale = 1.3, ShowContinueBanner = false });
        var s = new LibraryStore(new AppPaths(t.Path)).LoadSettings();
        Assert.Equal(1.3, s.TextScale);
        Assert.False(s.ShowContinueBanner);
    }
}
