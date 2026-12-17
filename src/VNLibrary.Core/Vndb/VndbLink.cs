using VNLibrary.Core.Models;
using VNLibrary.Core.Storage;

namespace VNLibrary.Core.Vndb;

/// <summary>
/// What the user chose in the VNDB dialog. <see cref="ReleaseId"/> null = the work itself (the default flow).
/// <see cref="CoverDownload"/> is a temporary file imported when the link is applied.
/// </summary>
public sealed record VndbLinkResult(string VnId, string? ReleaseId, VndbDetails Details, string? CoverDownload, bool ApplyTitle, bool ApplyCover, VndbExtras? Extras = null);

/// <summary>
/// Applies a VNDB link to an edition. Only VNDB fields change (ids, cached details, the cached VNDB cover, and the title or
/// cover when the user asked): the user's description, banner, background, framing, language override, launch settings,
/// controller settings and play history are never touched. Shared by the one-step link in the library and Edit → Save.
/// </summary>
public static class VndbLink
{
    /// <param name="entry">The edition to update (a working copy).</param>
    /// <param name="previous">The edition as saved before (decides whether the cached VNDB cover can be kept).</param>
    public static void Apply(LibraryEntry entry, LibraryEntry previous, VndbLinkResult r, LibraryStore store)
    {
        // Keep the cached VNDB cover unless a new one was downloaded or the work changed.
        string? coverRel = r.VnId == previous.VndbId ? previous.Vndb?.CoverFile : null;
        if (r.CoverDownload is not null) coverRel = store.ImportArt(entry.Id, r.CoverDownload, ArtKind.VndbCover);
        else if (coverRel is null) store.RemoveArt(entry.Id, ArtKind.VndbCover);

        if (r.ApplyCover && r.CoverDownload is not null && entry.CoverFile is not null)
        {
            store.RemoveArt(entry.Id, ArtKind.Cover); // the user asked for VNDB's cover instead of their own
            entry.CoverFile = null;
        }
        if (r.ApplyTitle && !string.IsNullOrWhiteSpace(r.Details.Title)) entry.Title = r.Details.Title;

        entry.VndbId = r.VnId;
        entry.VndbReleaseId = r.ReleaseId;
        entry.Vndb = r.Details with { CoverFile = coverRel };
        // v1.18 picker cache (length, tags, all languages): new data when fetched, else kept while the work stays the same.
        entry.VndbExtra = r.Extras ?? (previous.VndbExtra is { } x && x.VnId == r.VnId ? x : null);
        // A description identical to VNDB's old text means "follow VNDB": keep following it.
        if (!string.IsNullOrWhiteSpace(entry.Description) && entry.Description.Trim() == (previous.Vndb?.Description ?? "").Trim())
            entry.Description = "";
    }

    /// <summary>v1.67 a work id typed or pasted into the VNDB search: "v88", "V88", "https://vndb.org/v88", "vndb.org/v88/chars".
    /// Null for anything else (a title search).</summary>
    public static string? ParseWorkId(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var m = System.Text.RegularExpressions.Regex.Match(input.Trim(), @"^(?:(?:https?://)?(?:www\.)?vndb\.org/)?[vV](\d{1,7})(?:[/?#].*)?$");
        return m.Success ? "v" + m.Groups[1].Value.TrimStart('0').PadLeft(1, '0') : null;
    }

    /// <summary>Short label of the current link: "work v28806" or "release r143230 (Spanish · PS Vita)".</summary>
    public static string Describe(LibraryEntry e) =>
        e.VndbId is null ? "not linked"
        : e.VndbReleaseId is null ? $"the work itself ({e.VndbId})"
        : $"release {e.VndbReleaseId}{(e.Vndb is { LanguagesFromRelease: true, Languages.Count: > 0 } d ? $" ({string.Join(", ", LanguageOrder.DisplayNames(d.Languages.Select(l => l.Code)))})" : "")}";
}
