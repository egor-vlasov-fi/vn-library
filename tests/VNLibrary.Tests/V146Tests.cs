using VNLibrary.Core.Inbox;
using Xunit;

namespace VNLibrary.Tests;

/// <summary>v1.46 phone check schedule: fast while in use, slower in the background / idle / during a game, backing off on failures and 429.</summary>
public class V146PollPolicyTests
{
    private static TimeSpan Next(bool min = false, bool game = false, bool active = true, double idleMin = 0, int fails = 0, TimeSpan? ra = null)
        => PhonePollPolicy.Next(min, game, active, TimeSpan.FromMinutes(idleMin), fails, ra);

    [Fact] public void InUse_IsFiveSeconds() => Assert.Equal(TimeSpan.FromSeconds(5), Next());
    [Fact] public void PhoneInHand_StillFast() => Assert.Equal(TimeSpan.FromSeconds(5), Next(idleMin: 4)); // no PC input while using the phone
    [Fact] public void Background_IsThirtySeconds() => Assert.Equal(TimeSpan.FromSeconds(30), Next(active: false));
    [Fact] public void GameRunning_IsSlow() => Assert.Equal(TimeSpan.FromSeconds(60), Next(game: true));
    [Fact] public void Minimized_IsSlow() => Assert.Equal(TimeSpan.FromSeconds(60), Next(min: true));
    [Fact] public void IdleTenMinutes_IsSlow() => Assert.Equal(TimeSpan.FromSeconds(60), Next(idleMin: 10));
    [Fact] public void AwayFortyMinutes_IsSlowest() => Assert.Equal(TimeSpan.FromSeconds(180), Next(idleMin: 41));

    [Theory]
    [InlineData(1, 10)]
    [InlineData(2, 20)]
    [InlineData(3, 40)]
    [InlineData(5, 160)]
    [InlineData(6, 300)]
    [InlineData(30, 300)]
    public void Failures_BackOffExponentially(int fails, int seconds) => Assert.Equal(TimeSpan.FromSeconds(seconds), Next(fails: fails));

    [Fact] public void Backoff_NeverFasterThanNormal() => Assert.Equal(TimeSpan.FromSeconds(60), Next(game: true, fails: 1));
    [Fact] public void RateLimited_HonoursRetryAfter() => Assert.Equal(TimeSpan.FromSeconds(90), Next(fails: 1, ra: TimeSpan.FromSeconds(90)));
    [Fact] public void RateLimited_RetryAfterCapped() => Assert.Equal(PhonePollPolicy.MaxBackoff, Next(fails: 1, ra: TimeSpan.FromHours(2)));
}

/// <summary>v1.46 one /v1/health request serves VN Library and Game Shelf; a 429 carries Retry-After.</summary>
public class V146HealthTests
{
    private static InboxConnection Conn => new("https://inbox.example.org", new string('t', 32));

    private sealed class Handler(System.Net.HttpStatusCode code, string body, TimeSpan? retryAfter = null) : HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            var r = new HttpResponseMessage(code) { Content = new StringContent(body) };
            if (retryAfter is { } ra) r.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(ra);
            return Task.FromResult(r);
        }
    }

    [Fact]
    public async Task Health_carries_vn_and_game_counts()
    {
        var h = new Handler(System.Net.HttpStatusCode.OK, """{"ok":true,"open":1,"changes":2,"gameOps":3}""");
        using var api = new InboxHttpApi(Conn, h);
        Assert.Equal(new InboxHealth(1, 2, 3), await api.HealthAsync(default));
        Assert.Equal(1, h.Calls);
        using var old = new InboxHttpApi(Conn, new Handler(System.Net.HttpStatusCode.OK, """{"ok":true,"open":0}"""));
        Assert.Equal(new InboxHealth(0, 0, null), await old.HealthAsync(default)); // a service before Game Shelf
    }

    [Fact]
    public async Task Health_429_is_rate_limited_with_retry_after()
    {
        using var api = new InboxHttpApi(Conn, new Handler((System.Net.HttpStatusCode)429, "{}", TimeSpan.FromSeconds(42)));
        var ex = await Assert.ThrowsAsync<InboxRateLimitedException>(() => api.HealthAsync(default));
        Assert.Equal(TimeSpan.FromSeconds(42), ex.RetryAfter);
        using var down = new InboxHttpApi(Conn, new Handler(System.Net.HttpStatusCode.BadGateway, "{}"));
        await Assert.ThrowsAsync<HttpRequestException>(() => down.HealthAsync(default));
    }
}
