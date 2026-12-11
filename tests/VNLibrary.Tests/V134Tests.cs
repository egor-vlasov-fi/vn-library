using VNLibrary.Core.Storage;
using VNLibrary.Core.Vndb;

namespace VNLibrary.Tests;

/// <summary>v1.34: Discover's "Start from" (No starting game, tags only, like a game / favorites), its saved choice and wording.</summary>
public class V134Tests
{
    [Fact]
    public void No_starting_game_is_general_without_tags_and_tags_only_with_them()
    {
        Assert.Equal(DiscoverBasisKind.General, DiscoverBasis.Kind(DiscoverBasis.ModeNone, 0));
        Assert.Equal(DiscoverBasisKind.TagsOnly, DiscoverBasis.Kind(DiscoverBasis.ModeNone, 2));
        Assert.Equal(DiscoverBasisKind.LikeGame, DiscoverBasis.Kind(DiscoverBasis.ModeGame, 0));
        Assert.Equal(DiscoverBasisKind.LikeFavorites, DiscoverBasis.Kind(DiscoverBasis.ModeFavorites, 1));
    }

    [Fact]
    public void The_applied_summary_names_the_three_cases_differently()
    {
        Assert.Equal("General recommendations", DiscoverBasis.Lead(DiscoverBasis.ModeNone, "CLANNAD", ""));
        Assert.Equal("Tags only: Mystery or Drama", DiscoverBasis.Lead(DiscoverBasis.ModeNone, "CLANNAD", "Mystery or Drama"));
        Assert.Equal("Like CLANNAD", DiscoverBasis.Lead(DiscoverBasis.ModeGame, "CLANNAD", ""));
        Assert.Equal("Like CLANNAD  ·  Mystery", DiscoverBasis.Lead(DiscoverBasis.ModeGame, "CLANNAD", "Mystery"));
        Assert.Equal("Like my favorites", DiscoverBasis.Lead(DiscoverBasis.ModeFavorites, null, ""));
    }

    [Fact]
    public void Nothing_saved_means_no_starting_game_never_a_silently_picked_game()
    {
        var (mode, game, _) = DiscoverBasis.Restore(null, ["v4", "v24"], favoriteCount: 3);
        Assert.Equal(DiscoverBasis.ModeNone, mode);
        Assert.Equal(-1, game);
    }

    [Fact]
    public void A_saved_choice_round_trips_and_falls_back_when_it_no_longer_applies()
    {
        Assert.Equal("vn:v4", DiscoverBasis.Save(DiscoverBasis.ModeGame, "v4"));
        Assert.Equal("favorites", DiscoverBasis.Save(DiscoverBasis.ModeFavorites, null));
        Assert.Equal("none", DiscoverBasis.Save(DiscoverBasis.ModeNone, "v4"));
        Assert.Equal((DiscoverBasis.ModeGame, 1), Pick(DiscoverBasis.Restore("vn:V24", ["v4", "v24"], 0)));
        Assert.Equal((DiscoverBasis.ModeFavorites, -1), Pick(DiscoverBasis.Restore("favorites", ["v4"], 2)));
        Assert.Equal((DiscoverBasis.ModeNone, -1), Pick(DiscoverBasis.Restore("vn:v99", ["v4"], 0)));     // the game left the library
        Assert.Equal((DiscoverBasis.ModeNone, -1), Pick(DiscoverBasis.Restore("favorites", ["v4"], 0)));  // no favorites now
        Assert.Equal((DiscoverBasis.ModeNone, -1), Pick(DiscoverBasis.Restore("none", [], 0)));           // an empty library works
        static (int, int) Pick((int Mode, int Game, string _) r) => (r.Mode, r.Game);
    }

    [Fact]
    public void General_recommendations_rank_by_rating_without_saying_your_filters()
    {
        var hi = new DiscoverVn("v1", "High") { Rating = 90, VoteCount = 500 };
        var lo = new DiscoverVn("v2", "Low") { Rating = 70, VoteCount = 500 };
        var res = VndbDiscovery.Rank([], [lo, hi], new DiscoverRequest());
        Assert.Equal(["v1", "v2"], res.Select(r => r.Vn.Id));
        Assert.Equal("Well rated on VNDB (9.0/10)", res[0].Reason);
        var filtered = VndbDiscovery.Rank([], [hi], new DiscoverRequest { Language = "en" });
        Assert.EndsWith("with your filters", filtered[0].Reason);
    }

    [Fact]
    public void The_saved_source_stays_in_the_preview_sidecar()
    {
        Assert.Contains("discoverSource", PreviewSidecar.SettingsFields);
    }
}
