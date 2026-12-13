using System.Text.Json.Nodes;
using VNLibrary.Core.Games;
using VNLibrary.Core.Models;
using VNLibrary.Core.Steam;
using Xunit;

namespace VNLibrary.Tests;

/// <summary>v1.52 Import from Steam over the owned list, and the background search rules.</summary>
public class V152SteamImportTests
{
    private static readonly SteamImportRules.PickGame[] Installed = [new(990001, "Fixture Installed", true, false), new(228980, "Steamworks Common Redistributables", true, true)];
    private static readonly SteamOwnedGame[] Owned =
    [
        new(1611600, "WARNO"), new(990001, "Fixture Installed (account name)"), new(271590, "Grand Theft Auto V Legacy"), new(3240220, "Grand Theft Auto V Enhanced"),
        new(220, "Half-Life 2"), new(70, "Half-Life"), new(4000, "Garry's Mod"),
    ];

    [Fact]
    public void Installed_only_lists_the_scan_and_all_owned_adds_the_account()
    {
        Assert.Equal([990001, 228980], SteamImportRules.Arrange(Installed, Owned, allOwned: false, "").Select(g => g.AppId).Order().Reverse());
        var all = SteamImportRules.Arrange(Installed, Owned, allOwned: true, "");
        Assert.Equal(8, all.Count); // one row per AppID
        Assert.Equal("Fixture Installed", all.Single(g => g.AppId == 990001).Name); // the installed entry wins
        Assert.True(all.Single(g => g.AppId == 990001).Installed);
        Assert.False(all.Single(g => g.AppId == 1611600).Installed);
    }

    [Fact]
    public void Search_finds_an_uninstalled_owned_game_by_title_or_exact_appid()
    {
        Assert.Equal([1611600], SteamImportRules.Arrange(Installed, Owned, true, "warno").Select(g => g.AppId));
        Assert.Empty(SteamImportRules.Arrange(Installed, Owned, false, "warno")); // installed only: not there
        Assert.Equal([1611600], SteamImportRules.Arrange(Installed, Owned, true, "1611600").Select(g => g.AppId));
        Assert.Empty(SteamImportRules.Arrange(Installed, Owned, true, "16116")); // AppID: exact only
        // ranking: equal, starts with, word start, contains
        var hl = SteamImportRules.Arrange([], Owned, true, "half-life").Select(g => g.Name).ToList();
        Assert.Equal(["Half-Life", "Half-Life 2"], hl);
        var gta = SteamImportRules.Arrange([], Owned, true, "auto").Select(g => g.AppId).ToList();
        Assert.Equal([3240220, 271590], gta); // both editions, distinguishable by name
    }

    [Fact]
    public void An_owned_entry_carries_its_appid_and_nothing_to_install()
    {
        var e = SteamImportRules.OwnedEntry(1611600, "WARNO");
        Assert.Equal(EntrySource.Steam, e.Source);
        Assert.Equal(1611600, e.SteamAppId);
        Assert.True(e.SteamOwnershipLinked);
        Assert.Null(e.SteamInstallDir);
        Assert.Equal("WARNO", e.ImportedTitle);
    }

    [Fact]
    public void A_repeated_appid_is_never_imported_twice()
    {
        var lib = new[] { new LibraryEntry { Title = "WARNO", Source = EntrySource.Steam, SteamAppId = 1611600 } };
        var keep = SteamImportRules.WithoutDuplicates(lib, [SteamImportRules.OwnedEntry(1611600, "WARNO"), SteamImportRules.OwnedEntry(3240220, "GTA V Enhanced"), SteamImportRules.OwnedEntry(271590, "GTA V Legacy")], out var skipped);
        Assert.Equal([3240220, 271590], keep.Select(e => e.SteamAppId!.Value));
        Assert.Single(skipped);
    }
}

public class V152BackgroundRuleTests
{
    [Theory]
    [InlineData(3840, 1240, BgSize.Any, true)]
    [InlineData(3840, 1240, BgSize.P1440, false)]
    [InlineData(3840, 1240, BgSize.P2160, false)]
    [InlineData(2560, 1440, BgSize.P1440, true)]
    [InlineData(2559, 1440, BgSize.P1440, false)]
    [InlineData(3840, 2160, BgSize.P2160, true)]
    [InlineData(3840, 2159, BgSize.P2160, false)]
    [InlineData(1200, 1800, BgSize.Any, true)]
    [InlineData(0, 0, BgSize.Any, false)]
    public void One_size_rule_on_both_dimensions(int w, int h, BgSize s, bool fits) => Assert.Equal(fits, BackgroundSearchRules.Fits(w, h, s));

    [Fact]
    public void Danbooru_and_wallhaven_count_what_the_size_left_out()
    {
        var posts = JsonNode.Parse("""
            [{"id":1,"rating":"g","image_width":3840,"image_height":2160,"file_url":"https://cdn.donmai.us/a.jpg","preview_file_url":"https://cdn.donmai.us/a_s.jpg"},
             {"id":2,"rating":"g","image_width":3840,"image_height":1240,"file_url":"https://cdn.donmai.us/b.jpg","preview_file_url":"https://cdn.donmai.us/b_s.jpg"}]
            """);
        var r = BackgroundSearchRules.ParseDanbooru(posts, BgSize.P2160, "t");
        Assert.Equal(["1"], r.Hits.Select(h => h.Id));
        Assert.Equal(1, r.SizeFiltered);
        Assert.Equal(2, BackgroundSearchRules.ParseDanbooru(posts, BgSize.Any, "t").Hits.Count);
    }

    [Theory]
    [InlineData("Silent Hill 2", BgSize.P2160, "Silent Hill 2 4K wallpaper")]
    [InlineData("Silent Hill 2", BgSize.Any, "Silent Hill 2 wallpaper")]
    [InlineData("Silent Hill 2", BgSize.P1440, "Silent Hill 2 1440p wallpaper")]
    [InlineData("Silent Hill 2 4k wallpaper", BgSize.P2160, "Silent Hill 2 4k wallpaper")]
    [InlineData("NieR Automata background", BgSize.P2160, "NieR Automata background 4K")]
    [InlineData("  Tsui   no Sora ", BgSize.Any, "Tsui no Sora wallpaper")]
    public void Google_text_from_title_and_size_without_repeats(string text, BgSize size, string expected) => Assert.Equal(expected, BackgroundSearchRules.GoogleQuery(text, size));

    [Fact]
    public void Google_url_uses_the_large_filter_except_for_any_size()
    {
        Assert.Contains("tbs=isz:l", BackgroundSearchRules.GoogleImagesUrl("Silent Hill 2 4K wallpaper", BgSize.P2160));
        Assert.DoesNotContain("tbs=", BackgroundSearchRules.GoogleImagesUrl("Silent Hill 2 wallpaper", BgSize.Any));
        Assert.Contains("q=Silent%20Hill%202%204K%20wallpaper", BackgroundSearchRules.GoogleImagesUrl("Silent Hill 2 4K wallpaper", BgSize.P2160));
    }

    [Fact]
    public void Silent_hill_2_editions_rank_exact_names_first_by_year()
    {
        var games = new List<SgdbGame>
        {
            new(10, "Silent Hill 3", 2003), new(11, "Silent Hill 2: Restless Dreams", 2002), new(12, "Silent Hill 2", 2024), new(13, "Silent Hill", 1999),
            new(14, "Silent Hill 2", 2001), new(15, "Silent Hill 2 (PAL)", null), new(16, "Silent Hill 2 Enhanced Edition", 2020), new(17, "Silent Hill: Homecoming 2", 2008),
        };
        var r = BackgroundSearchRules.RankSgdbGames(games, "Silent Hill 2");
        Assert.Equal([14, 12], r.Take(2).Select(x => x.Game.Id)); // 2001 and 2024 side by side
        Assert.All(r.Take(2), x => Assert.Equal(0, x.Group));
        Assert.Equal([11, 16, 15], r.Skip(2).Take(3).Select(x => x.Game.Id)); // other editions, by year, unknown year last
        Assert.True(r.Single(x => x.Game.Id == 10).Group > 1); // other entries of the series after them
        Assert.True(r.Single(x => x.Game.Id == 13).Group > 1);
    }

    [Fact]
    public void Steamgriddb_poster_skips_nsfw_and_humor()
    {
        var j = JsonNode.Parse("""{"success":true,"data":[{"nsfw":true,"thumb":"https://cdn2.steamgriddb.com/thumb/x.jpg"},{"humor":false,"nsfw":false,"thumb":"https://cdn2.steamgriddb.com/thumb/y.jpg"}]}""");
        Assert.Equal("https://cdn2.steamgriddb.com/thumb/y.jpg", BackgroundSearchRules.ParseSgdbPoster(j));
        Assert.Contains("grids/game/5?dimensions=600x900", BackgroundSearchRules.SgdbPosterQuery("https://www.steamgriddb.com/api/v2", 5));
    }
}

/// <summary>v1.52 GTA V / VI posters: a 3:4 catalog cover is never cropped at its sides; a Steam 2:3 capsule replaces it when there is one.</summary>
public class V152PosterTests
{
    [Fact]
    public void Gta_covers_are_fitted_whole_or_replaced_by_a_portrait_variant()
    {
        Assert.Equal(PosterFit.Fit, GameArtRules.Poster(1185, 1580, 208, 312));       // GTA V IGDB original
        Assert.Equal(PosterFit.Fit, GameArtRules.Poster(1581, 2108, 208, 312));       // GTA VI IGDB original
        Assert.True(GameArtRules.WantsPortraitVariant(810, 1080, 208, 312));
        Assert.True(GameArtRules.IsPortraitVariant(600, 900, 208, 312));              // Steam library_600x900_2x
        Assert.False(GameArtRules.IsPortraitVariant(460, 215, 208, 312));             // a header-shaped answer
        Assert.False(GameArtRules.IsPortraitVariant(300, 450, 208, 312));             // too small
        Assert.False(GameArtRules.WantsPortraitVariant(600, 900, 208, 312));          // already 2:3
        Assert.Equal(PosterFit.Fill, GameArtRules.Poster(620, 910, 208, 312));        // a 0.68:1 box: a sliver (2%) is cropped
        Assert.Equal(PosterFit.Contain, GameArtRules.Poster(900, 1000, 208, 312));    // nearly square: whole, wide-art bands
        Assert.Equal(0.111, GameArtRules.CropLoss(1185, 1580, 208, 312), 3);
    }
}
