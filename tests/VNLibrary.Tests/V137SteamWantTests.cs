using VNLibrary.Core.Models;
using VNLibrary.Core.Steam;
using VNLibrary.Core.Storage;

namespace VNLibrary.Tests;

/// <summary>
/// v1.37 reliability pass: a saved Want to read work whose Steam edition is installed later. Synthetic Steam folders only
/// (temp directory); the same scan → dedup → match pipeline the import dialog and Want to read page use.
/// </summary>
public class V137SteamWantTests
{
    private const int SgApp = 412830, Sg0App = 825630;

    private static void Manifest(string lib, int appId, string name, string dir, int flags = 4, bool folder = true)
    {
        var sa = Path.Combine(lib, "steamapps");
        Directory.CreateDirectory(sa);
        File.WriteAllText(Path.Combine(sa, $"appmanifest_{appId}.acf"),
            $"\"AppState\"\n{{\n \"appid\" \"{appId}\"\n \"name\" \"{name}\"\n \"StateFlags\" \"{flags}\"\n \"installdir\" \"{dir}\"\n}}\n");
        if (folder) Directory.CreateDirectory(Path.Combine(sa, "common", dir));
    }

    private static void Folders(string root, params string[] libs)
    {
        var sa = Path.Combine(root, "steamapps"); Directory.CreateDirectory(sa);
        var body = string.Join("\n", libs.Select((l, i) => $" \"{i}\" {{ \"path\" \"{l.Replace("\\", "\\\\")}\" }}"));
        File.WriteAllText(Path.Combine(sa, "libraryfolders.vdf"), $"\"libraryfolders\"\n{{\n{body}\n}}\n");
    }

    private static WantToReadItem SteinsGate() => new()
    {
        VnId = "v2002", Title = "STEINS;GATE", AddedUtc = new DateTime(2026, 12, 3, 16, 4, 12, DateTimeKind.Utc),
        CoverFile = @"art\wishlist\v2002.jpg",
        PosterArt = new WantArtOverride(@"art\wishlist\v2002-poster.jpg", null, new ArtFraming(), DateTime.UtcNow),
        Releases = [new WantRelease { Id = "r53521", Title = "STEINS;GATE - Download Edition", SteamAppIds = [SgApp], Official = true }],
    };

    /// <summary>What the import dialog builds for each ticked app (SteamImportWindow.Import_Click).</summary>
    private static LibraryEntry FromApp(SteamApp a) => new()
    {
        Title = a.Name, Edition = "Steam", Source = EntrySource.Steam, SteamAppId = a.AppId,
        SteamInstallDir = a.InstallPath, SteamLibraryPath = a.LibraryPath, RemapperEnabled = false,
    };

    private static List<int> Installed(string root) =>
        SteamLibraryScanner.Scan(root).Apps.Where(a => a.InstallFolderExists).Select(a => a.AppId).ToList();

    private static List<LibraryEntry> Import(List<LibraryEntry> library, string root, params int[] tick)
    {
        var picked = SteamLibraryScanner.Scan(root).Apps.Where(a => tick.Contains(a.AppId)).Select(FromApp).ToList();
        var add = SteamImportRules.WithoutDuplicates(library, picked, out _);
        library.AddRange(add);
        return add;
    }

    [Fact]
    public void Installed_Steam_edition_is_offered_imported_once_and_matched_without_touching_the_saved_title()
    {
        using var t = new TempDir();
        var root = t.Sub("Steam");
        Folders(root, root);
        Manifest(root, SgApp, "STEINS;GATE", "STEINS;GATE");
        Manifest(root, Sg0App, "STEINS;GATE 0", "STEINS;GATE 0");
        var want = SteinsGate();
        var local = new LibraryEntry { Title = "STEINS;GATE", Edition = "Standalone", Source = EntrySource.Local, VndbId = "v2002", ExePath = @"C:\x\sg.exe" };
        var library = new List<LibraryEntry> { local };

        // Offered: only the AppID VNDB lists for this work (the similar-named STEINS;GATE 0 is a different work).
        Assert.Equal([SgApp], WantToRead.InstalledNotImported(want, Installed(root), library));
        var first = Import(library, root, SgApp);
        Assert.Single(first);
        // "Refresh" twice (the dialog rescans; the same AppID ticked again) and a restart-equivalent rescan: never a second entry.
        Assert.Empty(Import(library, root, SgApp));
        Assert.Empty(Import(library, root, SgApp));
        Assert.Single(library, e => e.SteamAppId == SgApp);
        Assert.Empty(WantToRead.InstalledNotImported(want, Installed(root), library));

        // Distinct editions stay distinct matches; the unrelated similar name never matches.
        var sg0 = Import(library, root, Sg0App).Single();
        var m = WantToRead.Match(want, library);
        Assert.Equal(2, m.Count);
        Assert.Contains(m, x => x.EntryId == local.Id && x.Kind == WantLinkKind.VndbLink);
        Assert.Contains(m, x => x.EntryId == first[0].Id && x.Kind == WantLinkKind.SteamAppId);
        Assert.DoesNotContain(m, x => x.EntryId == sg0.Id);
        // The saved title and its artwork are not part of any of this.
        Assert.Equal(@"art\wishlist\v2002-poster.jpg", want.PosterArt!.File);
    }

    [Fact]
    public void A_name_match_alone_never_links_or_offers_an_import()
    {
        using var t = new TempDir();
        var root = t.Sub("Steam");
        Folders(root, root);
        Manifest(root, 999001, "STEINS;GATE", "STEINS;GATE (other)"); // same name, AppID VNDB doesn't list
        var want = SteinsGate();
        var library = new List<LibraryEntry>();
        Assert.Empty(WantToRead.InstalledNotImported(want, Installed(root), library));
        Import(library, root, 999001);
        Assert.Empty(WantToRead.Match(want, library));
        // and a saved work without release data has no Steam identity at all
        Assert.Empty(WantToRead.Match(want with { Releases = [] }, [new LibraryEntry { Title = "STEINS;GATE", Source = EntrySource.Steam, SteamAppId = SgApp }]));
    }

    [Fact]
    public void Unavailable_library_uninstall_and_reinstall_keep_the_entry_and_never_duplicate_it()
    {
        using var t = new TempDir();
        var root = t.Sub("Steam");
        var ext = t.Sub("Ext");
        Folders(root, root, ext);
        Manifest(ext, SgApp, "STEINS;GATE", "STEINS;GATE");
        var want = SteinsGate();
        var library = new List<LibraryEntry>();
        var e = Import(library, root, SgApp).Single();
        e.Favorite = true; e.ReadingStatus = ReadingStatus.Reading; e.CoverFile = "art/x/cover.png";

        // The second library goes away (unplugged drive): a warning, the app disappears from the scan, the entry stays matched.
        Directory.Delete(ext, true);
        var scan = SteamLibraryScanner.Scan(root);
        Assert.Contains(scan.Warnings, w => w.Contains("Ext"));
        Assert.DoesNotContain(scan.Apps, a => a.AppId == SgApp);
        Assert.Single(WantToRead.Match(want, library));
        Assert.Empty(WantToRead.InstalledNotImported(want, Installed(root), library));

        // Reinstalled (manifest back, possibly in another library): still one entry, nothing offered, data unchanged.
        Manifest(root, SgApp, "STEINS;GATE", "STEINS;GATE");
        Assert.Empty(Import(library, root, SgApp));
        var only = Assert.Single(library);
        Assert.True(only.Favorite);
        Assert.Equal(ReadingStatus.Reading, only.ReadingStatus);
        Assert.Equal("art/x/cover.png", only.CoverFile);
    }

    [Fact]
    public void A_saved_title_this_build_cannot_read_is_never_erased_by_a_later_save()
    {
        using var t = new TempDir();
        var dir = t.Sub("data");
        // one readable title, one whose framing mode is written as a name (a hand edit / another build), one damaged
        File.WriteAllText(Path.Combine(dir, PreviewSidecar.FileName), """
            { "version": 1, "wantToRead": { "items": [
              { "vnId": "v5", "title": "Readable", "addedUtc": "2026-12-01T00:00:00Z" },
              { "vnId": "v2002", "title": "STEINS;GATE", "addedUtc": "2026-12-02T00:00:00Z",
                "posterArt": { "file": "art\\wishlist\\v2002-poster.jpg", "framing": { "focusX": 0.5, "focusY": 0.3, "fit": "Fill", "zoom": 1.2 }, "setUtc": "2026-12-04T01:00:00Z" } },
              { "vnId": "v7", "title": "Damaged", "addedUtc": 12 } ] } }
            """);
        var sc = new PreviewSidecar(dir);
        var read = sc.ReadWantToRead();
        // the name form is understood (numbers stay what this build writes)
        Assert.Equal(["v5", "v2002"], read.Select(i => i.VnId));
        Assert.Equal(ArtFit.Fill, read[1].PosterArt!.Framing.Fit);

        // a save of what was read (any Want to read change) keeps the unreadable one as it was
        sc.WriteWantToRead(WantToRead.Upsert(read, new WantToReadItem { VnId = "v24", Title = "New" }, out _));
        sc.Save();
        var raw = File.ReadAllText(Path.Combine(dir, PreviewSidecar.FileName));
        Assert.Contains("\"Damaged\"", raw);
        var again = new PreviewSidecar(dir);
        Assert.Equal(["v24", "v5", "v2002"], again.ReadWantToRead().Select(i => i.VnId));
        // an explicit removal of a readable title still removes it; the damaged one is still kept
        again.WriteWantToRead(WantToRead.Remove(again.ReadWantToRead(), "v5")); again.Save();
        var last = new PreviewSidecar(dir);
        Assert.Equal(["v24", "v2002"], last.ReadWantToRead().Select(i => i.VnId));
        Assert.Contains("\"Damaged\"", File.ReadAllText(Path.Combine(dir, PreviewSidecar.FileName)));
        // a readable copy saved later for the same work replaces the unreadable one (no duplicate work ids)
        last.WriteWantToRead(last.ReadWantToRead().Append(new WantToReadItem { VnId = "v7", Title = "Saved again" })); last.Save();
        var fin = new PreviewSidecar(dir);
        Assert.Single(fin.ReadWantToRead(), i => i.VnId == "v7");
        Assert.DoesNotContain("\"Damaged\"", File.ReadAllText(Path.Combine(dir, PreviewSidecar.FileName)));
    }

    [Fact]
    public void Half_written_manifest_is_a_warning_not_a_failure_and_the_store_keeps_everything_across_a_restart()
    {
        using var t = new TempDir();
        var root = t.Sub("Steam");
        Folders(root, root);
        Manifest(root, SgApp, "STEINS;GATE", "STEINS;GATE");
        File.WriteAllText(Path.Combine(root, "steamapps", "appmanifest_825630.acf"), "\"AppState\"\n{\n \"appid\" \"825630\"\n \"na"); // interrupted write
        var scan = SteamLibraryScanner.Scan(root);
        Assert.Contains(scan.Apps, a => a.AppId == SgApp);
        Assert.Single(scan.Warnings);

        var store = new LibraryStore(new AppPaths(t.Sub("data")));
        var library = new List<LibraryEntry>();
        var e = Import(library, root, SgApp).Single();
        e.Favorite = true; e.ReadingStatus = ReadingStatus.Reading;
        store.Save(library);
        var want = SteinsGate();
        store.SaveWantToRead([want with { LinkedEntries = [e.Id] }]);
        store.SavePlayNext([new PlayNextItem(e.Id, e.Title, e.Edition, DateTime.UtcNow)]);

        // restart: a new store over the same folder
        var again = new LibraryStore(new AppPaths(Path.Combine(t.Path, "data")));
        var lib2 = again.Load();
        var w2 = Assert.Single(again.LoadWantToRead());
        Assert.Single(lib2, x => x.SteamAppId == SgApp);
        Assert.True(lib2[0].Favorite);
        Assert.Equal([e.Id], w2.LinkedEntries);
        Assert.Equal(want.PosterArt!.File, w2.PosterArt!.File);
        Assert.Equal(want.CoverFile, w2.CoverFile);
        Assert.Single(again.LoadPlayNext(), p => p.Id == e.Id);
        // a refresh of the saved title (Update from VNDB) keeps the link and the user's artwork
        var up = WantToRead.Upsert(again.LoadWantToRead(), want with { PosterArt = null, Description = "new" }, out bool added);
        Assert.False(added);
        Assert.Equal([e.Id], up[0].LinkedEntries);
        Assert.NotNull(up[0].PosterArt);
    }
}
