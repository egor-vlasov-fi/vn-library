using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace VNLibrary.Core.Models;

/// <summary>v1.50 the smallest original a background search accepts.</summary>
public enum BgSize { P1440 = 0, P2160 = 1 }

public enum BgSource { Wallhaven = 0, Danbooru = 1 }

/// <summary>One search result: a thumbnail to show, the original (downloaded only to preview or apply) and where it comes from.</summary>
public sealed record BgHit(BgSource Source, string Id, string ThumbUrl, string OriginalUrl, string PageUrl, int Width, int Height, string? Credit)
{
    public string Dimensions => $"{Width}×{Height}";
    public string SourceName => Source == BgSource.Wallhaven ? "wallhaven.cc" : "danbooru.donmai.us";
}

/// <summary>State: "ok", "none" (no matches), "offline", "rate_limited", "error". <see cref="More"/>: another page exists.</summary>
public sealed record BgSearchResult(string State, IReadOnlyList<BgHit> Hits, bool More, string? Tag = null)
{
    public static BgSearchResult Fail(string state) => new(state, [], false);
}

/// <summary>
/// v1.50 "Find a background…": pure rules (tested) for the two documented APIs. Wallhaven (wallhaven.cc/help/api): SFW only
/// (purity=100), landscape, <c>atleast</c> = the size on the original file; results carry the original's dimensions. Danbooru
/// (danbooru.donmai.us/wiki_pages/help:api): the title's copyright tag (tags.json, category 3), then posts with <c>rating:g</c>
/// (General only); anonymous searches allow two tags, so the size is checked here on each post's original width and height.
/// Wide 16:9 results come first; nothing narrower than square is offered.
/// </summary>
public static class BackgroundSearchRules
{
    public static (int W, int H) Min(BgSize s) => s == BgSize.P2160 ? (3840, 2160) : (2560, 1440);
    public static string SizeName(BgSize s) => s == BgSize.P2160 ? "4K or larger" : "1440p or larger";

    public static bool Fits(int w, int h, BgSize s) { var (mw, mh) = Min(s); return w >= mw && h >= mh && w >= h; }

    /// <summary>16:9 (and 16:10) first, then the rest in the source's own order.</summary>
    public static List<BgHit> Order(IEnumerable<BgHit> hits) =>
        hits.Select((h, i) => (h, i)).OrderBy(x => Math.Abs((double)x.h.Width / x.h.Height - 16.0 / 9) < 0.12 ? 0 : 1).ThenBy(x => x.i).Select(x => x.h).ToList();

    public static string WallhavenQuery(string apiBase, string q, BgSize s, int page) =>
        $"{apiBase.TrimEnd('/')}/search?q={Uri.EscapeDataString(q.Trim())}&categories=111&purity=100&atleast={Min(s).W}x{Min(s).H}&ratios=landscape&sorting=relevance&page={Math.Max(1, page)}";

    public static BgSearchResult ParseWallhaven(JsonNode? d, BgSize s)
    {
        if (d?["data"] is not JsonArray arr) return BgSearchResult.Fail("error");
        var hits = new List<BgHit>();
        foreach (var x in arr)
        {
            if (x is null) continue;
            if (!string.Equals(x["purity"]?.ToString(), "sfw", StringComparison.OrdinalIgnoreCase)) continue; // asked for SFW only; never trusted blindly
            int w = Int(x["dimension_x"]), h = Int(x["dimension_y"]);
            string? path = x["path"]?.ToString(), thumb = x["thumbs"]?["small"]?.ToString() ?? x["thumbs"]?["large"]?.ToString(), page = x["url"]?.ToString();
            if (!Fits(w, h, s) || !Https(path) || !Https(thumb) || !Https(page)) continue;
            hits.Add(new BgHit(BgSource.Wallhaven, x["id"]?.ToString() ?? path!, thumb!, path!, page!, w, h, Https(x["source"]?.ToString()) ? x["source"]!.ToString() : null));
        }
        int cur = Int(d["meta"]?["current_page"]), last = Int(d["meta"]?["last_page"]);
        return new BgSearchResult(hits.Count == 0 && cur <= 1 ? "none" : "ok", Order(hits), last > cur);
    }

    /// <summary>A Danbooru tag from a title: "Sakura no Uta" → "sakura_no_uta" (used to look up the copyright tag).</summary>
    public static string TagWords(string title)
    {
        var t = ImageSearch.ShortTitle(title).ToLowerInvariant();
        t = Regex.Replace(t, @"[^\p{L}\p{N}]+", "_").Trim('_');
        return t;
    }

    public static string DanbooruTagsQuery(string apiBase, string title) =>
        $"{apiBase.TrimEnd('/')}/tags.json?search[name_matches]={Uri.EscapeDataString("*" + TagWords(title).Replace('_', '*') + "*")}&search[category]=3&search[hide_empty]=yes&search[order]=count&limit=10"; // words in order: "tsui_no_sora_(remake)" too

    /// <summary>The copyright tag for the title: an exact name first, else the most used one containing the words.</summary>
    public static string? PickTag(JsonNode? d, string title)
    {
        if (d is not JsonArray arr) return null;
        var words = TagWords(title);
        var tags = arr.Where(t => t is not null && Int(t["category"]) == 3 && t["is_deprecated"]?.GetValue<bool>() != true)
            .Select(t => (Name: t!["name"]?.ToString() ?? "", Count: Int(t["post_count"]))).Where(t => t.Name.Length > 0 && t.Count > 0).ToList();
        static string Plain(string n) => Regex.Replace(n, "[^a-z0-9]+", "");
        return tags.FirstOrDefault(t => t.Name == words).Name ?? tags.FirstOrDefault(t => Plain(t.Name) == Plain(words)).Name
            ?? tags.OrderByDescending(t => t.Count).FirstOrDefault().Name;
    }

    public static string DanbooruPostsQuery(string apiBase, string tag, int page) =>
        $"{apiBase.TrimEnd('/')}/posts.json?tags={Uri.EscapeDataString(tag + " rating:g")}&limit=100&page={Math.Max(1, page)}";

    public static BgSearchResult ParseDanbooru(JsonNode? d, BgSize s, string tag)
    {
        if (d is not JsonArray arr) return BgSearchResult.Fail("error");
        var hits = new List<BgHit>();
        foreach (var p in arr)
        {
            if (p is null || p["rating"]?.ToString() != "g") continue; // General only, checked on every post
            int w = Int(p["image_width"]), h = Int(p["image_height"]);
            string? file = p["file_url"]?.ToString(), thumb = p["preview_file_url"]?.ToString() ?? p["large_file_url"]?.ToString();
            if (!Fits(w, h, s) || !Https(file) || !Https(thumb)) continue;
            string id = p["id"]?.ToString() ?? "";
            hits.Add(new BgHit(BgSource.Danbooru, id, thumb!, file!, $"https://danbooru.donmai.us/posts/{id}", w, h, Https(p["source"]?.ToString()) ? p["source"]!.ToString() : null));
        }
        return new BgSearchResult(hits.Count == 0 ? "none" : "ok", Order(hits), arr.Count >= 100, tag);
    }

    /// <summary>The browser search (Pinterest) the user can open themselves: never fetched by the launcher.</summary>
    public static string PinterestUrl(string title) => "https://www.pinterest.com/search/pins/?q=" + Uri.EscapeDataString(ImageSearch.Query(title));

    private static bool Https(string? u) => u is not null && u.Length < 600
        && (u.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || u.StartsWith("http://127.0.0.1:", StringComparison.Ordinal)); // the local stand-in in tests
    private static int Int(JsonNode? n) { try { return n is null ? 0 : n.GetValue<int>(); } catch (Exception e) when (e is InvalidOperationException or FormatException) { return int.TryParse(n?.ToString(), out var v) ? v : 0; } }
}

/// <summary>
/// v1.50 the background search's network side. Only called on an explicit search; thumbnails are fetched into memory for the grid,
/// originals only for a preview or Apply. Base addresses can be pointed at a local stand-in (VNLIBRARY_DEBUG_WALLHAVEN_API,
/// VNLIBRARY_DEBUG_DANBOORU_API) for tests. A 429 is "rate_limited"; no connection is "offline"; neither blocks the UI.
/// </summary>
public sealed class BackgroundSearchClient
{
    private readonly HttpClient _http;
    public string WallhavenApi { get; }
    public string DanbooruApi { get; }

    public BackgroundSearchClient(string? wallhavenApi = null, string? danbooruApi = null, HttpClient? http = null)
    {
        WallhavenApi = wallhavenApi ?? "https://wallhaven.cc/api/v1";
        DanbooruApi = danbooruApi ?? "https://danbooru.donmai.us";
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        if (http is null) _http.DefaultRequestHeaders.UserAgent.ParseAdd("VNLibrary/1.50 (local game launcher)");
    }

    public async Task<BgSearchResult> SearchAsync(BgSource src, string query, BgSize size, int page, string? knownTag, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(query)) return BgSearchResult.Fail("none");
        try
        {
            if (src == BgSource.Wallhaven)
                return BackgroundSearchRules.ParseWallhaven(await Get(BackgroundSearchRules.WallhavenQuery(WallhavenApi, query, size, page), ct).ConfigureAwait(false), size);
            var tag = knownTag ?? BackgroundSearchRules.PickTag(await Get(BackgroundSearchRules.DanbooruTagsQuery(DanbooruApi, query), ct).ConfigureAwait(false), query);
            if (tag is null) return BgSearchResult.Fail("none");
            return BackgroundSearchRules.ParseDanbooru(await Get(BackgroundSearchRules.DanbooruPostsQuery(DanbooruApi, tag, page), ct).ConfigureAwait(false), size, tag);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Limited) { Log.Info($"Background search ({src}): rate limited"); return BgSearchResult.Fail("rate_limited"); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Log.Info($"Background search ({src}): no connection ({ex.GetType().Name})");
            return BgSearchResult.Fail("offline");
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            Log.Warn($"Background search ({src}): unreadable answer ({ex.Message})");
            return BgSearchResult.Fail("error");
        }
    }

    public async Task<byte[]?> BytesAsync(string url, long maxBytes, CancellationToken ct)
    {
        try
        {
            using var r = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!r.IsSuccessStatusCode || r.Content.Headers.ContentLength > maxBytes) return null;
            var b = await r.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            return b.Length > maxBytes ? null : b;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { return null; }
    }

    private sealed class Limited : Exception;

    private async Task<JsonNode?> Get(string url, CancellationToken ct)
    {
        using var r = await _http.GetAsync(url, ct).ConfigureAwait(false);
        if (r.StatusCode == (HttpStatusCode)429) throw new Limited();
        if (!r.IsSuccessStatusCode) throw new HttpRequestException($"HTTP {(int)r.StatusCode}");
        return JsonNode.Parse(await r.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
    }
}
