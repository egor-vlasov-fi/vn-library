using System.Text.Json.Nodes;

namespace VNLibrary.Core.Vndb;

/// <summary>v1.19 a VNDB tag as discovery uses it (with its id, which tag filters need).</summary>
public sealed record DiscoverTag(string Id, string Name, double Rating, int Spoiler, bool Lie, string Category);

/// <summary>v1.19 a VNDB work with the fields discovery ranks on and shows.</summary>
public sealed record DiscoverVn(string Id, string Title)
{
    public string? AltTitle { get; init; }
    public string? Released { get; init; }
    /// <summary>Languages the work is available in on VNDB (VNDB leaves machine translations out).</summary>
    public IReadOnlyList<string> Languages { get; init; } = [];
    /// <summary>v1.24 platforms of the work's releases (VNDB codes: win, swi, …).</summary>
    public IReadOnlyList<string> Platforms { get; init; } = [];
    public string? ImageUrl { get; init; }
    public string? ThumbnailUrl { get; init; }
    public double ImageSexual { get; init; }
    public double ImageViolence { get; init; }
    public int? LengthCategory { get; init; }
    public int? LengthMinutes { get; init; }
    public int LengthVotes { get; init; }
    /// <summary>Bayesian rating 10–100.</summary>
    public double? Rating { get; init; }
    public int VoteCount { get; init; }
    public IReadOnlyList<DiscoverTag> Tags { get; init; } = [];
    public IReadOnlyList<(string Id, string Name)> Developers { get; init; } = [];
    public IReadOnlyList<(string Id, string Title, string Relation, bool Official)> Relations { get; init; } = [];
    public string Url => $"https://vndb.org/{Id}";
}

/// <summary>One ranked suggestion with a single short reason backed by the metadata.</summary>
public sealed record DiscoverResult(DiscoverVn Vn, double Score, string Reason, bool Owned)
{
    /// <summary>v1.31 the chosen tags the work carries directly (a child tag, e.g. Murder Mystery for Mystery, also satisfies the filter).</summary>
    public IReadOnlyList<string> MatchedTags { get; init; } = [];
}

/// <summary>v1.31 how the chosen tags combine: a result needs at least one of them (Any) or every one (All).</summary>
public enum TagMatch { Any, All }

/// <summary>What the user asked for.</summary>
public sealed record DiscoverRequest
{
    /// <summary>v1.31 how <see cref="Tags"/> combine (Any is the default for existing profiles).</summary>
    public TagMatch TagMode { get; init; } = TagMatch.Any;
    /// <summary>Reference works (a game from the library, or the user's favorites). Empty = filters only.</summary>
    public IReadOnlyList<string> ReferenceIds { get; init; } = [];
    /// <summary>Language the work must be available in ("en", "ru"), or null for any.</summary>
    public string? Language { get; init; }
    /// <summary>VNDB length category 1–5, or null for any.</summary>
    public int? Length { get; init; }
    /// <summary>Extra tags the results should have (VNDB tag ids, e.g. "g7").</summary>
    public IReadOnlyList<DiscoverTag> Tags { get; init; } = [];
    public bool IncludeOwned { get; init; }
    public IReadOnlySet<string> OwnedIds { get; init; } = new HashSet<string>();
    /// <summary>v1.31 works never listed (Hide titles in Want to read). Applied when ranking, so the list fills up with others.</summary>
    public IReadOnlySet<string> HiddenIds { get; init; } = new HashSet<string>();
    /// <summary>What VNDB is asked (the in-memory cache key). Owned and hidden works are applied after, when ranking.</summary>
    public string Key => string.Join("|", ReferenceIds.Order()) + $"|{Language}|{Length}|{string.Join(",", Tags.Select(t => t.Id).Order())}|{(TagMode == TagMatch.All && Tags.Count > 1 ? "all" : "any")}";
}

/// <summary>
/// v1.19 Phase 4B: discovery of works outside the library. Pure parts (tag choice, filters, ranking, reasons) live here so they
/// are tested without the network; <see cref="VndbDiscoveryService"/> runs the few queries.
/// Ranking: meaningful non-spoiler tags shared with the references (weighted by both tag strengths), related works (VNDB
/// relations), and a shared developer as one signal among others; a small nudge for well-rated works. Play time is never used.
/// </summary>
public static class VndbDiscovery
{
    public const string VnFields = "id,title,alttitle,released,languages,platforms,image.url,image.thumbnail,image.sexual,image.violence,length,length_minutes,length_votes,rating,votecount," +
                                   "tags.id,tags.name,tags.rating,tags.spoiler,tags.lie,tags.category,developers.id,developers.name";
    public const string ReferenceFields = VnFields + ",relations.id,relations.title,relations.relation,relations.relation_official";

    public static readonly IReadOnlyDictionary<string, string> RelationNames = new Dictionary<string, string>
    {
        ["seq"] = "Sequel", ["preq"] = "Prequel", ["set"] = "Same setting", ["alt"] = "Alternative version", ["char"] = "Shares characters",
        ["side"] = "Side story", ["par"] = "Parent story", ["ser"] = "Same series", ["fan"] = "Fandisc", ["orig"] = "Original game",
    };

    /// <summary>VNDB's length bands from an average play time (under 2 h, 2–10 h, 10–30 h, 30–50 h, over 50 h).</summary>
    public static int? LengthFromMinutes(int? minutes) => minutes switch { null or <= 0 => null, < 120 => 1, < 600 => 2, < 1800 => 3, < 3000 => 4, _ => 5 };

    public static string LengthName(int? c) => c switch { 1 => "Very short", 2 => "Short", 3 => "Medium", 4 => "Long", 5 => "Very long", _ => "Length unknown" };

    /// <summary>Spoiler-free, non-lie, clearly applying, non-sexual-content tags, strongest first.</summary>
    /// <remarks>Content tags ("cont": themes, setting, characters) say what a work is about; technical ones ("tech": decade,
    /// route structure) only count lightly in ranking (<see cref="TagWeight"/>) and are used for searching only when a work has
    /// no content tags.</remarks>
    public static List<DiscoverTag> MeaningfulTags(DiscoverVn vn, int max = 8, bool contentOnly = false)
    {
        var ok = vn.Tags.Where(t => t.Spoiler == 0 && !t.Lie && t.Rating >= 1.3 && t.Category != "ero").ToList();
        var content = ok.Where(t => t.Category == "cont").ToList();
        var pool = contentOnly && content.Count > 0 ? content : ok;
        return pool.OrderByDescending(t => t.Rating * TagWeight(t)).ThenBy(t => t.Name, StringComparer.Ordinal).Take(max).ToList();
    }

    public static double TagWeight(DiscoverTag t) => t.Category == "tech" ? 0.35 : 1.0;

    /// <summary>The tags to search with: strongest across the references (summed), plus the user's own picks.</summary>
    public static List<DiscoverTag> SearchTags(IEnumerable<DiscoverVn> refs, IEnumerable<DiscoverTag> extra, int max = 6)
    {
        var fromRefs = refs.SelectMany(r => MeaningfulTags(r, contentOnly: true)).GroupBy(t => t.Id)
            .Select(g => (Tag: g.First(), Weight: g.Sum(t => t.Rating))).OrderByDescending(x => x.Weight).Select(x => x.Tag).Take(max);
        return extra.Concat(fromRefs).DistinctBy(t => t.Id).Take(max + extra.Count()).ToList();
    }

    /// <summary>
    /// v1.31 the user's chosen tags as one VNDB predicate every result must satisfy: any of them or all of them (spoiler-free,
    /// clearly applying; VNDB also counts a tag's child tags, e.g. Mystery includes Murder Mystery). Null when none are chosen.
    /// </summary>
    public static JsonNode? TagConstraint(IReadOnlyList<DiscoverTag> tags, TagMatch mode)
    {
        if (tags.Count == 0) return null;
        if (tags.Count == 1) return TagPred(tags[0]);
        var list = new JsonArray(mode == TagMatch.All ? "and" : "or");
        foreach (var t in tags) list.Add(TagPred(t));
        return list;
    }

    private static JsonArray TagPred(DiscoverTag t) => new("tag", "=", new JsonArray(t.Id, 0, 1.2));

    /// <summary>The tags that describe the references (similarity), never the user's own picks (those are required instead).</summary>
    public static List<DiscoverTag> SimilarityTags(IEnumerable<DiscoverVn> refs, IEnumerable<DiscoverTag> picked, int max = 6)
    {
        var mine = picked.Select(t => t.Id).ToHashSet();
        return SearchTags(refs, [], max + mine.Count).Where(t => !mine.Contains(t.Id)).Take(max).ToList();
    }

    /// <summary>A query restricted to the user's tags (<paramref name="required"/>); the original filter when there are none.</summary>
    public static JsonNode Require(JsonNode filter, JsonNode? required) =>
        required is null ? filter : new JsonArray("and", filter.DeepClone(), required.DeepClone());

    /// <summary>The main candidate query: any of the tags (spoiler-free, clearly applying), language, length, not the references.</summary>
    /// <param name="required">v1.31 the user's tags (<see cref="TagConstraint"/>): every candidate must satisfy it.</param>
    public static JsonNode CandidateFilter(IReadOnlyList<DiscoverTag> tags, string? language, int? length, IEnumerable<string> excludeIds, JsonNode? required = null)
    {
        var and = new JsonArray("and");
        if (required is not null) and.Add(required.DeepClone());
        if (tags.Count == 1) and.Add(TagPred(tags[0]));
        else if (tags.Count > 1) { var or = new JsonArray("or"); foreach (var t in tags) or.Add(TagPred(t)); and.Add(or); }
        if (!string.IsNullOrWhiteSpace(language)) and.Add(new JsonArray("lang", "=", language));
        if (length is int l and >= 1 and <= 5) and.Add(new JsonArray("length", "=", l));
        foreach (var id in excludeIds) and.Add(new JsonArray("id", "!=", id));
        and.Add(new JsonArray("votecount", ">=", 10)); // enough votes for the rating and tags to mean something
        return and.Count == 2 ? and[1]!.DeepClone() : and;
    }

    public static bool PassesFilters(DiscoverVn vn, string? language, int? length) =>
        (string.IsNullOrWhiteSpace(language) || vn.Languages.Contains(language, StringComparer.OrdinalIgnoreCase))
        && (length is null || vn.LengthCategory == length);

    /// <summary>Score, explain, deduplicate (by work id), hide the references and, unless asked, works already in the library.</summary>
    public static List<DiscoverResult> Rank(IReadOnlyList<DiscoverVn> refs, IEnumerable<DiscoverVn> candidates, DiscoverRequest req, int max = 30)
    {
        var refIds = refs.Select(r => r.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var refTags = refs.SelectMany(r => MeaningfulTags(r, 12).Select(t => (Ref: r, Tag: t))).ToList();
        var refDevs = refs.SelectMany(r => r.Developers.Select(d => (Ref: r, Dev: d))).ToList();
        var relations = refs.SelectMany(r => r.Relations.Select(x => (Ref: r, Rel: x))).ToList();
        var userTags = req.Tags.Select(t => t.Id).ToHashSet();
        var results = new List<DiscoverResult>();
        foreach (var c in candidates.DistinctBy(c => c.Id, StringComparer.OrdinalIgnoreCase))
        {
            if (refIds.Contains(c.Id) || req.HiddenIds.Contains(c.Id)) continue;
            bool owned = req.OwnedIds.Contains(c.Id);
            if (owned && !req.IncludeOwned) continue;
            var cTags = c.Tags.Where(t => t.Spoiler == 0 && !t.Lie && t.Rating >= 1.0).ToDictionary(t => t.Id, t => t);
            // Shared tags, best reference per tag.
            var shared = refTags.Where(rt => cTags.ContainsKey(rt.Tag.Id))
                .GroupBy(rt => rt.Tag.Id)
                .Select(g => (Tag: cTags[g.Key], Weight: g.Max(rt => Math.Min(rt.Tag.Rating, cTags[g.Key].Rating)) * TagWeight(cTags[g.Key]), Ref: g.OrderByDescending(rt => rt.Tag.Rating).First().Ref))
                .OrderByDescending(x => x.Weight).ToList();
            var picked = c.Tags.Where(t => userTags.Contains(t.Id) && t.Spoiler == 0 && !t.Lie).OrderByDescending(t => t.Rating).ToList();
            var rel = relations.FirstOrDefault(x => string.Equals(x.Rel.Id, c.Id, StringComparison.OrdinalIgnoreCase));
            var dev = refDevs.FirstOrDefault(x => c.Developers.Any(d => d.Id == x.Dev.Id));

            // v1.31: every candidate already satisfies the chosen tags (VNDB filtered them); how strongly it is tagged with them
            // counts (a 2.8 Mystery ranks above a 1.3 one). Similarity to the references orders the rest.
            double score = shared.Sum(s => s.Weight) + picked.Sum(t => 0.5 + Math.Clamp(t.Rating, 0, 3)) * 2.0;
            if (rel.Ref is not null) score += rel.Rel.Official ? 6 : 2.5;
            if (dev.Ref is not null) score += 1.5;
            if (c.Rating is double r) score += Math.Clamp((r - 60) / 40, 0, 1) * (refs.Count > 0 ? 0.8 : 3.0);
            if (score <= 0 && refs.Count > 0 && req.Tags.Count == 0) continue;

            var reason = Reason(c, shared.Select(s => (s.Tag.Name, s.Ref.Title)).ToList(), picked, rel, dev, refs.Count, req.Language is not null || req.Length is not null);
            if (req.Tags.Count > 0 && !reason.StartsWith("Tagged", StringComparison.Ordinal))
                reason = picked.Count > 0 ? $"{string.Join(", ", picked.Take(2).Select(t => t.Name))} · {reason}" : $"Matches your tags · {reason}";
            results.Add(new DiscoverResult(c, Math.Round(score, 3), reason, owned) { MatchedTags = picked.Select(t => t.Name).ToList() });
        }
        return results.OrderByDescending(r => r.Score).ThenByDescending(r => r.Vn.Rating ?? 0).ThenBy(r => r.Vn.Id, StringComparer.Ordinal).Take(max).ToList();
    }

    private static string Reason(DiscoverVn c, List<(string Tag, string RefTitle)> shared, List<DiscoverTag> picked,
        (DiscoverVn Ref, (string Id, string Title, string Relation, bool Official) Rel) rel, (DiscoverVn Ref, (string Id, string Name) Dev) dev, int refCount, bool filtered = true)
    {
        string ofRef(DiscoverVn r) => refCount > 1 ? $" of {r.Title}" : "";
        if (rel.Ref is not null)
            return $"{(RelationNames.TryGetValue(rel.Rel.Relation, out var n) ? n : "Related")}{(refCount > 1 ? $" to {rel.Ref.Title}" : "")}";
        var tags = shared.Take(3).Select(s => s.Tag).ToList();
        if (dev.Ref is not null && tags.Count > 0) return $"Same developer ({dev.Dev.Name}) · {string.Join(", ", tags.Take(2))}";
        if (dev.Ref is not null) return $"Same developer ({dev.Dev.Name}){ofRef(dev.Ref)}";
        if (tags.Count > 0) return $"Shares {string.Join(", ", tags)}{(refCount > 1 && shared.Count > 0 ? $" with {shared[0].RefTitle}" : "")}";
        if (picked.Count > 0) return $"Tagged {string.Join(", ", picked.Take(3).Select(t => t.Name))}";
        return c.Rating is double r ? $"Well rated on VNDB ({r / 10:0.0}/10){(filtered ? " with your filters" : "")}" : filtered ? "Matches your filters" : "On VNDB";
    }
}
