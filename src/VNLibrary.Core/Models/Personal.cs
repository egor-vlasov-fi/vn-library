using System.Text.Json.Nodes;

namespace VNLibrary.Core.Models;

/// <summary>v1.26 which editions a filter keeps by where they come from.</summary>
public enum SourceFilter { Any = 0, Steam = 1, Local = 2 }

/// <summary>v1.26 which editions a filter keeps by launch history.</summary>
public enum PlayedFilter { Any = 0, Played = 1, NeverPlayed = 2 }

/// <summary>
/// v1.26 a personal tag: the user's own label ("comfy", "for a rainy day"), kept only in VN Library's data on this PC and never
/// sent anywhere. Distinct from VNDB's tags (those describe a work on VNDB and are only used by Discover and the picker). Like
/// collections, a tag lists its editions by id, so a rename never touches the games and a deleted tag just disappears.
/// </summary>
public sealed class PersonalTag
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public List<Guid> Entries { get; init; } = new();
    public DateTime CreatedUtc { get; init; } = DateTime.UtcNow;
}

/// <summary>v1.26 the personal tags. Persisted in preview-data.json ("tags"), which no older build rewrites.</summary>
public sealed class TagSet
{
    public const int MaxNameLength = 40;
    private readonly List<PersonalTag> _items = new();
    public IReadOnlyList<PersonalTag> Items => _items;
    /// <summary>Raised after every change (create, rename, delete, assign, remove).</summary>
    public event Action? Changed;

    public TagSet() { }
    public TagSet(IEnumerable<PersonalTag> items)
    {
        foreach (var t in items)
        {
            var name = CleanName(t.Name);
            if (name.Length == 0 || _items.Any(x => x.Id == t.Id || Same(x.Name, name))) continue;
            _items.Add(new PersonalTag { Id = t.Id, Name = name, Entries = t.Entries.Distinct().ToList(), CreatedUtc = t.CreatedUtc });
        }
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.CurrentCultureIgnoreCase);

    /// <summary>Trimmed, single-line, without a leading '#', at most <see cref="MaxNameLength"/> characters.</summary>
    public static string CleanName(string? name)
    {
        var s = CollectionSet.CleanName(name).TrimStart('#').Trim();
        return s.Length > MaxNameLength ? s[..MaxNameLength].TrimEnd() : s;
    }

    public PersonalTag? Get(Guid id) => _items.FirstOrDefault(t => t.Id == id);
    public PersonalTag? Find(string name) => _items.FirstOrDefault(t => Same(t.Name, CleanName(name)));

    /// <summary>Tags in display order (by name).</summary>
    public IEnumerable<PersonalTag> Sorted => _items.OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase);

    /// <summary>Creates a tag, or returns the existing one with that name (tags are unique by name, ignoring case).</summary>
    public PersonalTag? Create(string name)
    {
        var clean = CleanName(name);
        if (clean.Length == 0) return null;
        if (Find(clean) is { } existing) return existing;
        var t = new PersonalTag { Name = clean };
        _items.Add(t);
        Changed?.Invoke();
        return t;
    }

    /// <summary>Renames; false when the name is empty or another tag already has it.</summary>
    public bool Rename(Guid id, string name)
    {
        var clean = CleanName(name);
        if (Get(id) is not { } t || clean.Length == 0 || clean == t.Name) return false;
        if (_items.Any(x => x.Id != id && Same(x.Name, clean))) return false;
        t.Name = clean;
        Changed?.Invoke();
        return true;
    }

    /// <summary>Deletes the tag (the games keep everything else).</summary>
    public bool Delete(Guid id)
    {
        if (_items.RemoveAll(t => t.Id == id) == 0) return false;
        Changed?.Invoke();
        return true;
    }

    public bool Has(Guid tagId, Guid entryId) => Get(tagId)?.Entries.Contains(entryId) == true;

    public bool Assign(Guid tagId, Guid entryId)
    {
        if (Get(tagId) is not { } t || t.Entries.Contains(entryId)) return false;
        t.Entries.Add(entryId);
        Changed?.Invoke();
        return true;
    }

    public bool Unassign(Guid tagId, Guid entryId)
    {
        if (Get(tagId) is not { } t || !t.Entries.Remove(entryId)) return false;
        Changed?.Invoke();
        return true;
    }

    /// <summary>Adds or removes; returns whether the edition now has the tag.</summary>
    public bool Toggle(Guid tagId, Guid entryId)
    {
        if (Has(tagId, entryId)) { Unassign(tagId, entryId); return false; }
        return Assign(tagId, entryId);
    }

    /// <summary>The edition's tags, by name.</summary>
    public IEnumerable<PersonalTag> Of(Guid entryId) => Sorted.Where(t => t.Entries.Contains(entryId));

    /// <summary>Ids of the edition's tags (for filters).</summary>
    public IReadOnlySet<Guid> IdsOf(Guid entryId) => _items.Where(t => t.Entries.Contains(entryId)).Select(t => t.Id).ToHashSet();

    /// <summary>Editions with the tag.</summary>
    public int Count(Guid tagId, IReadOnlySet<Guid> libraryIds) => Get(tagId)?.Entries.Count(libraryIds.Contains) ?? 0;

    /// <summary>Drops ids of editions no longer in the library. Returns how many were dropped.</summary>
    public int Prune(IEnumerable<Guid> libraryIds)
    {
        var live = libraryIds.ToHashSet();
        int n = 0;
        foreach (var t in _items) n += t.Entries.RemoveAll(id => !live.Contains(id));
        if (n > 0) Changed?.Invoke();
        return n;
    }

    /// <summary>"comfy, rainy day" for the edition (empty when it has none).</summary>
    public string Label(Guid entryId) => string.Join(", ", Of(entryId).Select(t => t.Name));
}

/// <summary>v1.26 a named filter: a saved Library filter, or the rule of a user-made smart collection.</summary>
public sealed class NamedFilter
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public LibraryFilter Filter { get; set; } = LibraryFilter.None;
    public DateTime CreatedUtc { get; init; } = DateTime.UtcNow;
}

/// <summary>v1.26 saved filters and user smart collections share this list type (each in its own preview-data.json section).</summary>
public sealed class NamedFilterSet
{
    private readonly List<NamedFilter> _items = new();
    public IReadOnlyList<NamedFilter> Items => _items;
    public event Action? Changed;
    /// <summary>The default name for a new item ("Saved filter", "Smart collection").</summary>
    public string Noun { get; }

    public NamedFilterSet(string noun, IEnumerable<NamedFilter>? items = null)
    {
        Noun = noun;
        foreach (var f in items ?? [])
        {
            var name = CollectionSet.CleanName(f.Name);
            if (name.Length == 0 || _items.Any(x => x.Id == f.Id)) continue;
            _items.Add(new NamedFilter { Id = f.Id, Name = name, Filter = f.Filter, CreatedUtc = f.CreatedUtc });
        }
    }

    public NamedFilter? Get(Guid? id) => id is Guid g ? _items.FirstOrDefault(f => f.Id == g) : null;
    public IEnumerable<NamedFilter> Sorted => _items.OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase);

    public string UniqueName(string name, Guid? except = null)
    {
        var baseName = CollectionSet.CleanName(name);
        if (baseName.Length == 0) baseName = Noun;
        string candidate = baseName;
        for (int n = 2; _items.Any(f => f.Id != except && string.Equals(f.Name, candidate, StringComparison.CurrentCultureIgnoreCase)); n++)
            candidate = $"{baseName} {n}";
        return candidate;
    }

    public NamedFilter? Create(string name, LibraryFilter filter)
    {
        if (CollectionSet.CleanName(name).Length == 0) return null;
        var f = new NamedFilter { Name = UniqueName(name), Filter = filter };
        _items.Add(f);
        Changed?.Invoke();
        return f;
    }

    public bool Update(Guid id, LibraryFilter filter)
    {
        if (Get(id) is not { } f || f.Filter.SameAs(filter)) return false;
        f.Filter = filter;
        Changed?.Invoke();
        return true;
    }

    public bool Rename(Guid id, string name)
    {
        if (Get(id) is not { } f || CollectionSet.CleanName(name).Length == 0) return false;
        var unique = UniqueName(name, id);
        if (unique == f.Name) return false;
        f.Name = unique;
        Changed?.Invoke();
        return true;
    }

    public bool Delete(Guid id)
    {
        if (_items.RemoveAll(f => f.Id == id) == 0) return false;
        Changed?.Invoke();
        return true;
    }

    /// <summary>
    /// A deleted tag leaves the rules that also ask for other tags. A rule whose only tag it was keeps asking for it (so it
    /// matches nothing and says "#(deleted tag)") rather than silently widening to every game. Returns how many changed.
    /// </summary>
    public int ForgetTag(Guid tagId)
    {
        int n = 0;
        foreach (var f in _items)
            if (f.Filter.Tags is { Count: > 1 } t && t.Contains(tagId)) { f.Filter = f.Filter.WithoutTag(tagId); n++; }
        if (n > 0) Changed?.Invoke();
        return n;
    }

    /// <summary>Rules still asking for a tag that no longer exists.</summary>
    public IEnumerable<NamedFilter> UsingTag(Guid tagId) => _items.Where(f => f.Filter.Tags?.Contains(tagId) == true);
}

/// <summary>v1.26 JSON for filters, tags and named filters (preview-data.json and the portable backup use the same shape).</summary>
public static class PersonalJson
{
    public static JsonObject Filter(LibraryFilter f)
    {
        var o = new JsonObject();
        if (f.FavoritesOnly) o["favoritesOnly"] = true;
        if (f.Statuses is { Count: > 0 } st)
            o["statuses"] = new JsonArray(st.OrderBy(ReadingStatusText.Order).Select(s => (JsonNode?)JsonValue.Create(s is null ? "None" : s.ToString())).ToArray());
        if (f.Tags is { Count: > 0 } tg) o["tags"] = new JsonArray(tg.Select(t => (JsonNode?)JsonValue.Create(t.ToString())).ToArray());
        if (f.Source != SourceFilter.Any) o["source"] = f.Source.ToString();
        if (f.Played != PlayedFilter.Any) o["played"] = f.Played.ToString();
        return o;
    }

    /// <summary>Reads a filter; unknown values are ignored (never throws).</summary>
    public static LibraryFilter Filter(JsonNode? node)
    {
        if (node is not JsonObject o) return LibraryFilter.None;
        bool fav = o["favoritesOnly"] is JsonValue fv && fv.TryGetValue(out bool b) && b;
        HashSet<ReadingStatus?>? statuses = null;
        if (o["statuses"] is JsonArray sa)
            foreach (var s in sa.OfType<JsonValue>())
            {
                if (!s.TryGetValue(out string? name) || name is null) continue;
                // Accept this format's names and the library file's older ones (NotStarted / Completed).
                ReadingStatus? v = name switch
                {
                    "None" => null,
                    "NotStarted" => ReadingStatus.PlanToRead,
                    "Completed" => ReadingStatus.Finished,
                    _ when Enum.TryParse<ReadingStatus>(name, out var rs) => rs,
                    _ => (ReadingStatus?)(-1),
                };
                if (v is (ReadingStatus)(-1)) continue;
                (statuses ??= new()).Add(v);
            }
        HashSet<Guid>? tags = null;
        if (o["tags"] is JsonArray ta)
            foreach (var t in ta.OfType<JsonValue>())
                if (t.TryGetValue(out string? ts) && Guid.TryParse(ts, out var g)) (tags ??= new()).Add(g);
        var source = o["source"] is JsonValue sv && sv.TryGetValue(out string? ss) && Enum.TryParse<SourceFilter>(ss, out var src) ? src : SourceFilter.Any;
        var played = o["played"] is JsonValue pv && pv.TryGetValue(out string? ps) && Enum.TryParse<PlayedFilter>(ps, out var pl) ? pl : PlayedFilter.Any;
        return new LibraryFilter(fav, statuses) { Tags = tags, Source = source, Played = played };
    }

    public static JsonArray Tags(IEnumerable<PersonalTag> tags)
    {
        var arr = new JsonArray();
        foreach (var t in tags)
            arr.Add(new JsonObject
            {
                ["id"] = t.Id.ToString(), ["name"] = t.Name, ["createdUtc"] = t.CreatedUtc,
                ["entries"] = new JsonArray(t.Entries.Select(e => (JsonNode?)JsonValue.Create(e.ToString())).ToArray()),
            });
        return arr;
    }

    public static List<PersonalTag> Tags(JsonNode? node)
    {
        var list = new List<PersonalTag>();
        if (node is not JsonArray arr) return list;
        foreach (var o in arr.OfType<JsonObject>())
        {
            if (!TryGuid(o["id"], out var id)) continue;
            string name = o["name"] is JsonValue n && n.TryGetValue(out string? ns) ? ns ?? "" : "";
            var created = o["createdUtc"] is JsonValue cv && cv.TryGetValue(out DateTime cd) ? cd : default;
            var entries = (o["entries"] as JsonArray)?.Select(x => TryGuid(x, out var g) ? g : Guid.Empty).Where(g => g != Guid.Empty).ToList() ?? new();
            list.Add(new PersonalTag { Id = id, Name = name, Entries = entries, CreatedUtc = created });
        }
        return list;
    }

    public static JsonArray Named(IEnumerable<NamedFilter> items)
    {
        var arr = new JsonArray();
        foreach (var f in items)
            arr.Add(new JsonObject { ["id"] = f.Id.ToString(), ["name"] = f.Name, ["createdUtc"] = f.CreatedUtc, ["rule"] = Filter(f.Filter) });
        return arr;
    }

    public static List<NamedFilter> Named(JsonNode? node)
    {
        var list = new List<NamedFilter>();
        if (node is not JsonArray arr) return list;
        foreach (var o in arr.OfType<JsonObject>())
        {
            if (!TryGuid(o["id"], out var id)) continue;
            string name = o["name"] is JsonValue n && n.TryGetValue(out string? ns) ? ns ?? "" : "";
            var created = o["createdUtc"] is JsonValue cv && cv.TryGetValue(out DateTime cd) ? cd : default;
            list.Add(new NamedFilter { Id = id, Name = name, CreatedUtc = created, Filter = Filter(o["rule"]) });
        }
        return list;
    }

    public static bool TryGuid(JsonNode? n, out Guid g)
    {
        g = Guid.Empty;
        return n is JsonValue v && v.TryGetValue(out string? s) && Guid.TryParse(s, out g);
    }
}
