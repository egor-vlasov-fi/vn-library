using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using VNLibrary.Core.Inbox;

namespace VNLibrary.Tests;

/// <summary>v1.57 pairing a PC with an account on a shared phone inbox (codes from the Mini App), and the library upload call.</summary>
public class V157Tests
{
    private static string Bundle(string url, string code) =>
        PhonePairing.BundlePrefix + Convert.ToBase64String(Encoding.UTF8.GetBytes(new JsonObject { ["url"] = url, ["code"] = code }.ToJsonString())).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    [Theory]
    [InlineData("K7QM-4TZP", "K7QM4TZP")]
    [InlineData("k7qm 4tzp", "K7QM4TZP")]
    [InlineData("K7QM4TZP", "K7QM4TZP")]
    [InlineData("K7QM-4TZ", null)]       // 7 characters
    [InlineData("K7QM-4TZ0", null)]      // 0 is not in the alphabet (never confused with O)
    [InlineData("K7QM-4TZI", null)]      // nor I
    public void Normalize_accepts_only_the_code_alphabet(string input, string? expected) => Assert.Equal(expected, PhonePairing.Normalize(input));

    [Fact]
    public void Parse_needs_an_address_for_a_short_code()
    {
        Assert.Null(PhonePairing.Parse("K7QM-4TZP", null, out var why));
        Assert.Contains("address", why);
        Assert.Equal(("https://inbox.example.org", "K7QM4TZP"), PhonePairing.Parse("K7QM-4TZP", "https://inbox.example.org/", out _));
        Assert.Equal(("https://other.example", "K7QM4TZP"), PhonePairing.Parse("https://other.example K7QM-4TZP", "https://inbox.example.org", out _));
        Assert.Equal(("https://other.example", "K7QM4TZP"), PhonePairing.Parse("k7qm-4tzp https://other.example/", null, out _));
        Assert.Null(PhonePairing.Parse("http://evil.example K7QM-4TZP", null, out why)); // only HTTPS (or this PC)
        Assert.Contains("https", why);
        Assert.Null(PhonePairing.Parse("hello", "https://inbox.example.org", out why));
        Assert.Null(why); // not a pairing code at all
    }

    [Fact]
    public void Parse_reads_a_full_code_with_its_address()
    {
        Assert.Equal(("https://inbox.example.org", "K7QM4TZP"), PhonePairing.Parse(Bundle("https://inbox.example.org/", "K7QM4TZP"), null, out _));
        Assert.Null(PhonePairing.Parse(Bundle("http://inbox.example.org", "K7QM4TZP"), null, out var why));
        Assert.NotNull(why);
        Assert.Null(PhonePairing.Parse(PhonePairing.BundlePrefix + "!!!", null, out why));
        Assert.NotNull(why);
    }

    [Fact]
    public void A_paired_token_is_stored_as_a_normal_connection_code()
    {
        var c = new InboxConnection("https://inbox.example.org", "tok-0123456789abcdefghijklmnop");
        var code = PhonePairing.ToConnectionCode(c);
        Assert.StartsWith(InboxConnection.CodePrefix, code);
        Assert.Equal(c, InboxConnection.FromCode(code));
    }

    private sealed class Fake(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public string? Sent;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Sent = $"{request.Method} {request.RequestUri} {(request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct))}";
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    [Fact]
    public async Task PairAsync_exchanges_the_code_for_a_token()
    {
        var f = new Fake(HttpStatusCode.OK, """{"ok":true,"token":"tok-0123456789abcdefghijklmnopq","account":{"name":"Friend","role":"member"}}""");
        var r = await PhonePairing.PairAsync("https://inbox.example.org/", "K7QM4TZP", "PC-1", CancellationToken.None, f);
        Assert.Null(r.Error);
        Assert.Equal("Friend", r.AccountName);
        Assert.Equal(new InboxConnection("https://inbox.example.org", "tok-0123456789abcdefghijklmnopq"), r.Connection);
        Assert.StartsWith("POST https://inbox.example.org/v1/pair ", f.Sent);
        Assert.Contains("\"code\":\"K7QM4TZP\"", f.Sent);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, """{"error":"That pairing code was already used. Make a new one in the app.","result":"used"}""", "already used")]
    [InlineData(HttpStatusCode.TooManyRequests, """{"error":"Too many attempts. Wait a few minutes."}""", "Too many")]
    [InlineData(HttpStatusCode.NotFound, """{"error":"not found"}""", "not found")]
    [InlineData(HttpStatusCode.OK, """{"ok":true}""", "no token")]
    public async Task PairAsync_reports_the_services_reason(HttpStatusCode status, string body, string expect)
    {
        var r = await PhonePairing.PairAsync("https://inbox.example.org", "K7QM4TZP", "PC", CancellationToken.None, new Fake(status, body));
        Assert.Null(r.Connection);
        Assert.Contains(expect, r.Error);
    }

    [Fact]
    public async Task Library_upload_is_skipped_quietly_by_an_older_service()
    {
        using var api = new InboxHttpApi(new InboxConnection("https://inbox.example.org", "tok-0123456789abcdefghijklmnopq"), new Fake(HttpStatusCode.NotFound, "{}"));
        Assert.False(await api.PutLibraryAsync(new JsonObject { ["items"] = new JsonArray(), ["collections"] = new JsonArray() }, CancellationToken.None));
        using var api2 = new InboxHttpApi(new InboxConnection("https://inbox.example.org", "tok-0123456789abcdefghijklmnopq"), new Fake(HttpStatusCode.OK, """{"ok":true}"""));
        Assert.True(await api2.PutLibraryAsync(new JsonObject { ["items"] = new JsonArray(), ["collections"] = new JsonArray() }, CancellationToken.None));
    }
}
