using VNLibrary.Core.Models;

namespace VNLibrary.Core.Steam;

/// <summary>
/// v1.19 duplicate prevention for Steam imports. A Steam edition's identity is its AppID: an AppID already in the library as a
/// Steam edition is never imported again (also enforced by the import itself, not only the checkboxes). Local copies and other
/// editions of the same title are separate entries and are never affected.
/// </summary>
public static class SteamImportRules
{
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
}
