using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace VNLibrary.Core.Inbox;

/// <summary>
/// v1.57 pairing VN Library with an account on a shared phone inbox (a friend's library on the same service). The Mini App shows a
/// short one-time code ("K7QM-4TZP", 10 minutes) and, when the service knows its public address, a full code ("vnlpair1:…") that
/// carries the address too. The launcher exchanges the code for a token of its own (POST /v1/pair) and keeps it exactly like a
/// connection code (<see cref="InboxConnection"/>, DPAPI-encrypted in the profile). The code itself is never stored.
/// </summary>
public static partial class PhonePairing
{
    public const string BundlePrefix = "vnlpair1:";
    private const string Alphabet = "ABCDEFGHJKMNPQRSTVWXYZ23456789";

    /// <summary>What the user pasted or typed: the service address (from a full code, typed beside the code, or <paramref name="knownUrl"/>)
    /// and the 8-character code. Null when it isn't a pairing code. <paramref name="error"/> says why when it looks like one but can't be used.</summary>
    public static (string Url, string Code)? Parse(string? text, string? knownUrl, out string? error)
    {
        error = null;
        var t = (text ?? "").Trim();
        if (t.Length == 0) return null;
        if (t.StartsWith(BundlePrefix, StringComparison.Ordinal))
        {
            try
            {
                var b64 = t[BundlePrefix.Length..].Trim().Replace('-', '+').Replace('_', '/');
                b64 = b64.PadRight(b64.Length + (4 - b64.Length % 4) % 4, '=');
                var node = JsonNode.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(b64)));
                var url = node?["url"]?.GetValue<string>()?.TrimEnd('/');
                var code = Normalize(node?["code"]?.GetValue<string>());
                if (url is null || code is null || !InboxConnection.IsAllowedUrl(url)) { error = "That pairing code is damaged. Make a new one in the app."; return null; }
                return (url, code);
            }
            catch (Exception ex) when (ex is FormatException or JsonException or InvalidOperationException) { error = "That pairing code is damaged. Make a new one in the app."; return null; }
        }
        // "https://service.example K7QM-4TZP" (either order), or the code alone when the address is known
        var um = UrlIn().Match(t);
        string? typedUrl = um.Success ? um.Value.TrimEnd('/', '.', ',') : null;
        var rest = um.Success ? t.Remove(um.Index, um.Length).Insert(um.Index, " ") : t;
        var c = Normalize(rest);
        if (c is null) return null;
        var use = typedUrl ?? knownUrl?.TrimEnd('/');
        if (use is null) { error = "Type the service address too (it is shown in the app under the code), or use the full code."; return null; }
        if (!InboxConnection.IsAllowedUrl(use)) { error = "The service address must start with https://."; return null; }
        return (use, c);
    }

    /// <summary>"k7qm 4tzp" → "K7QM4TZP"; null when it isn't 8 characters of the code alphabet.</summary>
    public static string? Normalize(string? s)
    {
        var c = Regex.Replace(s ?? "", @"[\s\-]", "").ToUpperInvariant();
        return c.Length == 8 && c.All(ch => Alphabet.Contains(ch)) ? c : null;
    }

    [GeneratedRegex(@"https?://[^\s]+", RegexOptions.IgnoreCase)]
    private static partial Regex UrlIn();

    public sealed record Result(InboxConnection? Connection, string? AccountName, string? Error);

    /// <summary>Exchanges the code for this PC's token. A used or expired code, or a wrong one, gives the service's own words.</summary>
    public static async Task<Result> PairAsync(string url, string code, string device, CancellationToken ct, HttpMessageHandler? handler = null)
    {
        using var http = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        http.Timeout = TimeSpan.FromSeconds(20);
        http.DefaultRequestHeaders.UserAgent.ParseAdd("VNLibrary/1.57");
        HttpResponseMessage r;
        try
        {
            // a buffered body with Content-Length (PostAsJsonAsync streams it chunked, which the service's simple HTTP server doesn't read)
            var json = new JsonObject { ["code"] = code, ["device"] = device }.ToJsonString();
            r = await http.PostAsync(url.TrimEnd('/') + "/v1/pair", new StringContent(json, Encoding.UTF8, "application/json"), ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { return new(null, null, $"The service didn't answer ({ex.Message})."); }
        using (r)
        {
            JsonNode? body = null;
            try { body = JsonNode.Parse(await r.Content.ReadAsStringAsync(ct)); } catch (JsonException) { }
            if (!r.IsSuccessStatusCode)
                return new(null, null, body?["error"]?.GetValue<string>() ?? (r.StatusCode == System.Net.HttpStatusCode.NotFound ? "This service doesn't support pairing codes (it needs VN Inbox 1.57)." : $"The service answered {(int)r.StatusCode}."));
            var token = body?["token"]?.GetValue<string>();
            if (token is not { Length: >= 24 }) return new(null, null, "The service gave no token.");
            return new(new InboxConnection(url.TrimEnd('/'), token), body?["account"]?["name"]?.GetValue<string>(), null);
        }
    }

    /// <summary>The connection code (vnlinbox1:…) for a token, so the pairing is stored exactly like a pasted connection code.</summary>
    public static string ToConnectionCode(InboxConnection c)
    {
        var raw = Encoding.UTF8.GetBytes(new JsonObject { ["url"] = c.Url, ["token"] = c.Token }.ToJsonString());
        return InboxConnection.CodePrefix + Convert.ToBase64String(raw).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}
