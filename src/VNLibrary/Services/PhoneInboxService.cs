using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Text;
using VNLibrary.Core;
using VNLibrary.Core.Inbox;
using VNLibrary.Core.Models;
using VNLibrary.Core.Vndb;

namespace VNLibrary.Services;

/// <summary>
/// v1.40 Add from phone, app side. The connection (the queue's address and its access token) is kept in this profile as
/// <c>phone-inbox.key</c>, encrypted with Windows DPAPI for the current user: it is not in settings.json, backups, logs or the
/// build. Sync runs at start-up once connected (and from TV Mode on request), on the UI thread with awaited network calls, and
/// saves through <see cref="Wishlist.SaveFound"/> — the same path as Search VNDB.
/// </summary>
public static class PhoneInbox
{
    public const string KeyFile = "phone-inbox.key";
    public static event Action? Changed;

    private static InboxState? _state;
    public static InboxState State => _state ??= InboxState.Load(App.Services.Paths.Root);
    public static bool Syncing { get; private set; }
    public static InboxSyncResult? LastResult { get; private set; }

    public static InboxConnection? Connection
    {
        get
        {
            var path = Path.Combine(App.Services.Paths.Root, KeyFile);
            var fi = new FileInfo(path);
            if (!fi.Exists) { _conn = null; return null; }
            // v1.44 decrypted once per version of the key file (it was read and DPAPI-decrypted on every check, on the UI thread)
            if (_conn is { } k && k.Written == fi.LastWriteTimeUtc && k.Length == fi.Length) return k.Connection;
            InboxConnection? c;
            try { c = InboxConnection.FromCode(Encoding.UTF8.GetString(Dpapi.Unprotect(File.ReadAllBytes(path)))); }
            catch (Exception ex) { Log.Warn($"Add from phone: connection not readable ({ex.GetType().Name}); connect again"); c = null; }
            _conn = (fi.LastWriteTimeUtc, fi.Length, c);
            return c;
        }
    }

    private static (DateTime Written, long Length, InboxConnection? Connection)? _conn;

    public static bool Connected => Connection is not null;

    /// <summary>Saves a connection code (validated). Returns the connection, or null when the code isn't one.</summary>
    public static InboxConnection? Connect(string code)
    {
        var c = InboxConnection.FromCode(code);
        if (c is null) { Log.Warn("Add from phone: that isn't a connection code (or the address isn't HTTPS)"); return null; }
        if (Connection is { } old && old.Url != c.Url) ArchiveState("connected to another service"); // v1.57 item numbers belong to one queue
        var path = Path.Combine(App.Services.Paths.Root, KeyFile);
        File.WriteAllBytes(path, Dpapi.Protect(Encoding.UTF8.GetBytes(code.Trim())));
        Log.Info($"Add from phone: connected to {c.Display}");
        Changed?.Invoke();
        return c;
    }

    /// <summary>
    /// v1.57 pairs this PC with an account on a shared inbox: a short code from the Mini App (with the service address typed beside
    /// it, the current connection's, or <c>phoneInboxUrl</c> in VNLibrary.defaults.json next to the exe) or a full "vnlpair1:" code.
    /// The token the service returns is stored exactly like a connection code. Moving to another account or service starts a new
    /// local inbox state (the old one is kept as a file), so item numbers from the other queue can never be mistaken for these.
    /// </summary>
    public static async Task<(InboxConnection? Connection, string? Account, string? Error)> PairAsync(string text)
    {
        var p = PhonePairing.Parse(text, Connection?.Url ?? DefaultServiceUrl, out var why);
        if (p is not { } pc) return (null, null, why ?? "That isn't a pairing code (8 letters and digits, like K7QM-4TZP).");
        Log.Info($"Add from phone: pairing with {new InboxConnection(pc.Url, new string('x', 24)).Display}");
        var r = await PhonePairing.PairAsync(pc.Url, pc.Code, Environment.MachineName, CancellationToken.None);
        if (r.Connection is not { } c) { Log.Warn($"Add from phone: pairing refused ({r.Error})"); return (null, null, r.Error); }
        if (Connection is { } old && (old.Url != c.Url || old.Token != c.Token)) ArchiveState("paired with an account");
        Connect(PhonePairing.ToConnectionCode(c));
        Log.Info($"Add from phone: paired with {c.Display} as '{r.AccountName}'");
        return (c, r.AccountName, null);
    }

    /// <summary>v1.57 the shared service's address for typed pairing codes (VNLibrary.defaults.json beside the exe: {"phoneInboxUrl": "https://…"}).</summary>
    public static string? DefaultServiceUrl
    {
        get
        {
            try
            {
                var f = Path.Combine(AppContext.BaseDirectory, "VNLibrary.defaults.json");
                if (!File.Exists(f)) return null;
                var u = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(f))?["phoneInboxUrl"]?.GetValue<string>()?.Trim();
                return u is { Length: > 0 } && InboxConnection.IsAllowedUrl(u) ? u.TrimEnd('/') : null;
            }
            catch (Exception ex) { Log.Warn($"VNLibrary.defaults.json not read ({ex.GetType().Name})"); return null; }
        }
    }

    private static void ArchiveState(string why)
    {
        var root = App.Services.Paths.Root;
        var f = Path.Combine(root, InboxState.FileName);
        try
        {
            if (File.Exists(f)) File.Move(f, Path.Combine(root, $"phone-inbox.before-{DateTime.Now:yyyyMMdd-HHmmss}.json"));
            _state = null; _sharedSignature = null; _librarySignature = null; LastResult = null;
            Log.Info($"Add from phone: a new inbox state ({why}); the previous one was kept beside it");
        }
        catch (IOException ex) { Log.Warn($"Add from phone: previous inbox state not moved: {ex.Message}"); }
    }

    public static void Disconnect()
    {
        var path = Path.Combine(App.Services.Paths.Root, KeyFile);
        try { if (File.Exists(path)) File.Delete(path); } catch (IOException ex) { Log.Warn($"Add from phone: key not removed: {ex.Message}"); }
        Log.Info("Add from phone: disconnected (the queue keeps its links)");
        Changed?.Invoke();
    }

    private static InboxSync Engine(IInboxApi api) => new(api, new Resolver(), new Saver(), State, Persist);

    /// <summary>Fetches the queue and imports what it can. Null when not connected or a sync is already running.</summary>
    public static async Task<InboxSyncResult?> SyncAsync(string how)
    {
        if (Syncing || Connection is not { } c) return null;
        Syncing = true; Changed?.Invoke();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            Log.Info($"Add from phone: sync ({how}) with {c.Display}");
            using var api = new InboxHttpApi(c);
            var r = await Engine(api).RunAsync(CancellationToken.None);
            LastResult = r;
            Log.Info($"{r.Summary} ({sw.ElapsedMilliseconds} ms)");
            if (r.Error is null)
            {
                foreach (var gone in State.ExpireStashes(DateTime.UtcNow)) Wishlist.DeleteFiles(gone); // removed from the phone over 30 days ago
                await ShareWantAsync(api, force: true);
                await ShareLibraryAsync(api, force: false); // v1.57
                await ImportCollectionsAsync(api); // v1.59 collections imported on the phone from someone's share
                await ApplyCollectionOpsAsync(api); // v1.60 collections made or edited on the phone
            }
            return r;
        }
        catch (Exception ex)
        {
            Log.Warn($"Add from phone: sync failed ({ex.GetType().Name}: {ex.Message})");
            return LastResult = new InboxSyncResult(0, 0, 0, 0, ex.Message);
        }
        finally
        {
            Persist();
            Syncing = false;
            Changed?.Invoke();
        }
    }

    /// <summary>The user chose one of the candidates (or retries the link): imported and acknowledged as a normal item.</summary>
    public static async Task<InboxStatus?> ResolveAsync(InboxRecord rec, string? chosenVnId, string how)
    {
        if (Connection is not { } c) return null;
        try
        {
            using var api = new InboxHttpApi(c);
            var item = new InboxItem(rec.Id, "", "", rec.Url, rec.ReceivedUtc.ToString("o"), rec.Note, 0);
            var st = await Engine(api).ImportAsync(item, rec, CancellationToken.None, chosenVnId);
            Log.Info($"Add from phone: #{rec.Id} {how} → {st?.ToString() ?? "still waiting"}");
            return st;
        }
        finally { Persist(); Changed?.Invoke(); }
    }

    public static async Task<bool> DismissAsync(InboxRecord rec)
    {
        if (Connection is not { } c) return false;
        try { using var api = new InboxHttpApi(c); return await Engine(api).DismissAsync(rec, CancellationToken.None); }
        finally { Persist(); Changed?.Invoke(); }
    }

    /// <summary>
    /// v1.42 between syncs (every 45 s while VN Library runs): one small request asks whether adds or removals wait; only then a
    /// full sync runs. A Want to read list changed on this PC is shared with the phone (once it has been quiet for a few seconds).
    /// Returns the sync's result when one ran.
    /// </summary>
    /// <remarks>v1.46 one /v1/health request for VN Library and Game Shelf both (before: one each); the answer carries what
    /// Game Shelf needs and whether the check failed (the caller backs off), instead of hiding failures.</remarks>
    public static async Task<PhoneCheck?> CheckAsync()
    {
        if (Syncing || Connection is not { } c) return null;
        InboxHealth health;
        Syncing = true;
        try
        {
            using var api = new InboxHttpApi(c);
            health = await api.HealthAsync(CancellationToken.None);
            if (health is { Open: 0, Changes: 0 } && _wantDirtyUtc is { } d && DateTime.UtcNow - d > TimeSpan.FromSeconds(5))
                await ShareWantAsync(api, force: false);
            if (health is { Open: 0, Changes: 0 } && _librarySignature != "-") await ShareLibraryAsync(api, force: false); // v1.57 only when it changed
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            return new PhoneCheck(null, null, ex); // offline or refused: the caller waits longer before the next check
        }
        finally { Syncing = false; }
        var synced = health.Open > 0 || health.Changes > 0 ? await SyncAsync("phone changes waiting") : null;
        return new PhoneCheck(synced, health.GameOps, null);
    }

    /// <summary>v1.46 a check's outcome: the VN sync it ran (if any), Game Shelf operations waiting (null: unknown or an old service), a failure.</summary>
    public sealed record PhoneCheck(InboxSyncResult? Synced, int? GameOps, Exception? Failure);

    // ---------- v1.43 Recently removed (one history for the phone and this PC) ----------

    /// <summary>A title removed on this PC: kept in the v1.42 removal list beside the phone's removals (files stay on disk).</summary>
    public static void RecordLocalRemoval(WantToReadItem item, string how)
    {
        var r = RecentlyRemoved.Local(State, item, DateTime.UtcNow);
        Persist();
        Log.Info($"Recently removed: {r.VnId} '{item.Title}' removed on this PC ({how}); kept for Restore until {(r.UpdatedUtc + InboxState.StashKeep).ToLocalTime():d MMM}");
        Changed?.Invoke();
    }

    /// <summary>What can be restored now (newest first).</summary>
    public static List<InboxRemoval> Restorable() => RecentlyRemoved.List(State, Wishlist.Contains, DateTime.UtcNow);

    /// <summary>
    /// Restore on this PC: the kept entry goes back to Want to read as it was. Removed from the phone or here, it is the same
    /// history and the same entry the phone's Restore would bring back. Connected, a full sync follows: removals still waiting to be
    /// acknowledged are told first, then the phone gets the new list (so the title shows as saved there, not removed).
    /// Returns the title restored, or null when nothing was kept (already restored, expired) or the work is saved again.
    /// </summary>
    public static string? Restore(string vnId)
    {
        if (Wishlist.Contains(vnId)) { Log.Info($"Recently removed: {vnId} is saved again; nothing to restore"); return null; }
        var kept = State.TakeStash(vnId);
        if (kept is null) { Log.Info($"Recently removed: nothing kept for {vnId}"); return null; }
        bool put = Wishlist.Restore(kept, "restored on this PC from Recently removed");
        Persist();
        Log.Info($"Recently removed: {vnId} '{kept.Title}' {(put ? "restored on this PC" : "was already saved")}");
        Changed?.Invoke();
        if (put && Connected) _ = SyncAsync("restore on this PC");
        return put ? kept.Title : null;
    }

    /// <summary>At start-up (connected or not): kept entries older than 30 days are dropped and their files deleted.</summary>
    public static void ExpireKept()
    {
        var gone = State.ExpireStashes(DateTime.UtcNow);
        if (gone.Count == 0) return;
        foreach (var g in gone) Wishlist.DeleteFiles(g);
        Persist();
        Log.Info($"Recently removed: {gone.Count} entr{(gone.Count == 1 ? "y" : "ies")} older than 30 days dropped");
    }

    private static DateTime? _wantDirtyUtc;
    private static string? _sharedSignature, _librarySignature;

    /// <summary>v1.57 the library and collections for the Mini App (set by the window): titles, ids, statuses, play time and public
    /// cover addresses only.</summary>
    public static Func<System.Text.Json.Nodes.JsonObject?>? LibrarySnapshot { get; set; }

    /// <summary>v1.58 the local cover file of each library title by its id (set by the window with <see cref="LibrarySnapshot"/>).</summary>
    public static Func<IReadOnlyDictionary<string, string>>? LibraryCoverFiles { get; set; }

    /// <summary>v1.58 the thumbnails the service asked for, in batches of about 1.5 MB; a failure leaves the rest for the next sync.</summary>
    private static async Task UploadCoversAsync(IInboxApi api, IReadOnlyDictionary<string, (string Hash, byte[] Data)> thumbs)
    {
        var want = api.MissingCovers.ToHashSet(StringComparer.Ordinal);
        if (want.Count == 0) return;
        var todo = thumbs.Values.Where(t => want.Remove(t.Hash)).ToList();
        int stored = 0;
        for (int i = 0; i < todo.Count;)
        {
            var batch = new List<(string, byte[])>(); long size = 0;
            while (i < todo.Count && (batch.Count == 0 || size + todo[i].Data.Length < 1_500_000)) { batch.Add(todo[i]); size += todo[i].Data.Length; i++; }
            stored += await api.PutCoversAsync(batch, CancellationToken.None);
        }
        Log.Info($"Add from phone: {stored} of {todo.Count} cover thumbnail(s) uploaded");
        if (stored < todo.Count) _librarySignature = null; // the next sync asks again
    }

    /// <summary>v1.59 makes a collection on this PC for each one imported on the phone (once: the service is told when it's done).</summary>
    public static Func<JsonObject, string?>? CollectionImporter { get; set; }

    /// <summary>v1.60 applies one collection edit from the phone on the UI thread: (result, note), or null when it belongs to the other
    /// shelf (applied when that shelf is open; it waits on the service).</summary>
    public static Func<JsonObject, (string Result, string Note)?>? CollectionOpApplier { get; set; }

    private static async Task ApplyCollectionOpsAsync(IInboxApi api)
    {
        if (CollectionOpApplier is not { } apply) return;
        try
        {
            if (await api.CollectionOpsAsync(CancellationToken.None) is not { Count: > 0 } ops) return;
            foreach (var op in ops)
            {
                if (op["id"]?.GetValue<long>() is not long id) continue;
                (string Result, string Note)? r;
                try { r = await System.Windows.Application.Current.Dispatcher.InvokeAsync(() => apply(op)); }
                catch (Exception ex) when (ex is InvalidOperationException or IOException) { r = ("failed", ex.Message); }
                if (r is null) continue;
                await api.AckCollectionOpAsync(id, r.Value.Result, r.Value.Note, CancellationToken.None);
                Log.Info($"Add from phone: collection edit {id} ({(string?)op["kind"]}) → {r.Value.Result}{(r.Value.Note.Length > 0 ? $" ({r.Value.Note})" : "")}");
            }
            _librarySignature = null; // the phone sees the result at once (with the new revisions)
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            Log.Warn($"Add from phone: collection edits not read ({ex.Message}); next sync tries again");
        }
    }

    private static async Task ImportCollectionsAsync(IInboxApi api)
    {
        if (CollectionImporter is not { } make) return;
        try
        {
            if (await api.CollectionImportsAsync(CancellationToken.None) is not { Count: > 0 } list) return;
            foreach (var imp in list)
            {
                if (imp["id"]?.GetValue<long>() is not long id) continue;
                string? result;
                try { result = await System.Windows.Application.Current.Dispatcher.InvokeAsync(() => make(imp)); }
                catch (Exception ex) when (ex is InvalidOperationException or IOException) { result = $"failed: {ex.Message}"; }
                if (result is null) continue; // the other shelf: made when that shelf is open
                await api.AckCollectionImportAsync(id, result, CancellationToken.None);
                Log.Info($"Add from phone: imported collection {id} → {result}");
            }
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            Log.Warn($"Add from phone: imported collections not read ({ex.Message})");
        }
    }

    /// <summary>v1.59 a share link for a title or collection on this PC's account; (answer, null) or (null, why).</summary>
    public static async Task<(JsonObject? Share, string? Error)> CreateShareAsync(JsonObject body)
    {
        if (Connection is not { } c) return (null, "Connect Add from phone first (Settings › Add from phone): links are made by your VN Inbox.");
        try
        {
            using var api = new InboxHttpApi(c);
            var r = await api.CreateShareAsync(body, CancellationToken.None);
            return r is null ? (null, "Your VN Inbox is older and can't make share links yet.") : (r, null);
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            return (null, $"The link couldn't be made: {ex.Message}");
        }
    }

    public static async Task<bool> RevokeShareAsync(long id)
    {
        if (Connection is not { } c) return false;
        try { using var api = new InboxHttpApi(c); return await api.RevokeShareAsync(id, CancellationToken.None); }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or TaskCanceledException) { Log.Warn($"Share: link {id} not turned off ({ex.Message})"); return false; }
    }

    /// <summary>v1.57 shares the library when it changed since the last upload (or always when forced); quiet on failure.</summary>
    private static async Task ShareLibraryAsync(IInboxApi api, bool force)
    {
        try
        {
            if (LibrarySnapshot?.Invoke() is not { } snap) return;
            // v1.58 each title's own cover (the one this PC shows, custom ones included) as a small JPEG named by its hash; the file
            // path never leaves the PC
            var files = LibraryCoverFiles?.Invoke() ?? new Dictionary<string, string>();
            var thumbs = await Task.Run(() => PhoneCoverThumbs.For(files));
            foreach (var it in (snap["items"] as System.Text.Json.Nodes.JsonArray ?? []).OfType<System.Text.Json.Nodes.JsonObject>())
                if ((string?)it["id"] is { } iid && thumbs.TryGetValue(iid, out var th)) it["coverHash"] = th.Hash;
            var sig = snap["items"]!.ToJsonString() + snap["collections"]!.ToJsonString();
            if (!force && sig == _librarySignature) return;
            if (await api.PutLibraryAsync(snap, CancellationToken.None))
            {
                _librarySignature = sig;
                Log.Info($"Add from phone: library shared with the phone ({(snap["items"] as System.Text.Json.Nodes.JsonArray)?.Count} title(s), {(snap["collections"] as System.Text.Json.Nodes.JsonArray)?.Count} collection(s), {thumbs.Count} cover thumbnail(s); {api.MissingCovers.Count} to upload)");
                await UploadCoversAsync(api, thumbs);
            }
            else if (_librarySignature != "-") { _librarySignature = "-"; Log.Info("Add from phone: this inbox doesn't keep a library (older service); skipped"); }
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or TaskCanceledException or IOException or InvalidOperationException)
        {
            Log.Warn($"Add from phone: library not shared ({ex.Message}); next sync tries again");
        }
    }

    /// <summary>Want to read changed on this PC: the phone gets the new list at the next check.</summary>
    public static void WantChanged() { if (Connected) _wantDirtyUtc = DateTime.UtcNow; }

    /// <summary>v1.41 after a successful sync: the read-only Want to read list for the phone's Mini App (quiet on failure).
    /// v1.42: also between syncs when the list changed here; the same list is not sent twice in a row unless forced.</summary>
    private static async Task ShareWantAsync(IInboxApi api, bool force)
    {
        try
        {
            var items = Wishlist.Items();
            var snap = WantSnapshot.Build(items, DateTime.UtcNow);
            var sig = snap["items"]!.ToJsonString();
            _wantDirtyUtc = null;
            if (!force && sig == _sharedSignature) return;
            if (await api.PutWantAsync(snap, CancellationToken.None))
            {
                _sharedSignature = sig;
                State.WantSharedUtc = DateTime.UtcNow;
                Log.Info($"Add from phone: Want to read shared with the phone ({items.Count} title(s))");
            }
            else Log.Info("Add from phone: this inbox doesn't keep a Want to read list (older service); skipped");
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or TaskCanceledException or IOException)
        {
            Log.Warn($"Add from phone: Want to read not shared ({ex.Message}); next sync tries again");
        }
    }

    private static void Persist()
    {
        try { State.Save(App.Services.Paths.Root); } catch (Exception ex) { Log.Warn($"Add from phone: {InboxState.FileName} not saved: {ex.Message}"); }
    }

    private sealed class Saver : IWantSaver
    {
        public bool Contains(string vnId) => Wishlist.Contains(vnId);
        public string? TitleOf(string vnId) => Wishlist.Get(vnId)?.Title;
        // v1.44 the sync's changes are background changes (pages rebuild once the controller rests)
        public bool Save(DiscoverVn vn, string reason) => Wishlist.AsBackground(() => Wishlist.SaveFound(vn, reason));
        public bool CanRemove => true;
        public WantToReadItem? Remove(string vnId) => Wishlist.AsBackground(() => Wishlist.RemoveKeepingFiles(vnId, "removed from phone"));
        public bool Restore(WantToReadItem item) => Wishlist.AsBackground(() => Wishlist.Restore(item, "restored from phone"));
    }

    /// <summary>The app's VNDB client and Steam matching.</summary>
    private sealed class Resolver : IInboxResolver
    {
        public async Task<InboxResolution> VndbAsync(string vnId, CancellationToken ct)
        {
            var got = await App.Services.Vndb.DiscoverByIdsAsync([vnId], VndbDiscovery.VnFields, ct);
            return got.FirstOrDefault() is { } vn ? InboxResolution.One(vn) : InboxResolution.None($"{vnId} isn't on VNDB.");
        }

        public async Task<InboxResolution> SteamAsync(int appId, CancellationToken ct)
        {
            var releases = await App.Services.Vndb.ReleasesBySteamAppIdAsync(appId, ct);
            var cands = InboxSteam.Candidates(appId, releases);
            string? how = null;
            if (cands.Count == 0 && DemoParent(appId) is int parent)
            {
                // not on VNDB under the demo's own AppID: Steam's app data names its full game
                releases = await App.Services.Vndb.ReleasesBySteamAppIdAsync(parent, ct);
                cands = InboxSteam.Candidates(parent, releases);
                how = $"Steam demo {appId} of {parent}";
            }
            if (cands.Count == 0) return InboxResolution.None($"No VNDB work lists Steam app {appId}.");
            if (cands.Count > 1) return InboxResolution.Many(cands, $"Steam app {appId} matches {cands.Count} works on VNDB. Choose one.");
            var c = cands[0];
            var got = await App.Services.Vndb.DiscoverByIdsAsync([c.VnId], VndbDiscovery.VnFields, ct);
            if (got.FirstOrDefault() is not { } vn) return InboxResolution.None($"{c.VnId} isn't on VNDB.");
            if (c.Trial) how ??= "from a demo's store page (the demo isn't counted as owned)";
            return InboxResolution.One(vn, how);
        }

        private static int? DemoParent(int appId)
        {
            try
            {
                if (App.Services.DetectSteamRoot() is not { } root) return null;
                var k = Core.Steam.SteamAppInfo.Read(root, [appId]);
                return k.TryGetValue(appId, out var kind) && kind.IsDemo && kind.ParentAppId is int p and > 0 ? p : null;
            }
            catch (Exception ex) { Log.Warn($"Add from phone: Steam app data not read ({ex.Message})"); return null; }
        }
    }

    /// <summary>Windows DPAPI (current user) through crypt32, so no extra package is needed.</summary>
    private static class Dpapi
    {
        [StructLayout(LayoutKind.Sequential)] private struct Blob { public int Size; public IntPtr Data; }
        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CryptProtectData(ref Blob input, string? desc, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, ref Blob output);
        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CryptUnprotectData(ref Blob input, IntPtr desc, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, ref Blob output);
        [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr h);
        private const int UiForbidden = 0x1;

        public static byte[] Protect(byte[] data) => Run(data, true);
        public static byte[] Unprotect(byte[] data) => Run(data, false);

        private static byte[] Run(byte[] data, bool protect)
        {
            var h = GCHandle.Alloc(data, GCHandleType.Pinned);
            try
            {
                var input = new Blob { Size = data.Length, Data = h.AddrOfPinnedObject() };
                var output = new Blob();
                bool ok = protect ? CryptProtectData(ref input, "VN Library phone inbox", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, UiForbidden, ref output)
                                  : CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, UiForbidden, ref output);
                if (!ok) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                try { var r = new byte[output.Size]; Marshal.Copy(output.Data, r, 0, output.Size); return r; }
                finally { LocalFree(output.Data); }
            }
            finally { h.Free(); }
        }
    }
}
