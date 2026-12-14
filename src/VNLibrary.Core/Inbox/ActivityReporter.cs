using System.Text.Json.Nodes;

namespace VNLibrary.Core.Inbox;

/// <summary>
/// v1.60 live activity for the phone and friends: which game this PC's launcher is tracking as running right now. Only a real
/// session counts (the launcher calls <see cref="Started"/> when a launch is confirmed running and <see cref="Ended"/> when its
/// processes exit); a selected, recent or "Reading" / "Playing" title never does.
/// <para>
/// Each report carries a sequence number that only grows (milliseconds, bumped past the previous one), so the service ignores an
/// older request that arrives late. Reports are sent one at a time and only the newest state is sent: a quick switch between two
/// games ends with the second. While a game runs a heartbeat repeats the state every <see cref="Heartbeat"/>; without it the service
/// lets the record go stale (the launcher or PC went offline). A failed send is retried on the next heartbeat tick. Older services
/// (404) get nothing more until the connection changes.
/// </para>
/// </summary>
public sealed class ActivityReporter : IDisposable
{
    public static readonly TimeSpan Heartbeat = TimeSpan.FromSeconds(60);

    private readonly Func<IInboxApi?> _api;
    private readonly Func<DateTime> _now;
    private readonly object _gate = new();
    private readonly List<(Guid Id, JsonObject Title)> _running = new(); // newest last
    private readonly SemaphoreSlim _send = new(1, 1);
    private readonly Timer? _timer;
    private long _seq;
    private int _dirty;            // 1: the newest state hasn't reached the service yet
    private bool _unsupported;
    private DateTime _lastSentUtc;
    private bool _disposed;

    /// <param name="api">a client for the current connection (null: not connected); the reporter disposes it after each send.</param>
    /// <param name="startTimer">false in tests: call <see cref="TickAsync"/> instead.</param>
    public ActivityReporter(Func<IInboxApi?> api, Func<DateTime>? now = null, bool startTimer = true)
    {
        _api = api;
        _now = now ?? (() => DateTime.UtcNow);
        if (startTimer) _timer = new Timer(_ => _ = TickAsync(), null, TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(15));
    }

    /// <summary>The title now reported (null: none).</summary>
    public JsonObject? Current { get { lock (_gate) return _running.Count > 0 ? _running[^1].Title : null; } }
    public long LastSeq => Interlocked.Read(ref _seq);
    /// <summary>Raised after each send attempt with (playing title or null, accepted).</summary>
    public event Action<JsonObject?, bool>? Sent;

    /// <summary>A launch was confirmed running. <paramref name="title"/>: public catalog fields only (title, shelf, vnId, gameId,
    /// steamAppId, year, cover, libId); never paths, arguments, device names or process details.</summary>
    public Task Started(Guid entryId, JsonObject title)
    {
        title = (JsonObject)title.DeepClone();
        title["startedUtc"] = _now().ToString("yyyy-MM-ddTHH:mm:ssZ");
        lock (_gate)
        {
            _running.RemoveAll(r => r.Id == entryId);
            _running.Add((entryId, title));
        }
        return Changed();
    }

    /// <summary>That session ended (or never started). Another game still running becomes the reported one.</summary>
    public Task Ended(Guid entryId)
    {
        lock (_gate) { if (_running.RemoveAll(r => r.Id == entryId) == 0) return Task.CompletedTask; }
        return Changed();
    }

    /// <summary>The connection changed (connected, disconnected, another service): the next state is sent again.</summary>
    public void Reset() { _unsupported = false; Interlocked.Exchange(ref _dirty, 1); }

    private Task Changed() { Interlocked.Exchange(ref _dirty, 1); return SendAsync(); }

    /// <summary>The heartbeat (also the retry): sends when the state is unsent, or every <see cref="Heartbeat"/> while a game runs.</summary>
    public Task TickAsync()
    {
        bool playing; lock (_gate) playing = _running.Count > 0;
        if (Volatile.Read(ref _dirty) == 1 || (playing && _now() - _lastSentUtc >= Heartbeat - TimeSpan.FromSeconds(1))) return SendAsync();
        return Task.CompletedTask;
    }

    private long NextSeq()
    {
        long ms = new DateTimeOffset(_now()).ToUnixTimeMilliseconds();
        while (true)
        {
            long cur = Interlocked.Read(ref _seq), next = Math.Max(cur + 1, ms);
            if (Interlocked.CompareExchange(ref _seq, next, cur) == cur) return next;
        }
    }

    private async Task SendAsync()
    {
        if (_disposed || _unsupported) return;
        await _send.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_disposed) return;
            Interlocked.Exchange(ref _dirty, 0);
            JsonObject? state; lock (_gate) state = _running.Count > 0 ? (JsonObject)_running[^1].Title.DeepClone() : null;
            var api = _api();
            if (api is null) { Interlocked.Exchange(ref _dirty, 1); return; }
            bool ok = false;
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                ok = await api.PutActivityAsync(NextSeq(), state, cts.Token).ConfigureAwait(false);
                if (!ok) { _unsupported = true; Log.Info("Activity: this inbox doesn't take live activity (older service); not reported"); }
                else { _lastSentUtc = _now(); Log.Info($"Activity: reported {(state is null ? "nothing running" : $"'{(string?)state["title"]}' running")}"); }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or InvalidOperationException)
            {
                Interlocked.Exchange(ref _dirty, 1); // retried on the next tick
                Log.Warn($"Activity: not reported ({ex.Message}); trying again shortly");
            }
            finally { (api as IDisposable)?.Dispose(); }
            Sent?.Invoke(state, ok);
        }
        finally { _send.Release(); }
    }

    public void Dispose()
    {
        _disposed = true;
        _timer?.Dispose();
    }
}
