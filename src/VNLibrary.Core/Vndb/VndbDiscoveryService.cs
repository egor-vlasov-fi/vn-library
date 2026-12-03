using System.Text.Json.Nodes;

namespace VNLibrary.Core.Vndb;

/// <summary>
/// v1.19 runs a discovery request: one query for the references (with their tags, developers and relations), one tag-based
/// candidate query, the related works, and the other works of the references' developers: at most four requests, spaced by
/// the client. Results are kept in memory for 30 minutes per request. Only VNDB is contacted, and only public VNDB ids of
/// the reference works and the chosen filters are sent (no notes, play history or library details).
/// </summary>
public sealed class VndbDiscoveryService(VndbClient client)
{
    private readonly Dictionary<string, (DateTime At, List<DiscoverVn> Refs, List<DiscoverVn> Candidates)> _cache = new();

    public async Task<(List<DiscoverVn> Refs, List<DiscoverResult> Results, bool FromCache)> RunAsync(DiscoverRequest req, CancellationToken ct, Action<string>? progress = null, Action<string>? trace = null)
    {
        string key = req.Key;
        lock (_cache)
            if (_cache.TryGetValue(key, out var hit) && DateTime.UtcNow - hit.At < TimeSpan.FromMinutes(30))
                return (hit.Refs, VndbDiscovery.Rank(hit.Refs, hit.Candidates, req), true);

        var refs = new List<DiscoverVn>();
        if (req.ReferenceIds.Count > 0)
        {
            progress?.Invoke("Reading the reference on VNDB…");
            refs = await client.DiscoverByIdsAsync(req.ReferenceIds, VndbDiscovery.ReferenceFields, ct);
        }
        // v1.31: the chosen tags are required of every candidate (any or all of them, server side, so VNDB's tag tree counts);
        // the references' own tags only decide which matching works come first. Before, the chosen tags were one more "or"
        // beside the references' tags and the related / developer works were not filtered by them at all.
        var required = VndbDiscovery.TagConstraint(req.Tags, req.TagMode);
        var excl = refs.Select(r => r.Id).ToList();
        var candidates = new List<DiscoverVn>();
        async Task Query(string what, JsonNode filter, int n)
        {
            var got = await client.DiscoverAsync(filter, VndbDiscovery.VnFields, n, ct);
            trace?.Invoke($"{what} {filter.ToJsonString()} sort=rating → {got.Count}");
            candidates.AddRange(got);
        }
        if (required is null)
        {
            var tags = VndbDiscovery.SearchTags(refs, []);
            if (refs.Count == 0)
            {
                // v1.34 No starting game and no tags: general recommendations (well-rated works, with the language / length
                // filters when set). Before, nothing was asked and the search said "Choose something to go on".
                progress?.Invoke("Finding well-rated works…");
                await Query("general", VndbDiscovery.CandidateFilter([], req.Language, req.Length, excl), 80);
            }
            else if (tags.Count > 0 || req.Language is not null || req.Length is not null)
            {
                progress?.Invoke("Finding similar works…");
                await Query("candidates", VndbDiscovery.CandidateFilter(tags, req.Language, req.Length, excl), 80);
            }
        }
        else
        {
            var similar = VndbDiscovery.SimilarityTags(refs, req.Tags);
            progress?.Invoke(refs.Count > 0 ? "Finding similar works with your tags…" : "Finding works with your tags…");
            if (similar.Count > 0) await Query("similar+tags", VndbDiscovery.CandidateFilter(similar, req.Language, req.Length, excl, required), 80);
            // Every well-rated match too, so a mood the reference doesn't share still fills the list (ranked after similar ones).
            await Query("tags", VndbDiscovery.CandidateFilter([], req.Language, req.Length, excl, required), similar.Count > 0 ? 50 : 80);
        }
        var relatedIds = refs.SelectMany(r => r.Relations).Where(x => x.Official).Select(x => x.Id).Distinct().Take(40).ToList();
        if (relatedIds.Count > 0)
        {
            progress?.Invoke("Checking related works…");
            List<DiscoverVn> got;
            if (required is null) got = await client.DiscoverByIdsAsync(relatedIds, VndbDiscovery.VnFields, ct);
            else
            {
                JsonNode ids = relatedIds.Count == 1 ? new JsonArray("id", "=", relatedIds[0]) : new JsonArray(new JsonNode[] { "or" }.Concat(relatedIds.Select(i => (JsonNode)new JsonArray("id", "=", i))).ToArray());
                got = await client.DiscoverAsync(VndbDiscovery.Require(ids, required), VndbDiscovery.VnFields, relatedIds.Count, ct);
            }
            got = got.Where(v => VndbDiscovery.PassesFilters(v, req.Language, req.Length)).ToList();
            trace?.Invoke($"related ids {string.Join(",", relatedIds)}{(required is null ? "" : " + tags")} → {got.Count}");
            candidates.AddRange(got);
        }
        var devs = refs.SelectMany(r => r.Developers).DistinctBy(d => d.Id).Take(3).ToList();
        if (devs.Count > 0)
        {
            progress?.Invoke("Checking other works by the same developer…");
            JsonNode devFilter = devs.Count == 1 ? Dev(devs[0].Id) : new JsonArray(new JsonNode[] { "or" }.Concat(devs.Select(d => (JsonNode)Dev(d.Id))).ToArray());
            devFilter = VndbDiscovery.Require(devFilter, required);
            try { var got = (await client.DiscoverAsync(devFilter, VndbDiscovery.VnFields, 30, ct)).Where(v => VndbDiscovery.PassesFilters(v, req.Language, req.Length)).ToList(); trace?.Invoke($"developer {devFilter.ToJsonString()} → {got.Count}"); candidates.AddRange(got); }
            catch (VndbException ex) when (ex.Kind == VndbErrorKind.BadResponse) { Log.Warn($"Discovery: developer query skipped: {ex.Message}"); }
        }
        lock (_cache) _cache[key] = (DateTime.UtcNow, refs, candidates);
        return (refs, VndbDiscovery.Rank(refs, candidates, req), false);

        static JsonArray Dev(string id) => new("developer", "=", new JsonArray("id", "=", id));
    }
}
