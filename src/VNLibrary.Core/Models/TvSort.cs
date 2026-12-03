namespace VNLibrary.Core.Models;

/// <summary>
/// v1.36 the TV Library and Want to read sort orders (each saved on its own, preview sidecar). Dates come from the data as it is:
/// a title without a date (never played, or an older saved title without a saved date) is never given one; it goes after every
/// dated title in both directions, A–Z among themselves. Ties are broken by title, then edition, then id, so the order never
/// depends on the order the data happened to be read in.
/// </summary>
public static class TvSort
{
    // TV Library
    public const string RecentlyPlayed = "RecentlyPlayed", RecentlyAdded = "RecentlyAdded", TitleAsc = "TitleAsc", TitleDesc = "TitleDesc";
    // Want to read
    public const string RecentlySaved = "RecentlySaved", OldestSaved = "OldestSaved";

    public static readonly string[] LibraryModes = [RecentlyPlayed, RecentlyAdded, TitleAsc, TitleDesc];
    public static readonly string[] WantModes = [RecentlySaved, OldestSaved, TitleAsc, TitleDesc];

    /// <summary>Titles compare as the Library always has (current culture, case-insensitive).</summary>
    public static readonly StringComparer TitleComparer = StringComparer.CurrentCultureIgnoreCase;

    /// <summary>
    /// The TV Library order: the saved choice, or (never chosen) the Library's own order (<see cref="LibrarySort"/>: Last played →
    /// Recently played, Title → Title A–Z), so an existing profile sees the order it had.
    /// </summary>
    public static string LibraryMode(string? saved, LibrarySort fallback) =>
        LibraryModes.FirstOrDefault(m => string.Equals(m, saved, StringComparison.OrdinalIgnoreCase))
        ?? (fallback == LibrarySort.LastPlayed ? RecentlyPlayed : TitleAsc);

    public static string WantMode(string? saved) =>
        WantModes.FirstOrDefault(m => string.Equals(m, saved, StringComparison.OrdinalIgnoreCase)) ?? RecentlySaved;

    public static string Label(string mode) => mode switch
    {
        RecentlyPlayed => "Recently played",
        RecentlyAdded => "Recently added",
        RecentlySaved => "Recently saved",
        OldestSaved => "Oldest saved",
        TitleDesc => "Title Z–A",
        _ => "Title A–Z",
    };

    /// <summary>A date the data really has (DateTime.MinValue / default means none was saved).</summary>
    private static DateTime? Known(DateTime? d) => d is { } v && v > DateTime.MinValue.AddDays(1) ? v : null;

    /// <summary>
    /// The TV Library order. Pinned editions stay first (as in every Library order), then the chosen order. A missing date goes
    /// after the dated ones.
    /// </summary>
    public static List<T> Library<T>(IEnumerable<T> items, string mode, Func<T, string> title, Func<T, string?> edition, Func<T, bool> pinned,
        Func<T, DateTime?> played, Func<T, DateTime?> added, Func<T, Guid> id)
    {
        IOrderedEnumerable<T> q = items.OrderByDescending(pinned);
        q = mode switch
        {
            RecentlyPlayed => q.ThenBy(x => Known(played(x)) is null).ThenByDescending(x => Known(played(x)) ?? DateTime.MinValue),
            RecentlyAdded => q.ThenBy(x => Known(added(x)) is null).ThenByDescending(x => Known(added(x)) ?? DateTime.MinValue),
            _ => q,
        };
        q = mode == TitleDesc ? q.ThenByDescending(title, TitleComparer).ThenByDescending(x => edition(x) ?? "", TitleComparer)
                              : q.ThenBy(title, TitleComparer).ThenBy(x => edition(x) ?? "", TitleComparer);
        return q.ThenBy(id).ToList();
    }

    /// <summary>The Want to read order (newest saved first by default). A title without a saved date goes last in both date orders.</summary>
    public static List<WantToReadItem> Want(IEnumerable<WantToReadItem> items, string mode)
    {
        var list = items.ToList();
        IOrderedEnumerable<WantToReadItem> q = mode switch
        {
            OldestSaved => list.OrderBy(x => Known(x.AddedUtc) is null).ThenBy(x => Known(x.AddedUtc) ?? DateTime.MaxValue),
            TitleAsc => list.OrderBy(x => x.Title, TitleComparer),
            TitleDesc => list.OrderByDescending(x => x.Title, TitleComparer),
            _ => list.OrderBy(x => Known(x.AddedUtc) is null).ThenByDescending(x => Known(x.AddedUtc) ?? DateTime.MinValue),
        };
        q = mode == TitleDesc ? q.ThenByDescending(x => x.Title, TitleComparer) : q.ThenBy(x => x.Title, TitleComparer);
        return q.ThenBy(x => x.VnId, StringComparer.OrdinalIgnoreCase).ToList();
    }
}

/// <summary>
/// v1.36 the Details gallery's thumbnail strip: equal cells across the gallery's width. The cell size depends only on the room
/// (window size and UI size), never on how many screenshots a title has, so switching titles never moves the strip or the large
/// picture above it.
/// </summary>
public static class GalleryStrip
{
    public const int MaxCells = 6;

    /// <summary>
    /// How many whole cells fit in <paramref name="room"/> and their width: as many as fit at <paramref name="minUseful"/> or wider
    /// (at least one), each as wide as the room allows up to <paramref name="maxWidth"/> (the height cap that keeps the large
    /// picture its room); when that cap makes cells narrower, more of them may fit.
    /// </summary>
    public static (int Count, double Width) Fit(double room, double gap, double minUseful, double maxWidth)
    {
        if (room <= 0) return (1, Math.Max(1, Math.Min(minUseful, maxWidth)));
        minUseful = Math.Min(minUseful, maxWidth);
        int k = Math.Clamp((int)Math.Floor((room + gap) / (minUseful + gap)), 1, MaxCells);
        double w = Math.Min(maxWidth, (room - (k - 1) * gap) / k);
        int k2 = Math.Clamp((int)Math.Floor((room + gap) / (w + gap)), k, MaxCells);
        return (k2, Math.Floor(w));
    }

    /// <summary>
    /// The first visible cell for <paramref name="selected"/> of <paramref name="n"/> with <paramref name="visible"/> cells: the
    /// window stays put while the selection is inside it with a neighbour beyond it still in view; it moves one step at a time
    /// otherwise, so the selected cell is always visible and, while there are more, never at the very edge.
    /// </summary>
    public static int Window(int n, int visible, int selected, int previousStart)
    {
        if (n <= visible || visible <= 0) return 0;
        selected = Math.Clamp(selected, 0, n - 1);
        int maxStart = n - visible;
        int start = Math.Clamp(previousStart, 0, maxStart);
        int lo = visible >= 3 ? 1 : 0; // keep one neighbour on each side visible when there is room for three
        if (selected - start < lo) start = selected - lo;
        if (start + visible - 1 - selected < lo) start = selected - visible + 1 + lo;
        return Math.Clamp(start, 0, maxStart);
    }

    /// <summary>The large picture's fixed frame in its host: the widest box of <paramref name="aspect"/> that fits.</summary>
    public static (double Width, double Height) Viewport(double hostW, double hostH, double aspect = 16.0 / 9)
    {
        if (hostW <= 0 || hostH <= 0) return (0, 0);
        double w = Math.Floor(Math.Min(hostW, hostH * aspect));
        return (w, Math.Floor(w / aspect));
    }
}
