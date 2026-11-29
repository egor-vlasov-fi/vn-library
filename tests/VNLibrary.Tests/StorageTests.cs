using VNLibrary.Core.Models;
using VNLibrary.Core.Storage;

namespace VNLibrary.Tests;

public class StorageTests
{
    [Fact]
    public void Two_entries_with_the_same_title_keep_independent_data()
    {
        using var t = new TempDir();
        var store = new LibraryStore(new AppPaths(t.Path));
        var steam = new LibraryEntry { Title = "SubaHibi", Edition = "Steam", Source = EntrySource.Steam, SteamAppId = 658620 };
        var local = new LibraryEntry { Title = "SubaHibi", Edition = "10th Anniversary", Source = EntrySource.Local, ExePath = @"D:\VN\SubaHibi\SubaHibi.exe", Arguments = "-windowed", TrackedExeOverride = "SubaHibi_game.exe" };

        var img1 = Path.Combine(t.Path, "a.png"); File.WriteAllBytes(img1, [1, 2, 3]);
        var img2 = Path.Combine(t.Path, "b.jpg"); File.WriteAllBytes(img2, [4, 5, 6]);
        steam.CoverFile = store.ImportArt(steam.Id, img1, ArtKind.Cover);
        local.CoverFile = store.ImportArt(local.Id, img2, ArtKind.Cover);
        local.BannerFile = store.ImportArt(local.Id, img1, ArtKind.Banner);

        var p = ControllerProfile.CreateStarter();
        p.StickSpeed = 2222;
        store.SaveProfile(local.Id, p);
        store.Save([steam, local]);

        var reloaded = new LibraryStore(new AppPaths(t.Path)).Load();
        Assert.Equal(2, reloaded.Count);
        var s = reloaded.Single(e => e.Id == steam.Id);
        var l = reloaded.Single(e => e.Id == local.Id);
        Assert.Equal("SubaHibi", s.Title); Assert.Equal("SubaHibi", l.Title);
        Assert.Equal(658620, s.SteamAppId); Assert.Equal(EntrySource.Steam, s.Source);
        Assert.Equal("10th Anniversary", l.Edition); Assert.Equal("-windowed", l.Arguments); Assert.Equal("SubaHibi_game.exe", l.TrackedExeOverride);
        Assert.NotEqual(s.CoverFile, l.CoverFile);
        Assert.Equal([1, 2, 3], File.ReadAllBytes(store.Paths.ResolveArt(s.CoverFile)!));
        Assert.Equal([4, 5, 6], File.ReadAllBytes(store.Paths.ResolveArt(l.CoverFile)!));
        Assert.Null(s.BannerFile);
        Assert.Equal(2222, store.LoadProfile(l.Id).StickSpeed);
        Assert.False(store.HasProfile(s.Id));
        Assert.Equal(1400, store.LoadProfile(s.Id).StickSpeed); // starter default
    }

    [Fact]
    public void Reimporting_art_replaces_the_old_file()
    {
        using var t = new TempDir();
        var store = new LibraryStore(new AppPaths(t.Path));
        var id = Guid.NewGuid();
        var img = Path.Combine(t.Path, "a.png"); File.WriteAllBytes(img, [1]);
        var first = store.ImportArt(id, img, ArtKind.Cover);
        Thread.Sleep(5);
        var second = store.ImportArt(id, img, ArtKind.Cover);
        Assert.NotEqual(first, second);
        Assert.False(File.Exists(store.Paths.ResolveArt(first)));
        Assert.True(File.Exists(store.Paths.ResolveArt(second)));
        store.DeleteEntryData(id);
        Assert.False(File.Exists(store.Paths.ResolveArt(second)));
    }

    [Fact]
    public void Corrupt_library_falls_back_to_backup()
    {
        using var t = new TempDir();
        var store = new LibraryStore(new AppPaths(t.Path));
        store.Save([new LibraryEntry { Title = "One" }]);
        store.Save([new LibraryEntry { Title = "One" }, new LibraryEntry { Title = "Two" }]); // .bak now holds "One"
        File.WriteAllText(store.Paths.LibraryFile, "{ not json");
        var loaded = store.Load();
        Assert.Single(loaded);
        Assert.Equal("One", loaded[0].Title);
        Assert.NotEmpty(Directory.GetFiles(t.Path, "library.json.corrupt-*"));
    }

    [Fact]
    public void Profile_values_are_clamped_on_load()
    {
        using var t = new TempDir();
        var store = new LibraryStore(new AppPaths(t.Path));
        var id = Guid.NewGuid();
        File.WriteAllText(store.ProfilePath(id), """{ "stickDeadZone": 5, "stickSpeed": -3, "bindings": [ { "button": "South", "action": "KeyTap", "virtualKey": 13 } ] }""");
        var p = store.LoadProfile(id);
        Assert.Equal(0.9, p.StickDeadZone);
        Assert.Equal(50, p.StickSpeed);
        Assert.Equal(13, p.Bindings.Single().VirtualKey);
    }
}
