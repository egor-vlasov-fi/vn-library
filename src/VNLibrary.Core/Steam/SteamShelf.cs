using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using VNLibrary.Core.Games;
using VNLibrary.Core.Models;
using VNLibrary.Core.Storage;

namespace VNLibrary.Core.Steam;

/// <summary>v1.48 Game Shelf › Library › Steam games.</summary>
public enum SteamShelfMode { Off, Installed, Owned }

/// <summary>One game of the Steam account (Steam Web API IPlayerService/GetOwnedGames).</summary>
public sealed record SteamOwnedGame(int AppId, string Name, long PlaytimeMinutes = 0, DateTime? LastPlayedUtc = null);

/// <summary>The last account list that was fetched successfully (kept when a later lookup fails).</summary>
public sealed class SteamOwnedList
{
    public ulong SteamId { get; set; }
    public DateTime FetchedUtc { get; set; }
    public List<SteamOwnedGame> Games { get; set; } = new();
}

/// <summary>A Steam game Game Shelf shows because of the Steam view (nothing is saved for it unless the user keeps it).</summary>
public sealed record SteamShelfGame(int AppId, string Name, bool Installed, Guid EntryId, string? WantId, string? InstallPath = null, string? LibraryPath = null);

public sealed class SteamShelfResult
{
    public List<SteamShelfGame> Shown { get; } = new();
    /// <summary>AppIDs a saved Game Shelf card already is (its own launch settings, art and history stay; no second card).</summary>
    public HashSet<int> CoveredBySaved { get; } = new();
    /// <summary>AppIDs left out because they are VN Library titles.</summary>
    public HashSet<int> InVnLibrary { get; } = new();
}

/// <summary>
/// v1.48 which Steam games the Steam view adds to Game Shelf's Library. Off adds none. Installed adds the games installed on this PC
/// (the same scan as Import from Steam); All owned adds the account's other games too (not installed: Install in Steam). A game a
/// saved card already is (same AppID, or a match that knows steam:&lt;id&gt;) never gets a second card; VN Library's Steam titles stay
/// on VN Library. A Want to play game with the same AppID (its id, or the catalog's Steam id) is linked by id, never copied, and
/// Want to play itself is never changed. Each view card has a fixed id per AppID, so focus and selection survive a refresh.
/// </summary>
public static class SteamShelfView
{
    public static Guid EntryIdFor(int appId)
    {
        var h = MD5.HashData(Encoding.UTF8.GetBytes($"vnlibrary-steam-view:{appId}"));
        h[6] = (byte)((h[6] & 0x0F) | 0x30); h[8] = (byte)((h[8] & 0x3F) | 0x80); // a v3-style (name-based) Guid
        return new Guid(h);
    }

    public static bool IsViewId(Guid id, int? appId) => appId is int a && EntryIdFor(a) == id;

    public static SteamShelfResult Build(SteamShelfMode mode, IEnumerable<SteamApp> installed, IEnumerable<SteamOwnedGame>? owned,
        IEnumerable<LibraryEntry> savedGames, IEnumerable<GameEntryMeta> meta, IEnumerable<int> vnAppIds, IEnumerable<GameWantItem> want,
        Func<string, GameInfo?> info)
    {
        var r = new SteamShelfResult();
        if (mode == SteamShelfMode.Off) return r;
        var saved = savedGames.ToList();
        var savedIds = saved.Select(e => e.Id).ToHashSet();
        var covered = saved.Where(e => e.SteamAppId is int).Select(e => e.SteamAppId!.Value).ToHashSet();
        foreach (var m in meta.Where(m => savedIds.Contains(m.EntryId)))
            foreach (var id in m.AllIds())
                if (id.StartsWith("steam:", StringComparison.Ordinal) && int.TryParse(id[6..], out var a)) covered.Add(a);
        var vn = vnAppIds.ToHashSet();
        var wantBySteam = new Dictionary<int, string>();
        foreach (var w in want)
        {
            foreach (var a in SteamIdsOf(w.Id, info(w.Id))) wantBySteam.TryAdd(a, w.Id);
        }
        var seen = new HashSet<int>();
        void Add(int appId, string name, bool inst, string? path, string? lib)
        {
            if (appId <= 0 || !seen.Add(appId)) return;
            if (vn.Contains(appId)) { r.InVnLibrary.Add(appId); return; }
            if (covered.Contains(appId)) { r.CoveredBySaved.Add(appId); return; }
            r.Shown.Add(new SteamShelfGame(appId, string.IsNullOrWhiteSpace(name) ? $"Steam app {appId}" : name.Trim(), inst, EntryIdFor(appId), wantBySteam.GetValueOrDefault(appId), path, lib));
        }
        foreach (var app in installed.Where(a => !a.IsTool && a.FullyInstalled)) Add(app.AppId, app.Name, true, app.InstallPath, app.LibraryPath);
        if (mode == SteamShelfMode.Owned && owned is not null)
            foreach (var g in owned) Add(g.AppId, g.Name, false, null, null);
        r.Shown.Sort((x, y) => string.Compare(x.Name, y.Name, StringComparison.CurrentCultureIgnoreCase));
        return r;
    }

    /// <summary>The Steam AppIDs a catalog game is known by: a steam: id itself, the catalog's Steam app, or its other ids.</summary>
    public static IEnumerable<int> SteamIdsOf(string? id, GameInfo? info)
    {
        var set = new HashSet<int>();
        void Try(string? s) { if (GameIds.Normalize(s) is { } n && n.StartsWith("steam:", StringComparison.Ordinal) && int.TryParse(n[6..], out var a) && a > 0) set.Add(a); }
        Try(id);
        if (info is not null)
        {
            if (info.SteamAppId is int sa && sa > 0) set.Add(sa);
            foreach (var x in info.AlsoIds) Try(x);
        }
        return set;
    }

    public static SteamShelfMode Parse(string? s) => s?.Trim().ToLowerInvariant() switch
    {
        "installed" => SteamShelfMode.Installed,
        "owned" or "all" or "allowned" => SteamShelfMode.Owned,
        _ => SteamShelfMode.Off,
    };

    public static string Name(SteamShelfMode m) => m switch { SteamShelfMode.Installed => "Installed", SteamShelfMode.Owned => "All owned", _ => "Off" };
    public static string Setting(SteamShelfMode m) => m switch { SteamShelfMode.Installed => "Installed", SteamShelfMode.Owned => "Owned", _ => "Off" };
}

/// <summary>Why the account list couldn't be read (shown in Game Shelf; the last good list stays).</summary>
public enum SteamOwnedState { Ok, NoKey, NoAccount, InvalidKey, PrivateProfile, Unreachable, BadAnswer }

/// <summary>
/// v1.48 the Steam account's games through Steam's supported Web API (IPlayerService/GetOwnedGames, with app names). It needs a Steam
/// Web API key (steamcommunity.com/dev/apikey) and the account's SteamID64, read from Steam's loginusers.vdf (the most recent
/// account). The key is kept only on this PC, in <c>steam-web.key</c> next to the profile, encrypted with Windows DPAPI for the
/// current user; it is never in settings.json, backups or logs, and never sent anywhere but api.steampowered.com. The last
/// successful list is kept in <c>steam-owned.json</c> and used when a later lookup fails.
/// </summary>
public sealed class SteamOwnedService
{
    public const string KeyFile = "steam-web.key";
    public const string CacheFile = "steam-owned.json";
    public const string DefaultBase = "https://api.steampowered.com";
    private readonly string _root;
    private readonly HttpClient _http;
    private readonly string _base;
    private readonly SemaphoreSlim _refreshGate = new(1);

    public SteamOwnedService(string profileRoot, HttpMessageHandler? handler = null, string? apiBase = null)
    {
        _root = profileRoot;
        _base = (apiBase ?? DefaultBase).TrimEnd('/');
        _http = new HttpClient(handler ?? new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All }, disposeHandler: true) { Timeout = TimeSpan.FromSeconds(20) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd(GameCatalog.UserAgent);
    }

    public SteamOwnedState LastState { get; private set; } = SteamOwnedState.Ok;
    public string KeyPath => Path.Combine(_root, KeyFile);
    public string CachePath => Path.Combine(_root, CacheFile);
    public bool HasKey => File.Exists(KeyPath);

    public static bool LooksLikeKey(string? key) => key is not null && key.Trim().Length == 32 && key.Trim().All(Uri.IsHexDigit);

    public void SaveKey(string key)
    {
        var k = key.Trim().ToUpperInvariant();
        if (!LooksLikeKey(k)) throw new ArgumentException("A Steam Web API key is 32 letters and digits (0–9, A–F).");
        Directory.CreateDirectory(_root);
        File.WriteAllBytes(KeyPath, Dpapi.Protect(Encoding.UTF8.GetBytes(k)));
    }

    public void ForgetKey() { try { File.Delete(KeyPath); } catch (IOException) { } }

    private string? ReadKey()
    {
        try { return File.Exists(KeyPath) ? Encoding.UTF8.GetString(Dpapi.Unprotect(File.ReadAllBytes(KeyPath))) : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { Log.Warn($"Steam account: key file unreadable ({ex.GetType().Name})"); return null; }
    }

    public SteamOwnedList? LoadCached()
    {
        try { return File.Exists(CachePath) ? JsonFile.Read<SteamOwnedList>(CachePath) : null; }
        catch (Exception ex) when (ex is JsonException or IOException) { Log.Warn($"Steam account: {CacheFile} unreadable ({ex.Message})"); return null; }
    }

    /// <summary>The most recent Steam account on this PC (SteamID64), or null.</summary>
    public static ulong? AccountId(string? steamRoot)
    {
        if (steamRoot is null) return null;
        if (SteamPlaytime.ResolveAccount(steamRoot) is uint acc) return SteamPlaytime.SteamId64Base + acc;
        return null;
    }

    /// <summary>Fetches the account list; on success it is saved and returned, on failure the last good list (or null) and why.</summary>
    public async Task<(SteamOwnedList? List, SteamOwnedState State, bool Fresh)> RefreshAsync(ulong? steamId, CancellationToken ct = default)
    {
        await _refreshGate.WaitAsync(ct).ConfigureAwait(false);
        try { return await RefreshCoreAsync(steamId, ct).ConfigureAwait(false); }
        finally { _refreshGate.Release(); }
    }

    private async Task<(SteamOwnedList? List, SteamOwnedState State, bool Fresh)> RefreshCoreAsync(ulong? steamId, CancellationToken ct)
    {
        var cached = LoadCached();
        var key = ReadKey();
        if (key is null) return Done(SteamOwnedState.NoKey);
        if (steamId is not ulong sid) return Done(SteamOwnedState.NoAccount);
        var url = $"{_base}/IPlayerService/GetOwnedGames/v1/?key={Uri.EscapeDataString(key)}&steamid={sid}&include_appinfo=1&include_played_free_games=1&format=json";
        try
        {
            var timing = System.Diagnostics.Stopwatch.StartNew();
            using var resp = await _http.GetAsync(url, ct).ConfigureAwait(false);
            if (resp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return Done(SteamOwnedState.InvalidKey);
            if (!resp.IsSuccessStatusCode) { Log.Warn($"Steam account: GetOwnedGames answered {(int)resp.StatusCode}"); return Done(SteamOwnedState.Unreachable); }
            var text = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            long fetch = timing.ElapsedMilliseconds;
            var (games, state) = Parse(text);
            Log.Info($"Steam account: HTTP and body {fetch} ms; parse and deduplicate {timing.ElapsedMilliseconds - fetch} ms");
            ct.ThrowIfCancellationRequested();
            if (state != SteamOwnedState.Ok) return Done(state);
            var list = new SteamOwnedList { SteamId = sid, FetchedUtc = DateTime.UtcNow, Games = games };
            try { JsonFile.Write(CachePath, list); } catch (IOException ex) { Log.Warn($"Steam account: list not cached ({ex.Message})"); }
            LastState = SteamOwnedState.Ok;
            return (list, SteamOwnedState.Ok, true);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            Log.Warn($"Steam account: GetOwnedGames failed ({ex.GetType().Name})"); // never the URL: it carries the key
            return Done(SteamOwnedState.Unreachable);
        }

        (SteamOwnedList?, SteamOwnedState, bool) Done(SteamOwnedState s)
        {
            LastState = s;
            return (cached is not null && (steamId is null || cached.SteamId == steamId) ? cached : null, s, false);
        }
    }

    /// <summary>GetOwnedGames' answer: {"response":{"game_count":n,"games":[{"appid":440,"name":"…","playtime_forever":m,"rtime_last_played":t}]}}.
    /// An empty response object is what Steam sends for a private game list.</summary>
    public static (List<SteamOwnedGame> Games, SteamOwnedState State) Parse(string json)
    {
        try
        {
            var resp = JsonNode.Parse(json)?["response"] as JsonObject;
            if (resp is null) return (new(), SteamOwnedState.BadAnswer);
            if (resp["games"] is not JsonArray arr) return (new(), resp.Count == 0 ? SteamOwnedState.PrivateProfile : SteamOwnedState.Ok);
            var list = new List<SteamOwnedGame>();
            foreach (var g in arr.OfType<JsonObject>())
            {
                int id = g["appid"]?.GetValue<int>() ?? 0;
                if (id <= 0) continue;
                string name = g["name"]?.GetValue<string>() ?? "";
                long play = g["playtime_forever"]?.GetValue<long>() ?? 0;
                long last = g["rtime_last_played"]?.GetValue<long>() ?? 0;
                list.Add(new SteamOwnedGame(id, name, play, last > 0 ? DateTimeOffset.FromUnixTimeSeconds(last).UtcDateTime : null));
            }
            return (list.GroupBy(x => x.AppId).Select(x => x.First()).ToList(), SteamOwnedState.Ok);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException) { return (new(), SteamOwnedState.BadAnswer); }
    }

    public static string Explain(SteamOwnedState s) => s switch
    {
        SteamOwnedState.NoKey => "All owned needs a Steam Web API key (free, from steamcommunity.com/dev/apikey). Installed games still show.",
        SteamOwnedState.NoAccount => "No Steam account was found on this PC (Steam's loginusers.vdf). Installed games still show.",
        SteamOwnedState.InvalidKey => "Steam refused the Web API key. Enter it again, or use Installed.",
        SteamOwnedState.PrivateProfile => "Steam didn't list the account's games: the profile's game details are private. Installed games still show.",
        SteamOwnedState.Unreachable => "Steam couldn't be reached. Installed games still show.",
        SteamOwnedState.BadAnswer => "Steam's answer couldn't be read. Installed games still show.",
        _ => "",
    };

    /// <summary>Windows DPAPI (current user) through crypt32.</summary>
    internal static class Dpapi
    {
        [StructLayout(LayoutKind.Sequential)] private struct Blob { public int Size; public IntPtr Data; }
        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CryptProtectData(ref Blob input, string? desc, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, ref Blob output);
        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CryptUnprotectData(ref Blob input, IntPtr desc, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, ref Blob output);
        [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr h);

        public static byte[] Protect(byte[] data) => Run(data, true);
        public static byte[] Unprotect(byte[] data) => Run(data, false);

        private static byte[] Run(byte[] data, bool protect)
        {
            var h = GCHandle.Alloc(data, GCHandleType.Pinned);
            try
            {
                var input = new Blob { Size = data.Length, Data = h.AddrOfPinnedObject() };
                var output = new Blob();
                bool ok = protect ? CryptProtectData(ref input, "VN Library Steam Web API key", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, ref output)
                                  : CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, ref output);
                if (!ok) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                try { var r = new byte[output.Size]; Marshal.Copy(output.Data, r, 0, output.Size); return r; }
                finally { LocalFree(output.Data); }
            }
            finally { h.Free(); }
        }
    }
}
