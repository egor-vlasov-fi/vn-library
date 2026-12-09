using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using VNLibrary.Core.Models;
using VNLibrary.Core.Storage;
using VNLibrary.Core.Vndb;

namespace VNLibrary.Core.Inbox;

/// <summary>
/// v1.40 Add from phone. A link sent to the private Telegram bot waits in the always-on queue (tools\PhoneInbox\vnl_inbox.py);
/// when VN Library starts online it fetches the open items, saves each title to Want to read through the same save path as
/// Search VNDB, and only then acknowledges the item. Anything it can't resolve on its own stays open (with a note) and is shown
/// in TV Mode for the user to resolve, retry or dismiss. The service only ever sees the links and their import state.
/// </summary>
public sealed record InboxConnection(string Url, string Token)
{
    public const string CodePrefix = "vnlinbox1:";

    /// <summary>The connection code printed by <c>vnl_inbox.py connect-code</c>: "vnlinbox1:" + base64url({url, token}).</summary>
    public static InboxConnection? FromCode(string? code)
    {
        var c = code?.Trim() ?? "";
        if (!c.StartsWith(CodePrefix, StringComparison.Ordinal)) return null;
        try
        {
            var b64 = c[CodePrefix.Length..].Replace('-', '+').Replace('_', '/');
            b64 = b64.PadRight(b64.Length + (4 - b64.Length % 4) % 4, '=');
            var node = JsonNode.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(b64)));
            var url = node?["url"]?.GetValue<string>()?.TrimEnd('/');
            var token = node?["token"]?.GetValue<string>();
            if (url is null || token is not { Length: >= 24 } || !IsAllowedUrl(url)) return null;
            return new InboxConnection(url, token);
        }
        catch (Exception ex) when (ex is FormatException or JsonException or InvalidOperationException) { return null; }
    }

    /// <summary>HTTPS, or plain HTTP only to this PC (a local test instance).</summary>
    public static bool IsAllowedUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || (u.Scheme == Uri.UriSchemeHttp && u.IsLoopback));

    /// <summary>The address without the token, for logs and Settings.</summary>
    public string Display => Uri.TryCreate(Url, UriKind.Absolute, out var u) ? $"{u.Scheme}://{u.Authority}" : "(invalid)";

    public override string ToString() => Display; // never the token
}

/// <summary>One open item of the queue, as the service lists it.</summary>
public sealed record InboxItem(long Id, string Kind, string Key, string Url, string? ReceivedUtc, string? Note, int Attempts);

/// <summary>What a link points at: a VNDB work or a Steam app.</summary>
public sealed record InboxTarget(string? VnId, int? SteamAppId)
{
    private static readonly Regex Vndb = new(@"(?:^|vndb\.org/)(v\d+)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Steam = new(@"(?:store\.steampowered\.com|steamcommunity\.com)/app/(\d+)|s\.team/a/(\d+)|^steam:(\d+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>A VNDB work link (or "vndb:v123"), a Steam store / community app link (or "steam:123"); null for anything else.</summary>
    public static InboxTarget? Parse(string? link)
    {
        var s = link?.Trim() ?? "";
        if (s.StartsWith("vndb:", StringComparison.OrdinalIgnoreCase)) s = s[5..];
        var st = Steam.Match(s);
        if (st.Success && int.TryParse(st.Groups[1].Success ? st.Groups[1].Value : st.Groups[2].Success ? st.Groups[2].Value : st.Groups[3].Value, out int app) && app > 0)
            return new InboxTarget(null, app);
        var v = Vndb.Match(s);
        if (v.Success && WantToRead.NormalizeId(v.Groups[1].Value) is { } id) return new InboxTarget(id, null);
        return null;
    }

    public string Key => VnId is { } v ? $"vndb:{v}" : $"steam:{SteamAppId}";
}

public enum InboxStatus { Imported, Present, Attention, Dismissed }

/// <summary>A candidate work for a link that matched more than one (a Steam bundle, a release shared by several works).</summary>
public sealed record InboxCandidate(string VnId, string Title, string? Released, bool Trial);

/// <summary>What VN Library knows locally about one queue item (kept in phone-inbox.json in the profile).</summary>
public sealed record InboxRecord
{
    public long Id { get; init; }
    public string Url { get; init; } = "";
    public InboxStatus Status { get; init; }
    public string? VnId { get; init; }
    public string? Title { get; init; }
    /// <summary>Why it needs attention, or how it was resolved ("from a demo's store page").</summary>
    public string? Note { get; init; }
    public List<InboxCandidate> Candidates { get; init; } = new();
    /// <summary>Saved locally (or found present) but the service wasn't told yet: the next sync tells it (never saved twice).</summary>
    public bool AckPending { get; init; }
    public DateTime ReceivedUtc { get; init; }
    public DateTime UpdatedUtc { get; init; }
}

/// <summary>The local record list (newest first) with the last sync's outcome.</summary>
public sealed class InboxState
{
    public const string FileName = "phone-inbox.json";
    public List<InboxRecord> Records { get; set; } = new();
    public DateTime? LastSyncUtc { get; set; }
    public string? LastError { get; set; }
    /// <summary>v1.41 when the phone last received the Want to read list (null: never, or the service is older).</summary>
    public DateTime? WantSharedUtc { get; set; }

    [JsonIgnore] public IEnumerable<InboxRecord> NeedsAttention => Records.Where(r => r.Status == InboxStatus.Attention);
    [JsonIgnore] public IEnumerable<InboxRecord> Done => Records.Where(r => r.Status is InboxStatus.Imported or InboxStatus.Present);

    public InboxRecord? Get(long id) => Records.FirstOrDefault(r => r.Id == id);

    public void Put(InboxRecord r)
    {
        int i = Records.FindIndex(x => x.Id == r.Id);
        if (i >= 0) Records[i] = r; else Records.Insert(0, r);
        // keep the list short: every open problem, and the 60 most recent others
        var keep = Records.Where(x => x.Status == InboxStatus.Attention || x.AckPending).Concat(Records.Where(x => x.Status != InboxStatus.Attention && !x.AckPending).Take(60)).Select(x => x.Id).ToHashSet();
        Records = Records.Where(x => keep.Contains(x.Id)).OrderByDescending(x => x.Id).ToList();
    }

    public static InboxState Load(string root)
    {
        try { return JsonFile.Read<InboxState>(Path.Combine(root, FileName)) ?? new InboxState(); }
        catch (Exception ex) { Log.Warn($"Add from phone: {FileName} unreadable ({ex.Message}); starting empty"); return new InboxState(); }
    }

    public void Save(string root) => JsonFile.Write(Path.Combine(root, FileName), this);
}

/// <summary>The queue service's API. The token is only ever sent as the Authorization header (never logged).</summary>
public interface IInboxApi
{
    Task<List<InboxItem>> OpenItemsAsync(CancellationToken ct);
    Task AckAsync(long id, string result, string? vnId, string? title, string? note, CancellationToken ct);
    Task NoteAsync(long id, string note, CancellationToken ct);

    /// <summary>v1.41: replaces the service's read-only copy of Want to read (see <see cref="WantSnapshot"/>). False when the
    /// service is older and has no place for it (nothing to do then).</summary>
    Task<bool> PutWantAsync(JsonObject snapshot, CancellationToken ct) => Task.FromResult(false);
}

/// <summary>
/// v1.41 the read-only copy of Want to read that the phone's Mini App browses while the PC is off. Only what a list needs:
/// the VNDB id, title, release date, VNDB cover address with its content ratings (the service applies the bot's explicit
/// artwork policy) and when it was saved. No local paths, artwork copies, links to library entries, play time or settings.
/// </summary>
public static class WantSnapshot
{
    public static JsonObject Build(IEnumerable<WantToReadItem> items, DateTime nowUtc) => new()
    {
        ["generatedUtc"] = nowUtc.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ"),
        ["items"] = new JsonArray(items.Where(i => WantToRead.NormalizeId(i.VnId) is not null).Select(i => (JsonNode)new JsonObject
        {
            ["vnId"] = WantToRead.NormalizeId(i.VnId),
            ["title"] = i.Title,
            ["released"] = i.Released,
            ["imageUrl"] = i.ImageUrl is { } u && u.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? u : null,
            ["imageSexual"] = i.ImageSexual,
            ["imageViolence"] = i.ImageViolence,
            ["addedUtc"] = i.AddedUtc == default ? null : i.AddedUtc.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ"),
        }).ToArray()),
    };
}

public sealed class InboxHttpApi : IInboxApi, IDisposable
{
    private readonly HttpClient _http;

    public InboxHttpApi(InboxConnection c, HttpMessageHandler? handler = null)
    {
        _http = handler is null ? new HttpClient() : new HttpClient(handler);
        _http.BaseAddress = new Uri(c.Url.TrimEnd('/') + "/");
        _http.Timeout = TimeSpan.FromSeconds(20);
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", c.Token);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("VNLibrary-PhoneInbox/1");
    }

    public async Task<List<InboxItem>> OpenItemsAsync(CancellationToken ct)
    {
        using var r = await _http.GetAsync("v1/items", ct);
        Ensure(r);
        var node = JsonNode.Parse(await r.Content.ReadAsStringAsync(ct));
        return (node?["items"] as JsonArray ?? []).OfType<JsonObject>().Select(o => new InboxItem(
            o["id"]!.GetValue<long>(), (string?)o["kind"] ?? "", (string?)o["key"] ?? "", (string?)o["url"] ?? "",
            (string?)o["receivedUtc"], (string?)o["note"], o["attempts"]?.GetValue<int>() ?? 0)).ToList();
    }

    public async Task AckAsync(long id, string result, string? vnId, string? title, string? note, CancellationToken ct)
    {
        var body = new JsonObject { ["result"] = result, ["vnId"] = vnId, ["title"] = title, ["note"] = note };
        using var r = await _http.PostAsync($"v1/items/{id}/ack", new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"), ct);
        Ensure(r);
    }

    public async Task NoteAsync(long id, string note, CancellationToken ct)
    {
        using var r = await _http.PostAsync($"v1/items/{id}/note", new StringContent(new JsonObject { ["note"] = note }.ToJsonString(), Encoding.UTF8, "application/json"), ct);
        Ensure(r);
    }

    public async Task<bool> PutWantAsync(JsonObject snapshot, CancellationToken ct)
    {
        using var r = await _http.PutAsync("v1/want", new StringContent(snapshot.ToJsonString(), Encoding.UTF8, "application/json"), ct);
        // a v1.40 service doesn't know the call (404, or 501 for the method): the queue still works, the phone just has no list
        if (r.StatusCode is System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.MethodNotAllowed or System.Net.HttpStatusCode.NotImplemented) return false;
        Ensure(r);
        return true;
    }

    private static void Ensure(HttpResponseMessage r)
    {
        if (r.IsSuccessStatusCode) return;
        throw new HttpRequestException(r.StatusCode == System.Net.HttpStatusCode.Unauthorized
            ? "the inbox refused the connection code (unauthorized)" : $"the inbox answered {(int)r.StatusCode}", null, r.StatusCode);
    }

    public void Dispose() => _http.Dispose();
}

/// <summary>How a link resolved: one work, several candidates, nothing, or a failure to ask (network: retry later).</summary>
public sealed record InboxResolution(DiscoverVn? Work, List<InboxCandidate> Candidates, string? Problem, bool Retryable, string? HowNote = null)
{
    public static InboxResolution One(DiscoverVn vn, string? how = null) => new(vn, new(), null, false, how);
    public static InboxResolution Many(List<InboxCandidate> c, string why) => new(null, c, why, false);
    public static InboxResolution None(string why) => new(null, new(), why, false);
    public static InboxResolution Failed(string why) => new(null, new(), why, true);
}

/// <summary>Turns a VNDB id or a Steam AppID into a work (the app's VNDB client and Steam matching; faked in tests).</summary>
public interface IInboxResolver
{
    Task<InboxResolution> VndbAsync(string vnId, CancellationToken ct);
    Task<InboxResolution> SteamAsync(int appId, CancellationToken ct);
}

/// <summary>Want to read, as the sync sees it (the shared save path; faked in tests).</summary>
public interface IWantSaver
{
    bool Contains(string vnId);
    /// <summary>The saved title of a work already in Want to read (for the record and the bot's reply).</summary>
    string? TitleOf(string vnId);
    /// <summary>Saves the work (deduplicated by VNDB ID); true when it was added. Must be on disk when it returns.</summary>
    bool Save(DiscoverVn vn, string reason);
}

/// <summary>One sync's outcome, for the status line.</summary>
public sealed record InboxSyncResult(int Imported, int Present, int Attention, int Waiting, string? Error)
{
    public string Summary =>
        Error is not null ? $"Add from phone: couldn't sync ({Error})."
        : Imported + Present + Attention == 0 ? "Add from phone: nothing new."
        : "Add from phone: " + string.Join(", ", new[]
        {
            Imported > 0 ? $"{Imported} added to Want to read" : null,
            Present > 0 ? $"{Present} already saved" : null,
            Attention > 0 ? $"{Attention} need{(Attention == 1 ? "s" : "")} attention" : null,
            Waiting > 0 ? $"{Waiting} waiting for VNDB" : null,
        }.Where(x => x is not null)) + ".";
}

/// <summary>
/// The import itself. Per open item: parse the link; a work already in Want to read is acknowledged "present"; otherwise it is
/// resolved (VNDB id directly; a Steam AppID through VNDB's releases with that AppID — one work only, else it needs attention)
/// and saved, and only after the save the item is acknowledged "imported". A failed acknowledgement is retried on the next sync
/// (the title is then found present, so it is never saved twice). Network problems leave items open for the next start.
/// </summary>
public sealed class InboxSync(IInboxApi api, IInboxResolver resolver, IWantSaver want, InboxState state)
{
    public const string Reason = "Added from phone";

    public async Task<InboxSyncResult> RunAsync(CancellationToken ct)
    {
        int imported = 0, present = 0, attention = 0, waiting = 0;
        List<InboxItem> items;
        try { items = await api.OpenItemsAsync(ct); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            state.LastError = ex.Message;
            Log.Warn($"Add from phone: queue not reached ({ex.GetType().Name}: {ex.Message})");
            return new(0, 0, 0, 0, ex.Message);
        }
        Log.Info($"Add from phone: {items.Count} open item(s) in the queue");
        foreach (var item in items)
        {
            ct.ThrowIfCancellationRequested();
            var rec = state.Get(item.Id) ?? new InboxRecord { Id = item.Id, Url = item.Url, ReceivedUtc = ParseUtc(item.ReceivedUtc) };
            if (rec.Status == InboxStatus.Dismissed) { await TryAck(rec, "dismissed", ct); continue; }
            if (rec.AckPending && rec.Status is InboxStatus.Imported or InboxStatus.Present)
            {
                // saved earlier; only the acknowledgement was lost
                if (await TryAck(rec, rec.Status == InboxStatus.Imported ? "imported" : "present", ct)) { if (rec.Status == InboxStatus.Imported) imported++; else present++; }
                continue;
            }
            var outcome = await ImportAsync(item, rec, ct);
            switch (outcome)
            {
                case InboxStatus.Imported: imported++; break;
                case InboxStatus.Present: present++; break;
                case InboxStatus.Attention: attention++; break;
                default: waiting++; break;
            }
        }
        state.LastSyncUtc = DateTime.UtcNow;
        state.LastError = null;
        return new(imported, present, attention, waiting, null);
    }

    /// <summary>One item: resolved and saved (returns its new status), or left as it was (null: retry later).</summary>
    public async Task<InboxStatus?> ImportAsync(InboxItem item, InboxRecord rec, CancellationToken ct, string? chosenVnId = null)
    {
        var target = chosenVnId is not null ? new InboxTarget(chosenVnId, null) : InboxTarget.Parse(item.Url) ?? InboxTarget.Parse(item.Key);
        if (target is null)
        {
            await Attention(rec, "Not a VNDB or Steam link.", new(), ct);
            return InboxStatus.Attention;
        }
        if (target.VnId is { } known && want.Contains(known))
            return await Done(rec, InboxStatus.Present, known, rec.Title ?? want.TitleOf(known), rec.Note, ct);
        InboxResolution res;
        try { res = target.VnId is { } v ? await resolver.VndbAsync(v, ct) : await resolver.SteamAsync(target.SteamAppId!.Value, ct); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or VndbException or IOException) { res = InboxResolution.Failed(ex.Message); }
        if (res.Retryable)
        {
            Log.Warn($"Add from phone: #{item.Id} not resolved now ({res.Problem}); kept for the next start");
            state.Put(rec with { Note = $"Waiting: {res.Problem}", UpdatedUtc = DateTime.UtcNow, Status = rec.Status == InboxStatus.Attention ? InboxStatus.Attention : rec.Status });
            return null;
        }
        if (res.Work is not { } vn)
        {
            await Attention(rec, res.Problem ?? "Not found on VNDB.", res.Candidates, ct);
            return InboxStatus.Attention;
        }
        var id = WantToRead.NormalizeId(vn.Id) ?? vn.Id;
        if (want.Contains(id)) return await Done(rec, InboxStatus.Present, id, vn.Title, res.HowNote, ct);
        bool added = want.Save(vn, Reason);
        Log.Info($"Add from phone: #{item.Id} {item.Url} → {id} '{vn.Title}' {(added ? "saved to Want to read" : "was already saved")}{(res.HowNote is null ? "" : $" ({res.HowNote})")}");
        return await Done(rec, added ? InboxStatus.Imported : InboxStatus.Present, id, vn.Title, res.HowNote, ct);
    }

    /// <summary>The user chose to dismiss a problem link: removed from the queue (nothing is saved).</summary>
    public async Task<bool> DismissAsync(InboxRecord rec, CancellationToken ct)
    {
        var r = rec with { Status = InboxStatus.Dismissed, AckPending = true, UpdatedUtc = DateTime.UtcNow };
        state.Put(r);
        return await TryAck(r, "dismissed", ct);
    }

    private async Task<InboxStatus> Done(InboxRecord rec, InboxStatus status, string vnId, string? title, string? note, CancellationToken ct)
    {
        // saved (or found) locally first: recorded with the acknowledgement still due, then acknowledged
        var r = rec with { Status = status, VnId = vnId, Title = title ?? rec.Title, Note = note, Candidates = new(), AckPending = true, UpdatedUtc = DateTime.UtcNow };
        state.Put(r);
        await TryAck(r, status == InboxStatus.Imported ? "imported" : "present", ct);
        return status;
    }

    private async Task<bool> TryAck(InboxRecord r, string result, CancellationToken ct)
    {
        try
        {
            await api.AckAsync(r.Id, result, r.VnId, r.Title, r.Note, ct);
            state.Put(r with { AckPending = false });
            Log.Info($"Add from phone: #{r.Id} acknowledged ({result})");
            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Log.Warn($"Add from phone: #{r.Id} saved locally, acknowledgement failed ({ex.Message}); retried next sync");
            return false;
        }
    }

    private async Task Attention(InboxRecord rec, string why, List<InboxCandidate> candidates, CancellationToken ct)
    {
        bool changed = rec.Status != InboxStatus.Attention || rec.Note != why;
        state.Put(rec with { Status = InboxStatus.Attention, Note = why, Candidates = candidates, UpdatedUtc = DateTime.UtcNow });
        Log.Info($"Add from phone: #{rec.Id} {rec.Url} needs attention: {why} ({candidates.Count} candidate(s))");
        if (!changed) return;
        try { await api.NoteAsync(rec.Id, why, ct); } catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { }
    }

    private static DateTime ParseUtc(string? s) => DateTime.TryParse(s, null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var d) ? d : DateTime.UtcNow;
}

/// <summary>
/// Steam AppID → work, with the existing matching (<see cref="VndbMatcher.ClassifySteam"/>): VNDB's releases that list this
/// AppID. One work (one or several releases of it) is verified; several works (a bundle) need the user's choice; none: when
/// Steam's local app data says the app is a demo, its full game's AppID is tried once. A demo's store page saves the work it
/// is a demo of (a wish to read it); ownership is never derived from Want to read.
/// </summary>
public static class InboxSteam
{
    public static List<InboxCandidate> Candidates(int appId, IReadOnlyList<VndbRelease> releases)
    {
        var m = VndbMatcher.ClassifySteam(appId, releases);
        return m.Candidates.GroupBy(c => WantToRead.NormalizeId(c.VnId) ?? c.VnId)
            .Select(g => new InboxCandidate(g.Key, g.First().VnTitle, g.Select(c => c.Release.Released).Where(x => x is not null).OrderBy(x => x).FirstOrDefault(),
                g.All(c => string.Equals(c.Release.RTypeFor(g.Key), "trial", StringComparison.OrdinalIgnoreCase))))
            .ToList();
    }
}
