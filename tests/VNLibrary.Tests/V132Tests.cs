using System.Text.Json.Nodes;
using VNLibrary.Core.Input;
using VNLibrary.Core.Models;
using VNLibrary.Core.Storage;
using VNLibrary.Core.Vndb;

namespace VNLibrary.Tests;

/// <summary>v1.32: verified Previous work / Sequel links, the centred carousel, total vs last played, the Details layout setting.</summary>
public class V132Tests
{
    private static VndbRelation R(string id, string rel, bool official = true, string? released = null, string title = "") => new(id, title.Length > 0 ? title : id, rel, official, released);

    [Fact]
    public void Previous_work_is_only_an_official_prequel_as_VNDB_states_it()
    {
        // Tomoyo After (v12) lists CLANNAD (v4) as "preq": CLANNAD is its previous work.
        var links = VndbRelations.Links("v12", [R("v4", "preq", title: "CLANNAD")]);
        var l = Assert.Single(links);
        Assert.Equal(VndbRelations.LinkKind.Previous, l.Kind);
        Assert.Equal("v4", l.Id);
        Assert.Equal("Previous work", l.Label);
    }

    [Fact]
    public void Other_relations_are_never_shown_as_previous_or_sequel()
    {
        // ef - a fairy tale of the two. (v88): side stories, a fandisc and "same setting" (12 no Tsuki no Eve) — no predecessor.
        var ef = new[] { R("v1025", "side"), R("v12562", "set"), R("v20275", "side"), R("v24372", "side"), R("v4189", "fan") };
        Assert.Empty(VndbRelations.Links("v88", ef));
        Assert.Empty(VndbRelations.Links("v1", [R("v2", "alt"), R("v3", "orig"), R("v4", "par"), R("v5", "ser"), R("v6", "char")]));
        // unofficial prequels and sequels are left out (ambiguous); the work itself never links to itself
        Assert.Empty(VndbRelations.Links("v1", [R("v2", "preq", official: false), R("v3", "seq", official: false), R("v1", "preq")]));
    }

    [Fact]
    public void Sequels_are_labelled_and_ordered_after_prequels()
    {
        // Muv-Luv Alternative (v92): Muv-Luv (v93) is its prequel, Integrate (v26768) its sequel.
        var links = VndbRelations.Links("v92", [R("v26768", "seq", released: "2012-01-01"), R("v93", "preq", released: "2003-02-28")]);
        Assert.Equal(["Previous work", "Sequel"], links.Select(x => x.Label));
        Assert.Equal(["v93", "v26768"], links.Select(x => x.Id));
        // at most two of each, oldest first; duplicates once
        var many = VndbRelations.Links("v9", [R("v3", "preq", released: "2010"), R("v1", "preq", released: "2001"), R("v2", "preq", released: "2005"), R("v1", "preq", released: "2001")]);
        Assert.Equal(["v1", "v2"], many.Select(x => x.Id));
    }

    [Fact]
    public void Relations_are_parsed_from_the_work_lookup()
    {
        var n = JsonNode.Parse("""{"id":"v12","title":"Tomoyo After","relations":[{"id":"v4","title":"CLANNAD","relation":"preq","relation_official":true,"released":"2004-04-28"},{"id":"v9","title":"X","relation":"seq"}]}""")!;
        var vn = VndbClient.ParseVn(n);
        Assert.Equal(2, vn.Relations.Count);
        Assert.Equal(new VndbRelation("v4", "CLANNAD", "preq", true, "2004-04-28"), vn.Relations[0]);
        Assert.False(vn.Relations[1].Official); // missing = not official (nothing speculative)
        Assert.Empty(VndbClient.ParseVn(JsonNode.Parse("""{"id":"v1","title":"A"}""")!).Relations);
    }

    [Fact]
    public void Centred_rail_puts_the_selected_cover_on_the_centre_line_with_upright_neighbours()
    {
        var g = new RailLayout(400, 571, 0.7, 40, 960, 24) { Centered = true };
        var (x, s, o) = g.Place(3, 3);
        Assert.Equal(960 - 200, x); Assert.Equal(1, s); Assert.Equal(1, o);
        // neighbours mirror each other around the centre line (scale about their own centre)
        var right = g.Place(4, 3); var left = g.Place(2, 3);
        Assert.Equal(960, ((right.X + 200) + (left.X + 200)) / 2, 6);
        Assert.Equal(0.7, right.Scale); Assert.Equal(right.Scale, left.Scale);
        // visible gap between the selected cover and its neighbour is the gap
        Assert.Equal(960 + 200 + 40, right.X + 200 - 400 * 0.7 / 2, 6);
        // one title: centred, nothing invented; the first and last titles stay centred too
        Assert.Equal((960 - 200, 1.0, 1.0), g.Place(0, 0));
        Assert.True(g.Place(1, 2).Opacity > g.Place(0, 2).Opacity);
        // the v1.29 left-anchored rail is unchanged
        var old = new RailLayout(300, 428, 0.74, 34, 92, 24);
        Assert.Equal((92.0, 1.0, 1.0), old.Place(2, 2));
        Assert.Equal(92 + 300 + 34, old.Place(3, 2).X);
    }

    [Fact]
    public void Carousel_covers_fit_the_room()
    {
        Assert.Equal((Math.Round(476 * 0.7), 476.0), RailLayout.Fit(840, 364, 340, 600));
        Assert.Equal(600, RailLayout.Fit(2000, 364, 340, 600).Height);
        Assert.Equal(340, RailLayout.Fit(500, 364, 340, 600).Height);
    }

    [Fact]
    public void Total_and_last_played_are_separate_figures()
    {
        var now = new DateTime(2026, 12, 3, 12, 0, 0, DateTimeKind.Utc);
        Assert.Equal("24 h 18 min total", PlayTimeText.Total(24 * 3600 + 18 * 60));
        Assert.Equal("45 min total", PlayTimeText.Total(45 * 60));
        Assert.Equal("under a minute total", PlayTimeText.Total(20));
        Assert.Null(PlayTimeText.Total(0)); Assert.Null(PlayTimeText.Total(null));
        Assert.Equal("Last played today", PlayTimeText.LastPlayed(now.AddHours(-1), now));
        Assert.Null(PlayTimeText.LastPlayed(null, now));
        // SubaHibi-like: Steam's total (minutes) wins over VN Library's short count; the short last session never replaces it
        var steam = new Core.Steam.SteamAppPlay(658620, 61 * 60 + 5, now.AddMinutes(-30));
        var (sec, last, fromSteam) = Core.Steam.SteamPlaytime.Effective(95, now.AddMinutes(-30), steam);
        Assert.True(fromSteam);
        Assert.Equal("61 h 5 min total", PlayTimeText.Total(sec));
        Assert.Equal("Last played today", PlayTimeText.LastPlayed(last, now));
    }

    [Fact]
    public void Details_layout_defaults_to_Legacy_and_is_kept_by_the_preview_sidecar()
    {
        Assert.Equal("Legacy", new AppSettings().TvDetailsLayout);
        Assert.Contains("tvDetailsLayout", PreviewSidecar.SettingsFields);
        var json = System.Text.Json.JsonSerializer.Serialize(new AppSettings { TvDetailsLayout = "Gallery" }, JsonFile.Options);
        Assert.Equal("Gallery", System.Text.Json.JsonSerializer.Deserialize<AppSettings>(json, JsonFile.Options)!.TvDetailsLayout);
        Assert.Equal("Legacy", System.Text.Json.JsonSerializer.Deserialize<AppSettings>("{}", JsonFile.Options)!.TvDetailsLayout);
    }
}
