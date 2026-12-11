using VNLibrary.Core.Input;

namespace VNLibrary.Tests;

/// <summary>v1.24 TV Details focus order: header + body in reading order, one clear boundary.</summary>
public sealed class V124NavTests
{
    // Header: Play, Note, Status, Close in one line.
    private static readonly NavRect[] Header = { new(0, 0, 120, 60), new(136, 0, 160, 60), new(312, 0, 120, 60), new(448, 0, 110, 60) };
    // Body (content coordinates): About text, Show thumbnail, tabs (2), shots 2×2, View all.
    private static readonly NavRect[] Body =
    {
        new(0, 50, 612, 256),     // 0 About text
        new(0, 470, 220, 54),     // 1 Show thumbnail
        new(0, 640, 140, 54),     // 2 VNDB tab
        new(154, 640, 240, 54),   // 3 My screenshots tab
        new(0, 760, 300, 168),    // 4 shot 1
        new(314, 760, 300, 168),  // 5 shot 2
        new(0, 944, 300, 168),    // 6 shot 3
        new(314, 944, 300, 168),  // 7 shot 4
        new(0, 1130, 160, 54),    // 8 View all
    };

    private static (bool, int)? Step(bool h, int from, NavCommand d, int last = -1, double top = 0, double bottom = 600) =>
        OrderedNav.Step(Header, Body, h, from, d, last, top, bottom);

    [Fact]
    public void UpFromThumbnailsWalksBackThroughEverySection()
    {
        Assert.Equal((false, 6), Step(false, 8, NavCommand.Up, top: 700, bottom: 1300));
        Assert.Equal((false, 4), Step(false, 6, NavCommand.Up, top: 700, bottom: 1300));
        Assert.Equal((false, 2), Step(false, 4, NavCommand.Up, top: 600, bottom: 1200));   // the source tabs, not a header button
        Assert.Equal((false, 1), Step(false, 2, NavCommand.Up, top: 400, bottom: 1000));   // Show thumbnail
        Assert.Equal((false, 0), Step(false, 1, NavCommand.Up, top: 400, bottom: 1000));   // About's text
        Assert.Equal((true, 0), Step(false, 0, NavCommand.Up));                            // only then the header (Play)
    }

    [Fact]
    public void GridKeepsItsColumnAndLeftRightStayInTheLine()
    {
        Assert.Equal((false, 7), Step(false, 5, NavCommand.Down, top: 600, bottom: 1200));
        Assert.Equal((false, 3), Step(false, 5, NavCommand.Up, top: 600, bottom: 1200));
        Assert.Equal((false, 5), Step(false, 4, NavCommand.Right, top: 600, bottom: 1200));
        Assert.Null(Step(false, 5, NavCommand.Right, top: 600, bottom: 1200));
        Assert.Null(Step(false, 1, NavCommand.Left, top: 400, bottom: 1000));
    }

    [Fact]
    public void HeaderBoundaryRemembersTheButtonAndLandsOnAbout()
    {
        Assert.Equal((false, 0), Step(true, 2, NavCommand.Down));                  // Status ↓ → About
        Assert.Equal((true, 2), Step(false, 0, NavCommand.Up, last: 2));           // ↑ → back to Status
        Assert.Null(Step(true, 0, NavCommand.Up));
    }

    [Fact]
    public void StickScrolledFocusResumesFromWhatIsVisible()
    {
        // Focus on About, the right stick scrolled to the screenshots: Down resumes at the first line in view.
        Assert.Equal((false, 4), Step(false, 0, NavCommand.Down, top: 700, bottom: 1300));
        // Header ↓ after scrolling: the first line still in view, not About.
        Assert.Equal((false, 4), Step(true, 0, NavCommand.Down, top: 700, bottom: 1300));
    }

    [Fact]
    public void ShortPanelWithoutSavesOrShots()
    {
        var body = new[] { new NavRect(0, 50, 612, 96) };
        Assert.Equal((false, 0), OrderedNav.Step(Header, body, true, 0, NavCommand.Down, -1, 0, 600));
        Assert.Null(OrderedNav.Step(Header, body, false, 0, NavCommand.Down, -1, 0, 600));
        Assert.Equal((true, 0), OrderedNav.Step(Header, body, false, 0, NavCommand.Up, -1, 0, 600));
    }

    [Fact]
    public void WrappedHeaderIsTwoLines()
    {
        var header = new[] { new NavRect(0, 0, 300, 60), new NavRect(320, 0, 300, 60), new NavRect(0, 76, 300, 60) };
        var lines = OrderedNav.Lines(header);
        Assert.Equal(2, lines.Count);
        Assert.Equal((true, 2), OrderedNav.Step(header, Body, true, 0, NavCommand.Down, -1, 0, 600));
        Assert.Equal((false, 0), OrderedNav.Step(header, Body, true, 2, NavCommand.Down, -1, 0, 600));
        Assert.Equal((true, 2), OrderedNav.Step(header, Body, false, 0, NavCommand.Up, -1, 0, 600)); // last header line
    }
}

public sealed class V124EdgeTrimTests
{
    [Fact] public void LightScanLineIsTrimmed() => Assert.Equal(1, VNLibrary.Core.Models.EdgeTrim.Lines(new double[] { 222, 40, 38, 38, 38 }));
    [Fact] public void BlendedTwoPixelLineAfterDownscale() => Assert.Equal(2, VNLibrary.Core.Models.EdgeTrim.Lines(new double[] { 170, 110, 60, 50, 48 }));
    [Fact] public void DarkOrUniformEdgeIsKept()
    {
        Assert.Equal(0, VNLibrary.Core.Models.EdgeTrim.Lines(new double[] { 37, 37, 38, 38, 38 }));
        Assert.Equal(0, VNLibrary.Core.Models.EdgeTrim.Lines(new double[] { 240, 238, 236, 235, 235 })); // a white cover stays white
    }
}

public sealed class V124FactChipTests
{
    [Fact]
    public void LengthIsLabelledAnEstimateAndTimePlayedIsSeparate()
    {
        var chips = VNLibrary.Core.Vndb.FactChips.For(new[] { "ja", "en" }, "2010-03-26", new[] { "win", "swi" }, 4965, 4, playedSeconds: 3600 * 28);
        Assert.Equal("Estimated length · 82 h 45 min", chips.Single(c => c.Kind == "length").Text);
        Assert.Equal("Time played · 28 h", chips.Single(c => c.Kind == "played").Text);
        Assert.Equal("26 Mar 2010", chips.Single(c => c.Kind == "released").Text);
        Assert.Equal("Windows / Switch", chips.Single(c => c.Kind == "platforms").Text);
    }

    [Fact]
    public void ReleaseDatesOfEveryPrecision()
    {
        Assert.Equal("Mar 2010", VNLibrary.Core.Vndb.FactChips.ReleaseText("2010-03"));
        Assert.Equal("2010", VNLibrary.Core.Vndb.FactChips.ReleaseText("2010"));
        Assert.Null(VNLibrary.Core.Vndb.FactChips.ReleaseText("TBA"));
    }

    [Fact]
    public void SuggestedTagsHaveDistinctVndbIds() =>
        Assert.All(VNLibrary.Core.Vndb.DiscoverTagCatalog.Suggested, t => Assert.Matches("^g[0-9]+$", t.Id));
}
