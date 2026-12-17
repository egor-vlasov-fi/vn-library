using System.IO;
using VNLibrary.Core;
using VNLibrary.Core.Models;

namespace VNLibrary;

/// <summary>
/// v1.62 My Artwork in its saved orientation. A quarter turn is saved with the framing of whatever uses the picture: the title's
/// background (<c>BackgroundFraming.Rotate</c>) or its wallpaper rotation's entry for the same pooled file. The wallpaper drew it
/// turned, but Details › My Artwork (thumbnail, selected preview, full-screen viewer) and the item's sheet decoded the file as stored,
/// so Tsui no Sora's group illustration showed sideways there. All of them now ask <see cref="MyArtTurn"/> and turn the decoded copy
/// (<see cref="Services.Art.LoadTurned"/>); the file and the pool are untouched, and nothing is cached under a turned key, so a new
/// turn (Apply in the preview) shows the next time the strip loads and is never applied twice.
/// </summary>
public partial class MainWindow
{
    /// <summary>The saved quarter turn (0, 90, 180, 270) for the pooled file <paramref name="poolFile"/> of the card <paramref name="entryId"/>:
    /// its background's framing when the background is this file, else the entry of its rotation that holds this file (the one shown
    /// now first), else 0.</summary>
    private int MyArtTurn(Guid entryId, string? poolFile) => ArtFraming.CleanRotate(MyArtSavedFraming(entryId, poolFile)?.Rotate ?? 0);

    /// <summary>v1.62 the whole saved framing (turn, crop, fit, focus) behind <see cref="MyArtTurn"/>, or null when nothing uses the file.
    /// The preview opened from My Artwork starts from it, so it shows the picture as saved and "Update framing in rotation" appears
    /// as soon as the turn (or anything else) differs.</summary>
    private ArtFraming? MyArtSavedFraming(Guid entryId, string? poolFile)
    {
        if (string.IsNullOrEmpty(poolFile)) return null;
        string? full = Full(poolFile);
        if (full is null) return null;
        bool Same(string? rel) => rel is not null && Full(rel) is { } f && string.Equals(f, full, StringComparison.OrdinalIgnoreCase);
        var vm = AllCards().FirstOrDefault(v => v.Id == entryId);
        if (vm is not null && Same(vm.Model.BackgroundFile)) return (vm.Model.BackgroundFraming ?? ArtFraming.Default).Normalize();
        if (Rot.SetOf(entryId) is { } set)
        {
            Rot.Doc.Current.TryGetValue(entryId, out var cur);
            if (set.Entries.Where(e => Same(e.File)).OrderByDescending(e => e.Id == cur).FirstOrDefault() is { } hit) return (hit.Framing ?? ArtFraming.Default).Normalize();
        }
        return null;

        string? Full(string p)
        {
            try { return Path.GetFullPath(Path.IsPathRooted(p) ? p : S.Paths.ResolveArt(p) ?? p); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
        }

    }
}
