namespace VNLibrary.Core.Vndb;

/// <summary>What is known about one work for the Series shelf (from VNDB, or only from another work's relation entry).</summary>
/// <param name="Loaded">The work's own relations are known (false: only its id, title and date, from a relation that names it).</param>
public sealed record SeriesNode(string Id, string Title, string? Released, IReadOnlyList<VndbRelation> Relations, bool Loaded = true,
    string? ImageUrl = null, bool ImageSensitive = false);

public enum SeriesRowKind { Main, Branch, Alternate, Side, FanDisc, SameSeries }

public sealed record SeriesPart(string Id, string Title, string? Released, bool Current);

public sealed record SeriesRow(SeriesRowKind Kind, string Label, IReadOnlyList<SeriesPart> Parts);

/// <param name="Complete">Every part of the main line has been loaded (no further prequel / sequel is waiting to be followed).</param>
public sealed record SeriesShelf(IReadOnlyList<SeriesRow> Rows, bool Complete)
{
    public int MainCount => Rows.Where(r => r.Kind is SeriesRowKind.Main or SeriesRowKind.Branch).Sum(r => r.Parts.Count);
    public int Total => Rows.Sum(r => r.Parts.Count);
    /// <summary>There is something to show besides the work itself.</summary>
    public bool Any => Total > 1;
    public static readonly SeriesShelf Empty = new([], true);
}

/// <summary>
/// v1.38 the Series shelf: VNDB's official prequel / sequel relations followed across works, by id, into an ordered main line
/// (FLOWERS: Spring → Summer → Autumn → Winter from any of the four). Spoiler-free: only ids, titles and dates are used.
/// <list type="bullet">
/// <item>Only official <c>seq</c> / <c>preq</c> relations form the line; a relation stated on either side counts.</item>
/// <item>Shortcut relations (VNDB often also lists Spring → Autumn) are dropped, so a chain stays a chain.</item>
/// <item>Where the order is really ambiguous (two different sequels of one work), the line through the current work is the main
/// row and each other branch gets its own row; nothing is merged by release date.</item>
/// <item>Alternative versions, side stories (and parent stories), fan discs and "same series" works of the line's members are
/// listed in their own rows and never placed in the line. Other relation types and unofficial relations are ignored.</item>
/// </list>
/// Pure logic; the caller fetches works until <see cref="Frontier"/> is empty.
/// </summary>
public static class SeriesBuilder
{
    public const int MaxParts = 40;

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    private static string Norm(string id) => id.Trim().ToLowerInvariant();

    /// <summary>The main-line works whose own relations aren't known yet (the start itself first), to fetch next.</summary>
    public static List<string> Frontier(string startId, IReadOnlyDictionary<string, SeriesNode> known)
    {
        var (nodes, _) = Line(Norm(startId), known);
        return nodes.Where(id => !known.TryGetValue(id, out var n) || !n.Loaded).Take(MaxParts).ToList();
    }

    /// <summary>The works connected to the start by official seq / preq relations, and the directed edges (earlier, later).</summary>
    private static (List<string> Nodes, HashSet<(string From, string To)> Edges) Line(string start, IReadOnlyDictionary<string, SeriesNode> known)
    {
        var nodes = new List<string> { start };
        var seen = new HashSet<string> { start };
        var edges = new HashSet<(string, string)>();
        // An edge stated on a work that was reached later still connects: scan until nothing new appears.
        for (int i = 0; i < nodes.Count && nodes.Count < MaxParts; i++)
        {
            string id = nodes[i];
            if (known.TryGetValue(id, out var n))
                foreach (var r in n.Relations)
                {
                    if (!r.Official || r.Id.Length == 0 || r.Relation is not ("seq" or "preq")) continue;
                    string other = Norm(r.Id);
                    if (other == id) continue;
                    edges.Add(r.Relation == "seq" ? (id, other) : (other, id));
                    if (seen.Add(other)) nodes.Add(other);
                }
            // Relations that other known works state about this one.
            foreach (var (kid, kn) in known)
            {
                string k = Norm(kid);
                if (seen.Contains(k)) continue;
                if (kn.Relations.Any(r => r.Official && r.Relation is "seq" or "preq" && Norm(r.Id) == id) && seen.Add(k)) nodes.Add(k);
            }
        }
        return (nodes, edges);
    }

    public static SeriesShelf Build(string startId, IReadOnlyDictionary<string, SeriesNode> known)
    {
        string start = Norm(startId);
        var (nodes, edges) = Line(start, known);
        var titles = new Dictionary<string, (string Title, string? Released)>();
        foreach (var (kid, n) in known)
        {
            titles[Norm(kid)] = (n.Title, n.Released);
            foreach (var r in n.Relations) if (r.Id.Length > 0 && r.Title.Length > 0) titles.TryAdd(Norm(r.Id), (r.Title, r.Released));
        }
        foreach (var (kid, n) in known) if (n.Loaded) titles[Norm(kid)] = (n.Title, n.Released ?? titles.GetValueOrDefault(Norm(kid)).Released);
        string Date(string id) => titles.TryGetValue(id, out var t) && t.Released is { Length: >= 4 } d && char.IsDigit(d[0]) ? d : "9999";
        SeriesPart Part(string id) => new(id, titles.TryGetValue(id, out var t) ? t.Title : id, titles.TryGetValue(id, out var t2) ? t2.Released : null, id == start);
        int ByDate(string a, string b) { int c = string.CompareOrdinal(Date(a), Date(b)); return c != 0 ? c : string.CompareOrdinal(Part(a).Title, Part(b).Title); }

        var rows = new List<SeriesRow>();
        var lineSet = nodes.ToHashSet();
        if (nodes.Count > 1)
        {
            var next = nodes.ToDictionary(n => n, _ => new HashSet<string>());
            foreach (var (a, b) in edges) if (lineSet.Contains(a) && lineSet.Contains(b)) next[a].Add(b);
            bool cyclic = HasCycle(nodes, next);
            if (cyclic)
            {
                // Contradictory data: fall back to release order, all in one row.
                var all = nodes.ToList(); all.Sort(ByDate);
                rows.Add(new(SeriesRowKind.Main, "Series", all.Select(Part).ToList()));
            }
            else
            {
                Reduce(nodes, next);
                var prev = nodes.ToDictionary(n => n, _ => new HashSet<string>());
                foreach (var a in nodes) foreach (var b in next[a]) prev[b].Add(a);
                // The main row: the longest path through the start (ties: the earlier-released neighbour).
                var main = new List<string> { start };
                for (string at = start; prev[at].Count > 0;) { at = Best(prev[at], prev, ByDate); main.Insert(0, at); }
                for (string at = start; next[at].Count > 0;) { at = Best(next[at], next, ByDate); main.Add(at); }
                rows.Add(new(SeriesRowKind.Main, "Series", main.Select(Part).ToList()));
                // What is left: each connected group is a branch of its own, in its own order.
                var left = nodes.Where(n => !main.Contains(n)).ToHashSet();
                while (left.Count > 0)
                {
                    var group = new List<string>();
                    var queue = new Queue<string>(); var first = left.OrderBy(Date, StringComparer.Ordinal).First();
                    queue.Enqueue(first); left.Remove(first);
                    while (queue.Count > 0)
                    {
                        var x = queue.Dequeue(); group.Add(x);
                        foreach (var y in next[x].Concat(prev[x])) if (left.Remove(y)) queue.Enqueue(y);
                    }
                    var ordered = Topological(group, next, ByDate);
                    // Where it leaves the main row, when that is clear.
                    string? from = main.LastOrDefault(m => ordered.Any(g => next[m].Contains(g)));
                    string? into = from is null ? main.FirstOrDefault(m => ordered.Any(g => prev[m].Contains(g))) : null;
                    string label = from is not null ? $"Branch after {Part(from).Title}" : into is not null ? $"Branch before {Part(into).Title}" : "Branch";
                    rows.Add(new(SeriesRowKind.Branch, label, ordered.Select(Part).ToList()));
                }
            }
        }

        // Related works of the line's members, kept out of the line.
        var kinds = new (SeriesRowKind Kind, string Label, string[] Rel)[]
        {
            (SeriesRowKind.Alternate, "Alternative versions", ["alt"]),
            (SeriesRowKind.Side, "Side stories", ["side", "par"]),
            (SeriesRowKind.FanDisc, "Fan discs", ["fan"]),
            (SeriesRowKind.SameSeries, "Same series", ["ser"]),
        };
        var placed = new HashSet<string>(lineSet);
        foreach (var (kind, label, rel) in kinds)
        {
            var ids = new List<string>();
            foreach (var m in nodes)
                if (known.TryGetValue(m, out var n))
                    foreach (var r in n.Relations)
                        if (r.Official && r.Id.Length > 0 && rel.Contains(r.Relation) && placed.Add(Norm(r.Id))) ids.Add(Norm(r.Id));
            if (ids.Count == 0) continue;
            ids.Sort(ByDate);
            rows.Add(new(kind, label, ids.Take(MaxParts).Select(Part).ToList()));
        }
        if (rows.Count > 0 && rows.All(r => r.Kind is not (SeriesRowKind.Main or SeriesRowKind.Branch)))
            rows.Insert(0, new(SeriesRowKind.Main, "This work", [Part(start)]));
        bool complete = nodes.All(id => known.TryGetValue(id, out var n) && n.Loaded);
        return new SeriesShelf(rows, complete);
    }

    private static string Best(HashSet<string> options, Dictionary<string, HashSet<string>> dir, Comparison<string> byDate)
    {
        // The neighbour that leads furthest; among equals the earlier one.
        var memo = new Dictionary<string, int>();
        int Depth(string n) { if (memo.TryGetValue(n, out var d)) return d; memo[n] = 0; int best = 0; foreach (var m in dir[n]) best = Math.Max(best, 1 + Depth(m)); return memo[n] = best; }
        var list = options.ToList();
        list.Sort((a, b) => { int c = Depth(b).CompareTo(Depth(a)); return c != 0 ? c : byDate(a, b); });
        return list[0];
    }

    private static bool HasCycle(List<string> nodes, Dictionary<string, HashSet<string>> next)
    {
        var state = new Dictionary<string, int>();
        bool Visit(string n)
        {
            if (state.TryGetValue(n, out var s)) return s == 1;
            state[n] = 1;
            foreach (var m in next[n]) if (Visit(m)) return true;
            state[n] = 2;
            return false;
        }
        return nodes.Any(Visit);
    }

    /// <summary>Transitive reduction of a DAG: an edge a→c goes when c is also reachable from a through another work.</summary>
    private static void Reduce(List<string> nodes, Dictionary<string, HashSet<string>> next)
    {
        bool Reaches(string from, string to, string skipDirectFrom)
        {
            var stack = new Stack<string>(); var seen = new HashSet<string>();
            foreach (var m in next[from]) if (!(from == skipDirectFrom && m == to)) stack.Push(m);
            while (stack.Count > 0)
            {
                var x = stack.Pop();
                if (x == to) return true;
                if (!seen.Add(x)) continue;
                foreach (var y in next[x]) stack.Push(y);
            }
            return false;
        }
        foreach (var a in nodes)
            foreach (var c in next[a].ToList())
                if (Reaches(a, c, a)) next[a].Remove(c);
    }

    private static List<string> Topological(List<string> group, Dictionary<string, HashSet<string>> next, Comparison<string> byDate)
    {
        var set = group.ToHashSet();
        var indeg = group.ToDictionary(g => g, _ => 0);
        foreach (var a in group) foreach (var b in next[a]) if (set.Contains(b)) indeg[b]++;
        var result = new List<string>();
        var ready = group.Where(g => indeg[g] == 0).ToList();
        while (ready.Count > 0)
        {
            ready.Sort(byDate);
            var x = ready[0]; ready.RemoveAt(0); result.Add(x);
            foreach (var b in next[x]) if (set.Contains(b) && --indeg[b] == 0) ready.Add(b);
        }
        return result;
    }
}
