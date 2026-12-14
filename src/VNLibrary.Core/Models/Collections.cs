namespace VNLibrary.Core.Models;

/// <summary>v1.19 a user-made collection inside VN Library (Steam's own collections are never read or changed).</summary>
public sealed class LibraryCollection
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    /// <summary>Library entry ids, in the order they were added. An edition can be in several collections.</summary>
    public List<Guid> Entries { get; init; } = new();
    public DateTime CreatedUtc { get; init; } = DateTime.UtcNow;
}

/// <summary>
/// v1.19 collections. Persisted only in preview-data.json (like Play Next), so a save by the stable build — which knows nothing
/// about them — leaves them intact. Deleting a collection never removes its games from the library.
/// </summary>
public sealed class CollectionSet
{
    public const int MaxNameLength = 60;
    private readonly List<LibraryCollection> _items = new();

    public IReadOnlyList<LibraryCollection> Items => _items;
    public event Action? Changed;

    public CollectionSet() { }
    public CollectionSet(IEnumerable<LibraryCollection> items)
    {
        foreach (var c in items)
        {
            var name = CleanName(c.Name);
            if (name.Length == 0 || _items.Any(x => x.Id == c.Id)) continue;
            _items.Add(new LibraryCollection { Id = c.Id, Name = name, Entries = c.Entries.Distinct().ToList(), CreatedUtc = c.CreatedUtc });
        }
    }

    /// <summary>Trimmed, single-line, at most <see cref="MaxNameLength"/> characters.</summary>
    public static string CleanName(string? name)
    {
        var s = string.Join(' ', (name ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return s.Length > MaxNameLength ? s[..MaxNameLength].TrimEnd() : s;
    }

    public LibraryCollection? Get(Guid id) => _items.FirstOrDefault(c => c.Id == id);

    /// <summary>A name not used yet ("Favorites", "Favorites 2", …), case-insensitively.</summary>
    public string UniqueName(string name, Guid? except = null)
    {
        var baseName = CleanName(name);
        if (baseName.Length == 0) baseName = "Collection";
        string candidate = baseName;
        for (int n = 2; _items.Any(c => c.Id != except && string.Equals(c.Name, candidate, StringComparison.CurrentCultureIgnoreCase)); n++)
            candidate = $"{baseName} {n}";
        return candidate;
    }

    public LibraryCollection? Create(string name)
    {
        if (CleanName(name).Length == 0) return null;
        var c = new LibraryCollection { Name = UniqueName(name) };
        _items.Add(c);
        Changed?.Invoke();
        return c;
    }

    /// <summary>v1.60 a collection made on the phone: it keeps the phone's id, so later edits from the phone find it.</summary>
    public LibraryCollection? CreateWithId(Guid id, string name)
    {
        if (CleanName(name).Length == 0 || Get(id) is not null) return Get(id);
        var c = new LibraryCollection { Id = id, Name = UniqueName(name) };
        _items.Add(c);
        Changed?.Invoke();
        return c;
    }

    /// <summary>v1.60 the titles of a collection, in this order (duplicates dropped).</summary>
    public bool SetEntries(Guid id, IEnumerable<Guid> entries)
    {
        if (Get(id) is not { } c) return false;
        var list = entries.Distinct().ToList();
        if (list.SequenceEqual(c.Entries)) return false;
        c.Entries.Clear(); c.Entries.AddRange(list);
        Changed?.Invoke();
        return true;
    }

    /// <summary>v1.60 a short fingerprint of the name and the ordered titles: the phone sends the one it saw with an edit, and the PC
    /// applies the edit only when its collection still has it (otherwise both sides changed it: a conflict, nothing overwritten).</summary>
    public static string Rev(LibraryCollection c)
    {
        var text = c.Name + "\n" + string.Join(",", c.Entries.Select(e => e.ToString("N")));
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)))[..12].ToLowerInvariant();
    }

    public bool Rename(Guid id, string name)
    {
        if (Get(id) is not { } c || CleanName(name).Length == 0) return false;
        var unique = UniqueName(name, id);
        if (unique == c.Name) return false;
        c.Name = unique;
        Changed?.Invoke();
        return true;
    }

    /// <summary>Removes the collection only; its games stay in the library.</summary>
    public bool Delete(Guid id)
    {
        if (_items.RemoveAll(c => c.Id == id) == 0) return false;
        Changed?.Invoke();
        return true;
    }

    public bool Contains(Guid collectionId, Guid entryId) => Get(collectionId)?.Entries.Contains(entryId) == true;

    public bool Add(Guid collectionId, Guid entryId)
    {
        if (Get(collectionId) is not { } c || c.Entries.Contains(entryId)) return false;
        c.Entries.Add(entryId);
        Changed?.Invoke();
        return true;
    }

    public bool Remove(Guid collectionId, Guid entryId)
    {
        if (Get(collectionId) is not { } c || !c.Entries.Remove(entryId)) return false;
        Changed?.Invoke();
        return true;
    }

    /// <summary>Adds or removes; returns whether the edition is now in the collection.</summary>
    public bool Toggle(Guid collectionId, Guid entryId)
    {
        if (Contains(collectionId, entryId)) { Remove(collectionId, entryId); return false; }
        return Add(collectionId, entryId);
    }

    /// <summary>Collections the edition belongs to.</summary>
    public IEnumerable<LibraryCollection> Of(Guid entryId) => _items.Where(c => c.Entries.Contains(entryId));

    /// <summary>Drops ids of editions that are no longer in the library (e.g. removed). Returns how many were dropped.</summary>
    public int Prune(IEnumerable<Guid> libraryIds)
    {
        var live = libraryIds.ToHashSet();
        int n = 0;
        foreach (var c in _items) n += c.Entries.RemoveAll(id => !live.Contains(id));
        if (n > 0) Changed?.Invoke();
        return n;
    }

    /// <summary>Live entry count of a collection (ids still in the library).</summary>
    public int Count(Guid collectionId, IReadOnlySet<Guid> libraryIds) => Get(collectionId)?.Entries.Count(libraryIds.Contains) ?? 0;
}

/// <summary>
/// v1.25 the cover mosaic on a collection tile: one cover fills the tile; two sit side by side; three are one large cover and two
/// small ones; four or more show the first four as a 2 × 2 grid. Cells are (column, row, column span, row span) on a 2 × 2 grid.
/// </summary>
public static class CollectionMosaic
{
    public static IReadOnlyList<(int Col, int Row, int ColSpan, int RowSpan)> Cells(int covers) => Math.Max(0, covers) switch
    {
        0 => [],
        1 => [(0, 0, 2, 2)],
        2 => [(0, 0, 1, 2), (1, 0, 1, 2)],
        3 => [(0, 0, 1, 2), (1, 0, 1, 1), (1, 1, 1, 1)],
        _ => [(0, 0, 1, 1), (1, 0, 1, 1), (0, 1, 1, 1), (1, 1, 1, 1)],
    };

    /// <summary>"Empty", "1 game", "12 games".</summary>
    public static string CountText(int count) => count <= 0 ? "Empty" : count == 1 ? "1 game" : $"{count} games";
}
