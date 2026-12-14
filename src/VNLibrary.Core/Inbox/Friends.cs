using System.Text.Json.Nodes;

namespace VNLibrary.Core.Inbox;

/// <summary>v1.60 a person as the service shows them to others: name, username and a photo address (or none: initials).</summary>
public sealed record FriendPerson(long Id, string Name, string? Handle, string? Avatar)
{
    public static FriendPerson From(JsonObject? o) => new((long?)o?["id"] ?? 0, (string?)o?["name"] ?? "Friend", (string?)o?["handle"], (string?)o?["avatar"]);
    public string Initials => string.Concat(Name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(w => char.ToUpperInvariant(w[0]))) is { Length: > 0 } i ? i : "?";
    public string HandleText => Handle is { Length: > 0 } h ? "@" + h : "";
}

public sealed record FriendRequest(long Id, FriendPerson Person, bool Incoming);

/// <summary>A running title on a friend's profile (public catalog fields only).</summary>
public sealed record LiveTitle(string Title, string Shelf, string? VnId, string? GameId, string? Cover)
{
    public static LiveTitle From(JsonObject o) => new((string?)o["title"] ?? "", (string?)o["shelf"] ?? "vn", (string?)o["vnId"], (string?)o["gameId"], (string?)o["cover"]);
}

public sealed record ShelfStats(int Titles, int Finished, int PlayMinutes)
{
    public static ShelfStats? From(JsonNode? n) => n is JsonObject o ? new((int?)o["titles"] ?? 0, (int?)o["finished"] ?? 0, (int?)o["playMinutes"] ?? 0) : null;
    public string PlayText => PlayMinutes >= 60 ? $"{PlayMinutes / 60:N0} h" : $"{PlayMinutes} min";
}

public sealed record FriendProfile(FriendPerson Person, bool StatsShared, bool StatusShared, bool Synced, ShelfStats? Vn, ShelfStats? Games, IReadOnlyList<LiveTitle> Live)
{
    public static FriendProfile From(JsonObject o) => new(FriendPerson.From(o), (bool?)o["statsShared"] ?? false, (bool?)o["statusShared"] ?? false, (bool?)o["synced"] ?? false,
        ShelfStats.From(o["stats"]?["vn"]), ShelfStats.From(o["stats"]?["games"]), (o["live"] as JsonArray ?? []).OfType<JsonObject>().Select(LiveTitle.From).ToList());
}

public sealed record FriendsState(string? Handle, IReadOnlyList<FriendPerson> Friends, IReadOnlyList<FriendRequest> Requests, bool ShareStats, bool ShareStatus)
{
    public static FriendsState From(JsonObject o)
    {
        var req = new List<FriendRequest>();
        foreach (var r in (o["requests"]?["incoming"] as JsonArray ?? []).OfType<JsonObject>()) req.Add(new((long?)r["id"] ?? 0, FriendPerson.From(r["person"] as JsonObject), true));
        foreach (var r in (o["requests"]?["outgoing"] as JsonArray ?? []).OfType<JsonObject>()) req.Add(new((long?)r["id"] ?? 0, FriendPerson.From(r["person"] as JsonObject), false));
        return new((string?)o["handle"], (o["friends"] as JsonArray ?? []).OfType<JsonObject>().Select(FriendPerson.From).ToList(), req,
            (bool?)o["privacy"]?["shareStats"] ?? false, (bool?)o["privacy"]?["shareStatus"] ?? false);
    }
}

/// <summary>
/// v1.60 the launcher's Friends calls (the paired account, its own token): the same endpoints and rules as the Mini App. Answers
/// carry the service's own wording on failure (<see cref="FriendsException"/>); a service before 1.60 answers 404 (<see cref="Unsupported"/>).
/// </summary>
public sealed class FriendsClient(Func<InboxHttpApi?> api)
{
    public bool Unsupported { get; private set; }

    private async Task<JsonObject> Call(HttpMethod m, string path, JsonObject? body = null, CancellationToken ct = default)
    {
        using var a = api() ?? throw new FriendsException("Connect Add from phone first (Settings › Add from phone): friends live on your VN Inbox.");
        var (status, obj) = await a.SendJsonAsync(m, path, body, ct).ConfigureAwait(false);
        if (status == 404 && path == "v1/friends") { Unsupported = true; throw new FriendsException("Your VN Inbox is older and has no friends yet (update it to 1.60)."); }
        if (status is < 200 or > 299) throw new FriendsException((string?)obj?["error"] ?? $"The inbox answered {status}.", (string?)obj?["state"]);
        return obj ?? new JsonObject();
    }

    public async Task<FriendsState> StateAsync(CancellationToken ct = default) => FriendsState.From(await Call(HttpMethod.Get, "v1/friends", ct: ct));
    public async Task<FriendProfile> ProfileAsync(long id, CancellationToken ct = default) => FriendProfile.From(await Call(HttpMethod.Get, $"v1/friends/{id}/profile", ct: ct));

    /// <summary>(person or null, relation: none | friends | outgoing | incoming | self).</summary>
    public async Task<(FriendPerson? Person, string Relation)> LookupAsync(string handle, CancellationToken ct = default)
    {
        var o = await Call(HttpMethod.Get, "v1/users/lookup?handle=" + Uri.EscapeDataString(handle.Trim().TrimStart('@')), ct: ct);
        return (bool?)o["found"] == true ? (FriendPerson.From(o["person"] as JsonObject), (string?)o["relation"] ?? "none") : (null, "none");
    }

    /// <summary>"sent" | "already_sent" | "accepted".</summary>
    public async Task<string> RequestAsync(string handle, CancellationToken ct = default) =>
        (string?)(await Call(HttpMethod.Post, "v1/friends/request", new JsonObject { ["handle"] = handle.Trim().TrimStart('@') }, ct))["result"] ?? "sent";

    public async Task<string> AnswerAsync(long requestId, string action, CancellationToken ct = default) =>
        (string?)(await Call(HttpMethod.Post, $"v1/friends/requests/{requestId}/{action}", new JsonObject(), ct))["result"] ?? action;

    /// <summary>A single-use friend link (t.me), the existing sharing path.</summary>
    public async Task<string?> LinkAsync(CancellationToken ct = default)
    {
        var o = await Call(HttpMethod.Post, "v1/friends/link", new JsonObject(), ct);
        return (string?)o["link"] ?? (string?)o["appLink"] ?? (string?)o["webLink"];
    }
}

public sealed class FriendsException(string message, string? state = null) : Exception(message)
{
    public string? State { get; } = state;
}

/// <summary>v1.60 a keyboard shortcut written as "Ctrl+Shift+F": Win32 RegisterHotKey modifiers and virtual key. Plain keys and
/// Shift+Tab (Steam's overlay) are refused.</summary>
public readonly record struct HotKey(uint Modifiers, uint Key, string Text)
{
    public const uint Alt = 1, Ctrl = 2, Shift = 4, Win = 8;

    public static HotKey? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        uint mods = 0, key = 0;
        foreach (var raw in text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (raw.ToLowerInvariant())
            {
                case "ctrl" or "control": mods |= Ctrl; continue;
                case "shift": mods |= Shift; continue;
                case "alt": mods |= Alt; continue;
                case "win": mods |= Win; continue;
            }
            if (key != 0) return null;
            var k = raw.ToUpperInvariant();
            if (k.Length == 1 && char.IsAsciiLetterOrDigit(k[0])) key = k[0];
            else if (k.Length is 2 or 3 && k[0] == 'F' && int.TryParse(k[1..], out int f) && f is >= 1 and <= 12) key = (uint)(0x70 + f - 1);
            else if (k == "TAB") key = 0x09;
            else if (k is "`" or "OEM3" or "TILDE") key = 0xC0;
            else return null;
        }
        if (key == 0 || (mods & (Ctrl | Alt | Win)) == 0 && !(key >= 0x70 && key <= 0x7B && mods != 0)) return null; // needs Ctrl, Alt or Win
        if (key == 0x09 && mods == Shift) return null; // Steam's overlay
        return new HotKey(mods, key, text.Trim());
    }
}
