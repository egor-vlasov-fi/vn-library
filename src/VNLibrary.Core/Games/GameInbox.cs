using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using VNLibrary.Core.Inbox;
using VNLibrary.Core.Models;

namespace VNLibrary.Core.Games;

/// <summary>v1.45 one Game Shelf change from the phone (GET /v1/games/ops): "add" or "remove" for Want to play.</summary>
public sealed record GameInboxOp(long Id, string Action, string GameId, string? Title, int? Year, string? Cover, string? Note, string? CreatedUtc);

/// <summary>
/// v1.45 Game Shelf's side of the phone inbox: its own endpoints (/v1/games/...), so the VN sync and launchers before 1.45 never meet a
/// game. A service older than 1.45 answers 404: the calls return null / false and nothing else happens.
/// </summary>
public sealed class GameInboxApi : IDisposable
{
    private readonly HttpClient _http;

    public GameInboxApi(InboxConnection c, HttpMessageHandler? handler = null)
    {
        _http = handler is null ? new HttpClient() : new HttpClient(handler);
        _http.BaseAddress = new Uri(c.Url.TrimEnd('/') + "/");
        _http.Timeout = TimeSpan.FromSeconds(20);
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", c.Token);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("VNLibrary-GameShelf/1");
    }

    private static bool Missing(HttpResponseMessage r) =>
        r.StatusCode is System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.MethodNotAllowed or System.Net.HttpStatusCode.NotImplemented;

    private static void Ensure(HttpResponseMessage r)
    {
        if (!r.IsSuccessStatusCode) throw new HttpRequestException($"the inbox answered {(int)r.StatusCode}", null, r.StatusCode);
    }

    /// <summary>Game operations waiting (from /v1/health), or null when the service doesn't know Game Shelf.</summary>
    public async Task<int?> WaitingAsync(CancellationToken ct)
    {
        using var r = await _http.GetAsync("v1/health", ct);
        Ensure(r);
        var n = JsonNode.Parse(await r.Content.ReadAsStringAsync(ct));
        return n?["gameOps"]?.GetValue<int>();
    }

    public async Task<List<GameInboxOp>?> OpsAsync(CancellationToken ct)
    {
        using var r = await _http.GetAsync("v1/games/ops", ct);
        if (Missing(r)) return null;
        Ensure(r);
        var node = JsonNode.Parse(await r.Content.ReadAsStringAsync(ct));
        return (node?["ops"] as JsonArray ?? []).OfType<JsonObject>().Select(o => new GameInboxOp(
            o["id"]!.GetValue<long>(), (string?)o["action"] ?? "", (string?)o["gameId"] ?? "", (string?)o["title"],
            o["info"]?["year"] is JsonValue y && y.TryGetValue<int>(out var yi) ? yi : null, (string?)o["info"]?["cover"], (string?)o["info"]?["note"],
            (string?)o["createdUtc"])).ToList();
    }

    public async Task AckAsync(long id, string result, string? note, CancellationToken ct)
    {
        var body = new JsonObject { ["result"] = result, ["note"] = note };
        using var r = await _http.PostAsync($"v1/games/ops/{id}/ack", new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"), ct);
        Ensure(r);
    }

    public async Task<bool> PutWantAsync(JsonObject snapshot, CancellationToken ct)
    {
        using var r = await _http.PutAsync("v1/games/want", new StringContent(snapshot.ToJsonString(), Encoding.UTF8, "application/json"), ct);
        if (Missing(r)) return false;
        Ensure(r);
        return true;
    }

    public void Dispose() => _http.Dispose();
}

/// <summary>v1.45 pure rules for the phone's Game Shelf changes (tested).</summary>
public static class GameInboxRules
{
    /// <summary>
    /// Applies one phone operation to Want to play. Returns the ack: "applied" (changed), "present" (an add that was already there),
    /// "absent" (a removal of something not there), or "failed" with a note (not a game id this version understands).
    /// A removal never touches a library game: only the saved Want to play item goes.
    /// </summary>
    /// v1.47: an add of a game Game Shelf already has (matched library game, by any of its ids or by title and year) or that Want to
    /// play already holds under another id is "present": nothing is added twice. <paramref name="library"/> gives the matched library
    /// games and their titles.
    public static (string Result, string? Note) Apply(GameInboxOp op, List<GameWantItem> want, DateTime nowUtc,
        IReadOnlyCollection<(GameEntryMeta Meta, string Title)>? library = null)
    {
        var id = GameIds.Normalize(op.GameId);
        if (id is null) return ("failed", "Not a game this VN Library understands");
        switch (op.Action)
        {
            case "add" when library is not null && GameShelfRules.LibraryGameFor(id, [], op.Title, op.Year, library.Select(l => l.Meta)) is { } has:
                return ("present", $"Already in Game Shelf as \"{library.First(l => l.Meta == has).Title}\"");
            case "add" when GameShelfRules.WantFor(id, [], op.Title, op.Year, want) is { } same && same.Id != id:
                return ("present", $"Already on Want to play as \"{same.Title}\"");
            case "add":
                var item = new GameWantItem
                {
                    Id = id, Title = string.IsNullOrWhiteSpace(op.Title) ? id : op.Title!.Trim(), Year = op.Year, Note = op.Note,
                    CoverUrl = op.Cover, Origin = "phone", SavedUtc = nowUtc,
                };
                return GameShelfRules.AddWant(want, item) ? ("applied", null) : ("present", null);
            case "remove":
                return want.RemoveAll(w => w.Id == id) > 0 ? ("applied", null) : ("absent", null);
            default:
                return ("failed", $"Unknown change '{op.Action}'");
        }
    }

    /// <summary>What the phone may know of Want to play: id, title, year, cover address, note, installed or not, saved date.
    /// Never a path, argument or setting.</summary>
    public static JsonObject Snapshot(IEnumerable<GameWantItem> want, Func<GameWantItem, bool> installed, DateTime nowUtc,
        IEnumerable<(GameEntryMeta Meta, string Title)>? library = null) => new()
    {
        // v1.47 matched library games by catalog id (no paths, no settings), so the phone shows them as "In Game Shelf" and never adds
        // them a second time. Omitted when null (the service then keeps the list it has).
        ["library"] = library is null ? null : new JsonArray(library.Where(l => l.Meta.CatalogId is not null).Select(l => (JsonNode)new JsonObject
        {
            ["gameId"] = GameIds.Normalize(l.Meta.CatalogId), ["also"] = new JsonArray(l.Meta.AlsoIds.Select(a => (JsonNode?)JsonValue.Create(a)).ToArray()),
            ["title"] = l.Meta.CatalogTitle ?? l.Title, ["year"] = l.Meta.Year,
        }).ToArray()),
        ["generatedUtc"] = nowUtc.ToString("yyyy-MM-ddTHH:mm:ss.fffZ"),
        ["items"] = new JsonArray(want.Select(w => (JsonNode)new JsonObject
        {
            ["gameId"] = w.Id, ["title"] = w.Title, ["year"] = w.Year,
            ["coverUrl"] = w.CoverUrl is { } u && u.StartsWith("https://", StringComparison.Ordinal) ? u : null,
            ["note"] = w.Note is { Length: > 200 } n ? n[..200] : w.Note, ["installed"] = installed(w),
            ["addedUtc"] = w.SavedUtc.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ"),
        }).ToArray()),
    };
}
