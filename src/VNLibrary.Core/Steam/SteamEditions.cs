namespace VNLibrary.Core.Steam;

/// <summary>
/// v1.51 Link to Steam: editions of one game that Steam sells under separate AppIDs (GTA V Legacy 271590 / Enhanced 3240220). Only
/// explicit, verified AppID pairs live here; nothing is inferred from a title. A catalog-confirmed AppID brings its siblings up next to
/// it in the picker; the user still chooses the exact edition, and an edition the account doesn't own is never offered as owned.
/// </summary>
public static class SteamEditions
{
    public sealed record Edition(int AppId, string Name, string Label, string Family);

    public static readonly IReadOnlyList<Edition> Known =
    [
        new(3240220, "Grand Theft Auto V Enhanced", "Enhanced", "gta5"),
        new(271590, "Grand Theft Auto V Legacy", "Legacy", "gta5"),
        new(489830, "The Elder Scrolls V: Skyrim Special Edition", "Special Edition", "skyrim"),
        new(72850, "The Elder Scrolls V: Skyrim", "Original", "skyrim"),
        new(570940, "DARK SOULS: REMASTERED", "Remastered", "darksouls"),
        new(211420, "DARK SOULS: Prepare To Die Edition", "Prepare To Die Edition", "darksouls"),
    ];

    public static Edition? Of(int appId) => Known.FirstOrDefault(e => e.AppId == appId);

    /// <summary>The confirmed AppIDs plus every verified edition of the same game (family order: newest edition first).</summary>
    public static IReadOnlyList<int> Expand(IEnumerable<int> confirmed)
    {
        var set = confirmed.ToList();
        var families = set.Select(Of).OfType<Edition>().Select(e => e.Family).ToHashSet();
        var result = Known.Where(e => families.Contains(e.Family)).Select(e => e.AppId).ToList();
        foreach (var id in set) if (!result.Contains(id)) result.Add(id);
        return result;
    }

    /// <summary>
    /// Picker order: an exact AppID typed as the query first, then the suggested editions (confirmed + verified siblings, adjacent, in
    /// family order), then everything else by name. Filtering is by name or AppID (case-insensitive).
    /// </summary>
    public static List<SteamOwnedGame> Arrange(IEnumerable<SteamOwnedGame> owned, IEnumerable<int> confirmed, string query = "")
    {
        var suggested = Expand(confirmed).ToList();
        int Rank(SteamOwnedGame g) { int i = suggested.IndexOf(g.AppId); return i < 0 ? int.MaxValue : i; }
        query = query.Trim();
        bool exactId = int.TryParse(query, out int qid);
        return owned
            .Where(g => query.Length == 0 || g.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase) || g.AppId.ToString().Contains(query))
            .OrderByDescending(g => exactId && g.AppId == qid)
            .ThenBy(Rank)
            .ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>Verified editions of the confirmed game that the owned list does NOT contain (shown as "not in your Steam library").</summary>
    public static List<Edition> MissingSiblings(IEnumerable<SteamOwnedGame> owned, IEnumerable<int> confirmed)
    {
        var have = owned.Select(g => g.AppId).ToHashSet();
        return Expand(confirmed).Select(Of).OfType<Edition>().Where(e => !have.Contains(e.AppId)).ToList();
    }
}
