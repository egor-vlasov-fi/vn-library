using System.IO;
using System.Windows.Media;
using VNLibrary.Core;
using VNLibrary.Core.Models;
using VNLibrary.Core.Vndb;

namespace VNLibrary.Services;

/// <summary>
/// v1.21 Want to read: works saved from Discover on VNDB, kept in preview-data.json (deduplicated by VNDB work id). Saving only
/// stores information: it never launches, imports or opens anything. Details (synopsis without spoiler blocks, releases, Steam
/// store links VNDB lists, and the cover when the content filter allows it) are fetched once in the background so the list
/// works offline afterwards. All calls are on the UI thread except the fetch itself.
/// </summary>
public static class Wishlist
{
    public static event Action? Changed;

    public static List<WantToReadItem> Items() => App.Services.Store.LoadWantToRead();

    public static bool Contains(string? vnId) => WantToRead.Contains(Items(), vnId);

    public static WantToReadItem? Get(string vnId) => Items().FirstOrDefault(i => i.VnId == WantToRead.NormalizeId(vnId));

    public static bool Save(WantToReadItem item)
    {
        var list = WantToRead.Upsert(Items(), item, out bool added);
        App.Services.Store.SaveWantToRead(list);
        Log.Info($"Want to read: {(added ? "saved" : "updated")} {item.VnId} '{item.Title}' ({list.Count} saved)");
        Changed?.Invoke();
        return added;
    }

    public static void Remove(string vnId, string how)
    {
        var item = Get(vnId);
        var list = WantToRead.Remove(Items(), vnId);
        App.Services.Store.SaveWantToRead(list);
        // The cached cover belongs only to the list entry.
        if (item?.CoverFile is { } rel)
            try { var full = Path.Combine(App.Services.Paths.Root, rel); if (File.Exists(full)) File.Delete(full); } catch (Exception ex) { Log.Warn($"Want to read: cover not deleted: {ex.Message}"); }
        Log.Info($"Want to read: removed {vnId} '{item?.Title}' ({how}); {list.Count} saved");
        Changed?.Invoke();
    }

    /// <summary>Remember that a library edition is this work (after an explicit import or a confirmed link).</summary>
    public static void Link(string vnId, Guid entryId)
    {
        if (Get(vnId) is not { } item || item.LinkedEntries.Contains(entryId)) return;
        Save(item with { LinkedEntries = item.LinkedEntries.Append(entryId).ToList() });
        Log.Info($"Want to read: {vnId} linked to library edition {entryId}");
    }

    private static readonly HashSet<string> Fetching = new();

    /// <summary>Fetch the synopsis, releases and cover (VNDB only). Returns the updated item, or null when it failed or was removed.</summary>
    public static async Task<WantToReadItem?> RefreshDetailsAsync(string vnId, CancellationToken ct = default) =>
        (await RefreshAsync(vnId, ct)).Item;

    /// <summary>v1.22: a fetch is running for this work (one request per work at a time).</summary>
    public static bool IsFetching(string vnId) { lock (Fetching) return Fetching.Contains(WantToRead.NormalizeId(vnId) ?? vnId); }

    /// <summary>v1.22 Update from VNDB: the outcome (updated / already up to date / failed with the reason / busy). Saved
    /// details are only replaced when VNDB returned something different; on failure nothing changes.</summary>
    public static async Task<(WantRefreshOutcome Outcome, WantToReadItem? Item, string? Error)> RefreshAsync(string vnId, CancellationToken ct = default)
    {
        vnId = WantToRead.NormalizeId(vnId) ?? vnId;
        lock (Fetching) if (!Fetching.Add(vnId)) return (WantRefreshOutcome.Busy, null, null);
        try
        {
            await DebugNetwork(ct);
            var client = App.Services.Vndb;
            var vn = await client.GetVnAsync(vnId, ct);
            var releases = await client.ReleasesForVnAsync(vnId, ct);
            if (Get(vnId) is not { } current) return (WantRefreshOutcome.Removed, null, null); // removed meanwhile
            var item = WantToRead.WithDetails(current, vn, releases, DateTime.UtcNow);
            if (!item.CoverHidden && item.ImageUrl is { } url && Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == "https" && u.Host.EndsWith("vndb.org"))
            {
                var (rel, full) = App.Services.Store.WantCoverPath(vnId);
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                    if (!File.Exists(full)) await client.DownloadAsync(url, full, ct);
                    item = item with { CoverFile = rel };
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { Log.Warn($"Want to read: cover for {vnId} not cached: {ex.Message}"); }
            }
            if (Get(vnId) is not { } latest) return (WantRefreshOutcome.Removed, null, null);
            if (!WantRefresh.Differs(latest, item))
            {
                // Nothing new: keep the saved item as it is (no rewrite, so the list doesn't rebuild under the controller focus).
                Log.Info($"Want to read: details for {vnId} already up to date");
                return (WantRefreshOutcome.AlreadyUpToDate, latest, null);
            }
            Save(item);
            Log.Info($"Want to read: details for {vnId}: synopsis {(string.IsNullOrEmpty(item.Description) ? "none" : $"{item.Description.Length} chars")}, {item.Releases.Count} releases, Steam AppIDs [{string.Join(",", item.SteamAppIds)}], cover {(item.CoverHidden ? "hidden (content filter)" : item.CoverFile is null ? "not cached" : "cached")}");
            return (WantRefreshOutcome.Updated, item, null);
        }
        catch (OperationCanceledException) { return (WantRefreshOutcome.Failed, null, "The request was cancelled."); }
        catch (VndbException ex) { Log.Warn($"Want to read: details for {vnId} not fetched ({ex.Kind}): {ex.Message}"); return (WantRefreshOutcome.Failed, null, ex.Message); }
        catch (Exception ex) when (ex is IOException or System.Net.Http.HttpRequestException) { Log.Warn($"Want to read: details for {vnId} not fetched: {ex.Message}"); return (WantRefreshOutcome.Failed, null, ex.Message); }
        finally { lock (Fetching) Fetching.Remove(vnId); }
    }

    private static readonly HashSet<string> Prefetching = new();

    /// <summary>
    /// v1.30 after an explicit Save: the media the Want to read page shows, fetched once in the background so it appears without
    /// Update from VNDB. One wide backdrop candidate (full size, the library's backdrop filter) and the first few permitted
    /// screenshot thumbnails; full-size screenshots wait until opened. Already cached files are not fetched again; one prefetch
    /// per work at a time. Failures are quiet (the saved title stays usable offline; Update from VNDB retries).
    /// </summary>
    public static async Task PrefetchMediaAsync(WantToReadItem item, CancellationToken ct = default)
    {
        lock (Prefetching) if (!Prefetching.Add(item.VnId)) return;
        int got = 0;
        try
        {
            var cache = App.Services.Screenshots;
            if (WantPage.ArtCandidates(item).FirstOrDefault() is { } art && cache.TryGet(art.Url) is null && await cache.GetAsync(art.Url) is not null) got++;
            foreach (var s in ScreenshotPicker.Gallery(item.Screenshots).Take(3))
            {
                ct.ThrowIfCancellationRequested();
                if (s.Thumbnail is { } t && cache.TryGet(t) is null && await cache.GetAsync(t) is not null) got++;
            }
            Log.Info($"Want to read: media for {item.VnId} prefetched after Save ({got} new file(s))");
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.Warn($"Want to read: media for {item.VnId} not prefetched: {ex.Message}"); }
        finally { lock (Prefetching) Prefetching.Remove(item.VnId); }
        if (got > 0) System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => Changed?.Invoke());
    }

    /// <summary>Verification only (debug-window launches): VNLIBRARY_DEBUG_VNDB_DELAY_MS slows every details request down,
    /// VNLIBRARY_DEBUG_VNDB_FAIL=1 makes it fail like an unreachable server.</summary>
    private static async Task DebugNetwork(CancellationToken ct)
    {
        if (Environment.GetEnvironmentVariable("VNLIBRARY_DEBUG_WINDOW") is not { Length: > 0 }) return;
        if (int.TryParse(Environment.GetEnvironmentVariable("VNLIBRARY_DEBUG_VNDB_DELAY_MS"), out int ms) && ms > 0)
        {
            Log.Info($"Debug: VNDB details request delayed {ms} ms");
            await Task.Delay(ms, ct);
        }
        if (Environment.GetEnvironmentVariable("VNLIBRARY_DEBUG_VNDB_FAIL") == "1")
            throw new VndbException(VndbErrorKind.Offline, "VNDB couldn't be reached (simulated for testing)");
    }

    /// <summary>The cached cover (null when hidden by the content filter or not cached).</summary>
    public static ImageSource? Cover(WantToReadItem item, int decodeWidth = 300) =>
        item.CoverHidden || item.CoverFile is null ? null : Art.LoadCover(Path.Combine(App.Services.Paths.Root, item.CoverFile), decodeWidth);
}
