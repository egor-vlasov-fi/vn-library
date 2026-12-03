using VNLibrary.Core.Models;

namespace VNLibrary.Tests;

/// <summary>v1.10.1: the Continue Playing time line ("12 h 40 min · Yesterday").</summary>
public class V1101Tests
{
    private static readonly DateTime Now = new DateTime(2026, 11, 30, 12, 0, 0, DateTimeKind.Local).ToUniversalTime();

    [Fact]
    public void Play_time_and_last_launch_make_one_line()
    {
        Assert.Equal("12 h 40 min  ·  Yesterday", PlayTimeText.Compact(45600, Now.AddDays(-1), Now));
        Assert.Equal("5 min  ·  Today", PlayTimeText.Compact(300, Now.AddHours(-4), Now));
    }

    [Fact]
    public void Unknown_parts_are_left_out()
    {
        Assert.Equal("Today", PlayTimeText.Compact(null, Now.AddMinutes(-3), Now));
        Assert.Equal("3 h", PlayTimeText.Compact(10800, null, Now));
        Assert.Null(PlayTimeText.Compact(null, null, Now));
        Assert.Null(PlayTimeText.Compact(0, null, Now));
    }

    [Fact]
    public void Older_launches_use_days_then_a_date()
    {
        Assert.Equal("3 days ago", PlayTimeText.Day(Now.AddDays(-3), Now));
        Assert.Equal(Now.AddDays(-20).ToLocalTime().ToString("d MMM"), PlayTimeText.Day(Now.AddDays(-20), Now));
        Assert.Contains("2024", PlayTimeText.Day(Now.AddYears(-2), Now));
    }
}
