using System.Text.Json.Serialization;
using VNLibrary.Core.Storage;

namespace VNLibrary.Core.Models;

/// <summary>
/// v1.53 My Artwork: pictures the user keeps for a title (from a preview, the current background, a rotation picture) without
/// applying them. The originals live in the shared content-addressed picture pool (<see cref="WallpaperSetStore.Folder"/>,
/// named by their SHA-1), so the same bytes are stored once whether they are in the gallery, a wallpaper set, a background or a
/// poster; a gallery item only refers to its file. Removing an item never deletes a file something else still uses (the pool's
/// garbage collection counts gallery items, sets, backgrounds and covers).
/// </summary>
public sealed class MyArtworkItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>The title it belongs to: a library card's id ("N" format) or a saved work ("want:v1234").</summary>
    public string Owner { get; set; } = "";
    /// <summary>The original in the pool, relative to the data folder (art\rotations\&lt;sha1&gt;.jpg).</summary>
    public string File { get; set; } = "";
    public int Width { get; set; }
    public int Height { get; set; }
    /// <summary>Where it came from ("wallhaven.cc", "local file", "current background"…) and its page when known.</summary>
    public string? Source { get; set; }
    public string? Page { get; set; }
    public DateTime AddedUtc { get; set; } = DateTime.UtcNow;

    [JsonIgnore] public string SizeText => Width > 0 && Height > 0 ? $"{Width}×{Height}" : "size unknown";
}

public sealed class MyArtworkDoc
{
    public int Version { get; set; } = 1;
    public List<MyArtworkItem> Items { get; set; } = new();
}

public sealed class MyArtworkStore
{
    public const string FileName = "my-artwork.json";
    private readonly string _root;
    private readonly object _gate = new();
    public MyArtworkDoc Doc { get; private set; }

    public MyArtworkStore(string root)
    {
        _root = root;
        Doc = Load();
    }

    public string PathName => System.IO.Path.Combine(_root, FileName);

    private MyArtworkDoc Load()
    {
        try { return System.IO.File.Exists(PathName) ? JsonFile.Read<MyArtworkDoc>(PathName) ?? new() : new(); }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            Log.Warn($"My Artwork: {FileName} unreadable ({ex.Message}); starting empty (the file is left as it is)");
            return new() { Version = -1 };
        }
    }

    public void Save()
    {
        lock (_gate)
        {
            if (Doc.Version < 0) { Log.Warn("My Artwork: not saved (the file couldn't be read at start)"); return; }
            try { JsonFile.Write(PathName, Doc); }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { Log.Warn($"My Artwork: not saved ({ex.Message})"); }
        }
    }

    public static string OwnerOf(Guid entryId) => entryId.ToString("N");
    public static string OwnerOfWant(string vnId) => "want:" + vnId;

    public IReadOnlyList<MyArtworkItem> For(string owner) => Doc.Items.Where(i => i.Owner == owner).OrderByDescending(i => i.AddedUtc).ToList();

    /// <summary>Adds a pool file to a title's gallery; the same file twice for one title is one item (returned with <c>Existed</c>).</summary>
    public (MyArtworkItem Item, bool Existed) Add(string owner, string poolFile, int width, int height, string? source, string? page)
    {
        var have = Doc.Items.FirstOrDefault(i => i.Owner == owner && string.Equals(i.File, poolFile, StringComparison.OrdinalIgnoreCase));
        if (have is not null) return (have, true);
        var it = new MyArtworkItem { Owner = owner, File = poolFile, Width = width, Height = height, Source = source, Page = page };
        Doc.Items.Add(it);
        return (it, false);
    }

    public bool Remove(Guid id) => Doc.Items.RemoveAll(i => i.Id == id) > 0;

    /// <summary>Every pool file the gallery refers to (for the pool's garbage collection).</summary>
    public IEnumerable<string> Files => Doc.Items.Select(i => i.File);
}

/// <summary>
/// v1.53 a poster's crop: the 2:3 part of a picture a card shows, from the framing chosen in the poster editor (Fill, focus point,
/// zoom). The same rule draws the editor's frame and crops the saved cover for Library and Details, so what was framed is what shows.
/// </summary>
public static class PosterCrop
{
    public const double Aspect = 2.0 / 3.0;

    /// <summary>The source rectangle (pixels) the card shows.</summary>
    public static (int X, int Y, int W, int H) SourceRect(int imageW, int imageH, ArtFraming? framing)
    {
        if (imageW <= 0 || imageH <= 0) return (0, 0, 0, 0);
        const double fw = 600, fh = 900;
        var f = (framing ?? ArtFraming.Default).Normalize() with { Fit = ArtFit.Fill };
        var r = ArtFramingMath.Layout(imageW, imageH, fw, fh, f);
        double s = r.Width / imageW;
        double x = -r.X / s, y = -r.Y / s, w = fw / s, h = fh / s;
        int ix = (int)Math.Clamp(Math.Round(x), 0, imageW - 1), iy = (int)Math.Clamp(Math.Round(y), 0, imageH - 1);
        int iw = (int)Math.Clamp(Math.Round(w), 1, imageW - ix), ih = (int)Math.Clamp(Math.Round(h), 1, imageH - iy);
        return (ix, iy, iw, ih);
    }
}
