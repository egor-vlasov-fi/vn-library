namespace VNLibrary.Core.Models;

/// <summary>
/// v1.29 the order of the user's own collections on My Collections (manual and smart ones alike): pinned collections first,
/// then the rest, each group sorted by name or by creation date (newest first). Collections saved before their creation date was
/// recorded have no date: by date they come after every dated one, in name order, so the order is stable and never pretends to
/// know when they were made. Ties are broken by name, then by id.
/// </summary>
public static class CollectionOrder
{
    public const string ByName = "Name", ByCreated = "Created";

    public sealed record Item(Guid Id, string Name, DateTime CreatedUtc);

    public static string Parse(string? sort) => sort == ByCreated ? ByCreated : ByName;

    /// <summary>A real creation time (older records were read as "no date").</summary>
    public static bool HasDate(DateTime createdUtc) => createdUtc.Year >= 2000;

    public static List<Guid> Arrange(IEnumerable<Item> items, string? sort, IReadOnlyCollection<Guid> pinned)
    {
        var list = items.GroupBy(i => i.Id).Select(g => g.First()).ToList();
        bool byDate = Parse(sort) == ByCreated;
        IEnumerable<Item> Sorted(IEnumerable<Item> group) => byDate
            ? group.OrderBy(i => HasDate(i.CreatedUtc) ? 0 : 1).ThenByDescending(i => HasDate(i.CreatedUtc) ? i.CreatedUtc : DateTime.MinValue)
                   .ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(i => i.Id)
            : group.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(i => i.Id);
        return Sorted(list.Where(i => pinned.Contains(i.Id))).Concat(Sorted(list.Where(i => !pinned.Contains(i.Id)))).Select(i => i.Id).ToList();
    }

    /// <summary>"Created 1 Dec 2026", or that the date was not recorded (older collections).</summary>
    public static string CreatedText(DateTime createdUtc) =>
        HasDate(createdUtc) ? $"Created {createdUtc.ToLocalTime():d MMM yyyy}" : "Creation date not recorded";

    public static string SortLabel(string? sort) => Parse(sort) == ByCreated ? "Newest first" : "Name";
}
