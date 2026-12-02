using VNLibrary.Core.Input;
using VNLibrary.Core.Models;
using Xunit;

namespace VNLibrary.Tests;

/// <summary>v1.27 TV tabs pass: poster strips and motion levels.</summary>
public class V127Tests
{
    [Theory]
    [InlineData(1056, 220, 196, 4)]
    [InlineData(1756, 248, 220, 7)]
    [InlineData(150, 248, 220, 1)]
    [InlineData(220, 248, 220, 1)]
    [InlineData(468, 248, 220, 2)]
    public void Visible_counts_whole_posters(double viewport, double pitch, double item, int expected)
        => Assert.Equal(expected, PosterStrip.Visible(viewport, pitch, item));

    [Fact]
    public void Follow_moves_one_poster_at_the_edges_and_never_past_the_end()
    {
        Assert.Equal(0, PosterStrip.Follow(0, 3, 4, 10));   // in view: no move
        Assert.Equal(1, PosterStrip.Follow(0, 4, 4, 10));   // one past the right edge: one step
        Assert.Equal(6, PosterStrip.Follow(6, 9, 4, 10));   // last poster
        Assert.Equal(6, PosterStrip.Follow(9, 9, 4, 10));   // a stale start is clamped
        Assert.Equal(2, PosterStrip.Follow(3, 2, 4, 10));   // left edge
        Assert.Equal(0, PosterStrip.Follow(0, 0, 4, 1));    // one poster
        Assert.Equal(0, PosterStrip.Follow(5, 0, 4, 0));    // empty
    }

    [Fact]
    public void Page_steps_a_whole_set_and_wraps()
    {
        Assert.Equal(4, PosterStrip.Page(0, 1, 4, 12));
        Assert.Equal(8, PosterStrip.Page(4, 1, 4, 12));
        Assert.Equal(0, PosterStrip.Page(8, 1, 4, 12));     // end → first set
        Assert.Equal(6, PosterStrip.Page(4, 1, 4, 10));     // the last set is full
        Assert.Equal(0, PosterStrip.Page(6, 1, 4, 10));
        Assert.Equal(6, PosterStrip.Page(0, -1, 4, 10));    // back from the first set → last set
        Assert.Equal(0, PosterStrip.Page(0, 1, 4, 3));      // fewer than a set: never moves
        Assert.Equal(5, PosterStrip.FocusAfterPage(0, 1, 4, 4, 12));
        Assert.Equal(9, PosterStrip.FocusAfterPage(4, 7, 6, 4, 10));
    }

    [Fact]
    public void Motion_levels_are_distinct_for_strips()
    {
        Assert.Equal(0, Motion.StripGlide(MotionLevel.Off));
        Assert.Equal(0, Motion.StripArrival(MotionLevel.Off));
        Assert.True(Motion.StripGlide(MotionLevel.Full) >= 2 * Motion.StripGlide(MotionLevel.Subtle)); // noticeable vs short
        Assert.True(Motion.StripArrival(MotionLevel.Full) > Motion.StripArrival(MotionLevel.Subtle));
        Assert.True(Motion.Offset(MotionLevel.Full, 16) >= 40); // page shifts read from a couch
    }
}
