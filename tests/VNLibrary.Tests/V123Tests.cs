using System.Text;
using VNLibrary.Core.Models;
using VNLibrary.Core.Saves;
using VNLibrary.Core.Vndb;

namespace VNLibrary.Tests;

/// <summary>v1.23 Phase 5A: read-only save detection (synthetic BGI .sud fixtures; never real saves).</summary>
public sealed class V123SaveTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "vnl-v123-" + Guid.NewGuid().ToString("N"));
    public V123SaveTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    static V123SaveTests() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    /// <summary>A save shaped like the verified ones: SYSTEMTIME, day label, chapter label, 320×240 thumbnail, "SDC FORMAT".</summary>
    private static byte[] Sud(DateTime t, string day, string chapter, byte fill = 0x40, bool marker = true)
    {
        var b = new byte[BgiSudFormat.StateOffset + 64];
        ushort[] st = [(ushort)t.Year, (ushort)t.Month, (ushort)t.DayOfWeek, (ushort)t.Day, (ushort)t.Hour, (ushort)t.Minute, (ushort)t.Second, 0];
        for (int i = 0; i < 8; i++) BitConverter.GetBytes(st[i]).CopyTo(b, i * 2);
        Encoding.GetEncoding(932).GetBytes(day).CopyTo(b, 0x10);
        Encoding.GetEncoding(932).GetBytes(chapter).CopyTo(b, 0x60);
        Array.Fill(b, fill, BgiSudFormat.ThumbOffset, BgiSudFormat.ThumbWidth * BgiSudFormat.ThumbHeight * 3);
        if (marker) "SDC FORMAT"u8.ToArray().CopyTo(b, BgiSudFormat.StateOffset);
        return b;
    }

    private string Write(string name, byte[] data, DateTime? mtime = null)
    {
        var p = Path.Combine(_dir, name);
        File.WriteAllBytes(p, data);
        if (mtime is { } m) File.SetLastWriteTime(p, m);
        return p;
    }

    private SaveLocation Loc() => new(SaveDetection.WonderfulEverydayEdition, _dir, BgiSudFormat.Instance, IsOverride: true);

    [Fact]
    public void Only_the_verified_Steam_edition_is_supported()
    {
        var we = new LibraryEntry { Source = EntrySource.Steam, SteamAppId = 658620, Title = "Subarashiki Hibi" };
        var loc = SaveDetection.LocationFor(we, _ => @"C:\Steam\common\WE");
        Assert.Equal(@"C:\Steam\common\WE\UserData", loc!.Folder);
        Assert.Null(SaveDetection.LocationFor(new LibraryEntry { Source = EntrySource.Steam, SteamAppId = 324160 }, _ => "x"));
        Assert.Null(SaveDetection.LocationFor(new LibraryEntry { Source = EntrySource.Local, ExePath = @"C:\Games\tsui\tsui.exe" }, _ => "x"));
        Assert.Equal(SaveState.NotInstalled, SaveDetection.Scan(SaveDetection.LocationFor(we, _ => null)!).State);
    }

    [Fact]
    public void Header_fields_are_read_and_the_newest_is_by_the_stored_time()
    {
        Write("Subarashikihibi10th000.sud", Sud(new DateTime(2026, 11, 23, 22, 29, 48), "７月１５日", "Down the Rabbit-Hole"));
        // The file time is newer, but the time stored in the save is older: the stored time decides.
        Write("Subarashikihibi10th001.sud", Sud(new DateTime(2026, 11, 20, 10, 0, 0), "７月２日", "It's my own Invention"), DateTime.Now);
        Write("Subarashikihibi10th031.sud", Sud(new DateTime(2026, 12, 1, 0, 14, 24), "７月５日", "Jabberwocky"), new DateTime(2026, 12, 1, 0, 14, 24));
        var s = SaveDetection.Scan(Loc());
        Assert.Equal(SaveState.Found, s.State);
        Assert.Equal(3, s.Count);
        Assert.Equal("Subarashikihibi10th031.sud", s.Newest!.Name);
        Assert.Equal(new DateTime(2026, 12, 1, 0, 14, 24), s.Newest.SavedLocal);
        Assert.Equal("Jabberwocky", s.Newest.ChapterLabel);
        Assert.Equal("７月５日", s.Newest.DayLabel);
        Assert.Equal("Newest save", SaveDetection.Heading(s));
        Assert.Equal("Jabberwocky  ·  ７月５日", SaveDetection.LabelText(s.Newest));
        Assert.Equal("Saved Today, 00:14", SaveDetection.WhenText(s.Newest, new DateTime(2026, 12, 1, 21, 0, 0)));
    }

    [Fact]
    public void Newer_unrelated_and_invalid_files_are_ignored()
    {
        Write("Subarashikihibi10th005.sud", Sud(new DateTime(2026, 11, 25, 13, 32, 13), "７月１４日", "Down the Rabbit-HoleⅡ"));
        var later = DateTime.Now.AddMinutes(5);
        Write("notes.txt", "not a save"u8.ToArray(), later);
        Write("SubarashikihibiSystem.dat", new byte[4096], later);
        Write("Subarashikihibi10th005.sud.bak", Sud(later, "x", "backup"), later);
        Write("Subarashikihibi10th099.sud", new byte[300000], later);                               // right name, no header
        Write("Subarashikihibi10th098.sud", Sud(later, "x", "half", marker: false), later);         // being written: no marker yet
        Write("Subarashikihibi10th097.sud", Sud(later, "x", "short")[..100000], later);              // truncated
        var s = SaveDetection.Scan(Loc());
        Assert.Equal(1, s.Count);
        Assert.Equal(3, s.Skipped);
        Assert.Equal("Subarashikihibi10th005.sud", s.Newest!.Name);
    }

    [Fact]
    public void A_newer_valid_save_becomes_the_newest()
    {
        Write("Subarashikihibi10th030.sud", Sud(new DateTime(2026, 11, 30, 23, 52, 57), "７月４日", "Jabberwocky"));
        Assert.Equal("Subarashikihibi10th030.sud", SaveDetection.Scan(Loc()).Newest!.Name);
        Write("Subarashikihibi10th032.sud", Sud(new DateTime(2026, 12, 1, 21, 2, 53), "", "Looking-glass Insects"));
        var s = SaveDetection.Scan(Loc());
        Assert.Equal("Subarashikihibi10th032.sud", s.Newest!.Name);
        Assert.Null(s.Newest.DayLabel); // an empty label stays empty (nothing is made up)
    }

    [Fact]
    public void Missing_empty_and_unreadable_folders_never_throw()
    {
        Assert.Equal(SaveState.FolderMissing, SaveDetection.Scan(Loc() with { Folder = Path.Combine(_dir, "nope") }).State);
        Assert.Equal(SaveState.NoSaves, SaveDetection.Scan(Loc()).State);
        // A save that is locked for reading by another program is skipped, not an error for Details.
        var p = Write("Subarashikihibi10th001.sud", Sud(new DateTime(2026, 11, 25), "a", "b"));
        using (new FileStream(p, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var s = SaveDetection.Scan(Loc());
            Assert.NotEqual(SaveState.Found, s.State);
            Assert.Equal(1, s.Skipped);
        }
        Assert.Equal(SaveState.Found, SaveDetection.Scan(Loc()).State);
    }

    [Fact]
    public void Thumbnail_is_read_on_request_and_only_from_an_unchanged_file()
    {
        Write("Subarashikihibi10th003.sud", Sud(new DateTime(2026, 11, 25, 13, 17, 41), "d", "c", fill: 0x7F));
        var s = SaveDetection.Scan(Loc());
        var t = SaveDetection.ReadThumbnail(s.Location, s.Newest!);
        Assert.NotNull(t);
        Assert.Equal((320, 240), (t!.Width, t.Height));
        Assert.All(t.Bgr24.Take(30), b => Assert.Equal(0x7F, b));
        // Replaced since the scan (new length): no stale picture.
        Write("Subarashikihibi10th003.sud", Sud(new DateTime(2026, 11, 26), "d", "c").Concat(new byte[10]).ToArray());
        Assert.Null(SaveDetection.ReadThumbnail(s.Location, s.Newest!));
    }

    [Fact]
    public void Scanning_never_writes()
    {
        var p = Write("Subarashikihibi10th003.sud", Sud(new DateTime(2026, 11, 25), "d", "c"), new DateTime(2026, 11, 25, 13, 17, 41));
        File.SetAttributes(p, FileAttributes.ReadOnly);
        try
        {
            var before = (File.GetLastWriteTimeUtc(p), File.ReadAllBytes(p));
            var s = SaveDetection.Scan(Loc());
            SaveDetection.ReadThumbnail(s.Location, s.Newest!);
            Assert.Equal(before.Item1, File.GetLastWriteTimeUtc(p));
            Assert.Equal(before.Item2, File.ReadAllBytes(p));
        }
        finally { File.SetAttributes(p, FileAttributes.Normal); }
    }

    [Theory]
    [InlineData(new byte[] { 0xEA, 7, 12, 0, 2, 0, 1, 0, 0, 0, 14, 0, 24, 0, 0x85, 2 }, true)]   // 2026-12-01 00:14:24.645 (a real header)
    [InlineData(new byte[] { 0xEA, 7, 13, 0, 2, 0, 1, 0, 0, 0, 14, 0, 24, 0, 0, 0 }, false)]     // month 13
    [InlineData(new byte[] { 0xEA, 7, 2, 0, 2, 0, 30, 0, 0, 0, 14, 0, 24, 0, 0, 0 }, false)]     // 30 February
    [InlineData(new byte[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, false)]
    public void SystemTime_is_validated(byte[] raw, bool valid) => Assert.Equal(valid, BgiSudFormat.SystemTime(raw) is not null);
}

public class V123WantPageTests
{
    [Fact]
    public void Primary_action_order()
    {
        Assert.Equal(WantPrimary.OpenInLibrary, WantPage.Primary(1, 1, 1));
        Assert.Equal(WantPrimary.ImportFromSteam, WantPage.Primary(0, 1, 1));
        Assert.Equal(WantPrimary.ViewOnSteam, WantPage.Primary(0, 0, 2));
        Assert.Equal(WantPrimary.OpenOnVndb, WantPage.Primary(0, 0, 0));
    }

    [Fact]
    public void Short_synopsis_keeps_the_first_paragraph_and_cuts_at_a_sentence()
    {
        Assert.Equal("", WantPage.ShortSynopsis(null));
        Assert.Equal("The first paragraph is long enough to stand alone. Two.", WantPage.ShortSynopsis("The first paragraph is long enough to stand alone. Two.\n\nA much later paragraph that is left out."));
        Assert.Equal("Hi. A tiny first paragraph keeps the next one.", WantPage.ShortSynopsis("Hi.\n\nA tiny first paragraph keeps the next one."));
        var longText = string.Join(" ", Enumerable.Repeat("A sentence that keeps going for a while.", 20));
        var s = WantPage.ShortSynopsis(longText, 200);
        Assert.True(s.Length <= 200);
        Assert.EndsWith(".", s);
    }

    [Fact]
    public void Artwork_candidates_use_the_library_backdrop_rule()
    {
        using var filter = VNLibrary.Core.Vndb.ArtFilter.Override(true); // v1.39 the rule with Hide NSFW artwork on
        var item = new WantToReadItem
        {
            VnId = "v17", Title = "x",
            Screenshots = new()
            {
                new VndbImage("https://t.vndb.org/sf/1.jpg", 1600, 1200, 0, 0),   // 4:3: not wide
                new VndbImage("https://t.vndb.org/sf/2.jpg", 1280, 720, 1.5, 0),  // flagged
                new VndbImage("https://t.vndb.org/sf/3.jpg", 1280, 720, 0, 0),    // ok
            },
        };
        Assert.Equal(["https://t.vndb.org/sf/3.jpg"], WantPage.ArtCandidates(item).Select(s => s.Url));
    }

    [Fact]
    public void Screenshots_survive_merges_and_count_as_a_change()
    {
        var a = new WantToReadItem { VnId = "v17", Title = "x", DetailsUtc = DateTime.UtcNow };
        var b = a with { Screenshots = new() { new VndbImage("https://t.vndb.org/sf/3.jpg", 1280, 720, 0, 0) } };
        Assert.True(WantRefresh.Differs(a, b));
        var list = WantToRead.Upsert(new[] { b }, a with { Reason = "again" }, out _);
        Assert.Single(list[0].Screenshots);
    }
}
