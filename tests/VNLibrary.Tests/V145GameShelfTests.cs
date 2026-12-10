using VNLibrary.Core.Games;
using VNLibrary.Core.Models;
using VNLibrary.Core.Storage;

namespace VNLibrary.Tests;

/// <summary>v1.45 Game Shelf: catalog ids, title rules, merging, storage and the match rules.</summary>
public class V145GameShelfTests
{
    [Theory]
    [InlineData("steam:2124490", "steam:2124490")]
    [InlineData("WD:q752835", "wd:Q752835")]
    [InlineData("gog:1141086411", "gog:1141086411")]
    [InlineData("steam:abc", null)]
    [InlineData("vndb:v1", null)]
    [InlineData("", null)]
    public void Ids_normalize(string id, string? expected) => Assert.Equal(expected, GameIds.Normalize(id));

    [Fact]
    public void Manual_ids_are_valid_and_folder_safe()
    {
        var id = GameIds.NewManual();
        Assert.True(GameIds.IsManual(id));
        Assert.DoesNotContain(':', GameIds.Folder(id));
        Assert.Equal("wd_Q752835", GameIds.Folder("wd:Q752835"));
    }

    [Theory]
    [InlineData("Silent Hill 2: Enhanced Edition", "Silent Hill 2", "Enhanced Edition")]
    [InlineData("Silent Hill 2 Enhanced Edition", "Silent Hill 2", "Enhanced Edition")]
    [InlineData("Silent Hill 2 - Director's Cut", "Silent Hill 2", "Director's Cut")]
    [InlineData("Silent Hill 3", "Silent Hill 3", null)]
    [InlineData("SILENT HILL 2 (Remake)", "SILENT HILL 2 (Remake)", null)] // a remake is another game, never an edition
    public void Editions_split_off_the_title(string title, string baseTitle, string? edition)
    {
        var (b, e) = GameTitles.SplitEdition(title);
        Assert.Equal(baseTitle, b);
        Assert.Equal(edition, e);
    }

    [Fact]
    public void Scores_prefer_the_exact_game()
    {
        Assert.Equal(100, GameTitles.Score("Silent Hill 2: Enhanced Edition", "Silent Hill 2"));
        Assert.Equal(100, GameTitles.Score("silent hill II", "SILENT HILL 2"));
        Assert.True(GameTitles.Score("silent hill 2", "Dead By Daylight - Silent Hill Chapter") < 30);
        Assert.False(GameCatalog.Relevant("silent hill 3", "Cathedral"));
        Assert.True(GameCatalog.Relevant("silent hill 3", "Silent Hill 3"));
    }

    [Fact]
    public void Merge_folds_the_store_app_into_its_work_and_keeps_the_original_apart()
    {
        var wd = new List<GameHit>
        {
            new("wd:Q752835", "Silent Hill 2", 2001, "2001 survival horror video game", null, true),
            new("wd:Q114770599", "Silent Hill 2", 2024, "2024 video game remake", null, true) { AlsoIds = ["steam:2124490"] },
        };
        var steam = new List<GameHit> { new("steam:2124490", "SILENT HILL 2", null, "On Steam", "https://x/cover.jpg", true) };
        var gog = new List<GameHit> { new("gog:2051029707", "SILENT HILL 2", 2024, "On GOG", "https://y/c.jpg", true) };
        var m = GameCatalog.Merge(wd, steam, gog);
        Assert.Equal(2, m.Count);
        Assert.Null(m[0].CoverUrl); // the 2001 game got nothing of the remake
        Assert.Empty(m[0].AlsoIds);
        Assert.Equal("https://x/cover.jpg", m[1].CoverUrl);
        Assert.Contains("gog:2051029707", m[1].AlsoIds);
        Assert.NotEqual(m[0].Label, m[1].Label);
    }

    [Fact]
    public void Wikipedia_thumbnails_become_their_originals()
    {
        Assert.Equal("https://upload.wikimedia.org/wikipedia/en/e/e3/Silent_Hill_3_screenshot.jpg",
            GameCatalog.CleanWikiUrl("https://thumb.wikimedia.org/wikipedia/en/thumb/e/e3/Silent_Hill_3_screenshot.jpg/330px-Silent_Hill_3_screenshot.jpg"));
        Assert.Equal("https://upload.wikimedia.org/wikipedia/en/9/95/Silent_Hill_2.jpg",
            GameCatalog.CleanWikiUrl("https://upload.wikimedia.org/wikipedia/en/9/95/Silent_Hill_2.jpg?utm_source=x"));
    }

    [Theory]
    [InlineData("7 Oct, 2024", 2024)]
    [InlineData("2004.09.07", 2004)]
    [InlineData("2025-05-08T08:50:00+0200", 2025)]
    [InlineData("coming soon", null)]
    public void Store_years(string s, int? y) => Assert.Equal(y, GameCatalog.Year(s));

    [Fact]
    public void A_match_never_changes_the_launch_settings()
    {
        var e = new LibraryEntry { Title = "Silent Hill 2: Enhanced Edition", Source = EntrySource.Local, ExePath = @"C:\Games\SH_2_DC\sh2pc.exe", Arguments = "-w", WorkingDirectory = @"C:\Games\SH_2_DC" };
        var m = new GameEntryMeta { EntryId = e.Id };
        var info = new GameInfo { Id = "wd:Q752835", Title = "Silent Hill 2", Year = 2001, Description = "A 2001 game." };
        GameShelfRules.ApplyMatch(e, m, info, "art/x/cover.jpg", keepTitle: false);
        Assert.Equal(@"C:\Games\SH_2_DC\sh2pc.exe", e.ExePath);
        Assert.Equal("-w", e.Arguments);
        Assert.Equal(@"C:\Games\SH_2_DC", e.WorkingDirectory);
        Assert.Equal("Silent Hill 2", e.Title);
        Assert.Equal("wd:Q752835", m.CatalogId);
        Assert.Equal(2001, m.Year);
        // the user's own choices stay
        m.CoverManual = true; m.DescriptionManual = true; e.Description = "mine"; e.CoverFile = "art/mine.png";
        GameShelfRules.ApplyMatch(e, m, info, "art/x/cover2.jpg", keepTitle: true);
        Assert.Equal("mine", e.Description);
        Assert.Equal("art/mine.png", e.CoverFile);
    }

    [Fact]
    public void Want_to_play_keeps_one_item_per_game_and_links_without_duplicates()
    {
        var list = new List<GameWantItem>();
        Assert.True(GameShelfRules.AddWant(list, new GameWantItem { Id = "WD:Q837338", Title = "Silent Hill 3" }));
        Assert.False(GameShelfRules.AddWant(list, new GameWantItem { Id = "wd:Q837338", Title = "Silent Hill 3" }));
        Assert.Single(list);
        var e = new LibraryEntry { Title = "SH3", Source = EntrySource.Local, ExePath = @"C:\Games\SH3\sh3.exe" };
        var meta = new List<GameEntryMeta> { new() { EntryId = e.Id, CatalogId = "wd:Q837338" } };
        Assert.Equal(e.Id, GameShelfRules.EntryFor(list[0], [e], meta)); // an already matched game is found, not added again
        Assert.Same(e, GameShelfRules.SameExecutable([e], @"c:\games\SH3\SH3.EXE"));
    }

    [Fact]
    public void Store_round_trips_in_its_own_file()
    {
        var dir = Path.Combine(Path.GetTempPath(), "vnl-gs-" + Guid.NewGuid().ToString("N"));
        try
        {
            var paths = new AppPaths(dir);
            var store = new GameShelfStore(paths);
            var doc = store.Load();
            Assert.Empty(doc.Entries);
            var e = new LibraryEntry { Title = "Silent Hill 3", Source = EntrySource.Local, ExePath = @"C:\Games\SH3\sh3.exe" };
            doc.Entries.Add(e);
            doc.Meta.Add(new GameEntryMeta { EntryId = e.Id, CatalogId = "wd:Q837338", Year = 2003 });
            doc.Want.Add(new GameWantItem { Id = "wd:Q752835", Title = "Silent Hill 2", EntryId = null });
            doc.PlayNext.Add(new PlayNextItem(e.Id, e.Title, null, DateTime.UtcNow));
            store.Save(doc);
            Assert.False(File.Exists(paths.LibraryFile)); // VN Library's file never gets a game
            var back = store.Load();
            Assert.Equal(@"C:\Games\SH3\sh3.exe", back.Entries.Single().ExePath);
            Assert.Equal(2003, back.Meta.Single().Year);
            Assert.Equal("wd:Q752835", back.Want.Single().Id);
            Assert.Single(back.PlayNext);
            store.WriteInfo(new GameInfo { Id = "wd:Q837338", Title = "Silent Hill 3", Year = 2003, Shots = [new GameShot { Url = "u", File = "f" }] });
            Assert.Equal("f", store.ReadInfo("wd:Q837338")!.Shots.Single().File);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Shelf_settings_are_preview_only()
    {
        foreach (var f in new[] { "activeShelf", "gameTvLastPage", "gameLastSelectedEntry", "profileFavoriteGame" })
            Assert.Contains(f, PreviewSidecar.SettingsFields);
        Assert.Equal(Shelf.Games, ShelfNames.Parse("games"));
        Assert.Equal(Shelf.Vn, ShelfNames.Parse(null));
    }

    [Fact]
    public void Phone_changes_apply_once_and_never_send_paths()
    {
        var want = new List<GameWantItem>();
        var now = DateTime.UtcNow;
        Assert.Equal(("applied", (string?)null), GameInboxRules.Apply(new GameInboxOp(1, "add", "WD:q837338", "Silent Hill 3", 2003, null, null, null), want, now));
        Assert.Equal("phone", want.Single().Origin);
        Assert.Equal("present", GameInboxRules.Apply(new GameInboxOp(2, "add", "wd:Q837338", "Silent Hill 3", 2003, null, null, null), want, now).Result); // a repeated op
        Assert.Equal("failed", GameInboxRules.Apply(new GameInboxOp(3, "add", @"C:\Games\x.exe", "x", null, null, null, null), want, now).Result);
        Assert.Equal("failed", GameInboxRules.Apply(new GameInboxOp(4, "launch", "wd:Q837338", null, null, null, null, null), want, now).Result);
        var snap = GameInboxRules.Snapshot(want, _ => true, now).ToJsonString();
        Assert.Contains("\"installed\":true", snap);
        Assert.DoesNotContain("exe", snap, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("applied", GameInboxRules.Apply(new GameInboxOp(5, "remove", "wd:Q837338", null, null, null, null, null), want, now).Result);
        Assert.Equal("absent", GameInboxRules.Apply(new GameInboxOp(6, "remove", "wd:Q837338", null, null, null, null, null), want, now).Result);
        Assert.Empty(want);
    }
}
