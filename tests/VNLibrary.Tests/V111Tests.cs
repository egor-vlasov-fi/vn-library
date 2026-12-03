using VNLibrary.Core.Models;
using VNLibrary.Core.Storage;

namespace VNLibrary.Tests;

/// <summary>v1.11: centred Library column (4K), stacking, text size setting.</summary>
public class V111Tests
{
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
