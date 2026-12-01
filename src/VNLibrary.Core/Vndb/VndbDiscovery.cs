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
public sealed record DiscoverResult(DiscoverVn Vn, double Score, string Reason, bool Owned);

/// <summary>What the user asked for.</summary>
public sealed record DiscoverRequest
{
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
    public string Key => string.Join("|", ReferenceIds.Order()) + $"|{Language}|{Length}|{string.Join(",", Tags.Select(t => t.Id).Order())}";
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

    /// <summary>The main candidate query: any of the tags (spoiler-free, clearly applying), language, length, not the references.</summary>
    public static JsonNode CandidateFilter(IReadOnlyList<DiscoverTag> tags, string? language, int? length, IEnumerable<string> excludeIds)
    {
        var and = new JsonArray("and");
        if (tags.Count == 1) and.Add(TagPred(tags[0]));
        else if (tags.Count > 1) { var or = new JsonArray("or"); foreach (var t in tags) or.Add(TagPred(t)); and.Add(or); }
        if (!string.IsNullOrWhiteSpace(language)) and.Add(new JsonArray("lang", "=", language));
        if (length is int l and >= 1 and <= 5) and.Add(new JsonArray("length", "=", l));
        foreach (var id in excludeIds) and.Add(new JsonArray("id", "!=", id));
        and.Add(new JsonArray("votecount", ">=", 10)); // enough votes for the rating and tags to mean something
        return and.Count == 2 ? and[1]!.DeepClone() : and;

        static JsonArray TagPred(DiscoverTag t) => new("tag", "=", new JsonArray(t.Id, 0, 1.2));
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
            if (refIds.Contains(c.Id)) continue;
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

            double score = shared.Sum(s => s.Weight) + picked.Count * 1.5;
            if (rel.Ref is not null) score += rel.Rel.Official ? 6 : 2.5;
            if (dev.Ref is not null) score += 1.5;
            if (c.Rating is double r) score += Math.Clamp((r - 60) / 40, 0, 1) * 0.8;
            if (score <= 0 && refs.Count > 0) continue;

            results.Add(new DiscoverResult(c, Math.Round(score, 3), Reason(c, shared.Select(s => (s.Tag.Name, s.Ref.Title)).ToList(), picked, rel, dev, refs.Count), owned));
        }
        return results.OrderByDescending(r => r.Score).ThenByDescending(r => r.Vn.Rating ?? 0).ThenBy(r => r.Vn.Id, StringComparer.Ordinal).Take(max).ToList();
    }

    private static string Reason(DiscoverVn c, List<(string Tag, string RefTitle)> shared, List<DiscoverTag> picked,
        (DiscoverVn Ref, (string Id, string Title, string Relation, bool Official) Rel) rel, (DiscoverVn Ref, (string Id, string Name) Dev) dev, int refCount)
    {
        string ofRef(DiscoverVn r) => refCount > 1 ? $" of {r.Title}" : "";
        if (rel.Ref is not null)
            return $"{(RelationNames.TryGetValue(rel.Rel.Relation, out var n) ? n : "Related")}{(refCount > 1 ? $" to {rel.Ref.Title}" : "")}";
        var tags = shared.Take(3).Select(s => s.Tag).ToList();
        if (dev.Ref is not null && tags.Count > 0) return $"Same developer ({dev.Dev.Name}) · {string.Join(", ", tags.Take(2))}";
        if (dev.Ref is not null) return $"Same developer ({dev.Dev.Name}){ofRef(dev.Ref)}";
        if (tags.Count > 0) return $"Shares {string.Join(", ", tags)}{(refCount > 1 && shared.Count > 0 ? $" with {shared[0].RefTitle}" : "")}";
        if (picked.Count > 0) return $"Tagged {string.Join(", ", picked.Take(3).Select(t => t.Name))}";
        return c.Rating is double r ? $"Well rated on VNDB ({r / 10:0.0}/10) with your filters" : "Matches your filters";
    }
}
