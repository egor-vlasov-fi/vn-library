namespace VNLibrary.Core.Vndb;

/// <summary>v1.34 what a Discover search starts from.</summary>
public enum DiscoverBasisKind
{
    /// <summary>No starting game and no tags: well-rated works (with any language / length filters).</summary>
    General,
    /// <summary>No starting game, with tags: works carrying those tags.</summary>
    TagsOnly,
    /// <summary>Like one game from the library.</summary>
    LikeGame,
    /// <summary>Like the user's favorites.</summary>
    LikeFavorites,
}

/// <summary>
/// v1.34 Discover's source ("Start from"), kept pure so the wording and the saved choice are tested without the UI. The form's
/// modes are 0 = a game in my library, 1 = my favorites, 2 = No starting game (v1.33 called it "Filters only" and required a
/// tag, language or length). The saved choice is "none", "favorites" or "vn:v24"; null means no choice was ever saved, and
/// No starting game is used — never a game picked silently.
/// </summary>
public static class DiscoverBasis
{
    public const int ModeGame = 0, ModeFavorites = 1, ModeNone = 2;
    public const string NoStartingGame = "No starting game";

    public static DiscoverBasisKind Kind(int mode, int tagCount) => mode switch
    {
        ModeGame => DiscoverBasisKind.LikeGame,
        ModeFavorites => DiscoverBasisKind.LikeFavorites,
        _ => tagCount > 0 ? DiscoverBasisKind.TagsOnly : DiscoverBasisKind.General,
    };

    /// <summary>The first part of the applied summary: "General recommendations", "Tags only: Mystery or Drama", "Like CLANNAD · Mystery".</summary>
    public static string Lead(int mode, string? gameTitle, string tagsText) => Kind(mode, tagsText.Length > 0 ? 1 : 0) switch
    {
        DiscoverBasisKind.LikeGame => (gameTitle is { Length: > 0 } t ? $"Like {t}" : "Like a game in my library") + (tagsText.Length > 0 ? $"  ·  {tagsText}" : ""),
        DiscoverBasisKind.LikeFavorites => "Like my favorites" + (tagsText.Length > 0 ? $"  ·  {tagsText}" : ""),
        DiscoverBasisKind.TagsOnly => $"Tags only: {tagsText}",
        _ => "General recommendations",
    };

    /// <summary>The saved form of a choice (null for a game without a VNDB id).</summary>
    public static string? Save(int mode, string? vnId) => mode switch
    {
        ModeGame => vnId is { Length: > 0 } ? "vn:" + vnId : null,
        ModeFavorites => "favorites",
        _ => "none",
    };

    /// <summary>
    /// The mode (and the game's index in <paramref name="gameIds"/>) for a saved choice. Nothing saved, a game no longer in the
    /// library, or favorites when there are none: No starting game.
    /// </summary>
    public static (int Mode, int GameIndex, string Why) Restore(string? saved, IReadOnlyList<string> gameIds, int favoriteCount)
    {
        if (saved is null) return (ModeNone, -1, "no saved choice");
        if (saved == "favorites") return favoriteCount > 0 ? (ModeFavorites, -1, "saved: favorites") : (ModeNone, -1, "saved favorites, but there are none now");
        if (saved.StartsWith("vn:", StringComparison.Ordinal))
        {
            string id = saved[3..];
            for (int i = 0; i < gameIds.Count; i++)
                if (string.Equals(gameIds[i], id, StringComparison.OrdinalIgnoreCase)) return (ModeGame, i, $"saved: game {id}");
            return (ModeNone, -1, $"saved game {id} is not in the library now");
        }
        return (ModeNone, -1, saved == "none" ? "saved: no starting game" : $"unknown saved choice '{saved}'");
    }
}
