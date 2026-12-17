namespace VNLibrary.Core.Models;

/// <summary>v1.63 where a Steam game linked from a news article lives in the launcher.</summary>
public enum NewsLinkKind { External, Library, WantToRead, WantToPlay, Preview }

/// <summary>A linked game's destination: an entry of the active library (Library, Want to read or Want to play) by its exact Steam AppID,
/// else the Steam store page (External).</summary>
/// <remarks>v1.64 <see cref="OtherShelf"/>: the entry is on the shelf that isn't shown (its Details open there); <see cref="NewsLinkKind.Preview"/>:
/// no entry anywhere, so the game's store information opens as a preview inside the launcher (nothing is saved until asked).</remarks>
public sealed record NewsLinkTarget(NewsLinkKind Kind, int AppId, string? Key, string? Title, bool OtherShelf = false)
{
    public bool Internal => Kind != NewsLinkKind.External;
}

/// <summary>
/// v1.63 resolves a Steam AppID from a news card or link to an existing entry. Only the exact AppID counts: a demo, the full game and a
/// similarly named edition each have their own AppID, so a card for the full game never opens the demo's entry or the reverse, and
/// titles are never compared. Library editions first (the card's own AppID), then saved titles (Want to read: the AppIDs VNDB's
/// official, non-patch releases link; Want to play: a "steam:&lt;AppID&gt;" id).
/// </summary>
public static class NewsLinks
{
    public static NewsLinkTarget Resolve(int app,
        IEnumerable<(string Key, int? SteamAppId, string Title)> library,
        IEnumerable<(string Key, IReadOnlyList<int> SteamAppIds, string Title)> wantToRead,
        IEnumerable<(string Id, string Title)> wantToPlay)
    {
        if (app <= 0) return new(NewsLinkKind.External, app, null, null);
        foreach (var e in library)
            if (e.SteamAppId == app) return new(NewsLinkKind.Library, app, e.Key, e.Title);
        foreach (var w in wantToRead)
            if (w.SteamAppIds.Contains(app)) return new(NewsLinkKind.WantToRead, app, w.Key, w.Title);
        string sid = $"steam:{app}";
        foreach (var g in wantToPlay)
            if (string.Equals(g.Id, sid, StringComparison.OrdinalIgnoreCase)) return new(NewsLinkKind.WantToPlay, app, g.Id, g.Title);
        return new(NewsLinkKind.External, app, null, null);
    }

    /// <summary>v1.64 both shelves: the shown shelf's entries first (Library, then its Want list), then the other shelf's, else a preview
    /// inside the launcher (<see cref="NewsLinkKind.Preview"/>) for a real AppID. Still the exact AppID only.</summary>
    public static NewsLinkTarget ResolveAcross(int app,
        IEnumerable<(string Key, int? SteamAppId, string Title)> library, IEnumerable<(string Key, IReadOnlyList<int> SteamAppIds, string Title)> wantToRead, IEnumerable<(string Id, string Title)> wantToPlay,
        IEnumerable<(string Key, int? SteamAppId, string Title)> otherLibrary, IEnumerable<(string Key, IReadOnlyList<int> SteamAppIds, string Title)> otherWantToRead, IEnumerable<(string Id, string Title)> otherWantToPlay)
    {
        if (app <= 0) return new(NewsLinkKind.External, app, null, null);
        var here = Resolve(app, library, wantToRead, wantToPlay);
        if (here.Internal) return here;
        var there = Resolve(app, otherLibrary, otherWantToRead, otherWantToPlay);
        if (there.Internal) return there with { OtherShelf = true };
        return new(NewsLinkKind.Preview, app, null, null);
    }

    /// <summary>The card's second line: what activating it does.</summary>
    public static string ActionLabel(NewsLinkTarget t) => t.Kind switch
    {
        NewsLinkKind.Library => "View Details",
        NewsLinkKind.WantToRead => "View Details · Want to read",
        NewsLinkKind.WantToPlay => "View Details · Want to play",
        NewsLinkKind.Preview => "View Details · not saved yet",
        _ => "Opens in Steam",
    };
}
