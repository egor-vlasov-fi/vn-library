namespace VNLibrary.Core.Models;

/// <summary>
/// v1.18 Play Next: one queued library entry. Keyed by the entry's stable id (never the title), so two editions of the same
/// novel queue separately. The title and edition are a snapshot taken when queued, so an entry deleted from the library later
/// still shows a readable row that can be removed.
/// </summary>
public sealed record PlayNextItem(Guid Id, string Title, string? Edition, DateTime AddedUtc);

/// <summary>
/// v1.18 Play Next queue: an ordered list without duplicates. Only explicit user actions change it (add, remove, move);
/// launching, exiting and status changes never consume an entry. Persisted in preview-data.json (see <see cref="Storage.PreviewSidecar"/>).
/// </summary>
public sealed class PlayNextQueue
{
    private readonly List<PlayNextItem> _items = new();

    public PlayNextQueue() { }
    public PlayNextQueue(IEnumerable<PlayNextItem> items)
    {
        foreach (var i in items) if (i.Id != Guid.Empty && !Contains(i.Id)) _items.Add(i);
    }

    public IReadOnlyList<PlayNextItem> Items => _items;
    public int Count => _items.Count;
    public bool Contains(Guid id) => _items.Any(i => i.Id == id);
    public int IndexOf(Guid id) => _items.FindIndex(i => i.Id == id);

    /// <summary>Adds the entry at the end. False (and no change) when it is already queued.</summary>
    public bool Add(LibraryEntry e, DateTime nowUtc)
    {
        if (Contains(e.Id)) return false;
        _items.Add(new PlayNextItem(e.Id, e.Title, string.IsNullOrWhiteSpace(e.Edition) ? null : e.Edition, nowUtc));
        return true;
    }

    /// <summary>Removes the entry; returns its former index, or -1 when it wasn't queued.</summary>
    public int Remove(Guid id)
    {
        int i = IndexOf(id);
        if (i >= 0) _items.RemoveAt(i);
        return i;
    }

    /// <summary>Moves the entry by <paramref name="delta"/> places (clamped). Returns its new index, or -1 when it isn't queued.</summary>
    public int Move(Guid id, int delta)
    {
        int i = IndexOf(id);
        if (i < 0) return -1;
        int to = Math.Clamp(i + delta, 0, _items.Count - 1);
        if (to == i) return i;
        var item = _items[i];
        _items.RemoveAt(i);
        _items.Insert(to, item);
        return to;
    }

    /// <summary>Refresh the title snapshots of entries still in the library (a rename shows up; deleted entries keep theirs).</summary>
    public bool RefreshSnapshots(IEnumerable<LibraryEntry> library)
    {
        bool changed = false;
        var byId = library.GroupBy(e => e.Id).ToDictionary(g => g.Key, g => g.First());
        for (int i = 0; i < _items.Count; i++)
        {
            if (!byId.TryGetValue(_items[i].Id, out var e)) continue;
            var ed = string.IsNullOrWhiteSpace(e.Edition) ? null : e.Edition;
            if (_items[i].Title == e.Title && _items[i].Edition == ed) continue;
            _items[i] = _items[i] with { Title = e.Title, Edition = ed };
            changed = true;
        }
        return changed;
    }

    /// <summary>The id of the entry that remains closest to a removed one (same index, else the one before), or null when empty.</summary>
    public Guid? NearestTo(int removedIndex) =>
        _items.Count == 0 ? null : _items[Math.Clamp(removedIndex, 0, _items.Count - 1)].Id;
}

public enum InstallState { Installed, NotInstalled, Unknown }

/// <summary>v1.18: whether an edition can be started now, from what is on disk (no network, no Steam calls).</summary>
public static class InstallCheck
{
    /// <summary>
    /// Standalone: the executable exists. Steam: the library's appmanifest and the install folder exist. A Steam edition without
    /// a recorded install folder is <see cref="InstallState.Unknown"/> (Steam itself decides when it is started).
    /// </summary>
    public static InstallState Of(LibraryEntry e)
    {
        try
        {
            if (e.Source == EntrySource.Local)
                return !string.IsNullOrWhiteSpace(e.ExePath) && File.Exists(e.ExePath) ? InstallState.Installed : InstallState.NotInstalled;
            if (e.SteamAppId is not int app || string.IsNullOrWhiteSpace(e.SteamInstallDir) || string.IsNullOrWhiteSpace(e.SteamLibraryPath))
                return InstallState.Unknown;
            bool manifest = File.Exists(Path.Combine(e.SteamLibraryPath!, "steamapps", $"appmanifest_{app}.acf"));
            return manifest && Directory.Exists(e.SteamInstallDir) ? InstallState.Installed : InstallState.NotInstalled;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return InstallState.Unknown;
        }
    }

    /// <summary>Launchable now: installed, or a Steam edition whose install state isn't recorded (Steam handles it).</summary>
    public static bool CanLaunch(InstallState s) => s != InstallState.NotInstalled;

    public static string Label(LibraryEntry e, InstallState s) => s switch
    {
        InstallState.Installed => "Installed",
        InstallState.NotInstalled => e.Source == EntrySource.Steam ? "Not installed in Steam" : string.IsNullOrWhiteSpace(e.ExePath) ? "Not installed · no copy linked" : "Game file not found", // v1.59 a card added without a copy
        _ => "Install state unknown",
    };
}

/// <summary>v1.18: how one queued entry shows in the Play Next list.</summary>
public enum PlayNextState { Ready, Unavailable, Removed }

public sealed record PlayNextRow(PlayNextItem Item, int Position, LibraryEntry? Entry, PlayNextState State, string Label, bool IsUpNext);

public static class PlayNextRows
{
    /// <summary>
    /// The rows in queue order. The first launchable entry is "Up next"; unavailable and deleted entries keep their place with a
    /// clear label. <paramref name="install"/> is injectable for tests.
    /// </summary>
    public static List<PlayNextRow> Build(PlayNextQueue queue, IEnumerable<LibraryEntry> library, Func<LibraryEntry, InstallState>? install = null)
    {
        install ??= InstallCheck.Of;
        var byId = library.GroupBy(e => e.Id).ToDictionary(g => g.Key, g => g.First());
        var rows = new List<PlayNextRow>();
        bool upNextTaken = false;
        for (int i = 0; i < queue.Items.Count; i++)
        {
            var item = queue.Items[i];
            if (!byId.TryGetValue(item.Id, out var e))
            {
                rows.Add(new PlayNextRow(item, i + 1, null, PlayNextState.Removed, "Removed from library", false));
                continue;
            }
            var s = install(e);
            if (!InstallCheck.CanLaunch(s))
            {
                rows.Add(new PlayNextRow(item, i + 1, e, PlayNextState.Unavailable, $"Unavailable · {InstallCheck.Label(e, s)}", false));
                continue;
            }
            bool up = !upNextTaken;
            upNextTaken = true;
            rows.Add(new PlayNextRow(item, i + 1, e, PlayNextState.Ready, up ? "Up next" : "Ready", up));
        }
        return rows;
    }
}
