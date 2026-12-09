using VNLibrary.Core.Vndb;
using Xunit;

namespace VNLibrary.Tests;

/// <summary>v1.38 Series shelf: VNDB prequel / sequel relations followed into an ordered line; other relations kept apart.</summary>
public class V138SeriesTests
{
    private static VndbRelation R(string id, string rel, string title = "", bool official = true, string? released = null) => new(id, title.Length > 0 ? title : id, rel, official, released);
    private static SeriesNode N(string id, string title, string released, params VndbRelation[] rel) => new(id, title, released, rel);
    private static Dictionary<string, SeriesNode> Map(params SeriesNode[] nodes) => nodes.ToDictionary(n => n.Id);

    /// <summary>FLOWERS as VNDB states it: every part names its neighbours, and shortcut relations exist too.</summary>
    private static Dictionary<string, SeriesNode> Flowers() => Map(
        N("v1", "Flowers -Le Volume sur Printemps-", "2014-04-18", R("v2", "seq", "Flowers -Le Volume sur Ete-"), R("v3", "seq", "Flowers -Le Volume sur Automne-"), R("v4", "seq", "Flowers -Le Volume sur Hiver-")),
        N("v2", "Flowers -Le Volume sur Ete-", "2015-04-17", R("v1", "preq"), R("v3", "seq"), R("v4", "seq")),
        N("v3", "Flowers -Le Volume sur Automne-", "2016-05-27", R("v1", "preq"), R("v2", "preq"), R("v4", "seq")),
        N("v4", "Flowers -Le Volume sur Hiver-", "2017-09-15", R("v1", "preq"), R("v2", "preq"), R("v3", "preq")));

    [Theory]
    [InlineData("v1")]
    [InlineData("v2")]
    [InlineData("v3")]
    [InlineData("v4")]
    public void Flowers_is_spring_summer_autumn_winter_from_any_of_the_four_parts(string start)
    {
        var shelf = SeriesBuilder.Build(start, Flowers());
        var row = Assert.Single(shelf.Rows);
        Assert.Equal(SeriesRowKind.Main, row.Kind);
        Assert.Equal(["v1", "v2", "v3", "v4"], row.Parts.Select(p => p.Id));
        Assert.Equal(start, Assert.Single(row.Parts, p => p.Current).Id);
        Assert.True(shelf.Complete);
    }

    [Fact]
    public void Only_the_owned_part_loaded_still_lists_the_others_by_name_and_asks_for_them()
    {
        var known = Map(Flowers()["v1"]);
        var shelf = SeriesBuilder.Build("v1", known);
        Assert.False(shelf.Complete);
        // Spring names all three as sequels; until they are loaded their mutual order is unknown, so they are never merged
        // into one line by date: Spring plus one, the others as branches.
        Assert.Equal(4, shelf.MainCount);
        Assert.Contains(shelf.Rows.SelectMany(r => r.Parts), p => p.Title.Contains("Hiver"));
        Assert.Equal(["v2", "v3", "v4"], SeriesBuilder.Frontier("v1", known));
        // Once loaded, the line is whole.
        Assert.Empty(SeriesBuilder.Frontier("v1", Flowers()));
    }

    [Fact]
    public void The_start_is_fetched_first_when_nothing_is_known()
    {
        Assert.Equal(["v7"], SeriesBuilder.Frontier("V7", new Dictionary<string, SeriesNode>()));
        Assert.False(SeriesBuilder.Build("v7", new Dictionary<string, SeriesNode>()).Any);
    }

    [Fact]
    public void A_relation_stated_only_on_the_other_side_still_connects()
    {
        var known = Map(N("a", "First", "2010", []), N("b", "Second", "2012", R("a", "preq")));
        Assert.Equal(["a", "b"], SeriesBuilder.Build("a", known).Rows[0].Parts.Select(p => p.Id));
    }

    [Fact]
    public void Two_different_sequels_of_one_work_are_shown_as_separate_branches()
    {
        var known = Map(
            N("a", "Origin", "2010", R("b", "seq"), R("c", "seq")),
            N("b", "Route B", "2012", R("a", "preq"), R("b2", "seq")),
            N("b2", "Route B 2", "2014", R("b", "preq")),
            N("c", "Route C", "2011", R("a", "preq")));
        var shelf = SeriesBuilder.Build("a", known);
        Assert.Equal(["a", "b", "b2"], shelf.Rows[0].Parts.Select(p => p.Id)); // the line that leads furthest
        var branch = shelf.Rows[1];
        Assert.Equal(SeriesRowKind.Branch, branch.Kind);
        Assert.Equal("Branch after Origin", branch.Label);
        Assert.Equal(["c"], branch.Parts.Select(p => p.Id));
        // From inside the shorter branch, that branch is the main row and the other one is the branch.
        var fromC = SeriesBuilder.Build("c", known);
        Assert.Equal(["a", "c"], fromC.Rows[0].Parts.Select(p => p.Id));
        Assert.Equal(["b", "b2"], fromC.Rows[1].Parts.Select(p => p.Id));
    }

    [Fact]
    public void Alternative_versions_side_stories_and_fan_discs_get_their_own_rows_and_never_join_the_line()
    {
        var known = Map(
            N("a", "Part 1", "2010", R("b", "seq"), R("x", "alt", "Part 1 Remake", released: "2020"), R("s", "side", "Side Story"), R("u", "seq", "Fan Sequel", official: false)),
            N("b", "Part 2", "2012", R("a", "preq"), R("f", "fan", "Fan Disc"), R("z", "set", "Same Setting"), R("q", "ser", "Sister Work")));
        var shelf = SeriesBuilder.Build("b", known);
        Assert.Equal([SeriesRowKind.Main, SeriesRowKind.Alternate, SeriesRowKind.Side, SeriesRowKind.FanDisc, SeriesRowKind.SameSeries], shelf.Rows.Select(r => r.Kind));
        Assert.Equal(["a", "b"], shelf.Rows[0].Parts.Select(p => p.Id));
        Assert.Equal("Part 1 Remake", shelf.Rows[1].Parts[0].Title);
        Assert.DoesNotContain(shelf.Rows.SelectMany(r => r.Parts), p => p.Id is "u" or "z"); // unofficial, same setting
        Assert.Empty(SeriesBuilder.Frontier("b", known)); // related works aren't followed further
    }

    [Fact]
    public void A_work_with_only_related_works_shows_itself_then_those()
    {
        var shelf = SeriesBuilder.Build("a", Map(N("a", "Solo", "2010", R("x", "alt", "Solo HD"))));
        Assert.Equal("This work", shelf.Rows[0].Label);
        Assert.True(shelf.Any);
        Assert.False(SeriesBuilder.Build("a", Map(N("a", "Solo", "2010"))).Any);
    }

    [Fact]
    public void Contradictory_relations_fall_back_to_release_order_without_hanging()
    {
        var known = Map(N("a", "A", "2012", R("b", "seq")), N("b", "B", "2010", R("a", "seq")));
        Assert.Equal(["b", "a"], SeriesBuilder.Build("a", known).Rows[0].Parts.Select(p => p.Id));
    }

    [Fact]
    public void Ids_are_matched_without_regard_to_case_and_a_work_never_appears_twice()
    {
        var known = Map(N("v1", "One", "2010", R("V2", "seq")), N("v2", "Two", "2011", R("V1", "preq"), R("v1", "alt")));
        var shelf = SeriesBuilder.Build("V2", known);
        Assert.Equal(["v1", "v2"], Assert.Single(shelf.Rows).Parts.Select(p => p.Id));
    }
}
