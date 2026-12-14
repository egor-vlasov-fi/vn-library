using System.Text.Json.Nodes;
using VNLibrary.Core.Inbox;

namespace VNLibrary.Tests;

/// <summary>v1.60 live activity: only real sessions, newest state wins, sequence grows, heartbeat, retry, older services.</summary>
public class V160ActivityTests
{
    private sealed class FakeApi : IInboxApi
    {
        public readonly List<(long Seq, string? Title)> Calls = new();
        public bool Fail, Old;
        public Task<List<InboxItem>> OpenItemsAsync(CancellationToken ct) => Task.FromResult(new List<InboxItem>());
        public Task AckAsync(long id, string result, string? vnId, string? title, string? note, CancellationToken ct) => Task.CompletedTask;
        public Task NoteAsync(long id, string note, CancellationToken ct) => Task.CompletedTask;
        public Task<bool> PutActivityAsync(long seq, JsonObject? playing, CancellationToken ct)
        {
            if (Fail) throw new HttpRequestException("offline");
            if (Old) return Task.FromResult(false);
            lock (Calls) Calls.Add((seq, (string?)playing?["title"]));
            return Task.FromResult(true);
        }
    }

    private static JsonObject T(string title) => new() { ["title"] = title, ["shelf"] = "games" };

    [Fact]
    public async Task Start_then_exit_reports_the_game_then_nothing()
    {
        var api = new FakeApi(); var now = new DateTime(2026, 12, 13, 20, 0, 0, DateTimeKind.Utc);
        using var r = new ActivityReporter(() => api, () => now, startTimer: false);
        var sh2 = Guid.NewGuid();
        await r.Started(sh2, T("Silent Hill 2"));
        Assert.Equal("Silent Hill 2", (string?)r.Current?["title"]);
        await r.Ended(sh2);
        Assert.Null(r.Current);
        Assert.Equal(["Silent Hill 2", null], api.Calls.Select(c => c.Title));
        Assert.True(api.Calls[1].Seq > api.Calls[0].Seq); // the same millisecond still grows
    }

    [Fact]
    public async Task Quick_switch_keeps_the_newest_and_a_late_end_of_the_old_game_doesnt_clear_it()
    {
        var api = new FakeApi(); var now = DateTime.UtcNow;
        using var r = new ActivityReporter(() => api, () => now, startTimer: false);
        Guid a = Guid.NewGuid(), b = Guid.NewGuid();
        await r.Started(a, T("Tsui no Sora"));
        await r.Started(b, T("Silent Hill 2"));
        await r.Ended(a);                    // the first game's exit arrives after the second started
        Assert.Equal("Silent Hill 2", (string?)r.Current?["title"]);
        Assert.Equal("Silent Hill 2", api.Calls[^1].Title);
        await r.Ended(Guid.NewGuid());       // an unknown session: nothing sent
        Assert.Equal(3, api.Calls.Count);
        var seqs = api.Calls.Select(c => c.Seq).ToList();
        Assert.Equal(seqs.OrderBy(x => x), seqs);
    }

    [Fact]
    public async Task Heartbeat_repeats_only_while_playing_and_failures_retry()
    {
        var api = new FakeApi(); var now = DateTime.UtcNow;
        using var r = new ActivityReporter(() => api, () => now, startTimer: false);
        var g = Guid.NewGuid();
        await r.Started(g, T("Silent Hill 2"));
        await r.TickAsync(); Assert.Single(api.Calls);           // too soon
        now += TimeSpan.FromSeconds(61);
        await r.TickAsync(); Assert.Equal(2, api.Calls.Count);   // heartbeat
        api.Fail = true;
        await r.Ended(g);                                         // offline: kept dirty
        api.Fail = false;
        await r.TickAsync();
        Assert.Null(api.Calls[^1].Title);
        int n = api.Calls.Count;
        now += TimeSpan.FromMinutes(5);
        await r.TickAsync(); Assert.Equal(n, api.Calls.Count);   // idle: no heartbeat
    }

    [Fact]
    public async Task Older_service_or_no_connection_sends_nothing_more()
    {
        var api = new FakeApi { Old = true };
        using var r = new ActivityReporter(() => api, startTimer: false);
        await r.Started(Guid.NewGuid(), T("X"));
        await r.Started(Guid.NewGuid(), T("Y"));
        Assert.Empty(api.Calls);
        using var none = new ActivityReporter(() => null, startTimer: false);
        await none.Started(Guid.NewGuid(), T("Z")); // not connected: no throw
        Assert.NotNull(none.Current);
    }

    [Fact]
    public async Task Started_title_gets_a_start_time_and_no_extra_fields()
    {
        var api = new FakeApi();
        using var r = new ActivityReporter(() => api, () => new DateTime(2026, 12, 13, 20, 1, 2, DateTimeKind.Utc), startTimer: false);
        var input = T("Silent Hill 2");
        await r.Started(Guid.NewGuid(), input);
        Assert.Equal("2026-12-13T20:01:02Z", (string?)r.Current?["startedUtc"]);
        Assert.Null(input["startedUtc"]); // the caller's node is not changed
    }
}

/// <summary>v1.60 Steam store links in news posts become blocks of their own (the reader draws them as title cards).</summary>
public class V160NewsLinkTests
{
    [Fact]
    public void Inline_store_link_breaks_out_of_its_paragraph()
    {
        var blocks = VNLibrary.Core.Steam.SteamNewsText.Blocks("[p]Wishlist it on [url=https://store.steampowered.com/app/4818880/Sakura/]its store page[/url] today, or visit [url=https://example.org]our site[/url].[/p]");
        var link = Assert.Single(blocks, b => b.Kind == VNLibrary.Core.Steam.NewsBlockKind.Link);
        Assert.Equal("https://store.steampowered.com/app/4818880/Sakura/", link.Url);
        Assert.Equal("its store page", link.Text);
        Assert.Contains(blocks, b => b.Kind == VNLibrary.Core.Steam.NewsBlockKind.Paragraph && b.Text.Contains("our site")); // other links stay in the text
    }
}
