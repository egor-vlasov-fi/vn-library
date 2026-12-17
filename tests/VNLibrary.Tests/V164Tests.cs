using System.Text.Json.Nodes;
using VNLibrary.Core.Models;
using VNLibrary.Core.Steam;
using Xunit;

namespace VNLibrary.Tests;

/// <summary>v1.64: news links across both shelves (and the in-launcher preview), Steam tag answers.</summary>
public class V164Tests
{
    private static readonly (string, int?, string)[] Vn = [("ef1", 1144300, "ef - the first tale.")];
    private static readonly (string, IReadOnlyList<int>, string)[] VnWant = [("v8213", new[] { 4818880 }, "Sakura no Uta")];
    private static readonly (string, int?, string)[] Games = [("zomboid", 108600, "Project Zomboid")];
    private static readonly (string, string)[] GameWant = [("steam:220", "Half-Life 2")];
    private static readonly (string, IReadOnlyList<int>, string)[] NoWant = [];
    private static readonly (string, string)[] NoPlay = [];

    [Theory]
    [InlineData(1144300, NewsLinkKind.Library, "ef1", false)]      // on the shown shelf
    [InlineData(4818880, NewsLinkKind.WantToRead, "v8213", false)]
    [InlineData(108600, NewsLinkKind.Library, "zomboid", true)]    // on the other shelf
    [InlineData(220, NewsLinkKind.WantToPlay, "steam:220", true)]
    [InlineData(668360, NewsLinkKind.Preview, null, false)]        // nowhere: a preview inside the launcher
    [InlineData(0, NewsLinkKind.External, null, false)]
    public void News_link_resolves_across_both_shelves(int app, NewsLinkKind kind, string? key, bool other)
    {
        var t = NewsLinks.ResolveAcross(app, Vn, VnWant, NoPlay, Games, NoWant, GameWant);
        Assert.Equal((kind, key, other), (t.Kind, t.Key, t.OtherShelf));
        Assert.Equal(app > 0, t.Internal);
    }

    [Fact]
    public void The_shown_shelf_wins_when_both_have_the_AppID()
    {
        var t = NewsLinks.ResolveAcross(108600, Games, NoWant, NoPlay, [("vnzomboid", 108600, "Project Zomboid")], NoWant, NoPlay);
        Assert.Equal(("zomboid", false), (t.Key, t.OtherShelf));
    }

    [Fact]
    public void Preview_label_says_it_stays_inside()
    {
        Assert.Equal("View Details · not saved yet", NewsLinks.ActionLabel(new(NewsLinkKind.Preview, 668360, null, null)));
    }

    [Fact]
    public void Steam_tags_parse_from_GetItems()
    {
        var answer = JsonNode.Parse("""
            {"response":{"store_items":[
              {"item_type":0,"id":1144300,"success":1,"appid":1144300,"name":"ef","tagids":[3799,5608,4947]},
              {"item_type":0,"id":108600,"success":1,"appid":108600,"name":"PZ","tagids":[1662,1659]},
              {"item_type":0,"id":5,"success":2,"appid":5}
            ]}}
            """)!;
        var tags = SteamStoreReader.ParseTags(answer);
        Assert.Contains(SteamStoreReader.VisualNovelTag, tags[1144300]);
        Assert.DoesNotContain(SteamStoreReader.VisualNovelTag, tags[108600]);
        Assert.False(tags.ContainsKey(5)); // not on the store: unknown, never "not a visual novel"
    }

    [Fact]
    public void Steam_tag_cache_reports_unknown_until_asked()
    {
        var dir = Path.Combine(Path.GetTempPath(), "vn164tags-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var r = new SteamStoreReader(dir);
            Assert.Null(r.IsVisualNovel(1144300));
            Assert.Equal([1144300, 108600], r.TagsWanted([1144300, 108600, 1144300, 0]));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}
