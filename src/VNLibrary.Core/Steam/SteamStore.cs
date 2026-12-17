using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using VNLibrary.Core.Games;

namespace VNLibrary.Core.Steam;

/// <summary>v1.58.1 the hosts screenshots may be downloaded from: vndb.org and the Steam store's CDNs (https only).</summary>
public static class ImageHosts
{
    private static readonly string[] SteamSuffixes = [".steamstatic.com", ".steampowered.com"];
    private static readonly string[] SteamExact = ["steamcdn-a.akamaihd.net"];
    public static bool IsVndb(Uri u) => u.Host == "vndb.org" || u.Host.EndsWith(".vndb.org", StringComparison.OrdinalIgnoreCase);
    public static bool IsSteam(Uri u) => SteamExact.Contains(u.Host, StringComparer.OrdinalIgnoreCase) || SteamSuffixes.Any(s => u.Host.EndsWith(s, StringComparison.OrdinalIgnoreCase));
    public static bool Allowed(Uri u) => u.Scheme == Uri.UriSchemeHttps && (IsVndb(u) || IsSteam(u));
    public static bool Allowed(string? url) => Uri.TryCreate(url, UriKind.Absolute, out var u) && Allowed(u);
}

/// <summary>v1.58.1 one store picture (Steam gives no size; the full picture's file name usually says it).</summary>
public sealed record SteamStoreShot(string Url, string? Thumb, int Width, int Height);

/// <summary>v1.62 one Steam store search result (Quick Search).</summary>
public sealed record SteamSearchHit(int AppId, string Name, string? Tiny);

/// <summary>v1.58.1 the store trailer. Steam serves trailers as DASH / HLS streams only (no MP4 any more). v1.59: played in the launcher
/// from its HLS stream (fMP4 segments, CORS open); <paramref name="FromFullGame"/> = taken from the full game's page (a demo's Details).</summary>
public sealed record SteamStoreTrailer(string Name, string? Thumb, string? Hls, string StoreUrl, bool FromFullGame = false)
{
    /// <summary>v1.59 a stream address the in-app player may load: Steam's video CDN over https (tests: a loopback stand-in).</summary>
    public static bool PlayableUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u)
        && ((u.Scheme == Uri.UriSchemeHttps && (u.Host.EndsWith(".steamstatic.com", StringComparison.OrdinalIgnoreCase) || u.Host.EndsWith(".akamaihd.net", StringComparison.OrdinalIgnoreCase)))
            || (u.Scheme == Uri.UriSchemeHttp && u.IsLoopback));
}

/// <summary>v1.58.1 one Steam news item. v1.59: <paramref name="Contents"/> = the post itself (Steam BBCode or HTML, shortened), so it reads
/// in the launcher; <paramref name="External"/> = a post from another site (Open in Steam / the original link then).</summary>
public sealed record SteamStoreNews(string Title, string Url, DateTime DateUtc, string? Feed, string? Contents = null, bool External = false, string? Author = null);

/// <summary>
/// v1.58.1 what the Steam store says about one installed app, for an entry that has no VNDB data of its own (an installed demo,
/// a Steam game on VN Library). The app's own fields come first; a demo whose store page is empty (Sakura no Uta's demo 5167480
/// has no description, screenshots or trailer) is filled from its full game, but only through a known relationship: the
/// demo's <c>fullgame</c> on the store, or the parent from Steam's appinfo (DemoInfo.FullSteamAppId) — never a similar title.
/// The demo keeps its own name, launch, install state and play time; this only feeds what Details shows.
/// Price is ignored entirely, so an unreleased game (media and text, no price) works the same.
/// </summary>
public sealed class SteamStoreInfo
{
    public int AppId { get; set; }
    public string? Type { get; set; }
    public string? Name { get; set; }
    /// <summary>The full game whose page filled the gaps (null: nothing was taken from another app).</summary>
    public int? BaseAppId { get; set; }
    public string? BaseName { get; set; }
    public string? Description { get; set; }
    public bool DescriptionFromBase { get; set; }
    public string? Developer { get; set; }
    /// <summary>The app's own release text ("14 Oct, 2026") and whether it is still coming.</summary>
    public string? Released { get; set; }
    public bool ComingSoon { get; set; }
    /// <summary>The full game's, when it differs (a demo out now, the game coming in December).</summary>
    public string? BaseReleased { get; set; }
    public bool BaseComingSoon { get; set; }
    public List<SteamStoreShot> Shots { get; set; } = new();
    public bool ShotsFromBase { get; set; }
    public SteamStoreTrailer? Trailer { get; set; }
    public List<SteamStoreNews> News { get; set; } = new();
    public DateTime FetchedUtc { get; set; } = DateTime.UtcNow;
    /// <summary>v1.59 the cache format: 2 = news with their contents (older caches are asked again once when online).</summary>
    public int Version { get; set; }
    /// <summary>v1.62: 3 = a demo's own news first (the full game's only when it has none, marked <see cref="NewsFromBase"/>) and the
    /// news request's failure kept apart from "no news" (<see cref="NewsFailed"/>).</summary>
    public const int CurrentVersion = 3;
    /// <summary>v1.62 the app whose news these are (this app, or the full game when <see cref="NewsFromBase"/>).</summary>
    public int? NewsAppId { get; set; }
    public bool NewsFromBase { get; set; }
    /// <summary>v1.62 the news request failed (offline, an error): "no news" is not known, so the entry point stays and the cache is
    /// asked again.</summary>
    public bool NewsFailed { get; set; }

    public string StoreUrl => $"https://store.steampowered.com/app/{BaseAppId ?? AppId}/";
    /// <summary>v1.62 this edition's own store page (Trailer &amp; news' Open in Steam: the page of the app the user is looking at).</summary>
    public string OwnStoreUrl => $"https://store.steampowered.com/app/{AppId}/";
    /// <summary>v1.62 Steam's news hub of the app the news came from.</summary>
    public string NewsHubUrl => $"https://store.steampowered.com/news/app/{NewsAppId ?? AppId}";
    /// <summary>v1.62 a trailer or news to show (either is enough for Trailer &amp; news).</summary>
    public bool HasMedia => Trailer is not null || News.Count > 0;
    /// <summary>v1.62 Steam answered and has neither (the entry point is left out); a failed news request is never "empty".</summary>
    public bool MediaConfirmedEmpty => !HasMedia && !NewsFailed;
    public bool HasAnything => !string.IsNullOrWhiteSpace(Description) || Shots.Count > 0 || Trailer is not null || News.Count > 0 || Released is not null;

    /// <summary>"Demo out 14 Oct 2026 · full game coming 16 Dec 2026" / "Released 3 Mar 2021" / "Coming 16 Dec 2026".</summary>
    public string? ReleaseLine()
    {
        static string When(string s) => s.Replace(",", "");
        var parts = new List<string>();
        bool demo = string.Equals(Type, "demo", StringComparison.OrdinalIgnoreCase);
        if (Released is { Length: > 0 } r) parts.Add(demo ? (ComingSoon ? $"Demo coming {When(r)}" : $"Demo out {When(r)}") : ComingSoon ? $"Coming {When(r)}" : $"Released {When(r)}");
        if (BaseReleased is { Length: > 0 } b && b != Released) parts.Add(BaseComingSoon ? $"full game coming {When(b)}" : $"full game released {When(b)}");
        else if (demo && BaseComingSoon && BaseReleased is null) parts.Add("full game coming soon");
        return parts.Count == 0 ? null : string.Join(" · ", parts);
    }

    /// <summary>The trailer and news as plain text under the synopsis (Details has no player; the store page plays the trailer).</summary>
    public string? Extras(int news = 3)
    {
        var lines = new List<string>();
        if (Trailer is { } t) lines.Add($"Trailer: {t.Name} (on the Steam store page)");
        if (News.Count > 0)
        {
            if (lines.Count > 0) lines.Add("");
            lines.Add("Steam news");
            foreach (var n in News.Take(news)) lines.Add($"• {n.DateUtc.ToLocalTime():d MMM yyyy} — {n.Title}");
        }
        return lines.Count == 0 ? null : string.Join("\n", lines);
    }

    /// <summary>Pages Details may open: the store, the community and Steam's news CDN (https).</summary>
    public static bool IsSteamPage(string host) => host is "store.steampowered.com" or "steamcommunity.com" or "steamstore-a.akamaihd.net";

    /// <summary>A news item opens its own page when Steam hosts it; an external post opens the game's news hub instead.</summary>
    public static string NewsUrl(string url, int app) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == "https" && IsSteamPage(u.Host) ? u.AbsoluteUri : $"https://store.steampowered.com/news/app/{app}";

    // ---------- parsing (pure, tested with the live answers for 5167480 / 4818880) ----------

    private static readonly Regex SizeInName = new(@"\.(\d{3,4})x(\d{3,4})\.jpg", RegexOptions.IgnoreCase);

    /// <summary>The <c>data</c> object of one appdetails answer, or null when the store has no page for the app.</summary>
    public static JsonObject? Data(JsonNode? appdetails, int appId) =>
        appdetails?[appId.ToString()] is { } a && a["success"]?.GetValue<bool>() == true ? a["data"] as JsonObject : null;

    /// <summary>The demo's full game as the store names it (<c>fullgame.appid</c>), else null.</summary>
    public static int? FullGameOf(JsonObject? data) =>
        data?["fullgame"]?["appid"]?.ToString() is { } s && int.TryParse(s, out var id) && id > 0 ? id : null;

    /// <summary>v1.58.1 shape: <paramref name="news"/> belongs to the full game when there is one (else to the app).</summary>
    public static SteamStoreInfo Merge(int appId, JsonObject? own, int? baseId, JsonObject? baseData, JsonNode? news) =>
        baseId is int b && b != appId ? Merge(appId, own, baseId, baseData, null, news) : Merge(appId, own, baseId, baseData, news, null);

    /// <summary>v1.62 the app's own news first; the full game's (<paramref name="baseNews"/>) only when the app has none, marked.</summary>
    public static SteamStoreInfo Merge(int appId, JsonObject? own, int? baseId, JsonObject? baseData, JsonNode? ownNews, JsonNode? baseNews)
    {
        var info = new SteamStoreInfo { AppId = appId, Type = own?["type"]?.ToString(), Name = own?["name"]?.ToString() };
        if (own is not null) Fill(info, own, fromBase: false);
        if (baseId is int b && baseData is not null && b != appId)
        {
            bool used = false;
            if (string.IsNullOrWhiteSpace(info.Description) && Text(baseData) is { Length: > 0 } d) { info.Description = d; info.DescriptionFromBase = used = true; }
            if (info.Shots.Count == 0 && ParseShots(baseData) is { Count: > 0 } s) { info.Shots = s; info.ShotsFromBase = used = true; }
            if (info.Trailer is null && ParseTrailer(baseData, b) is { } t) { info.Trailer = t with { FromFullGame = true }; used = true; }
            info.Developer ??= baseData["developers"]?.AsArray().FirstOrDefault()?.ToString();
            var (br, bc) = Release(baseData);
            if (br is not null) { info.BaseReleased = br; info.BaseComingSoon = bc; used = true; }
            if (info.Released is null && br is not null) { info.Released = br; info.ComingSoon = bc; info.BaseReleased = null; }
            if (used) { info.BaseAppId = b; info.BaseName = baseData["name"]?.ToString(); }
        }
        info.News = ParseNews(ownNews);
        info.NewsAppId = appId;
        if (info.News.Count == 0 && baseId is int nb && nb != appId && ParseNews(baseNews) is { Count: > 0 } bn)
        {
            info.News = bn; info.NewsFromBase = true; info.NewsAppId = nb;
            if (info.BaseAppId is null) { info.BaseAppId = nb; info.BaseName = baseData?["name"]?.ToString(); }
        }
        info.Version = SteamStoreInfo.CurrentVersion;
        return info;
    }

    private static void Fill(SteamStoreInfo info, JsonObject d, bool fromBase)
    {
        info.Description = Text(d);
        info.Developer = d["developers"]?.AsArray().FirstOrDefault()?.ToString();
        (info.Released, info.ComingSoon) = Release(d);
        info.Shots = ParseShots(d);
        info.Trailer = ParseTrailer(d, info.AppId);
        _ = fromBase;
    }

    private static string? Text(JsonObject d)
    {
        var shortText = GameTitles.PlainText(d["short_description"]?.ToString(), 600);
        var about = GameTitles.PlainText(d["about_the_game"]?.ToString(), 2400);
        var t = about.Length > shortText.Length + 40 ? about : shortText;
        return t.Length > 0 ? t : null;
    }

    private static (string? Text, bool Coming) Release(JsonObject d)
    {
        var r = d["release_date"];
        var text = r?["date"]?.ToString();
        bool coming = r?["coming_soon"]?.GetValue<bool>() == true;
        return (string.IsNullOrWhiteSpace(text) ? null : text.Trim(), coming);
    }

    private static List<SteamStoreShot> ParseShots(JsonObject d)
    {
        var list = new List<SteamStoreShot>();
        foreach (var s in d["screenshots"]?.AsArray() ?? [])
        {
            if (s?["path_full"]?.ToString() is not { Length: > 0 } full || !full.StartsWith("https://", StringComparison.Ordinal)) continue;
            var m = SizeInName.Match(full);
            int w = m.Success ? int.Parse(m.Groups[1].Value) : 1920, h = m.Success ? int.Parse(m.Groups[2].Value) : 1080;
            list.Add(new SteamStoreShot(full, s?["path_thumbnail"]?.ToString(), w, h));
            if (list.Count >= 16) break;
        }
        return list;
    }

    private static SteamStoreTrailer? ParseTrailer(JsonObject d, int appId)
    {
        var movies = d["movies"]?.AsArray();
        var m = movies?.FirstOrDefault(x => x?["highlight"]?.GetValue<bool>() == true) ?? movies?.FirstOrDefault();
        if (m is null) return null;
        string? thumb = m["thumbnail"]?.ToString();
        string? hls = m["hls_h264"]?.ToString();
        return new SteamStoreTrailer(m["name"]?.ToString() is { Length: > 0 } n ? n : "Trailer", thumb?.StartsWith("https://", StringComparison.Ordinal) == true ? thumb : null,
            SteamStoreTrailer.PlayableUrl(hls) ? hls : null, $"https://store.steampowered.com/app/{appId}/");
    }

    private static List<SteamStoreNews> ParseNews(JsonNode? n)
    {
        var list = new List<SteamStoreNews>();
        foreach (var it in n?["appnews"]?["newsitems"]?.AsArray() ?? [])
        {
            var title = it?["title"]?.ToString();
            var url = it?["url"]?.ToString();
            if (string.IsNullOrWhiteSpace(title) || url?.StartsWith("https://", StringComparison.Ordinal) != true) continue;
            long ts = it?["date"]?.GetValue<long>() ?? 0;
            var body = it?["contents"]?.ToString();
            if (body is { Length: > 60000 }) body = body[..60000];
            list.Add(new SteamStoreNews(title.Trim(), url, DateTimeOffset.FromUnixTimeSeconds(ts).UtcDateTime, it?["feedlabel"]?.ToString(),
                string.IsNullOrWhiteSpace(body) ? null : body, it?["is_external_url"] is JsonValue ev && ev.TryGetValue<bool>(out var ext) && ext && it?["feedname"]?.ToString() != "steam_community_announcements",
                it?["author"]?.ToString() is { Length: > 0 } au ? au : null));
            if (list.Count >= 8) break;
        }
        return list;
    }
}

/// <summary>v1.58.1 reads (and caches) <see cref="SteamStoreInfo"/>: appdetails for the app, its full game when it is a demo, and the
/// game's Steam news. Cached per app in <c>cache\steam-store</c> (a day while the game is still coming, a week otherwise), so a
/// refresh or re-sync picks it up for entries that already exist.</summary>
public sealed class SteamStoreReader : IDisposable
{
    private readonly HttpClient _http;
    private readonly string _dir;
    public string StoreApi { get; init; } = "https://store.steampowered.com";
    public string WebApi { get; init; } = "https://api.steampowered.com";
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public SteamStoreReader(string cacheDir, HttpMessageHandler? handler = null)
    {
        _dir = cacheDir;
        _http = new HttpClient(handler ?? new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All, PooledConnectionLifetime = TimeSpan.FromMinutes(5) }, disposeHandler: true)
        { Timeout = TimeSpan.FromSeconds(20) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd(GameCatalog.UserAgent);
    }

    public void Dispose() => _http.Dispose();

    private string FileOf(int appId) => Path.Combine(_dir, $"{appId}.json");

    /// <summary>The cached answer (any age), or null.</summary>
    public SteamStoreInfo? Cached(int appId)
    {
        try { return File.Exists(FileOf(appId)) ? JsonSerializer.Deserialize<SteamStoreInfo>(File.ReadAllText(FileOf(appId)), Json) : null; }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    public static bool Fresh(SteamStoreInfo i, DateTime now) =>
        !i.NewsFailed && now - i.FetchedUtc < ((i.ComingSoon || i.BaseComingSoon) ? TimeSpan.FromDays(1) : TimeSpan.FromDays(7));

    /// <summary>The store's answer for <paramref name="appId"/> (with <paramref name="baseAppId"/>, the parent Steam's appinfo
    /// names, when the store itself doesn't). Cached when fresh unless <paramref name="force"/>; null when the store can't be reached.</summary>
    public async Task<SteamStoreInfo?> GetAsync(int appId, int? baseAppId, bool force = false, CancellationToken ct = default) =>
        (await GetWithStateAsync(appId, baseAppId, force, ct).ConfigureAwait(false)).Info;

    /// <summary>v1.62 the answer and whether this request failed (<c>Failed</c>: the store couldn't be reached or refused; <c>Info</c> is
    /// then the older cached answer, or null). A failure is never reported as an empty result.</summary>
    public async Task<(SteamStoreInfo? Info, bool Failed)> GetWithStateAsync(int appId, int? baseAppId, bool force = false, CancellationToken ct = default)
    {
        var have = Cached(appId);
        if (!force && have is not null && have.Version >= SteamStoreInfo.CurrentVersion && Fresh(have, DateTime.UtcNow) && (baseAppId is null || have.BaseAppId is not null || have.HasAnything)) return (have, false);
        try
        {
            var own = StoreData(await GetJson($"{StoreApi}/api/appdetails?appids={appId}&l=english", ct).ConfigureAwait(false), appId);
            if (own.Failed) return (have, true);
            int? parent = SteamStoreInfo.FullGameOf(own.Data) ?? (baseAppId is int b && b != appId ? b : null);
            JsonObject? baseData = null;
            if (parent is int p) baseData = StoreData(await GetJson($"{StoreApi}/api/appdetails?appids={p}&l=english", ct).ConfigureAwait(false), p).Data;
            // v1.62 the app's own news first (a demo has its own announcements sometimes); the full game's only when it has none
            var (ownNews, ownNewsFailed) = await NewsOf(appId, ct).ConfigureAwait(false);
            JsonNode? baseNews = null; bool baseNewsFailed = false;
            if (parent is int pn && NewsCount(ownNews) == 0) (baseNews, baseNewsFailed) = await NewsOf(pn, ct).ConfigureAwait(false);
            var info = SteamStoreInfo.Merge(appId, own.Data, parent, baseData, ownNews, baseNews);
            info.NewsFailed = info.News.Count == 0 && (ownNewsFailed || baseNewsFailed);
            try
            {
                Directory.CreateDirectory(_dir);
                var tmp = FileOf(appId) + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(info, Json));
                File.Move(tmp, FileOf(appId), overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn($"Steam store: cache for {appId} not written ({ex.Message})"); }
            Log.Info($"Steam store: {appId} ({info.Type ?? "?"}) description {(info.Description is null ? "none" : info.DescriptionFromBase ? "from the full game" : "own")}, {info.Shots.Count} screenshot(s){(info.ShotsFromBase ? " from the full game" : "")}, trailer {(info.Trailer is null ? "none" : info.Trailer.FromFullGame ? "from the full game" : "own")}, {info.News.Count} news{(info.NewsFromBase ? " from the full game" : "")}{(info.NewsFailed ? " (news request failed)" : "")}{(info.BaseAppId is int ba ? $", full game {ba}" : "")}; {info.ReleaseLine() ?? "no date"}");
            return (info, false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException or FormatException)
        {
            Log.Warn($"Steam store: {appId} unavailable ({ex.GetType().Name}: {ex.Message})");
            return (have, true);
        }
    }

    /// <summary>v1.62 Quick Search: Steam's store search by title (apps only, in the store's order), or null when the store couldn't be
    /// reached (never "no results"). <c>Tiny</c> is the store's small capsule when it is on a Steam image host.</summary>
    public async Task<List<SteamSearchHit>?> SearchAsync(string term, CancellationToken ct = default)
    {
        try
        {
            var d = await GetJson($"{StoreApi}/api/storesearch/?term={Uri.EscapeDataString(term)}&l=english&cc=US", ct).ConfigureAwait(false);
            if (d is null) return null;
            var list = new List<SteamSearchHit>();
            foreach (var i in d["items"]?.AsArray() ?? [])
            {
                if (i?["id"] is not JsonValue iv || !iv.TryGetValue<int>(out int id) || id <= 0 || i["name"]?.ToString() is not { Length: > 0 } name) continue;
                if (i["type"]?.ToString() is { } t && t != "app") continue;
                var tiny = i["tiny_image"]?.ToString();
                list.Add(new SteamSearchHit(id, name.Trim(), ImageHosts.Allowed(tiny) ? tiny : null));
            }
            return list;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidOperationException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            Log.Warn($"Steam store: search '{term}' unavailable ({ex.GetType().Name})");
            return null;
        }
    }

    private static int NewsCount(JsonNode? n) => n?["appnews"]?["newsitems"]?.AsArray().Count ?? 0;

    private async Task<(JsonNode? News, bool Failed)> NewsOf(int app, CancellationToken ct)
    {
        try
        {
            var n = await GetJson($"{WebApi}/ISteamNews/GetNewsForApp/v2/?appid={app}&count=8&maxlength=0&format=json", ct).ConfigureAwait(false);
            return (n, n is null);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            Log.Warn($"Steam store: news of {app} unavailable ({ex.GetType().Name})");
            return (null, true);
        }
    }

    // ---------- v1.64 Steam's user tags (Add from Steam's Visual Novels filter) ----------

    /// <summary>Steam's "Visual Novel" tag id (IStoreService/GetTagList).</summary>
    public const int VisualNovelTag = 3799;
    private const int TagBatch = 100, TagCount = 20;
    private static readonly TimeSpan TagMaxAge = TimeSpan.FromDays(30), TagMissRetry = TimeSpan.FromDays(7);
    private readonly object _tagGate = new();
    private Dictionary<int, (int[]? Tags, DateTime At)>? _tags;
    private string TagFile => Path.Combine(_dir, "tags.json");

    private Dictionary<int, (int[]? Tags, DateTime At)> TagCache()
    {
        lock (_tagGate)
        {
            if (_tags is not null) return _tags;
            _tags = new();
            try
            {
                if (File.Exists(TagFile) && JsonNode.Parse(File.ReadAllText(TagFile))?["apps"] is JsonObject apps)
                    foreach (var (k, v) in apps)
                        if (int.TryParse(k, out int id) && v is JsonObject o && DateTime.TryParse(o["f"]?.ToString(), null, System.Globalization.DateTimeStyles.RoundtripKind, out var at))
                            _tags[id] = (o["t"] is JsonArray t ? t.Select(x => (int)x!).ToArray() : null, at);
            }
            catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException or FormatException) { Log.Warn($"Steam tags: cache unreadable ({ex.GetType().Name}); starting empty"); }
            return _tags;
        }
    }

    /// <summary>From the cache only: true / false when the app's tags are known (it has / lacks Visual Novel), null when unknown
    /// (never asked, not on the store, or Steam couldn't be reached).</summary>
    public bool? IsVisualNovel(int appId)
    {
        var c = TagCache();
        lock (_tagGate) return c.TryGetValue(appId, out var r) && r.Tags is { } t ? t.Contains(VisualNovelTag) : null;
    }

    /// <summary>The apps whose tags are unknown or stale (a miss is asked again after a week).</summary>
    public List<int> TagsWanted(IEnumerable<int> appIds)
    {
        var c = TagCache(); var now = DateTime.UtcNow;
        lock (_tagGate) return appIds.Where(id => id > 0).Distinct().Where(id => !c.TryGetValue(id, out var r) || now - r.At > (r.Tags is null ? TagMissRetry : TagMaxAge)).ToList();
    }

    /// <summary>Asks Steam (IStoreBrowseService/GetItems, no key) for the apps' top tags, <see cref="TagBatch"/> per request, and caches
    /// the answers (cache\steam-store	ags.json). <paramref name="progress"/> after each batch. Returns how many apps got tags.</summary>
    public async Task<int> FetchTagsAsync(IReadOnlyList<int> appIds, CancellationToken ct, Action<int>? progress = null)
    {
        int got = 0;
        for (int i = 0; i < appIds.Count; i += TagBatch)
        {
            var batch = appIds.Skip(i).Take(TagBatch).ToList();
            var input = "{\"ids\":[" + string.Join(",", batch.Select(a => "{\"appid\":" + a + "}")) + "],\"context\":{\"language\":\"english\",\"country_code\":\"US\"},\"data_request\":{\"include_tag_count\":" + TagCount + "}}";
            JsonNode? d;
            try { d = await GetJson($"{WebApi}/IStoreBrowseService/GetItems/v1?input_json={Uri.EscapeDataString(input)}", ct).ConfigureAwait(false); }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException && !ct.IsCancellationRequested) { Log.Warn($"Steam tags: batch of {batch.Count} failed ({ex.GetType().Name})"); break; }
            if (d is null) break;
            var parsed = ParseTags(d);
            var c = TagCache(); var now = DateTime.UtcNow;
            lock (_tagGate)
                foreach (var a in batch) c[a] = (parsed.TryGetValue(a, out var t) ? t : null, now); // not in the answer: not on the store (unknown)
            got += batch.Count(parsed.ContainsKey);
            progress?.Invoke(got);
        }
        SaveTags();
        return got;
    }

    /// <summary>Each store item's tag ids from one GetItems answer (tested with the live answer for 1144300 / 108600 / 668360).</summary>
    public static Dictionary<int, int[]> ParseTags(JsonNode answer)
    {
        var r = new Dictionary<int, int[]>();
        foreach (var it in answer["response"]?["store_items"]?.AsArray() ?? [])
        {
            if (it?["appid"] is not JsonNode an || !int.TryParse(an.ToString(), out int app) || it["success"] is JsonNode sn && sn.ToString() != "1") continue;
            var ids = it["tagids"]?.AsArray().Select(x => int.TryParse(x?.ToString(), out int v) ? v : 0).Where(v => v > 0).ToArray()
                ?? it["tags"]?.AsArray().Select(x => int.TryParse(x?["tagid"]?.ToString(), out int v) ? v : 0).Where(v => v > 0).ToArray();
            if (ids is not null) r[app] = ids;
        }
        return r;
    }

    private void SaveTags()
    {
        try
        {
            var apps = new JsonObject();
            lock (_tagGate)
                foreach (var (id, (tags, at)) in TagCache())
                    apps[id.ToString()] = new JsonObject { ["t"] = tags is null ? null : new JsonArray(tags.Select(x => (JsonNode)x).ToArray()), ["f"] = at.ToString("o") };
            Directory.CreateDirectory(_dir);
            var tmp = TagFile + ".tmp";
            File.WriteAllText(tmp, new JsonObject { ["v"] = 1, ["apps"] = apps }.ToJsonString());
            File.Move(tmp, TagFile, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn($"Steam tags: cache not saved ({ex.GetType().Name})"); }
    }

    private static (JsonObject? Data, bool Failed) StoreData(JsonNode? d, int appId) => d is null ? (null, true) : (SteamStoreInfo.Data(d, appId), false);

    private async Task<JsonNode?> GetJson(string url, CancellationToken ct)
    {
        using var r = await _http.GetAsync(url, ct).ConfigureAwait(false);
        if (!r.IsSuccessStatusCode) { Log.Warn($"Steam store: {(int)r.StatusCode} from {new Uri(url).Host}"); return null; }
        return JsonNode.Parse(await r.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
    }
}
