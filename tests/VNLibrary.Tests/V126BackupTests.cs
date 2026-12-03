using System.IO.Compression;
using System.Text.Json.Nodes;
using VNLibrary.Core.Models;
using VNLibrary.Core.Storage;

namespace VNLibrary.Tests;

/// <summary>v1.26 portable backup: export, preview, import into fresh and populated profiles, relink, validation, rollback.</summary>
public sealed class V126BackupTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "vnl-bak-" + Guid.NewGuid().ToString("N"));
    public V126BackupTests() => Directory.CreateDirectory(_root);
    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    private AppPaths P(string name) => new(Path.Combine(_root, name));

    /// <summary>A source profile with a Steam game, a local game (its program exists), tags, rules, Want to read, bookmarks, a profile and art.</summary>
    private (AppPaths Paths, LibraryEntry Steam, LibraryEntry Local, string Exe) Source()
    {
        var p = P("src");
        var store = new LibraryStore(p);
        var exe = Path.Combine(_root, "games-old", "Tsui", "tsui.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(exe)!); File.WriteAllText(exe, "x");
        var steam = new LibraryEntry { Title = "CLANNAD", Source = EntrySource.Steam, SteamAppId = 324160, Favorite = true, ReadingStatus = ReadingStatus.Reading, ReadingNote = "Route: Kotomi", PlayTimeSeconds = 3600 };
        var local = new LibraryEntry { Title = "Tsui no Sora", Source = EntrySource.Local, ExePath = exe, Pinned = true };
        var artRel = store.ImportArt(local.Id, WritePng(), ArtKind.Cover);
        local.CoverFile = artRel;
        store.Save([steam, local]);
        var tags = new TagSet(); var t = tags.Create("comfy")!; tags.Assign(t.Id, steam.Id); tags.Assign(t.Id, local.Id);
        store.SaveTags(tags.Items);
        store.SaveNamed(PreviewSidecar.SmartCollectionsSection, [new NamedFilter { Name = "Comfy", Filter = LibraryFilter.None.WithTag(t.Id, true) }]);
        store.SaveNamed(PreviewSidecar.SavedFiltersSection, [new NamedFilter { Name = "Steam only", Filter = LibraryFilter.None with { Source = SourceFilter.Steam } }]);
        store.SaveCollections([new LibraryCollection { Name = "Keys", Entries = [steam.Id] }], null);
        store.SaveWantToRead([new WantToReadItem { VnId = "v5", Title = "Little Busters!" }]);
        store.SaveBookmarks([new Bookmark { EntryId = steam.Id, Title = "Before the festival", Note = "slot 3" }]);
        store.SavePlayNext([new PlayNextItem(local.Id, local.Title, null, DateTime.UtcNow)]);
        store.SaveProfile(local.Id, ControllerProfile.CreateStarter());
        var s = store.LoadSettings(); s.TvUiSize = "Large"; s.WindowWidth = 1234; store.SaveSettings(s);
        return (p, steam, local, exe);
    }

    private string WritePng()
    {
        var f = Path.Combine(_root, "cover.png");
        File.WriteAllBytes(f, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        return f;
    }

    private string Export(AppPaths p, bool art = true)
    {
        var file = Path.Combine(_root, $"b-{Guid.NewGuid():N}{PortableBackup.Extension}");
        PortableBackup.Export(new LibraryStore(p), file, art, "1.26.0");
        return file;
    }

    [Fact]
    public void Export_then_import_into_a_fresh_profile_restores_everything()
    {
        var (src, steam, local, _) = Source();
        var file = Export(src);
        var dest = P("fresh");
        var preview = PortableBackup.Inspect(file, dest);
        Assert.Equal(2, preview.Added);
        Assert.Equal(1, preview.Tags);
        Assert.Equal(1, preview.Bookmarks);
        var r = PortableBackup.Apply(file, dest, new ImportOptions { IncludeSettings = true });
        Assert.Equal(2, r.Added);
        var store = new LibraryStore(dest);
        var entries = store.Load();
        var c = entries.Single(e => e.SteamAppId == 324160);
        Assert.True(c.Favorite); Assert.Equal(ReadingStatus.Reading, c.ReadingStatus); Assert.Equal("Route: Kotomi", c.ReadingNote); Assert.Equal(3600, c.PlayTimeSeconds);
        var l = entries.Single(e => e.Source == EntrySource.Local);
        Assert.True(l.Pinned);
        Assert.True(File.Exists(dest.ResolveArt(l.CoverFile)!), "cover copied");
        Assert.True(store.HasProfile(local.Id));
        Assert.Equal(2, new TagSet(store.LoadTags()).Items.Single().Entries.Count);
        Assert.Single(store.LoadNamed(PreviewSidecar.SmartCollectionsSection));
        Assert.Equal("Keys", store.LoadCollections().Items.Single().Name);
        Assert.Equal("v5", store.LoadWantToRead().Single().VnId);
        Assert.Equal("Before the festival", store.LoadBookmarks().Single().Title);
        Assert.Single(store.LoadPlayNext());
        var settings = store.LoadSettings();
        Assert.Equal("Large", settings.TvUiSize);
        Assert.Null(settings.WindowWidth); // window size never travels
        Assert.True(Directory.Exists(r.SnapshotFolder));
    }

    [Fact]
    public void Importing_twice_into_a_populated_profile_creates_no_duplicates()
    {
        var (src, _, _, _) = Source();
        var file = Export(src);
        var dest = P("pop");
        PortableBackup.Apply(file, dest, new ImportOptions());
        var again = PortableBackup.Inspect(file, dest);
        Assert.Equal(0, again.Added);
        PortableBackup.Apply(file, dest, new ImportOptions());
        var store = new LibraryStore(dest);
        Assert.Equal(2, store.Load().Count);
        Assert.Single(store.LoadTags());
        Assert.Single(store.LoadCollections().Items);
        Assert.Single(store.LoadNamed(PreviewSidecar.SmartCollectionsSection));
        Assert.Single(store.LoadBookmarks());
        Assert.Single(store.LoadWantToRead());
        Assert.Single(store.LoadPlayNext());
    }

    [Fact]
    public void Same_steam_game_with_another_id_is_merged_and_rules_follow_the_id()
    {
        var (src, steam, _, _) = Source();
        var file = Export(src);
        var dest = P("other-pc");
        var store = new LibraryStore(dest);
        var mine = new LibraryEntry { Title = "CLANNAD (here)", Source = EntrySource.Steam, SteamAppId = 324160, ReadingNote = "my note", PlayTimeSeconds = 7200 };
        store.Save([mine]);
        var tags = new TagSet(); var t = tags.Create("Comfy")!; store.SaveTags(tags.Items); // same name, other id
        var preview = PortableBackup.Inspect(file, dest);
        Assert.Contains(preview.Items, i => i.Action == ImportAction.Merge && i.TargetId == mine.Id && i.Reason.Contains("Steam"));
        PortableBackup.Apply(file, dest, new ImportOptions { Conflict = ImportConflict.KeepThisPc });
        store = new LibraryStore(dest);
        var merged = store.Load().Single(e => e.SteamAppId == 324160);
        Assert.Equal(mine.Id, merged.Id);
        Assert.Equal("my note", merged.ReadingNote);          // this PC wins
        Assert.True(merged.Favorite);                          // filled from the backup
        Assert.Equal(7200, merged.PlayTimeSeconds);           // never goes backwards
        var tag = store.LoadTags().Single();
        Assert.Equal(t.Id, tag.Id);                            // combined by name
        Assert.Contains(mine.Id, tag.Entries);                 // the backup's assignment follows the merged id
        var smart = store.LoadNamed(PreviewSidecar.SmartCollectionsSection).Single();
        Assert.Contains(t.Id, smart.Filter.Tags!);             // the rule points at this PC's tag
        Assert.Equal(mine.Id, store.LoadBookmarks().Single().EntryId);
    }

    [Fact]
    public void Prefer_backup_takes_its_data_but_keeps_this_pcs_install_folder()
    {
        var (src, steam, _, _) = Source();
        var file = Export(src);
        var dest = P("prefer");
        var store = new LibraryStore(dest);
        store.Save([new LibraryEntry { Id = steam.Id, Title = "x", Source = EntrySource.Steam, SteamAppId = 324160, ReadingNote = "mine", SteamInstallDir = @"D:\Steam\common\CLANNAD" }]);
        PortableBackup.Apply(file, dest, new ImportOptions { Conflict = ImportConflict.PreferBackup });
        var e = new LibraryStore(dest).Load().Single(x => x.SteamAppId == 324160);
        Assert.Equal("Route: Kotomi", e.ReadingNote);
        Assert.Equal(@"D:\Steam\common\CLANNAD", e.SteamInstallDir);
    }

    [Fact]
    public void Missing_program_is_flagged_and_relinked_by_folder_search()
    {
        var (src, _, local, exe) = Source();
        var file = Export(src);
        File.Delete(exe); // the program isn't at the old path on this PC
        var moved = Path.Combine(_root, "D-drive", "Games", "Tsui", "tsui.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(moved)!); File.WriteAllText(moved, "x");
        var decoy = Path.Combine(_root, "D-drive", "Games", "Other", "tsui.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(decoy)!); File.WriteAllText(decoy, "x");
        var dest = P("relink");
        var preview = PortableBackup.Inspect(file, dest);
        var missing = preview.NeedsRelink.Single();
        Assert.Equal("tsui.exe", missing.ExeName);
        var found = Relink.FindInFolder(Path.Combine(_root, "D-drive"), preview.NeedsRelink);
        Assert.Equal(moved, found[local.Id]); // the same parent folder name wins over the decoy
        var r = PortableBackup.Apply(file, dest, new ImportOptions { Relink = found });
        Assert.Equal(1, r.Relinked);
        var e = new LibraryStore(dest).Load().Single(x => x.Source == EntrySource.Local);
        Assert.Equal(moved, e.ExePath);
        Assert.DoesNotContain(PortableBackup.Inspect(file, dest).NeedsRelink, i => i.TargetId == e.Id && i.Action == ImportAction.Add);
    }

    [Fact]
    public void Invalid_files_are_refused_with_a_plain_reason_and_nothing_written()
    {
        var dest = P("val");
        var notZip = Path.Combine(_root, "x.vnlbackup"); File.WriteAllText(notZip, "hello");
        Assert.Contains("isn't a VN Library backup", Assert.Throws<BackupException>(() => PortableBackup.Inspect(notZip, dest)).Message);

        string Zip(string name, Action<ZipArchive> fill) { var f = Path.Combine(_root, name); using (var z = ZipFile.Open(f, ZipArchiveMode.Create)) fill(z); return f; }
        void Put(ZipArchive z, string n, string text) { using var w = new StreamWriter(z.CreateEntry(n).Open()); w.Write(text); }
        var other = Zip("other.vnlbackup", z => Put(z, "manifest.json", """{"format":"something-else","version":1}"""));
        Assert.Contains("isn't a VN Library backup", Assert.Throws<BackupException>(() => PortableBackup.Inspect(other, dest)).Message);
        var newer = Zip("newer.vnlbackup", z => { Put(z, "manifest.json", """{"format":"vnlibrary-backup","version":99}"""); Put(z, "library.json", """{"entries":[]}"""); });
        Assert.Contains("newer VN Library", Assert.Throws<BackupException>(() => PortableBackup.Inspect(newer, dest)).Message);
        var unsafePath = Zip("unsafe.vnlbackup", z => { Put(z, "manifest.json", """{"format":"vnlibrary-backup","version":1}"""); Put(z, "library.json", """{"entries":[]}"""); Put(z, "art/../../evil.txt", "x"); });
        Assert.Contains("unsafe", Assert.Throws<BackupException>(() => PortableBackup.Inspect(unsafePath, dest)).Message);
        var broken = Zip("broken.vnlbackup", z => { Put(z, "manifest.json", """{"format":"vnlibrary-backup","version":1}"""); Put(z, "library.json", "{ not json"); });
        Assert.Contains("damaged", Assert.Throws<BackupException>(() => PortableBackup.Inspect(broken, dest)).Message);
        Assert.False(File.Exists(dest.LibraryFile));
    }

    [Fact]
    public void A_cancelled_apply_restores_the_destination_exactly()
    {
        var (src, _, _, _) = Source();
        var file = Export(src);
        var dest = P("rollback");
        var store = new LibraryStore(dest);
        store.Save([new LibraryEntry { Title = "Only game", Source = EntrySource.Local }]);
        var before = File.ReadAllText(dest.LibraryFile);
        var beforeSidecar = File.ReadAllText(Path.Combine(dest.Root, PreviewSidecar.FileName));
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => PortableBackup.Apply(file, dest, new ImportOptions(), cts.Token));
        Assert.Equal(before, File.ReadAllText(dest.LibraryFile));
        Assert.Equal(beforeSidecar, File.ReadAllText(Path.Combine(dest.Root, PreviewSidecar.FileName)));
    }

    [Fact]
    public void Staged_import_is_applied_once_at_the_next_start()
    {
        var (src, _, _, _) = Source();
        var file = Export(src, art: false);
        var dest = P("staged");
        PortableBackup.Stage(file, dest, new ImportOptions { Conflict = ImportConflict.PreferBackup });
        var first = PortableBackup.ApplyPending(dest);
        Assert.NotNull(first?.Result);
        Assert.Equal(file, first!.Value.Source);
        Assert.Null(PortableBackup.ApplyPending(dest)); // consumed
        Assert.Equal(2, new LibraryStore(dest).Load().Count);
    }

    [Fact]
    public void Bookmarks_clean_titles_and_order_newest_first()
    {
        var set = new BookmarkSet();
        var g = Guid.NewGuid();
        Assert.Null(set.Add(g, "   ", null));
        var a = set.Add(g, "  Chapter   1 ", "  ")!;
        Assert.Equal("Chapter 1", a.Title); Assert.Null(a.Note);
        var b = set.Add(g, "Chapter 2", "note")!;
        Assert.True(set.Update(a.Id, "Chapter 1 (again)", null));
        Assert.Equal(a.Id, set.Of(g)[0].Id); // updated last → first
        Assert.Equal(1, set.Prune([]) > 0 ? 1 : 0);
        Assert.Empty(set.Items);
        var round = BookmarkSet.FromJson(BookmarkSet.ToJson([b]));
        Assert.Equal(b, round.Single());
    }
}
