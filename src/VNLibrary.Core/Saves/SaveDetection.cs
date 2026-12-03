using System.Text;
using System.Text.RegularExpressions;
using VNLibrary.Core.Models;

namespace VNLibrary.Core.Saves;

/// <summary>
/// v1.23 Phase 5A: read-only save detection for one verified edition.
/// <para>
/// Supported: <b>Wonderful Everyday: Down the Rabbit-Hole</b>, Steam AppID 658620 (BGI engine, BGI.exe). Saves live in the
/// install folder's <c>UserData</c> directory as <c>Subarashikihibi10th###.sud</c> (the prefix the current BGI.exe writes;
/// <c>SubarashikihibiENG###.sud</c> is the same format written by an earlier build). Verified on the real install
/// (2026-12-01, 26 saves, with a fan translation patch applied): each save starts with the time it was made (a Windows
/// SYSTEMTIME that matched the file's modification time within a second on every file), the in-game day label (Shift-JIS),
/// the chapter label, and a 320×240 24-bit thumbnail at 0x100, followed by the engine's "SDC FORMAT" state block at 0x38500.
/// </para>
/// <para>
/// Nothing is ever written. Only the known save folder is listed; other files there (settings, temporary files, anything not
/// named and shaped like a save) are ignored. The slot number is not shown: the file index has not been verified against the
/// game's own save screen. Nothing is inferred about the current chapter, route, ending or which save was loaded last.
/// </para>
/// </summary>
public static class SaveDetection
{
    public const int WonderfulEverydayAppId = 658620;
    public const string WonderfulEverydayEdition = "Wonderful Everyday: Down the Rabbit-Hole (Steam, BGI)";

    /// <summary>Where the supported edition keeps its saves, or null when the entry isn't that edition.</summary>
    /// <param name="steamInstallDir">Resolves a Steam AppID to its install folder (null when not installed).</param>
    /// <param name="overrideDir">Verification only: a fixture folder used instead of the real one.</param>
    public static SaveLocation? LocationFor(LibraryEntry entry, Func<int, string?> steamInstallDir, string? overrideDir = null)
    {
        if (entry.Source != EntrySource.Steam || entry.SteamAppId != WonderfulEverydayAppId) return null;
        if (overrideDir is { Length: > 0 }) return new SaveLocation(WonderfulEverydayEdition, overrideDir, BgiSudFormat.Instance, IsOverride: true);
        string? install = null;
        try { install = steamInstallDir(WonderfulEverydayAppId); } catch (Exception ex) { Log.Warn($"Saves: Steam install folder for {WonderfulEverydayAppId} not resolved: {ex.Message}"); }
        return new SaveLocation(WonderfulEverydayEdition, install is null ? null : Path.Combine(install, "UserData"), BgiSudFormat.Instance);
    }

    /// <summary>List the save folder and read the save headers (off the UI thread). Never throws; never writes.</summary>
    public static SaveSummary Scan(SaveLocation location, CancellationToken ct = default)
    {
        var dir = location.Folder;
        if (dir is null) return new SaveSummary(location, SaveState.NotInstalled, null, 0, 0, null);
        IEnumerable<FileInfo> files;
        try
        {
            var info = new DirectoryInfo(dir);
            if (!info.Exists) return new SaveSummary(location, SaveState.FolderMissing, null, 0, 0, null);
            files = info.EnumerateFiles("*", SearchOption.TopDirectoryOnly).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return new SaveSummary(location, SaveState.Unreadable, null, 0, 0, ex.Message);
        }
        var saves = new List<SaveFile>();
        int skipped = 0, unreadable = 0;
        string? lastProblem = null;
        foreach (var f in files)
        {
            ct.ThrowIfCancellationRequested();
            if (!location.Format.NameMatches(f.Name)) continue; // not a save of this edition: settings, temp files, anything else
            var (save, problem) = ReadWithRetry(location.Format, f, ct);
            if (save is not null) saves.Add(save);
            else
            {
                skipped++;
                if (problem is SaveReadProblem.Unreadable) unreadable++;
                lastProblem = $"{f.Name}: {problem}";
            }
        }
        if (skipped > 0) Log.Info($"Saves: {skipped} file(s) named like saves were skipped ({lastProblem})");
        if (saves.Count == 0)
            return new SaveSummary(location, unreadable > 0 ? SaveState.Unreadable : SaveState.NoSaves, null, 0, skipped, unreadable > 0 ? lastProblem : null);
        var newest = Newest(saves)!;
        return new SaveSummary(location, SaveState.Found, newest, saves.Count, skipped, null);
    }

    /// <summary>The newest save by the time recorded inside it (the file time only breaks ties).</summary>
    public static SaveFile? Newest(IEnumerable<SaveFile> saves) =>
        saves.OrderByDescending(s => s.SavedLocal).ThenByDescending(s => s.ModifiedUtc).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault();

    /// <summary>A file being written fails the header check or changes size while read: one short retry, then it is skipped.</summary>
    private static (SaveFile?, SaveReadProblem?) ReadWithRetry(ISaveFormat format, FileInfo f, CancellationToken ct)
    {
        for (int attempt = 0; ; attempt++)
        {
            var (save, problem) = TryRead(format, f);
            if (save is not null || attempt >= 1 || problem is SaveReadProblem.NotASave) return (save, problem);
            ct.WaitHandle.WaitOne(150);
            f.Refresh();
        }
    }

    private static (SaveFile?, SaveReadProblem?) TryRead(ISaveFormat format, FileInfo f)
    {
        try
        {
            f.Refresh();
            if (!f.Exists) return (null, SaveReadProblem.Changed);
            long before = f.Length;
            DateTime modified = f.LastWriteTimeUtc;
            byte[] head;
            using (var s = new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.SequentialScan))
            {
                head = new byte[Math.Min(format.HeaderBytes, s.Length)];
                s.ReadExactly(head);
            }
            f.Refresh();
            if (!f.Exists || f.Length != before || f.LastWriteTimeUtc != modified) return (null, SaveReadProblem.Changed);
            var header = format.ReadHeader(head, before);
            if (header is null) return (null, SaveReadProblem.NotASave);
            return (new SaveFile(f.FullName, f.Name, modified, before, header.SavedLocal, header.DayLabel, header.ChapterLabel, header.HasThumbnail), null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or EndOfStreamException)
        {
            return (null, ex is UnauthorizedAccessException ? SaveReadProblem.Unreadable : SaveReadProblem.Changed);
        }
    }

    /// <summary>The save's thumbnail (only on request), re-validated against the file as it is now. Null when it changed or has none.</summary>
    public static SaveThumbnail? ReadThumbnail(SaveLocation location, SaveFile save)
    {
        try
        {
            var f = new FileInfo(save.Path);
            if (!f.Exists || f.Length != save.Length || f.LastWriteTimeUtc != save.ModifiedUtc) return null; // replaced since the scan
            using var s = new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return location.Format.ReadThumbnail(s);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or EndOfStreamException) { Log.Warn($"Saves: thumbnail of {save.Name} not read: {ex.Message}"); return null; }
    }

    // ---------- Wording (shared by Desktop and TV Mode) ----------

    /// <summary>"Newest save" (the time is recorded in the save) or "Most recently modified save" (file time only).</summary>
    public static string Heading(SaveSummary s) => s.Newest is { SavedLocal: not null } ? "Newest save" : "Most recently modified save";

    public static string WhenText(SaveFile f, DateTime nowLocal)
    {
        var t = f.SavedLocal ?? f.ModifiedUtc.ToLocalTime();
        string day = t.Date == nowLocal.Date ? "Today" : t.Date == nowLocal.Date.AddDays(-1) ? "Yesterday"
            : t.Year == nowLocal.Year ? t.ToString("MMM d", System.Globalization.CultureInfo.InvariantCulture) : t.ToString("MMM d, yyyy", System.Globalization.CultureInfo.InvariantCulture);
        return $"{(f.SavedLocal is null ? "Modified" : "Saved")} {day}, {t:HH:mm}";
    }

    /// <summary>The labels the game stored in the save (day and chapter), as written; empty when there are none.</summary>
    public static string LabelText(SaveFile f) =>
        string.Join("  ·  ", new[] { f.ChapterLabel, f.DayLabel }.Where(x => !string.IsNullOrWhiteSpace(x)));

    public static string StateText(SaveSummary s) => s.State switch
    {
        SaveState.NotInstalled => "Not installed on this PC, so there are no saves to show.",
        SaveState.FolderMissing => "No save folder yet. It appears after the first save in the game.",
        SaveState.NoSaves => s.Skipped > 0 ? "No readable saves (files that don't look like saves are ignored)." : "No saves yet.",
        SaveState.Unreadable => "The save folder couldn't be read right now.",
        _ => s.Count == 1 ? "1 save" : $"{s.Count} saves",
    };
}

public enum SaveState { Found, NoSaves, FolderMissing, NotInstalled, Unreadable }

public enum SaveReadProblem { NotASave, Changed, Unreadable }

public sealed record SaveLocation(string Edition, string? Folder, ISaveFormat Format, bool IsOverride = false);

/// <summary>One valid save. <see cref="SavedLocal"/> is the time stored inside the save (local time, as the game wrote it).</summary>
public sealed record SaveFile(string Path, string Name, DateTime ModifiedUtc, long Length, DateTime? SavedLocal, string? DayLabel, string? ChapterLabel, bool HasThumbnail);

public sealed record SaveSummary(SaveLocation Location, SaveState State, SaveFile? Newest, int Count, int Skipped, string? Problem);

public sealed record SaveHeader(DateTime? SavedLocal, string? DayLabel, string? ChapterLabel, bool HasThumbnail);

/// <summary>Raw 24-bit pixels, top-down, blue-green-red (as stored in the save).</summary>
public sealed record SaveThumbnail(int Width, int Height, byte[] Bgr24);

public interface ISaveFormat
{
    /// <summary>Bytes read for the header check (no more is read while scanning).</summary>
    int HeaderBytes { get; }
    bool NameMatches(string fileName);
    SaveHeader? ReadHeader(ReadOnlySpan<byte> head, long fileLength);
    SaveThumbnail? ReadThumbnail(Stream s);
}

/// <summary>BGI <c>.sud</c> saves of Wonderful Everyday (see <see cref="SaveDetection"/>).</summary>
public sealed partial class BgiSudFormat : ISaveFormat
{
    public static readonly BgiSudFormat Instance = new();
    public const int ThumbOffset = 0x100, ThumbWidth = 320, ThumbHeight = 240, StateOffset = 0x38500;
    private static readonly byte[] StateMarker = "SDC FORMAT"u8.ToArray();
    public int HeaderBytes => StateOffset + StateMarker.Length;

    [GeneratedRegex(@"^Subarashikihibi(10th|ENG)\d{3}\.sud$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NameRegex();

    public bool NameMatches(string fileName) => NameRegex().IsMatch(fileName);

    static BgiSudFormat() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public SaveHeader? ReadHeader(ReadOnlySpan<byte> head, long fileLength)
    {
        if (head.Length < HeaderBytes || fileLength < HeaderBytes) return null;
        if (!head.Slice(StateOffset, StateMarker.Length).SequenceEqual(StateMarker)) return null;
        DateTime? saved = SystemTime(head[..16]);
        if (saved is null) return null; // every verified save has a valid time; anything else isn't trusted as a save
        return new SaveHeader(saved, Text(head[0x10..0x60]), Text(head[0x60..0xEE]), HasThumbnail: true);
    }

    public SaveThumbnail? ReadThumbnail(Stream s)
    {
        if (s.Length < HeaderBytes) return null;
        var marker = new byte[StateMarker.Length];
        s.Position = StateOffset;
        s.ReadExactly(marker);
        if (!marker.AsSpan().SequenceEqual(StateMarker)) return null;
        var px = new byte[ThumbWidth * ThumbHeight * 3];
        s.Position = ThumbOffset;
        s.ReadExactly(px);
        return new SaveThumbnail(ThumbWidth, ThumbHeight, px);
    }

    /// <summary>A Windows SYSTEMTIME (8 little-endian words); null unless every field is in range.</summary>
    public static DateTime? SystemTime(ReadOnlySpan<byte> b)
    {
        if (b.Length < 16) return null;
        Span<int> w = stackalloc int[8];
        for (int i = 0; i < 8; i++) w[i] = b[i * 2] | (b[i * 2 + 1] << 8);
        int y = w[0], mo = w[1], dow = w[2], d = w[3], h = w[4], mi = w[5], sec = w[6], ms = w[7];
        if (y is < 2000 or > 2100 || mo is < 1 or > 12 || dow > 6 || d < 1 || d > DateTime.DaysInMonth(y, mo) || h > 23 || mi > 59 || sec > 59 || ms > 999) return null;
        return new DateTime(y, mo, d, h, mi, sec, DateTimeKind.Local);
    }

    /// <summary>A zero-terminated Shift-JIS label; null when empty or not clean text.</summary>
    public static string? Text(ReadOnlySpan<byte> field)
    {
        int end = field.IndexOf((byte)0);
        var raw = end < 0 ? field : field[..end];
        if (raw.IsEmpty) return null;
        string t;
        try { t = Encoding.GetEncoding(932, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback).GetString(raw); }
        catch (DecoderFallbackException) { return null; }
        t = t.Trim();
        return t.Length == 0 || t.Any(c => char.IsControl(c)) ? null : t;
    }
}
