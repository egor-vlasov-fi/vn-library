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
    public static async Task<WantToReadItem?> RefreshDetailsAsync(string vnId, CancellationToken ct = default)
    {
        vnId = WantToRead.NormalizeId(vnId) ?? vnId;
        lock (Fetching) if (!Fetching.Add(vnId)) return null;
        try
        {
            var client = App.Services.Vndb;
            var vn = await client.GetVnAsync(vnId, ct);
            var releases = await client.ReleasesForVnAsync(vnId, ct);
            if (Get(vnId) is not { } current) return null; // removed meanwhile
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
            if (Get(vnId) is null) return null;
            Save(item);
            Log.Info($"Want to read: details for {vnId}: synopsis {(string.IsNullOrEmpty(item.Description) ? "none" : $"{item.Description.Length} chars")}, {item.Releases.Count} releases, Steam AppIDs [{string.Join(",", item.SteamAppIds)}], cover {(item.CoverHidden ? "hidden (content filter)" : item.CoverFile is null ? "not cached" : "cached")}");
            return item;
        }
        catch (OperationCanceledException) { return null; }
        catch (VndbException ex) { Log.Warn($"Want to read: details for {vnId} not fetched ({ex.Kind}): {ex.Message}"); return null; }
        finally { lock (Fetching) Fetching.Remove(vnId); }
    }

    /// <summary>The cached cover (null when hidden by the content filter or not cached).</summary>
    public static ImageSource? Cover(WantToReadItem item, int decodeWidth = 300) =>
        item.CoverHidden || item.CoverFile is null ? null : Art.Load(Path.Combine(App.Services.Paths.Root, item.CoverFile), decodeWidth);
}
