using VNLibrary.Core.Models;

namespace VNLibrary.Tests;

/// <summary>v1.3: Continue Playing pick, relative times, soft backdrop blur.</summary>
public class LibraryHomeTests
{
    [Fact]
    public void Continue_playing_is_the_most_recently_launched_edition()
    {
        var t0 = new DateTime(2026, 11, 29, 17, 0, 0, DateTimeKind.Utc);
        var never = new LibraryEntry { Title = "CLANNAD" };
        var older = new LibraryEntry { Title = "Tsui no Sora", LastPlayedUtc = t0.AddMinutes(31) };
        var newest = new LibraryEntry { Title = "SubaHibi", LastPlayedUtc = t0.AddMinutes(36) };
        Assert.Same(newest, ContinuePlaying.Pick([never, newest, older]));
        Assert.Same(newest, ContinuePlaying.Pick([older, never, newest]));
    }

    [Fact]
    public void Continue_playing_is_empty_without_launch_history()
    {
        Assert.Null(ContinuePlaying.Pick([new LibraryEntry(), new LibraryEntry()]));
        Assert.Null(ContinuePlaying.Pick([]));
    }

    [Fact]
    public void Two_editions_with_the_same_title_are_told_apart_by_launch_time()
    {
        var t0 = DateTime.UtcNow;
        var steam = new LibraryEntry { Title = "CLANNAD", Edition = "Steam", LastPlayedUtc = t0.AddHours(-2) };
        var local = new LibraryEntry { Title = "CLANNAD", Edition = "Standalone", LastPlayedUtc = t0.AddHours(-1) };
        Assert.Equal(local.Id, ContinuePlaying.Pick([steam, local])!.Id);
    }

    [Theory]
    [InlineData(10, "just now")]
    [InlineData(5 * 60, "5 min ago")]
    [InlineData(3 * 3600 + 120, "3 h ago")]
    public void Relative_time_labels(int secondsAgo, string expected)
    {
        var now = new DateTime(2026, 11, 29, 20, 0, 0, DateTimeKind.Utc);
        Assert.Equal(expected, RelativeTime.Format(now.AddSeconds(-secondsAgo), now));
    }

    [Fact]
    public void Old_launches_show_a_date()
    {
        var now = new DateTime(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc);
        Assert.Equal("3 days ago", RelativeTime.Format(now.AddDays(-3), now));
        Assert.DoesNotContain("ago", RelativeTime.Format(now.AddDays(-40), now));
    }

    [Fact]
    public void Box_blur_keeps_a_flat_image_flat_and_spreads_a_bright_pixel()
    {
        int w = 9, h = 9;
        var flat = Enumerable.Repeat((byte)120, w * h * 4).ToArray();
        BoxBlur.Apply(flat, w, h, 2);
        Assert.All(flat, b => Assert.Equal(120, b));

        var dot = new byte[w * h * 4];
        dot[(4 * w + 4) * 4] = 255; // one bright blue pixel in the middle
        BoxBlur.Apply(dot, w, h, 1);
        Assert.True(dot[(4 * w + 4) * 4] < 255);
        Assert.True(dot[(4 * w + 5) * 4] > 0);
        Assert.Equal(dot[(4 * w + 3) * 4], dot[(4 * w + 5) * 4]); // symmetric
    }
}
