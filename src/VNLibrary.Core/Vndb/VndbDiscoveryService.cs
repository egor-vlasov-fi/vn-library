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

    public async Task<(List<DiscoverVn> Refs, List<DiscoverResult> Results, bool FromCache)> RunAsync(DiscoverRequest req, CancellationToken ct, Action<string>? progress = null)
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
        var tags = VndbDiscovery.SearchTags(refs, req.Tags);
        var candidates = new List<DiscoverVn>();
        if (tags.Count > 0 || req.Language is not null || req.Length is not null)
        {
            progress?.Invoke("Finding similar works…");
            var filter = VndbDiscovery.CandidateFilter(tags, req.Language, req.Length, refs.Select(r => r.Id));
            candidates.AddRange(await client.DiscoverAsync(filter, VndbDiscovery.VnFields, 80, ct));
        }
        var relatedIds = refs.SelectMany(r => r.Relations).Where(x => x.Official).Select(x => x.Id).Distinct().Take(40).ToList();
        if (relatedIds.Count > 0)
        {
            progress?.Invoke("Checking related works…");
            candidates.AddRange((await client.DiscoverByIdsAsync(relatedIds, VndbDiscovery.VnFields, ct)).Where(v => VndbDiscovery.PassesFilters(v, req.Language, req.Length)));
        }
        var devs = refs.SelectMany(r => r.Developers).DistinctBy(d => d.Id).Take(3).ToList();
        if (devs.Count > 0)
        {
            progress?.Invoke("Checking other works by the same developer…");
            JsonNode devFilter = devs.Count == 1 ? Dev(devs[0].Id) : new JsonArray(new JsonNode[] { "or" }.Concat(devs.Select(d => (JsonNode)Dev(d.Id))).ToArray());
            try { candidates.AddRange((await client.DiscoverAsync(devFilter, VndbDiscovery.VnFields, 30, ct)).Where(v => VndbDiscovery.PassesFilters(v, req.Language, req.Length))); }
            catch (VndbException ex) when (ex.Kind == VndbErrorKind.BadResponse) { Log.Warn($"Discovery: developer query skipped: {ex.Message}"); }
        }
        lock (_cache) _cache[key] = (DateTime.UtcNow, refs, candidates);
        return (refs, VndbDiscovery.Rank(refs, candidates, req), false);

        static JsonArray Dev(string id) => new("developer", "=", new JsonArray("id", "=", id));
    }
}
