using VNLibrary.Core.Input;
using VNLibrary.Core.Models;
using VNLibrary.Core.Storage;
using VNLibrary.Core.Vndb;

namespace VNLibrary.Tests;

/// <summary>v1.5: search by every name, favorites/status filters, persistence.</summary>
public class LibraryOrganizeTests
{
    private static LibraryEntry SubaHibi() => new()
    {
        Title = "Wonderful Everyday Down the Rabbit-Hole", Edition = "Steam", Source = EntrySource.Steam, SteamAppId = 658620,
        ImportedTitle = "Wonderful Everyday Down the Rabbit-Hole", VndbId = "v3144",
        Vndb = new VndbDetails { Title = "Subarashiki Hibi ~Furenzoku Sonzai~", OriginalTitle = "素晴らしき日々～不連続存在～" },
        Aliases = ["SubaHibi"],
    };

    [Theory]
    [InlineData("Wonderful Everyday")]
    [InlineData("Subarashiki Hibi")]
    [InlineData("SubaHibi")]
    [InlineData("subahibi")]
    [InlineData("suba hibi")]       // compact match ignores spaces
    [InlineData("素晴らしき日々")]
    [InlineData("rabbit hole")]     // punctuation-insensitive
    [InlineData("658620")]
    public void Same_edition_is_found_by_every_name(string query) => Assert.True(LibrarySearch.Matches(SubaHibi(), query));

    [Fact]
    public void Names_still_match_after_the_display_title_changes()
    {
        var e = SubaHibi();
        e.Title = "My favourite VN";
        Assert.True(LibrarySearch.Matches(e, "Wonderful Everyday")); // the imported title
        Assert.True(LibrarySearch.Matches(e, "Subarashiki Hibi"));   // cached VNDB title
        Assert.True(LibrarySearch.Matches(e, "SubaHibi"));           // alias
        Assert.True(LibrarySearch.Matches(e, "favourite"));          // new title
        Assert.False(LibrarySearch.Matches(e, "CLANNAD"));
        Assert.False(LibrarySearch.Matches(e, "Wonderful CLANNAD")); // every term must match
    }

    [Fact]
    public void Aliases_parse_from_commas_and_lines_without_blanks_or_duplicates()
    {
        Assert.Equal(["SubaHibi", "Suba"], LibrarySearch.ParseAliases(" SubaHibi, Suba\n subahibi ,, "));
        Assert.Null(LibrarySearch.ParseAliases("  ,  "));
        Assert.Null(LibrarySearch.ParseAliases(null));
    }

    [Fact]
    public void Filters_combine_favorites_and_any_ticked_status()
    {
        var fav = new LibraryEntry { Favorite = true, ReadingStatus = ReadingStatus.Reading };
        var held = new LibraryEntry { ReadingStatus = ReadingStatus.OnHold };
        var none = new LibraryEntry();
        Assert.True(LibraryFilter.None.Matches(none));
        Assert.False(LibraryFilter.None.IsActive);
        var favOnly = new LibraryFilter(FavoritesOnly: true);
        Assert.True(favOnly.Matches(fav)); Assert.False(favOnly.Matches(held));
        var statuses = new LibraryFilter(Statuses: new HashSet<ReadingStatus?> { ReadingStatus.Reading, ReadingStatus.OnHold });
        Assert.True(statuses.Matches(fav)); Assert.True(statuses.Matches(held)); Assert.False(statuses.Matches(none));
        var noStatus = new LibraryFilter(Statuses: new HashSet<ReadingStatus?> { null });
        Assert.True(noStatus.Matches(none)); Assert.False(noStatus.Matches(held));
        var both = new LibraryFilter(true, new HashSet<ReadingStatus?> { ReadingStatus.OnHold });
        Assert.False(both.Matches(fav)); Assert.False(both.Matches(held));
        Assert.Equal("Favorites · Reading, On hold", new LibraryFilter(true, new HashSet<ReadingStatus?> { ReadingStatus.OnHold, ReadingStatus.Reading }).Describe());
        Assert.Equal("All", LibraryFilter.None.Describe());
    }

    [Fact]
    public void Favorites_status_aliases_and_capture_choice_persist_and_old_files_load()
    {
        using var t = new TempDir();
        var store = new LibraryStore(new AppPaths(t.Path));
        var a = new LibraryEntry { Title = "SubaHibi", Edition = "Steam", Source = EntrySource.Steam, Favorite = true, ReadingStatus = ReadingStatus.Completed, Aliases = ["Suba"], CaptureWithVnLibrary = true, PlayTimeSeconds = 60 };
        var b = new LibraryEntry { Title = "SubaHibi", Edition = "10th Anniversary", Source = EntrySource.Local }; // same title, independent edition
        store.Save([a, b]);
        var back = new LibraryStore(new AppPaths(t.Path)).Load();
        var ra = back.Single(x => x.Id == a.Id); var rb = back.Single(x => x.Id == b.Id);
        Assert.True(ra.Favorite); Assert.Equal(ReadingStatus.Completed, ra.ReadingStatus); Assert.Equal(["Suba"], ra.Aliases);
        Assert.True(ra.EffectiveCapture); Assert.Equal(60, ra.PlayTimeSeconds);
        Assert.False(rb.Favorite); Assert.Null(rb.ReadingStatus); Assert.Null(rb.Aliases);
        Assert.True(rb.EffectiveCapture); // standalone default

        // A v1.4 file: no new fields. Loads with defaults and remembers the current title as the imported one.
        File.WriteAllText(store.Paths.LibraryFile, """{"version":1,"entries":[{"id":"8c43853a-29ab-46aa-9cec-561d21908e0f","title":"Wonderful Everyday Down the Rabbit-Hole","source":"Steam","steamAppId":658620,"lastPlayedUtc":"2026-11-29T17:36:56Z"}]}""");
        var old = Assert.Single(new LibraryStore(new AppPaths(t.Path)).Load());
        Assert.False(old.Favorite); Assert.Null(old.ReadingStatus);
        Assert.Equal("Wonderful Everyday Down the Rabbit-Hole", old.ImportedTitle);
        Assert.False(old.EffectiveCapture); // Steam editions use Steam's screenshots by default
        Assert.NotNull(old.LastPlayedUtc);
    }

    [Fact]
    public void Clone_keeps_editions_independent()
    {
        var e = new LibraryEntry { Aliases = ["A"] };
        var c = e.Clone();
        c.Aliases!.Add("B");
        Assert.Equal(["A"], e.Aliases);
    }

    [Fact]
    public void Screenshot_shortcut_defaults_to_F12_and_can_be_disabled()
    {
        using var t = new TempDir();
        var paths = new AppPaths(t.Path);
        var store = new LibraryStore(paths);
        Assert.Equal(0x7B, store.LoadSettings().ScreenshotKey);
        var s = store.LoadSettings(); s.ScreenshotKey = 0; store.SaveSettings(s);
        Assert.Equal(0, new LibraryStore(paths).LoadSettings().ScreenshotKey);
    }
}

/// <summary>v1.5 screenshots: one capture per press, file naming, listing, Steam folder discovery.</summary>
public class ScreenshotTests
{
    [Fact]
    public void Held_key_or_button_counts_once_per_press()
    {
        var edge = new PressEdge();
        int captures = 0;
        foreach (var down in new[] { true, true, true, true, false, true, true, false, false })
            if (down) { if (edge.Down()) captures++; } else edge.Up();
        Assert.Equal(2, captures);
    }

    private static GamepadSnapshot Pad(params PadButton[] b) => new(true, b.Aggregate(0UL, (m, x) => m | GamepadSnapshot.Bit(x)), 0, 0, 0, 0, 0, 0);

    [Fact]
    public void Take_screenshot_binding_fires_once_per_press_only_in_front_and_injects_nothing()
    {
        var p = ControllerProfile.CreateStarter();
        p.Bindings.Add(new ButtonBinding(PadButton.North, BindingAction.TakeScreenshot));
        var sink = new FakeSink();
        var e = new RemapEngine(sink, p);
        int shots = 0;
        e.ScreenshotRequested += () => shots++;
        e.Update(Pad(), true, 0.004);
        for (int i = 0; i < 50; i++) e.Update(Pad(PadButton.North), true, 0.004); // held
        Assert.Equal(1, shots);
        e.Update(Pad(), true, 0.004);
        e.Update(Pad(PadButton.North), false, 0.004); // game not in front: ignored
        e.Update(Pad(), false, 0.004);
        Assert.Equal(1, shots);
        e.Update(Pad(), true, 0.004);
        e.Update(Pad(PadButton.North), true, 0.004);
        Assert.Equal(2, shots);
        Assert.Empty(sink.Events); // an app action, not a key: the game receives nothing
    }

    [Fact]
    public void Starter_profile_assigns_take_screenshot_to_view_only()
    {
        var shot = Assert.Single(ControllerProfile.CreateStarter().Bindings, b => b.Action == BindingAction.TakeScreenshot);
        Assert.Equal(PadButton.Back, shot.Button);
    }

    [Fact]
    public void Take_screenshot_binding_round_trips()
    {
        using var t = new TempDir();
        var store = new LibraryStore(new AppPaths(t.Path));
        var id = Guid.NewGuid();
        var p = ControllerProfile.CreateStarter();
        p.Bindings.Add(new ButtonBinding(PadButton.RightShoulder, BindingAction.TakeScreenshot));
        store.SaveProfile(id, p);
        Assert.Contains(store.LoadProfile(id).Bindings, b => b.Action == BindingAction.TakeScreenshot && b.Button == PadButton.RightShoulder);
    }

    [Fact]
    public void Capture_files_are_per_edition_unique_and_listed_newest_first_with_sources()
    {
        using var t = new TempDir();
        var paths = new AppPaths(t.Path);
        Guid a = Guid.NewGuid(), b = Guid.NewGuid();
        Assert.NotEqual(paths.ScreenshotsDir(a), paths.ScreenshotsDir(b)); // same title or not, never shared
        var dir = paths.ScreenshotsDir(a);
        Directory.CreateDirectory(dir);
        var now = new DateTime(2026, 11, 30, 12, 0, 0, 123);
        var p1 = PersonalScreenshots.NewCapturePath(dir, now);
        File.WriteAllBytes(p1, [1]);
        var p2 = PersonalScreenshots.NewCapturePath(dir, now); // same millisecond
        Assert.NotEqual(p1, p2);
        Assert.EndsWith(".png", p2);
        File.WriteAllBytes(p2, [2]);
        File.SetLastWriteTimeUtc(p1, DateTime.UtcNow.AddMinutes(-10));

        var steam = Path.Combine(t.Path, "steamshots");
        Directory.CreateDirectory(Path.Combine(steam, "thumbnails"));
        var s1 = Path.Combine(steam, "20261130120000_1.jpg"); File.WriteAllBytes(s1, [3]);
        File.WriteAllBytes(Path.Combine(steam, "thumbnails", "20261130120000_1.jpg"), [4]); // thumbnails are not listed
        File.SetLastWriteTimeUtc(s1, DateTime.UtcNow.AddMinutes(-5));

        var list = PersonalScreenshots.List(dir, steam);
        Assert.Equal([p2, s1, p1], list.Select(x => x.Path));
        Assert.Equal(["VN Library", "Steam", "VN Library"], list.Select(x => x.SourceLabel));
        Assert.Empty(PersonalScreenshots.List(paths.ScreenshotsDir(b), null));
    }

    private static string FakeSteam(TempDir t, string? loginUsers, params string[] accountsWithShots)
    {
        var root = Path.Combine(t.Path, "Steam");
        Directory.CreateDirectory(Path.Combine(root, "config"));
        if (loginUsers is not null) File.WriteAllText(Path.Combine(root, "config", "loginusers.vdf"), loginUsers);
        foreach (var acct in accountsWithShots)
            Directory.CreateDirectory(Path.Combine(root, "userdata", acct, "760", "remote", "658620", "screenshots"));
        Directory.CreateDirectory(Path.Combine(root, "userdata"));
        return root;
    }

    [Fact]
    public void Steam_folder_comes_from_the_most_recent_login()
    {
        using var t = new TempDir();
        // SteamID64 76561198000000123 -> account 39734395
        var root = FakeSteam(t, """
            "users"
            {
                "76561197960265829" { "AccountName" "other" "MostRecent" "0" }
                "76561198000000123" { "AccountName" "me" "MostRecent" "1" }
            }
            """, "39734395", "101");
        Assert.Equal(Path.Combine(root, "userdata", "39734395", "760", "remote", "658620", "screenshots"), SteamScreenshots.FindFolder(root, 658620));
        Assert.Null(SteamScreenshots.FindFolder(root, 324160)); // no screenshots for that game
    }

    [Fact]
    public void Without_login_info_only_an_unambiguous_folder_is_used()
    {
        using var t = new TempDir();
        var one = FakeSteam(t, null, "555");
        Assert.EndsWith(Path.Combine("555", "760", "remote", "658620", "screenshots"), SteamScreenshots.FindFolder(one, 658620));
        using var t2 = new TempDir();
        var two = FakeSteam(t2, null, "555", "777");
        Assert.Null(SteamScreenshots.FindFolder(two, 658620)); // two accounts: not guessed
        Assert.Null(SteamScreenshots.FindFolder(null, 658620));
    }

    [Fact]
    public void Steam_editions_default_to_steam_capture_and_standalone_to_vn_library()
    {
        Assert.False(new LibraryEntry { Source = EntrySource.Steam }.EffectiveCapture);
        Assert.True(new LibraryEntry { Source = EntrySource.Steam, CaptureWithVnLibrary = true }.EffectiveCapture);
        Assert.True(new LibraryEntry { Source = EntrySource.Local }.EffectiveCapture);
        Assert.False(new LibraryEntry { Source = EntrySource.Local, CaptureWithVnLibrary = false }.EffectiveCapture);
    }
}
