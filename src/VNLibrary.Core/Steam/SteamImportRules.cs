using VNLibrary.Core.Models;

namespace VNLibrary.Core.Steam;

/// <summary>
/// v1.19 duplicate prevention for Steam imports. A Steam edition's identity is its AppID: an AppID already in the library as a
/// Steam edition is never imported again (also enforced by the import itself, not only the checkboxes). Local copies and other
/// editions of the same title are separate entries and are never affected.
/// </summary>
public static class SteamImportRules
{
    /// <summary>
    /// v1.60.1 a Steam title newly added to VN Library starts in VN Input mode (VN Library's controller profile; the Steam Input
    /// conflict warning asks before its first launch). Game Shelf games keep Steam Input, and titles already in the library are never
    /// passed here, so their saved choice stays. The screenshot shortcut default (F12) lives in the app settings.
    /// </summary>
    public static void ApplyNewTitleControllerDefaults(Models.LibraryEntry entry, bool gameShelf)
    {
        if (!gameShelf && entry.Source == Models.EntrySource.Steam) entry.SteamControllerMode = Models.SteamControllerMode.VnLibrary;
    }

    public static HashSet<int> SteamAppIds(IEnumerable<LibraryEntry> library) =>
        library.Where(e => e.Source == EntrySource.Steam && e.SteamAppId is int).Select(e => e.SteamAppId!.Value).ToHashSet();

    /// <summary>The imports to add, without AppIDs already in the library or repeated within the batch.</summary>
    public static List<LibraryEntry> WithoutDuplicates(IEnumerable<LibraryEntry> library, IEnumerable<LibraryEntry> imported, out List<LibraryEntry> skipped)
    {
        var taken = SteamAppIds(library);
        var keep = new List<LibraryEntry>();
        skipped = new List<LibraryEntry>();
        foreach (var e in imported)
        {
            if (e.Source == EntrySource.Steam && e.SteamAppId is int id && !taken.Add(id)) { skipped.Add(e); continue; }
            keep.Add(e);
        }
        return keep;
    }

    /// <summary>v1.52 a game in Import from Steam: installed (its scan entry) and/or in the account's owned list.</summary>
    public sealed record PickGame(int AppId, string Name, bool Installed, bool IsTool);

    /// <summary>
    /// v1.52 Import from Steam's list: Installed only = the installed scan; All owned = the installed scan plus the account list (one
    /// row per AppID; the installed entry's name wins). Filtered by title (case-insensitive, any part) or an exact AppID; with a query,
    /// the exact AppID comes first, then titles equal to it, starting with it, with a word starting with it, then containing it.
    /// </summary>
    public static List<PickGame> Arrange(IEnumerable<PickGame> installed, IEnumerable<SteamOwnedGame>? owned, bool allOwned, string query)
    {
        var map = new Dictionary<int, PickGame>();
        foreach (var a in installed) if (a.AppId > 0) map.TryAdd(a.AppId, a);
        if (allOwned && owned is not null)
            foreach (var g in owned)
                if (g.AppId > 0 && !map.ContainsKey(g.AppId))
                    map[g.AppId] = new PickGame(g.AppId, string.IsNullOrWhiteSpace(g.Name) ? $"Steam app {g.AppId}" : g.Name.Trim(), false, false);
        query = (query ?? "").Trim();
        if (query.Length == 0) return map.Values.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(g => g.AppId).ToList();
        bool isId = int.TryParse(query, out int qid);
        int Rank(PickGame g)
        {
            if (isId && g.AppId == qid) return 0;
            var n = g.Name;
            if (n.Equals(query, StringComparison.CurrentCultureIgnoreCase)) return 1;
            if (n.StartsWith(query, StringComparison.CurrentCultureIgnoreCase)) return 2;
            int i = n.IndexOf(query, StringComparison.CurrentCultureIgnoreCase);
            if (i < 0) return -1;
            return char.IsLetterOrDigit(n[i - 1]) ? 4 : 3;
        }
        return map.Values.Select(g => (g, r: Rank(g))).Where(x => x.r >= 0)
            .OrderBy(x => x.r).ThenBy(x => x.g.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(x => x.g.AppId)
            .Select(x => x.g).ToList();
    }

    /// <summary>v1.52 a saved card for an owned Steam game that isn't installed: its AppID and name only; nothing is downloaded or installed.</summary>
    public static LibraryEntry OwnedEntry(int appId, string name) => new()
    {
        Title = name, ImportedTitle = name, Edition = "Steam", Source = EntrySource.Steam, SteamAppId = appId,
        SteamOwnershipLinked = true, RemapperEnabled = false,
    };
}

