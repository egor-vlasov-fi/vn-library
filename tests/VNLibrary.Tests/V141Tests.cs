using System.Net;
using System.Text.Json.Nodes;
using VNLibrary.Core.Inbox;
using VNLibrary.Core.Models;
using Xunit;

namespace VNLibrary.Tests;

/// <summary>v1.41 the read-only Want to read copy for the phone's Mini App.</summary>
public sealed class V141Tests
{
    private static WantToReadItem Item(string id, string title) => new()
    {
        VnId = id, Title = title, Released = "2012-12-31", ImageUrl = "https://t.vndb.org/cv/31/77731.jpg", ImageSexual = 0.2, ImageViolence = 1.6,
        AddedUtc = new DateTime(2026, 12, 9, 10, 0, 0, DateTimeKind.Utc), Description = "secret synopsis", CoverFile = @"covers\want\v12402.jpg",
        Reason = "Saved from Discover", LinkedEntries = [Guid.NewGuid()], Languages = ["en", "ja"], Developers = ["NOVECT"],
        PosterArt = new WantArtOverride(@"art\want\v12402-poster.png", "https://example.org/p.png", default!, DateTime.UtcNow),
    };

    [Fact]
    public void Snapshot_keeps_only_what_the_list_needs()
    {
        var snap = WantSnapshot.Build([Item("v12402", "The House in Fata Morgana"), Item("V4", "CLANNAD") with { ImageUrl = "file:///C:/x.jpg" }, Item("not-an-id", "x")],
            new DateTime(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc));
        Assert.Equal("2026-12-09T12:00:00Z", (string?)snap["generatedUtc"]);
        var items = snap["items"]!.AsArray();
        Assert.Equal(2, items.Count);
        var a = items[0]!.AsObject();
        Assert.Equal(["vnId", "title", "released", "imageUrl", "imageSexual", "imageViolence", "addedUtc"], a.Select(kv => kv.Key));
        Assert.Equal("v12402", (string?)a["vnId"]);
        Assert.Equal("2026-12-09T10:00:00Z", (string?)a["addedUtc"]);
        Assert.Equal(1.6, (double)a["imageViolence"]!);
        Assert.Equal("v4", (string?)items[1]!["vnId"]);
        Assert.Null(items[1]!["imageUrl"]); // never a local or non-HTTPS address
        var json = snap.ToJsonString();
        Assert.DoesNotContain("covers", json);
        Assert.DoesNotContain("secret synopsis", json);
        Assert.DoesNotContain(@"art\\want", json);
        Assert.DoesNotContain("Discover", json);
    }

    private sealed class Handler(HttpStatusCode code) : HttpMessageHandler
    {
        public HttpRequestMessage? Last;
        public string? Body;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Last = r;
            Body = r.Content is null ? null : await r.Content.ReadAsStringAsync(ct);
            return new HttpResponseMessage(code) { Content = new StringContent("{}") };
        }
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, true)]
    [InlineData(HttpStatusCode.NotFound, false)]       // a v1.40 service
    [InlineData(HttpStatusCode.NotImplemented, false)] // a v1.40 service (no PUT at all)
    public async Task Put_want_talks_to_new_and_old_services(HttpStatusCode code, bool expected)
    {
        var h = new Handler(code);
        using var api = new InboxHttpApi(new InboxConnection("https://inbox.example.org", new string('t', 32)), h);
        Assert.Equal(expected, await api.PutWantAsync(WantSnapshot.Build([Item("v1", "A")], DateTime.UtcNow), default));
        Assert.Equal(HttpMethod.Put, h.Last!.Method);
        Assert.Equal("https://inbox.example.org/v1/want", h.Last.RequestUri!.ToString());
        Assert.Equal("Bearer", h.Last.Headers.Authorization!.Scheme);
        Assert.Equal("v1", (string?)JsonNode.Parse(h.Body!)!["items"]![0]!["vnId"]);
    }

    [Fact]
    public async Task Put_want_refused_token_is_an_error()
    {
        using var api = new InboxHttpApi(new InboxConnection("https://inbox.example.org", new string('t', 32)), new Handler(HttpStatusCode.Unauthorized));
        await Assert.ThrowsAsync<HttpRequestException>(() => api.PutWantAsync(WantSnapshot.Build([], DateTime.UtcNow), default));
    }

    [Fact]
    public async Task Fakes_without_the_new_call_still_work()
    {
        IInboxApi api = new OldApi();
        Assert.False(await api.PutWantAsync(new JsonObject(), default));
    }

    private sealed class OldApi : IInboxApi
    {
        public Task<List<InboxItem>> OpenItemsAsync(CancellationToken ct) => Task.FromResult(new List<InboxItem>());
        public Task AckAsync(long id, string result, string? vnId, string? title, string? note, CancellationToken ct) => Task.CompletedTask;
        public Task NoteAsync(long id, string note, CancellationToken ct) => Task.CompletedTask;
    }
}
