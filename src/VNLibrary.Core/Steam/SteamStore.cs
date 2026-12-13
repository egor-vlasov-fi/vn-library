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
    public const int CurrentVersion = 2;

    public string StoreUrl => $"https://store.steampowered.com/app/{BaseAppId ?? AppId}/";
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

    public static SteamStoreInfo Merge(int appId, JsonObject? own, int? baseId, JsonObject? baseData, JsonNode? news)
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
        info.News = ParseNews(news);
        info.Version = SteamStoreInfo.CurrentVersion;
        if (info.News.Count > 0 && baseId is int nb && info.BaseAppId is null) { info.BaseAppId = nb; info.BaseName = baseData?["name"]?.ToString(); }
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
        now - i.FetchedUtc < ((i.ComingSoon || i.BaseComingSoon) ? TimeSpan.FromDays(1) : TimeSpan.FromDays(7));

    /// <summary>The store's answer for <paramref name="appId"/> (with <paramref name="baseAppId"/>, the parent Steam's appinfo
    /// names, when the store itself doesn't). Cached when fresh unless <paramref name="force"/>; null when the store can't be reached.</summary>
    public async Task<SteamStoreInfo?> GetAsync(int appId, int? baseAppId, bool force = false, CancellationToken ct = default)
    {
        var have = Cached(appId);
        if (!force && have is not null && have.Version >= SteamStoreInfo.CurrentVersion && Fresh(have, DateTime.UtcNow) && (baseAppId is null || have.BaseAppId is not null || have.HasAnything)) return have;
        try
        {
            var own = StoreData(await GetJson($"{StoreApi}/api/appdetails?appids={appId}&l=english", ct).ConfigureAwait(false), appId);
            if (own.Failed) return have;
            int? parent = SteamStoreInfo.FullGameOf(own.Data) ?? (baseAppId is int b && b != appId ? b : null);
            JsonObject? baseData = null;
            if (parent is int p) baseData = StoreData(await GetJson($"{StoreApi}/api/appdetails?appids={p}&l=english", ct).ConfigureAwait(false), p).Data;
            var news = await GetJson($"{WebApi}/ISteamNews/GetNewsForApp/v2/?appid={parent ?? appId}&count=8&maxlength=0&format=json", ct).ConfigureAwait(false);
            var info = SteamStoreInfo.Merge(appId, own.Data, parent, baseData, news);
            try
            {
                Directory.CreateDirectory(_dir);
                var tmp = FileOf(appId) + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(info, Json));
                File.Move(tmp, FileOf(appId), overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn($"Steam store: cache for {appId} not written ({ex.Message})"); }
            Log.Info($"Steam store: {appId} ({info.Type ?? "?"}) description {(info.Description is null ? "none" : info.DescriptionFromBase ? "from the full game" : "own")}, {info.Shots.Count} screenshot(s){(info.ShotsFromBase ? " from the full game" : "")}, trailer {(info.Trailer is null ? "none" : "yes")}, {info.News.Count} news{(info.BaseAppId is int ba ? $", full game {ba}" : "")}; {info.ReleaseLine() ?? "no date"}");
            return info;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException or FormatException)
        {
            Log.Warn($"Steam store: {appId} unavailable ({ex.GetType().Name}: {ex.Message})");
            return have;
        }
    }

    private static (JsonObject? Data, bool Failed) StoreData(JsonNode? d, int appId) => d is null ? (null, true) : (SteamStoreInfo.Data(d, appId), false);

    private async Task<JsonNode?> GetJson(string url, CancellationToken ct)
    {
        using var r = await _http.GetAsync(url, ct).ConfigureAwait(false);
        if (!r.IsSuccessStatusCode) { Log.Warn($"Steam store: {(int)r.StatusCode} from {new Uri(url).Host}"); return null; }
        return JsonNode.Parse(await r.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
    }
}
