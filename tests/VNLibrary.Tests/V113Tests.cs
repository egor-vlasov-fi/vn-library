using VNLibrary.Core.Models;
using VNLibrary.Core.Storage;

namespace VNLibrary.Tests;

/// <summary>v1.13: shared centred content area that scales on large screens, growing covers, pinning and sort.</summary>
public class V113Tests
{
    [Fact]
    public void Three_games_on_4K_get_large_covers_and_a_wide_details_column()
    {
        // 3840×2160 at 100 % (maximized: 3840 wide, about 2094 visible below the top bar).
        var r = LibraryLayout.Compute(3840, 2094, 185, 3);
        Assert.False(r.Stacked);
        Assert.Equal(LibraryLayout.MaxScale, r.Scale);
        Assert.Equal(3, r.Columns);
        Assert.True(r.CoverWidth >= 185 * 1.8, $"cover {r.CoverWidth}");
        Assert.Equal(LibraryLayout.MaxDetails, r.DetailsWidth);
        Assert.Equal(2, r.Tiles);
        // Fills most of the screen with balanced margins (the area is centred).
        Assert.InRange(r.ScreenWidth / 3840, 0.75, 0.92);
        // A moderate gap between the columns.
        Assert.InRange(r.Gap, LibraryLayout.MinGap, LibraryLayout.MaxGap);
    }

    [Theory]
    [InlineData(1440, 3)]
    [InlineData(1920, 3)]
    [InlineData(2560, 3)]
    [InlineData(3840, 3)]
    [InlineData(1440, 14)]
    [InlineData(3840, 14)]
    [InlineData(3840, 60)]
    public void Covers_never_shrink_below_the_cover_size_setting_and_fit_their_column(double width, int covers)
    {
        foreach (double poster in new[] { AppSettings.MinPosterWidth, 185, AppSettings.MaxPosterWidth })
        {
            var r = LibraryLayout.Compute(width, 900, poster, covers);
            Assert.True(r.CoverWidth >= poster);
            Assert.True(r.Columns * (r.CoverWidth + LibraryLayout.TileSpacing) + LibraryLayout.ShelfPadding <= r.LibraryWidth + 0.5);
            Assert.True(r.ScreenWidth <= width + 0.5, $"{width}: {r.ScreenWidth}");
            if (!r.Stacked) Assert.True(r.DetailsWidth >= LibraryLayout.MinDetails);
        }
    }

    [Fact]
    public void A_growing_library_adds_columns_then_wraps()
    {
        var three = LibraryLayout.Compute(3840, 2094, 185, 3);
        var many = LibraryLayout.Compute(3840, 2094, 185, 14);
        Assert.True(many.Columns > three.Columns);
        Assert.True(many.Columns < 14); // the rest wraps onto more rows
        Assert.Equal(three.DetailsWidth, many.DetailsWidth);
    }

    [Fact]
    public void Narrow_windows_stack_the_details_below_the_grid()
    {
        var r = LibraryLayout.Compute(1000, 700, 185, 3);
        Assert.True(r.Stacked);
        Assert.Equal(r.LibraryWidth, r.ContentWidth);
        Assert.True(r.DetailsWidth <= LibraryLayout.MaxStackedDetails);
        Assert.False(LibraryLayout.Compute(1440, 800, 185, 3).Stacked);
    }

    [Fact]
    public void Scale_is_one_up_to_1080p_and_capped_on_large_screens()
    {
        Assert.Equal(1, LibraryLayout.ScaleFor(1440));
        Assert.Equal(1, LibraryLayout.ScaleFor(1920));
        Assert.Equal(LibraryLayout.MaxScale, LibraryLayout.ScaleFor(3840));
        Assert.Equal(1, LibraryLayout.ScaleFor(double.NaN));
    }

    [Fact]
    public void Pinned_state_and_sort_survive_a_restart()
    {
        using var t = new TempDir();
        var store = new LibraryStore(new AppPaths(t.Path));
        var a = new LibraryEntry { Title = "A", Pinned = true };
        var b = new LibraryEntry { Title = "B" };
        store.Save([a, b]);
        store.SaveSettings(new AppSettings { LibrarySort = LibrarySort.LastPlayed });
        var re = new LibraryStore(new AppPaths(t.Path));
        var loaded = re.Load();
        Assert.True(loaded.Single(e => e.Id == a.Id).Pinned);
        Assert.False(loaded.Single(e => e.Id == b.Id).Pinned);
        Assert.Equal(LibrarySort.LastPlayed, re.LoadSettings().LibrarySort);
        // Files from older versions: not pinned, sorted by title.
        Assert.False(new LibraryEntry().Pinned);
        Assert.Equal(LibrarySort.Title, new AppSettings().LibrarySort);
    }
}
