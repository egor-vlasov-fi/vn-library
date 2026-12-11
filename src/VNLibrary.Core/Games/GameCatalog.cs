using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using VNLibrary.Core.Storage;

namespace VNLibrary.Core.Games;

/// <summary>
/// v1.45 Game Shelf's catalog. Keyless sources only (checked 2026-12-10):
/// <list type="bullet">
/// <item>Steam store (storesearch, appdetails, library_600x900 art) for games sold on Steam;</item>
/// <item>GOG (catalog.gog.com search with vertical covers; api.gog.com/products for description and screenshots);</item>
/// <item>Wikidata (search, identity, release dates, platforms, Steam ids; editions point to their work with P629) and English
/// Wikipedia (intro text, box art, screenshots) as the general catalog for older PC games that no store sells.</item>
/// </list>
/// IGDB and RAWG need credentials (401 without), PCGamingWiki refuses Cargo queries; none is required. A Wikidata work with a Steam
/// id is described from Steam (the exact store game). Network work never runs on the UI thread; results are cached by the caller.
/// <para>v1.47: IGDB is the primary catalog, reached through the phone inbox service (<see cref="Remote"/>), which keeps the Twitch
/// credentials and the access token and caches IGDB's answers; the launcher never holds an IGDB secret. Without the service, or when
/// it can't answer, search uses the keyless sources above. English Wikipedia's own (non-free) pictures are never imported.</para>
/// </summary>
public sealed class GameCatalog : IDisposable
{
    private readonly HttpClient _http;
    public static string UserAgent => $"VNLibrary-GameShelf/{typeof(GameCatalog).Assembly.GetName().Version?.ToString(3) ?? "1"} (personal desktop game launcher)";

    public GameCatalog(HttpMessageHandler? handler = null)
    {
        _http = new HttpClient(handler ?? new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All, PooledConnectionLifetime = TimeSpan.FromMinutes(5) }, disposeHandler: true)
        { Timeout = TimeSpan.FromSeconds(20) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
    }

    public void Dispose() => _http.Dispose();

    // ---------- v1.47 IGDB through the phone inbox service ----------

    /// <summary>The phone inbox connection (URL and the launcher's own token), or null when Add from phone isn't set up.</summary>
    public Func<Inbox.InboxConnection?>? Remote { get; set; }
    /// <summary>Who answered the last search: "IGDB", "fallback" (the service's keyless sources) or "local" (this PC's).</summary>
    public string LastSource { get; private set; } = "local";
    /// <summary>The service's IGDB state for the last search: ok, no_match, not_configured, invalid_credentials, unavailable; null = not asked.</summary>
    public string? LastIgdbState { get; private set; }

    /// <summary>IGDB's picture host: the only one remote catalog pictures are downloaded from.</summary>
    public const string IgdbImages = "https://images.igdb.com/igdb/image/upload/";

    private sealed class RemoteMissing(System.Net.HttpStatusCode code) : Exception($"the service answered {(int)code}") { public System.Net.HttpStatusCode Code { get; } = code; }

    private async Task<JsonNode?> RemoteGet(string pathAndQuery, CancellationToken ct)
    {
        if (Remote?.Invoke() is not { } c) return null;
        using var req = new HttpRequestMessage(HttpMethod.Get, c.Url.TrimEnd('/') + "/" + pathAndQuery);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", c.Token);
        using var r = await _http.SendAsync(req, ct).ConfigureAwait(false);
        if (!r.IsSuccessStatusCode) throw new RemoteMissing(r.StatusCode);
        return JsonNode.Parse(await r.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
    }

    /// <summary>An IGDB search cover at the sharper size for this PC's screens (search answers carry the phone's small covers).</summary>
    public static string? IgdbPicture(string? url) =>
        url is not null && url.StartsWith(IgdbImages, StringComparison.Ordinal) ? url.Replace("/t_cover_big/", "/t_cover_big_2x/") : url;

    /// <summary>The picture hosts the service hands out (the same list it allows itself): IGDB, Steam, GOG and Wikimedia Commons.</summary>
    private static readonly string[] PictureHosts = [IgdbImages, "https://shared.akamai.steamstatic.com/", "https://cdn.akamai.steamstatic.com/",
        "https://images.gog-statics.com/", "https://images-1.gog-statics.com/", "https://images-2.gog-statics.com/", "https://images-3.gog-statics.com/",
        "https://images-4.gog-statics.com/", "https://upload.wikimedia.org/"];

    private static string? RemotePicture(string? url) =>
        FreeImage(url) is { Length: < 600 } f && PictureHosts.Any(h => f.StartsWith(h, StringComparison.Ordinal)) ? f : null;

    /// <summary>Pure (tested): one search answer of the service into hits; unknown ids are skipped.</summary>
    public static List<GameHit> ParseRemoteHits(JsonNode? d)
    {
        var hits = new List<GameHit>();
        foreach (var x in d?["results"]?.AsArray() ?? [])
        {
            if (GameIds.Normalize(x?["id"]?.ToString()) is not { } id || x!["title"]?.ToString() is not { Length: > 0 } title) continue;
            int? year = x["year"] is JsonValue yv && yv.TryGetValue<int>(out var y) ? y : null;
            var also = (x["also"]?.AsArray() ?? []).Select(a => GameIds.Normalize(a?.ToString())).OfType<string>().ToList();
            bool pc = x["pc"] is JsonValue pv && pv.TryGetValue<bool>(out var pb) && pb;
            hits.Add(new GameHit(id, title, year, x["note"]?.ToString(), IgdbPicture(RemotePicture(x["cover"]?.ToString())), pc) { AlsoIds = also });
        }
        return hits;
    }

    /// <summary>Pure (tested): one Details answer of the service.</summary>
    public static GameInfo? ParseRemoteInfo(JsonNode? d)
    {
        var g = d?["game"];
        if (g is null || GameIds.Normalize(g["id"]?.ToString()) is not { } id) return null;
        var info = new GameInfo
        {
            Id = id, Title = g["title"]?.ToString() ?? id, Year = g["year"] is JsonValue yv && yv.TryGetValue<int>(out var y) ? y : null,
            Kind = g["kind"]?.ToString(), Developer = g["developer"]?.ToString(), Description = g["description"]?.ToString(),
            CoverUrl = RemotePicture(g["coverLarge"]?.ToString()) ?? IgdbPicture(RemotePicture(g["cover"]?.ToString())),
            OnPc = !(g["pc"] is JsonValue pv && pv.TryGetValue<bool>(out var pb) && !pb),
            SourceUrl = g["url"]?.ToString() is { } u && u.StartsWith("https://www.igdb.com/", StringComparison.Ordinal) ? u : null,
            Platforms = (g["platforms"]?.AsArray() ?? []).Select(p => p?.ToString()).OfType<string>().Take(12).ToList(),
            AlsoIds = (g["also"]?.AsArray() ?? []).Select(a => GameIds.Normalize(a?.ToString())).OfType<string>().ToList(),
        };
        foreach (var sh in (g["shots"]?.AsArray() ?? []).Take(10)) if (RemotePicture(sh?.ToString()) is { } su) info.Shots.Add(new GameShot { Url = su });
        return info;
    }

    /// <summary>v1.47 English Wikipedia's own uploads (/wikipedia/en/) are non-free: never imported. Commons pictures stay.</summary>
    public static string? FreeImage(string? url) => url is not null && url.Contains("/wikipedia/en/", StringComparison.OrdinalIgnoreCase) ? null : url;

    private const string VideoGame = "Q7889", GameEdition = "Q60997816", Windows = "Q1406", MsDos = "Q47604", PcPlatform = "Q16338";
    private static readonly HashSet<string> PcPlatforms = [Windows, MsDos, PcPlatform, "Q3251801" /* Linux */, "Q14116" /* macOS */];

    private async Task<JsonNode?> GetJson(string url, CancellationToken ct)
    {
        // one retry: Wikimedia and the stores answer 429 / 5xx (or time out) now and then under back-to-back requests
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                using var r = await _http.GetAsync(url, ct).ConfigureAwait(false);
                if (r.IsSuccessStatusCode) return JsonNode.Parse(await r.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
                bool transient = (int)r.StatusCode == 429 || (int)r.StatusCode >= 500;
                Log.Warn($"Game catalog: {(int)r.StatusCode} from {new Uri(url).Host}{(transient && attempt == 1 ? ", retrying" : "")}");
                if (!transient || attempt >= 2) return null;
            }
            catch (Exception ex) when (attempt < 2 && !ct.IsCancellationRequested && ex is HttpRequestException or TaskCanceledException)
            {
                Log.Warn($"Game catalog: {new Uri(url).Host} failed ({ex.GetType().Name}), retrying");
            }
            await Task.Delay(800, ct).ConfigureAwait(false);
        }
    }

    // ---------- Search ----------

    /// <summary>Search every source at once. Duplicates merge (a Wikidata work and its Steam app); editions show as their work.</summary>
    public async Task<List<GameHit>> SearchAsync(string query, CancellationToken ct = default)
    {
        query = (query ?? "").Trim();
        if (query.Length < 2) return new();
        // v1.47 IGDB first, through the service (which falls back to its own keyless search); this PC's keyless search when it can't answer
        if (Remote?.Invoke() is not null)
        {
            try
            {
                var d = await RemoteGet($"v1/games/catalog/search?q={Uri.EscapeDataString(query)}", ct).ConfigureAwait(false);
                var remote = ParseRemoteHits(d);
                LastSource = d?["source"]?.ToString() == "IGDB" ? "IGDB" : "fallback";
                LastIgdbState = d?["igdb"]?.ToString();
                LastSearchUnreachable = false;
                Log.Info($"Game catalog: '{query}' → {remote.Count} result(s) from the service ({LastSource}{(LastIgdbState is { } st && st != "ok" ? $", IGDB {st}" : "")})");
                return remote;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or RemoteMissing or InvalidOperationException or FormatException)
            {
                Log.Warn($"Game catalog: the service's search failed ({ex.GetType().Name}: {ex.Message}); searching from this PC");
                LastIgdbState = "unavailable";
            }
        }
        else LastIgdbState = null;
        LastSource = "local";
        // an edition is searched as its game ("Silent Hill 2 Enhanced Edition" → "Silent Hill 2"); the edition stays on the entry
        var q = GameTitles.SplitEdition(query).Base;
        var wd = SafeSearch(() => SearchWikidata(q, ct), "Wikidata");
        var steam = SafeSearch(() => SearchSteam(q, ct), "Steam");
        var gog = SafeSearch(() => SearchGog(q, ct), "GOG");
        int failedBefore = _failed;
        await Task.WhenAll(wd, steam, gog).ConfigureAwait(false);
        LastSearchUnreachable = _failed - failedBefore >= 3;
        var merged = Merge(wd.Result, steam.Result, gog.Result).Where(h => Relevant(q, h.Title)).ToList();
        Log.Info($"Game catalog: '{query}'{(q != query ? $" (as '{q}')" : "")} → {merged.Count} result(s) (Wikidata {wd.Result.Count}, Steam {steam.Result.Count}, GOG {gog.Result.Count})");
        return merged.OrderByDescending(h => GameTitles.Score(q, h.Title)).ThenByDescending(h => h.OnPc).ThenBy(h => h.Year ?? 9999).ToList();
    }

    /// <summary>Stores answer every query with something; keep results whose title actually has the words asked for.</summary>
    public static bool Relevant(string query, string title) =>
        GameTitles.Score(query, title) >= 30 || GameTitles.Normalize(title).Contains(GameTitles.Normalize(query), StringComparison.Ordinal);

    /// <summary>The last search reached none of the sources (offline): the page says so instead of "nothing found".</summary>
    public bool LastSearchUnreachable { get; private set; }
    private int _failed;

    private async Task<List<GameHit>> SafeSearch(Func<Task<List<GameHit>>> run, string name)
    {
        try { return await run().ConfigureAwait(false); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            Interlocked.Increment(ref _failed);
            Log.Warn($"Game catalog: {name} search failed ({ex.GetType().Name}: {ex.Message})");
            return new();
        }
    }

    /// <summary>Pure merge (tested): Steam / GOG hits that are the same game as a Wikidata work fold into it.</summary>
    public static List<GameHit> Merge(IReadOnlyList<GameHit> wd, IReadOnlyList<GameHit> steam, IReadOnlyList<GameHit> gog)
    {
        var list = new List<GameHit>(wd);
        foreach (var h in steam.Concat(gog))
        {
            int same = list.FindIndex(x => x.Id == h.Id || x.AlsoIds.Contains(h.Id)
                || (GameTitles.Normalize(x.Title) == GameTitles.Normalize(h.Title) && x.Year is int a && h.Year is int b && Math.Abs(a - b) <= 1 && (x.Id.StartsWith("wd:") || h.Id.StartsWith("wd:"))));
            if (same >= 0)
            {
                var x = list[same];
                list[same] = x with { CoverUrl = x.CoverUrl ?? h.CoverUrl, OnPc = x.OnPc || h.OnPc, AlsoIds = x.AlsoIds.Append(h.Id).Distinct().ToList() };
            }
            else list.Add(h);
        }
        return list;
    }

    private async Task<List<GameHit>> SearchSteam(string q, CancellationToken ct)
    {
        var d = await GetJson($"https://store.steampowered.com/api/storesearch/?term={Uri.EscapeDataString(q)}&l=english&cc=US", ct).ConfigureAwait(false);
        var hits = new List<GameHit>();
        foreach (var i in d?["items"]?.AsArray() ?? [])
        {
            if (i?["id"]?.GetValue<int>() is not int id || i["name"]?.GetValue<string>() is not { } name) continue;
            if (i["type"]?.GetValue<string>() is { } t && t != "app") continue;
            hits.Add(new GameHit(GameIds.Of(GameIds.Steam, id.ToString()), name, null, "On Steam", SteamCover(id), true));
        }
        return hits;
    }

    private async Task<List<GameHit>> SearchGog(string q, CancellationToken ct)
    {
        var d = await GetJson($"https://catalog.gog.com/v1/catalog?limit=10&query=like:{Uri.EscapeDataString(q)}&order=desc:score&productType=in:game,pack", ct).ConfigureAwait(false);
        var hits = new List<GameHit>();
        foreach (var p in d?["products"]?.AsArray() ?? [])
        {
            if (p?["id"]?.ToString() is not { Length: > 0 } id || p["title"]?.GetValue<string>() is not { } title) continue;
            int? year = Year(p["releaseDate"]?.ToString());
            var dev = p["developers"]?.AsArray().FirstOrDefault()?.ToString();
            hits.Add(new GameHit(GameIds.Of(GameIds.Gog, id), title, year, dev is null ? "On GOG" : $"On GOG · {dev}", p["coverVertical"]?.ToString(), true));
        }
        return hits;
    }

    private async Task<List<GameHit>> SearchWikidata(string q, CancellationToken ct)
    {
        var s = await GetJson($"https://www.wikidata.org/w/api.php?action=wbsearchentities&search={Uri.EscapeDataString(q)}&language=en&type=item&limit=15&format=json", ct).ConfigureAwait(false);
        var found = (s?["search"]?.AsArray() ?? []).Select(x => (Id: x?["id"]?.ToString(), Label: x?["label"]?.ToString(), Desc: x?["description"]?.ToString()))
            .Where(x => x.Id is not null).ToList();
        if (found.Count == 0) return new();
        var ents = await Entities(found.Select(f => f.Id!), ct).ConfigureAwait(false);
        // editions → their work (fetched too when it wasn't in the results)
        var works = new List<string>();
        foreach (var f in found)
        {
            if (ents.GetValueOrDefault(f.Id!) is not { } e) continue;
            var types = Ids(e, "P31");
            if (types.Contains(VideoGame)) works.Add(f.Id!);
            else if (types.Contains(GameEdition) && Ids(e, "P629").FirstOrDefault() is { } w) works.Add(w);
        }
        works = works.Distinct().ToList();
        var missing = works.Where(w => !ents.ContainsKey(w)).ToList();
        if (missing.Count > 0) foreach (var (k, v) in await Entities(missing, ct).ConfigureAwait(false)) ents[k] = v;
        var hits = new List<GameHit>();
        foreach (var w in works)
        {
            if (ents.GetValueOrDefault(w) is not { } e) continue;
            var label = Label(e) ?? found.FirstOrDefault(f => f.Id == w).Label;
            if (label is null) continue;
            var desc = Description(e) ?? found.FirstOrDefault(f => f.Id == w).Desc;
            var also = new List<string>();
            foreach (var sid in Strings(e, "P1733")) if (int.TryParse(sid, out var n)) also.Add(GameIds.Of(GameIds.Steam, n.ToString()));
            hits.Add(new GameHit(GameIds.Of(GameIds.Wikidata, w), label, FirstYear(e), desc, null, Ids(e, "P400").Any(PcPlatforms.Contains)) { AlsoIds = also });
        }
        return hits;
    }

    /// <summary>A poster for a search result without one (Wikidata works): its Steam art, else its Wikipedia box art. Two small requests.</summary>
    public async Task<string?> CoverUrlAsync(GameHit h, CancellationToken ct = default)
    {
        if (h.CoverUrl is not null) return FreeImage(h.CoverUrl);
        if (h.AlsoIds.Select(GameIds.Split).FirstOrDefault(p => p?.Kind == GameIds.Steam) is { } st) return SteamCover(int.Parse(st.Value));
        if (GameIds.Split(h.Id) is not { Kind: GameIds.Wikidata } wd) return null;
        try
        {
            var e = (await Entities([wd.Value], ct, sitelinks: true).ConfigureAwait(false)).GetValueOrDefault(wd.Value);
            if (e?["sitelinks"]?["enwiki"]?["title"]?.ToString() is not { } wp) return null;
            var sum = await GetJson($"https://en.wikipedia.org/api/rest_v1/page/summary/{Uri.EscapeDataString(wp.Replace(' ', '_'))}", ct).ConfigureAwait(false);
            return FreeImage(CleanWikiUrl(sum?["originalimage"]?["source"]?.ToString()));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException) { return null; }
    }

    // ---------- Details ----------

    /// <summary>Full metadata for one id, or null when the source doesn't know it (or is unreachable).</summary>
    public async Task<GameInfo?> FetchAsync(string id, CancellationToken ct = default)
    {
        var p = GameIds.Split(id);
        if (p is null) return null;
        try
        {
            return p.Value.Kind switch
            {
                GameIds.Steam => await FetchSteam(int.Parse(p.Value.Value), ct).ConfigureAwait(false),
                GameIds.Gog => await FetchGog(p.Value.Value, ct).ConfigureAwait(false),
                GameIds.Wikidata => await FetchWikidata(p.Value.Value, ct).ConfigureAwait(false),
                GameIds.Igdb => ParseRemoteInfo(await RemoteGet($"v1/games/catalog/game?id={Uri.EscapeDataString(id)}", ct).ConfigureAwait(false)),
                _ => null,
            };
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException or FormatException or RemoteMissing)
        {
            Log.Warn($"Game catalog: details of {id} failed ({ex.GetType().Name}: {ex.Message})");
            return null;
        }
    }

    // ---------- v1.49 Series ----------

    /// <summary>A series card's cover: IGDB's picture host only, at the sharper size.</summary>
    public static string? SeriesPicture(string? url) =>
        url is { Length: < 600 } u && u.StartsWith(IgdbImages, StringComparison.Ordinal) ? IgdbPicture(u) : null;

    /// <summary>
    /// v1.49 the game's series through the phone inbox service (IGDB). State: "ok" (a series, or none for a standalone game),
    /// "no_service" (Add from phone isn't set up), "not_igdb" (other catalogs have no series), "unsupported" (a service before 1.49),
    /// "unavailable" (no connection, IGDB down or not set up there). Only "ok" answers are worth caching.
    /// </summary>
    public async Task<(GameSeries? Series, string State)> SeriesAsync(string id, CancellationToken ct = default)
    {
        if (GameIds.Split(id) is not { Kind: GameIds.Igdb }) return (null, "not_igdb");
        if (Remote?.Invoke() is null) return (null, "no_service");
        try
        {
            var d = await RemoteGet($"v1/games/catalog/series?id={Uri.EscapeDataString(id)}", ct).ConfigureAwait(false);
            var s = GameSeriesRules.Parse(d, id);
            return s is null ? (null, "unavailable") : (s, "ok");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (RemoteMissing rm) when (rm.Code == HttpStatusCode.NotFound)
        {
            Log.Info($"Game catalog: no series for {id} from the service (404: a service before 1.49, or an unknown game)");
            return (null, "unsupported");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException or FormatException or RemoteMissing)
        {
            Log.Warn($"Game catalog: series of {id} failed ({ex.GetType().Name}: {ex.Message})");
            return (null, "unavailable");
        }
    }

    /// <summary>
    /// v1.50 the IGDB game a Steam app (steam:&lt;appid&gt;, or gog:&lt;id&gt;) is, from IGDB's own external-game mapping through the inbox
    /// service (<c>/v1/games/catalog/resolve</c>): never matched by title. State: "ok" (Igdb set), "none" (IGDB has no such mapping),
    /// "ambiguous" (several games, none chosen), "no_service", "unsupported" (a service before 1.50), "unavailable", "not_store".
    /// </summary>
    public async Task<(string? Igdb, string State)> ResolveIgdbAsync(string id, CancellationToken ct = default)
    {
        if (GameIds.Split(id) is not { Kind: GameIds.Steam or GameIds.Gog }) return (null, "not_store");
        if (Remote?.Invoke() is null) return (null, "no_service");
        try
        {
            var d = await RemoteGet($"v1/games/catalog/resolve?id={Uri.EscapeDataString(id)}", ct).ConfigureAwait(false);
            var status = d?["status"]?.ToString();
            var igdb = GameIds.Normalize(d?["igdb"]?.ToString());
            if (status == "ok" && GameIds.Split(igdb) is { Kind: GameIds.Igdb }) return (igdb, "ok");
            return (null, status is "none" or "ambiguous" ? status : "unavailable");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (RemoteMissing rm) when (rm.Code == HttpStatusCode.NotFound)
        {
            Log.Info($"Game catalog: {id} not resolved to IGDB (404: a service before 1.50)");
            return (null, "unsupported");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException or FormatException or RemoteMissing)
        {
            Log.Warn($"Game catalog: resolving {id} failed ({ex.GetType().Name}: {ex.Message})");
            return (null, "unavailable");
        }
    }

    public static string SteamCover(int appId) => $"https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/{appId}/library_600x900_2x.jpg";

    /// <summary>v1.53 a Steam app's store artwork as Steam lists it (IStoreBrowseService/GetItems, no key): the 2:3 library capsule,
    /// the library hero and the full-size screenshots.</summary>
    public sealed record SteamAssets(string? Capsule, string? Hero, IReadOnlyList<string> Screenshots);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, SteamAssets?> _steamAssets = new();

    /// <summary>
    /// v1.53 apps published since 2025 keep their art under a hashed folder (…/apps/3768760/1159a69…/library_600x900_2x.jpg), so the
    /// plain <see cref="SteamCover"/> URL is a 404 for them (007 First Light, Assassin's Creed Black Flag Resynced): the card got no
    /// cover ("OF") and Details a landscape header cropped to a poster. The real file names come from Steam's own store API.
    /// <paramref name="refresh"/> asks again (a remembered miss included). Null: Steam couldn't be asked.
    /// </summary>
    public async Task<SteamAssets?> SteamAssetsAsync(int appId, CancellationToken ct = default, bool refresh = false)
    {
        if (!refresh && _steamAssets.TryGetValue(appId, out var known)) return known;
        try
        {
            var input = "{\"ids\":[{\"appid\":" + appId + "}],\"context\":{\"language\":\"english\",\"country_code\":\"US\"},\"data_request\":{\"include_assets\":true,\"include_screenshots\":true}}";
            var d = await GetJson($"{SteamBrowseApi}?input_json={Uri.EscapeDataString(input)}", ct).ConfigureAwait(false);
            var item = d?["response"]?["store_items"]?.AsArray().FirstOrDefault(x => x?["appid"]?.ToString() == appId.ToString());
            if (item is null) { _steamAssets[appId] = null; return null; }
            var a = ParseSteamAssets(item);
            _steamAssets[appId] = a;
            return a;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException or FormatException)
        {
            Log.Warn($"Game catalog: Steam assets for {appId} unavailable ({ex.GetType().Name})");
            return null;
        }
    }

    public string SteamBrowseApi { get; init; } = "https://api.steampowered.com/IStoreBrowseService/GetItems/v1";

    /// <summary>v1.53 the URLs from one GetItems store item (tested with the live answers for 3768760, 3751950 and 214490).</summary>
    public static SteamAssets ParseSteamAssets(JsonNode item)
    {
        const string cdn = "https://shared.akamai.steamstatic.com/store_item_assets/";
        var fmt = item["assets"]?["asset_url_format"]?.ToString();
        string? Asset(string key) => fmt is { Length: > 0 } && item["assets"]?[key]?.ToString() is { Length: > 0 } f ? cdn + fmt.Replace("${FILENAME}", f) : null;
        var shots = new List<string>();
        foreach (var s in item["screenshots"]?["all_ages_screenshots"]?.AsArray() ?? [])
            if (s?["filename"]?.ToString() is { Length: > 0 } fn) shots.Add(cdn + fn);
        return new SteamAssets(Asset("library_capsule_2x") ?? Asset("library_capsule"), Asset("library_hero"), shots);
    }

    private async Task<GameInfo?> FetchSteam(int appId, CancellationToken ct)
    {
        var d = await GetJson($"https://store.steampowered.com/api/appdetails?appids={appId}&l=english", ct).ConfigureAwait(false);
        var app = d?[appId.ToString()];
        if (app?["success"]?.GetValue<bool>() != true || app["data"] is not JsonObject data) return null;
        var info = new GameInfo
        {
            Id = GameIds.Of(GameIds.Steam, appId.ToString()),
            Title = data["name"]?.ToString() ?? $"Steam app {appId}",
            Year = Year(data["release_date"]?["date"]?.ToString()),
            Kind = data["type"]?.ToString() is { } t && t != "game" ? $"Steam {t}" : null,
            Developer = data["developers"]?.AsArray().FirstOrDefault()?.ToString(),
            SteamAppId = appId,
            CoverUrl = SteamCover(appId),
            OnPc = true,
        };
        // v1.53 the capsule where Steam really keeps it (hashed folder for new apps); the plain URL stays for older apps
        if (await SteamAssetsAsync(appId, ct).ConfigureAwait(false) is { Capsule: { } cap }) info.CoverUrl = cap;
        var shortText = GameTitles.PlainText(data["short_description"]?.ToString(), 600);
        var about = GameTitles.PlainText(data["about_the_game"]?.ToString(), 2000);
        info.Description = about.Length > shortText.Length + 40 ? about : shortText;
        foreach (var s in data["screenshots"]?.AsArray().Take(10) ?? [])
            if (s?["path_full"]?.ToString() is { Length: > 0 } u) info.Shots.Add(new GameShot { Url = u });
        // a header picture when the portrait art doesn't exist (old apps) is chosen at download time
        info.Kind ??= data["genres"]?.AsArray().Select(g => g?["description"]?.ToString()).FirstOrDefault(x => x is not null) is { } genre ? $"{genre} game on Steam" : "Game on Steam";
        _steamHeader[appId] = data["header_image"]?.ToString();
        return info;
    }
    private readonly Dictionary<int, string?> _steamHeader = new();

    private async Task<GameInfo?> FetchGog(string id, CancellationToken ct)
    {
        var d = await GetJson($"https://api.gog.com/products/{id}?expand=description,screenshots&locale=en-US", ct).ConfigureAwait(false);
        if (d?["title"]?.ToString() is not { } title) return null;
        var info = new GameInfo
        {
            Id = GameIds.Of(GameIds.Gog, id), Title = title, GogId = id, OnPc = true,
            Year = Year(d["release_date"]?.ToString()),
            Description = GameTitles.PlainText((d["description"]?["full"] ?? d["description"]?["lead"])?.ToString()),
            Kind = "Game on GOG",
        };
        foreach (var s in d["screenshots"]?.AsArray().Take(10) ?? [])
            if (s?["formatter_template_url"]?.ToString() is { Length: > 0 } t) info.Shots.Add(new GameShot { Url = t.Replace("{formatter}", "ggvgl_2x").Replace(".png", ".jpg") });
        // the vertical cover only comes with search results
        try
        {
            var c = await GetJson($"https://catalog.gog.com/v1/catalog?limit=10&query=like:{Uri.EscapeDataString(title)}&productType=in:game,pack", ct).ConfigureAwait(false);
            var mine = c?["products"]?.AsArray().FirstOrDefault(p => p?["id"]?.ToString() == id);
            info.CoverUrl = mine?["coverVertical"]?.ToString();
            info.Developer = mine?["developers"]?.AsArray().FirstOrDefault()?.ToString();
            info.Year ??= Year(mine?["releaseDate"]?.ToString());
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException) { Log.Warn($"Game catalog: GOG cover of {id} failed ({ex.Message})"); }
        return info;
    }

    private async Task<GameInfo?> FetchWikidata(string q, CancellationToken ct)
    {
        var ents = await Entities([q], ct, sitelinks: true).ConfigureAwait(false);
        if (ents.GetValueOrDefault(q) is not { } e) return null;
        // an edition is described by its work
        if (!Ids(e, "P31").Contains(VideoGame) && Ids(e, "P629").FirstOrDefault() is { } work && work != q)
        {
            var w = await FetchWikidata(work, ct).ConfigureAwait(false);
            if (w is not null) return w;
        }
        var info = new GameInfo
        {
            Id = GameIds.Of(GameIds.Wikidata, q), WikidataId = q, Title = Label(e) ?? q, Year = FirstYear(e), Kind = Description(e),
            OnPc = Ids(e, "P400").Any(PcPlatforms.Contains),
        };
        info.Developer = await LabelOf(Ids(e, "P178").FirstOrDefault(), ct).ConfigureAwait(false);
        var steam = Strings(e, "P1733").Select(s => int.TryParse(s, out var n) ? n : 0).FirstOrDefault(n => n > 0);
        if (steam > 0)
        {
            // the exact store game: Steam's text and pictures, keeping the Wikidata identity
            var s = await FetchSteam(steam, ct).ConfigureAwait(false);
            if (s is not null)
            {
                s.Id = info.Id; s.WikidataId = q; s.Year = info.Year ?? s.Year; s.Kind = info.Kind ?? s.Kind; s.Developer = info.Developer ?? s.Developer;
                return s;
            }
        }
        var wp = e["sitelinks"]?["enwiki"]?["title"]?.ToString();
        if (wp is null) return info;
        info.WikipediaTitle = wp;
        var page = Uri.EscapeDataString(wp.Replace(' ', '_'));
        var sum = await GetJson($"https://en.wikipedia.org/api/rest_v1/page/summary/{page}", ct).ConfigureAwait(false);
        info.CoverUrl = FreeImage(CleanWikiUrl(sum?["originalimage"]?["source"]?.ToString()));
        var ex = await GetJson($"https://en.wikipedia.org/w/api.php?action=query&prop=extracts&exintro=1&explaintext=1&redirects=1&format=json&titles={Uri.EscapeDataString(wp)}", ct).ConfigureAwait(false);
        var text = ex?["query"]?["pages"]?.AsObject().Select(kv => kv.Value?["extract"]?.ToString()).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x));
        info.Description = GameTitles.PlainText(text ?? sum?["extract"]?.ToString(), 2400);
        var media = await GetJson($"https://en.wikipedia.org/api/rest_v1/page/media-list/{page}", ct).ConfigureAwait(false);
        var coverName = info.CoverUrl is { } cu ? Uri.UnescapeDataString(cu.Split('/').Last()) : null;
        foreach (var m in media?["items"]?.AsArray() ?? [])
        {
            if (m?["type"]?.ToString() != "image") continue;
            var file = m["title"]?.ToString() ?? "";
            var name = file.StartsWith("File:", StringComparison.OrdinalIgnoreCase) ? file[5..] : file;
            if (coverName is not null && string.Equals(name.Replace(' ', '_'), coverName.Replace(' ', '_'), StringComparison.OrdinalIgnoreCase)) continue;
            if (name.EndsWith(".svg", StringComparison.OrdinalIgnoreCase) || name.Contains("logo", StringComparison.OrdinalIgnoreCase)) continue;
            var src = FreeImage(m["srcset"]?.AsArray().LastOrDefault()?["src"]?.ToString() ?? m["original"]?["source"]?.ToString());
            if (src is null) continue;
            info.Shots.Add(new GameShot { Url = CleanWikiUrl(src.StartsWith("//") ? "https:" + src : src)! });
            if (info.Shots.Count >= 6) break;
        }
        return info;
    }

    /// <summary>Query string dropped; a thumbnail (…/thumb/e/e3/Name.jpg/330px-Name.jpg) becomes its original file (non-free
    /// pictures are small originals; larger thumbnails of them don't exist).</summary>
    public static string? CleanWikiUrl(string? u)
    {
        if (u is null) return null;
        u = u.Split('?')[0];
        int t = u.IndexOf("/thumb/", StringComparison.Ordinal);
        if (t > 0 && u.LastIndexOf('/') is int last && last > t + 7)
            u = u[..t].Replace("//thumb.wikimedia.org", "//upload.wikimedia.org") + "/" + u[(t + 7)..last];
        return u;
    }

    private async Task<Dictionary<string, JsonObject>> Entities(IEnumerable<string> ids, CancellationToken ct, bool sitelinks = false)
    {
        var list = ids.Distinct().Take(50).ToList();
        var url = $"https://www.wikidata.org/w/api.php?action=wbgetentities&ids={string.Join('|', list)}&props=claims|labels|descriptions{(sitelinks ? "|sitelinks" : "")}&languages=en&sitefilter=enwiki&format=json";
        var d = await GetJson(url, ct).ConfigureAwait(false);
        var r = new Dictionary<string, JsonObject>();
        foreach (var (k, v) in d?["entities"]?.AsObject() ?? new JsonObject()) if (v is JsonObject o && o["missing"] is null) r[k] = o;
        return r;
    }

    private async Task<string?> LabelOf(string? q, CancellationToken ct)
    {
        if (q is null) return null;
        try { return (await Entities([q], ct).ConfigureAwait(false)).GetValueOrDefault(q) is { } e ? Label(e) : null; }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException) { return null; }
    }

    private static string? Label(JsonObject e) => e["labels"]?["en"]?["value"]?.ToString();
    private static string? Description(JsonObject e) => e["descriptions"]?["en"]?["value"]?.ToString();
    private static IEnumerable<JsonNode?> Claims(JsonObject e, string p) => e["claims"]?[p]?.AsArray() ?? [];
    private static List<string> Ids(JsonObject e, string p) =>
        Claims(e, p).Select(c => c?["mainsnak"]?["datavalue"]?["value"]?["id"]?.ToString()).OfType<string>().ToList();
    private static List<string> Strings(JsonObject e, string p) =>
        Claims(e, p).Select(c => c?["mainsnak"]?["datavalue"]?["value"]).Where(v => v is JsonValue).Select(v => v!.ToString()).ToList();

    /// <summary>The earliest publication year (the game's first release).</summary>
    private static int? FirstYear(JsonObject e) =>
        Claims(e, "P577").Select(c => c?["mainsnak"]?["datavalue"]?["value"]?["time"]?.ToString()).OfType<string>()
            .Select(t => t.Length > 5 && int.TryParse(t.AsSpan(1, 4), out var y) ? y : (int?)null).Where(y => y is > 1950 and < 2100).Min();

    /// <summary>A year from store dates ("7 Oct, 2024", "2004.09.07", "2025-05-08T08:50:00+0200").</summary>
    public static int? Year(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var m = System.Text.RegularExpressions.Regex.Match(s, @"(19[5-9]\d|20\d\d)");
        return m.Success ? int.Parse(m.Value) : null;
    }

    // ---------- Pictures ----------

    /// <summary>
    /// Downloads the cover and screenshots into <paramref name="dir"/> (absolute), setting the cached files relative to
    /// <paramref name="dataRoot"/>. Existing files are kept. Returns the number of pictures now cached.
    /// </summary>
    public async Task<int> DownloadPicturesAsync(GameInfo info, string dataRoot, string dir, CancellationToken ct = default)
    {
        Directory.CreateDirectory(dir);
        int n = 0;
        string Rel(string full) => Path.GetRelativePath(dataRoot, full);
        if (info.CoverUrl is { } cu)
        {
            // v1.47 IGDB's large cover gets its own name: the small search-result cover already cached as cover.jpg isn't kept instead
            var f = Path.Combine(dir, (cu.Contains("/t_1080p/", StringComparison.Ordinal) ? "cover-hd" : "cover") + Ext(cu));
            if (File.Exists(f) || await Download(cu, f, ct).ConfigureAwait(false)
                || (info.SteamAppId is int app && _steamHeader.GetValueOrDefault(app) is { } h && await Download(h, f = Path.Combine(dir, "cover" + Ext(h)), ct).ConfigureAwait(false)))
            { info.CoverFile = Rel(f); n++; }
        }
        for (int i = 0; i < info.Shots.Count; i++)
        {
            var s = info.Shots[i];
            var f = Path.Combine(dir, $"shot-{i + 1:00}{Ext(s.Url)}");
            if (File.Exists(f) || await Download(s.Url, f, ct).ConfigureAwait(false)) { s.File = Rel(f); n++; }
        }
        return n;
    }

    public static string Ext(string url)
    {
        var e = Path.GetExtension(url.Split('?')[0]).ToLowerInvariant();
        return e is ".jpg" or ".jpeg" or ".png" or ".webp" or ".gif" ? e : ".jpg";
    }

    /// <summary>One picture to <paramref name="file"/> (atomic; tiny or non-image answers are rejected).</summary>
    public Task<bool> DownloadFileAsync(string url, string file, CancellationToken ct = default) => Download(url, file, ct);

    private async Task<bool> Download(string url, string file, CancellationToken ct)
    {
        try
        {
            using var r = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!r.IsSuccessStatusCode || r.Content.Headers.ContentType?.MediaType?.StartsWith("image/") == false) return false;
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var tmp = file + ".part";
            await using (var fs = File.Create(tmp)) await r.Content.CopyToAsync(fs, ct).ConfigureAwait(false);
            if (new FileInfo(tmp).Length < 512) { File.Delete(tmp); return false; }
            File.Move(tmp, file, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            Log.Warn($"Game catalog: picture {new Uri(url).Host} failed ({ex.Message})");
            return false;
        }
    }
}
