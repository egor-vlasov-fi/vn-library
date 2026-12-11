using VNLibrary.Core.Models;
using VNLibrary.Core.Storage;
using VNLibrary.Core.Vndb;

namespace VNLibrary.Tests;

/// <summary>v1.4: play time is timed only for confirmed sessions, counted once, and omitted when unknown.</summary>
public class PlayTimeTests
{
    private static readonly DateTime T0 = new(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Confirmed_session_is_counted_once()
    {
        var clock = new PlaySessionClock();
        var id = Guid.NewGuid();
        Assert.True(clock.Start(id, T0));
        Assert.Equal(TimeSpan.FromMinutes(45), clock.Stop(id, T0.AddMinutes(45)));
        Assert.Null(clock.Stop(id, T0.AddMinutes(50))); // duplicate stop (e.g. two exit signals) adds nothing
        Assert.False(clock.IsOpen(id));
    }

    [Fact]
    public void Second_confirmation_keeps_the_first_start_so_overlap_is_not_double_counted()
    {
        var clock = new PlaySessionClock();
        var id = Guid.NewGuid();
        clock.Start(id, T0);
        Assert.False(clock.Start(id, T0.AddMinutes(10))); // relaunch / launcher hand-off while running
        Assert.Equal(TimeSpan.FromMinutes(30), clock.Stop(id, T0.AddMinutes(30)));
    }

    [Fact]
    public void Very_short_sessions_count_as_failed_launches()
    {
        var clock = new PlaySessionClock();
        var id = Guid.NewGuid();
        clock.Start(id, T0);
        Assert.Null(clock.Stop(id, T0.AddSeconds(8)));
        Assert.False(clock.IsOpen(id));
    }

    [Fact]
    public void Stop_without_a_confirmed_start_counts_nothing_and_sessions_are_capped()
    {
        var clock = new PlaySessionClock();
        var id = Guid.NewGuid();
        Assert.Null(clock.Stop(id, T0)); // Steam never confirmed the AppID: nothing was started
        clock.Start(id, T0);
        Assert.Equal(PlaySessionClock.MaxSession, clock.Stop(id, T0.AddDays(3)));
        clock.Start(id, T0);
        clock.Abandon(id);
        Assert.Null(clock.Stop(id, T0.AddHours(1)));
    }

    [Fact]
    public void Record_turns_unknown_into_known_and_accumulates()
    {
        var e = new LibraryEntry();
        Assert.Null(e.PlayTimeSeconds);
        PlaySessionClock.Record(e, TimeSpan.FromMinutes(75));
        PlaySessionClock.Record(e, TimeSpan.FromMinutes(60));
        Assert.Equal(8100, e.PlayTimeSeconds);
        PlaySessionClock.Record(e, TimeSpan.Zero);
        Assert.Equal(8100, e.PlayTimeSeconds);
    }

    [Theory]
    [InlineData(8100, "2 h 15 min")]
    [InlineData(2700, "45 min")]
    [InlineData(7200, "2 h")]
    [InlineData(20, "less than a minute")]
    public void Duration_wording(int seconds, string expected) =>
        Assert.Equal(expected, PlayTimeText.Duration(TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void Play_line_matches_the_requested_format_and_omits_unknown_values()
    {
        var now = T0;
        Assert.Equal("2 h 15 min played · Last played 4 hours ago", PlayTimeText.Line(8100, now.AddHours(-4), now));
        Assert.Equal("Last played 4 hours ago", PlayTimeText.Line(null, now.AddHours(-4), now)); // launches before v1.4 weren't timed
        Assert.Equal("45 min played", PlayTimeText.Line(2700, null, now));
        Assert.Null(PlayTimeText.Line(null, null, now));
    }

    [Fact]
    public void Long_relative_time_is_spelled_out()
    {
        Assert.Equal("1 hour ago", RelativeTime.FormatLong(T0.AddHours(-1.5), T0));
        Assert.Equal("1 minute ago", RelativeTime.FormatLong(T0.AddSeconds(-90), T0));
        Assert.Equal("12 minutes ago", RelativeTime.FormatLong(T0.AddMinutes(-12), T0));
        Assert.Equal("just now", RelativeTime.FormatLong(T0.AddSeconds(-5), T0));
    }

    [Fact]
    public void Play_time_round_trips_and_older_files_load_without_it()
    {
        using var t = new TempDir();
        var store = new LibraryStore(new AppPaths(t.Path));
        var timed = new LibraryEntry { Title = "A", PlayTimeSeconds = 8100, LastPlayedUtc = T0 };
        var untimed = new LibraryEntry { Title = "B", LastPlayedUtc = T0 };
        store.Save([timed, untimed]);
        var json = File.ReadAllText(store.Paths.LibraryFile);
        Assert.Contains("\"playTimeSeconds\": 8100", json);
        Assert.Equal(1, json.Split("playTimeSeconds").Length - 1); // unknown stays absent, so v1.3 files are unchanged
        var back = store.Load();
        Assert.Equal(8100, back.Single(e => e.Title == "A").PlayTimeSeconds);
        Assert.Null(back.Single(e => e.Title == "B").PlayTimeSeconds);
        Assert.Equal(T0, back.Single(e => e.Title == "B").LastPlayedUtc);
    }

    [Fact]
    public void Continue_banner_setting_defaults_on_and_is_saved()
    {
        using var t = new TempDir();
        var paths = new AppPaths(t.Path);
        File.WriteAllText(paths.SettingsFile, """{"tiltEnabled":true,"posterWidth":140}"""); // v1.3 settings
        var store = new LibraryStore(paths);
        var s = store.LoadSettings();
        Assert.True(s.ShowContinueBanner);
        s.ShowContinueBanner = false;
        store.SaveSettings(s);
        Assert.False(new LibraryStore(paths).LoadSettings().ShowContinueBanner);
        Assert.Equal(140, new LibraryStore(paths).LoadSettings().PosterWidth);
    }
}

/// <summary>v1.4 featured artwork: the source order and the space split between artwork and shelf.</summary>
public class HeroArtTests
{
    private static VndbImage Shot(int w, int h, double sexual = 0, double violence = 0, string? url = null) =>
        new(url ?? $"https://t.vndb.org/sf/{w}x{h}-{sexual}-{Guid.NewGuid():N}.jpg", w, h, sexual, violence);

    [Fact]
    public void Custom_background_wins_then_wide_banner_then_screenshot_then_cover()
    {
        var shots = new[] { Shot(1920, 1080) };
        var bg = HeroArt.Pick("bg.jpg", new(2560, 1440), null, "banner.jpg", new(1920, 620), null, shots, "cover.jpg", new(600, 900));
        Assert.Equal(HeroArtKind.Background, bg.Kind);
        var banner = HeroArt.Pick(null, null, null, "banner.jpg", new(1920, 620), new ArtFraming(Fit: ArtFit.Fit), shots, "cover.jpg", new(600, 900));
        Assert.Equal(HeroArtKind.Banner, banner.Kind);
        Assert.Equal(ArtFit.Fit, banner.Framing!.Fit);
        Assert.Equal(1920.0 / 620, banner.Aspect!.Value, 3);
        var shot = HeroArt.Pick(null, null, null, null, null, null, shots, "cover.jpg", new(600, 900));
        Assert.Equal(HeroArtKind.Screenshot, shot.Kind);
        var cover = HeroArt.Pick(null, null, null, null, null, null, null, "cover.jpg", new(1135, 1981));
        Assert.Equal(HeroArtKind.Cover, cover.Kind);
        Assert.Equal(HeroDisplay.Portrait, cover.Display);
        Assert.Null(cover.Aspect); // the area keeps its default shape; the cover is drawn at its own
        Assert.Equal(HeroArtChoice.None, HeroArt.Pick(null, null, null, null, null, null, null, null, null));
    }

    [Fact]
    public void Tsui_no_Sora_falls_back_to_its_cover()
    {
        // Its cached VNDB screenshots are 4:3 (1600×1200) and it has no banner: the cover is featured.
        var shots = Enumerable.Range(0, 5).Select(_ => Shot(1600, 1200)).Append(Shot(1600, 1200, sexual: 2)).ToList();
        var pick = HeroArt.Pick(null, null, null, null, null, null, shots, "vndbcover.jpg", new(1135, 1981));
        Assert.Equal(HeroArtKind.Cover, pick.Kind);
    }

    [Fact]
    public void Small_or_square_banners_and_flagged_screenshots_are_not_featured()
    {
        using var filter = VNLibrary.Core.Vndb.ArtFilter.Override(true); // v1.39 the rule with Hide NSFW artwork on
        var header = HeroArt.Pick(null, null, null, "header.jpg", new(460, 215), null, null, "c.jpg", new(300, 450));
        Assert.Equal(HeroArtKind.Cover, header.Kind);
        var flagged = HeroArt.Pick(null, null, null, null, null, null, [Shot(1920, 1080, sexual: 1.2), Shot(1920, 1080, violence: 1.6)], "c.jpg", new(300, 450));
        Assert.Equal(HeroArtKind.Cover, flagged.Kind);
        var suggestiveish = HeroArt.Pick(null, null, null, null, null, null, [Shot(1920, 1080, sexual: 0.7)], "c.jpg", new(300, 450));
        Assert.Equal(HeroArtKind.Cover, suggestiveish.Kind); // the gallery may show it, but it isn't featured
    }

    [Fact]
    public void A_portrait_custom_background_is_shown_at_its_own_shape()
    {
        // v1.51: a background the user chose is always a full-window wallpaper (cropped to fill); before, anything under 1.3:1 was
        // "Portrait" and never drawn as the scene (a 4500×3500 Wallhaven original disappeared from the preview and the Library)
        var pick = HeroArt.Pick("tall.png", new(1280, 2000), null, null, null, null, null, null, null);
        Assert.Equal(HeroArtKind.Background, pick.Kind);
        Assert.Equal(HeroDisplay.Wide, pick.Display);
    }

    [Fact]
    public void Wide_banner_gets_its_own_proportions_when_there_is_room()
    {
        // 1920×1080 window, 140 px posters (the saved size): the 1920×620 banner shows whole at 620 px.
        var r = MainLayout.Compute(1920, 990, 1920.0 / 620, 140);
        Assert.Equal(620, r.HeroHeight);
        Assert.False(r.HeroCropped);
        Assert.Equal(140, r.PosterWidth);
        // Larger posters take their room from the artwork (cropped around its focus point), not the other way round.
        var big = MainLayout.Compute(1920, 990, 1920.0 / 620, 160);
        Assert.True(big.HeroCropped);
        Assert.Equal(160, big.PosterWidth);
    }

    [Fact]
    public void Shelf_keeps_its_row_and_artwork_is_cropped_rather_than_stretched()
    {
        var r = MainLayout.Compute(1440, 700, 1920.0 / 620, 140);
        Assert.True(r.HeroCropped);
        Assert.Equal(140, r.PosterWidth);
        Assert.Equal(700 - MainLayout.ShelfHeight(140), r.HeroHeight);
    }

    [Fact]
    public void Minimum_window_keeps_artwork_minimum_and_a_usable_shelf()
    {
        // 1000×640: 588 content - status - margins.
        var r = MainLayout.ComputeWithBanner(1000, 554, 1920.0 / 620, 140, bannerHeight: 68);
        Assert.False(r.BannerFits); // too short for banner + artwork + shelf: the banner steps aside
        Assert.Equal(MainLayout.MinHero, r.HeroHeight);
        Assert.InRange(r.PosterWidth, AppSettings.MinPosterWidth, 140);
        Assert.True(r.HeroHeight + MainLayout.ShelfHeight(r.PosterWidth) <= 554 + 0.5);

        var roomy = MainLayout.ComputeWithBanner(1440, 790, 1920.0 / 620, 140, bannerHeight: 68);
        Assert.True(roomy.BannerFits);
        var off = MainLayout.ComputeWithBanner(1440, 790, 1920.0 / 620, 140, bannerHeight: 0);
        Assert.Equal(roomy.HeroHeight + 68, off.HeroHeight); // banner off gives all of its space back
    }

    [Fact]
    public void Palette_samples_edges_and_darkens_toward_the_background()
    {
        // 10×2 image: left half pure red, right half pure blue (BGRA).
        var px = new byte[10 * 2 * 4];
        for (int y = 0; y < 2; y++)
            for (int x = 0; x < 10; x++)
            {
                int i = (y * 10 + x) * 4;
                if (x < 5) { px[i + 2] = 255; } else { px[i] = 255; }
                px[i + 3] = 255;
            }
        var (l, r, m) = ArtPalette.Sample(px, 10, 2);
        Assert.True(l.R > l.B && l.R < 255); // red, darkened
        Assert.True(r.B > r.R && r.B < 255); // blue, darkened
        Assert.InRange(m.R, 40, 140);
    }
}

/// <summary>v1.4 screenshots, languages and release presentation.</summary>
public class VndbPresentationTests
{
    [Fact]
    public void Gallery_drops_flagged_portrait_and_duplicate_screenshots_and_puts_the_safest_first()
    {
        using var filter = VNLibrary.Core.Vndb.ArtFilter.Override(true); // v1.39 the rule with Hide NSFW artwork on
        var a = new VndbImage("https://t.vndb.org/sf/1.jpg", 1600, 1200, 0.4, 0);
        var b = new VndbImage("https://t.vndb.org/sf/2.jpg", 1600, 1200, 0, 0);
        var flagged = new VndbImage("https://t.vndb.org/sf/3.jpg", 1600, 1200, 2, 0);
        var brutal = new VndbImage("https://t.vndb.org/sf/4.jpg", 1600, 1200, 0, 1.8);
        var portrait = new VndbImage("https://t.vndb.org/sf/5.jpg", 720, 1280, 0, 0);
        var c = new VndbImage("https://t.vndb.org/sf/6.jpg", 1600, 1200, 0, 0);
        var g = ScreenshotPicker.Gallery([a, flagged, b, brutal, portrait, c, b]);
        Assert.Equal(["https://t.vndb.org/sf/2.jpg", "https://t.vndb.org/sf/6.jpg", "https://t.vndb.org/sf/1.jpg"], g.Select(x => x.Url));
        Assert.Empty(ScreenshotPicker.Gallery(null));
        Assert.Empty(ScreenshotPicker.Gallery([flagged, portrait])); // the section is hidden
    }

    [Fact]
    public void Languages_are_deduplicated_with_English_and_Russian_first()
    {
        Assert.Equal(["en", "ru", "ja", "zh-Hans", "es"], LanguageOrder.Order(["ja", "ru", "zh-Hans", "en", "EN", "es", "ja"]));
        Assert.Equal(["ru", "ja"], LanguageOrder.Order(["ja", "ru"]));
        Assert.Equal(["English", "Russian", "Spanish", "Japanese", "Chinese (Simplified)"],
            LanguageOrder.DisplayNames(["es", "ja", "en", "zh-Hans", "ru"]));
    }

    private static VndbRelease Rel(string id, string date, string[] platforms, string[] langs, int[]? steam = null, bool patch = false, bool official = true, int? minAge = null) =>
        new(id, $"Release {id}", null, date, langs.Select(l => new VndbLanguage(l)).ToList(), platforms, steam ?? [], [("v1", "Work")], patch, official, false, minAge);

    [Fact]
    public void Releases_put_Steam_match_then_Windows_English_or_Russian_first()
    {
        var vita = Rel("r143230", "2025-10-11", ["psv"], ["es"]);
        var winJa = Rel("r1", "2020-12-25", ["win"], ["ja"]);
        var winEn = Rel("r2", "2023-01-01", ["win"], ["en"]);
        var winRuPatch = Rel("r3", "2026-03-12", ["win"], ["ru"], patch: true, official: false, minAge: 18);
        var switchEn = Rel("r4", "2024-05-01", ["swi"], ["en"]);
        var steam = Rel("r5", "2019-01-01", ["win"], ["ja"], steam: [12345]);
        var ranked = ReleaseInfo.Rank([vita, winJa, winEn, winRuPatch, switchEn, steam], 12345).Select(r => r.Id).ToList();
        Assert.Equal(["r5", "r2", "r3", "r1", "r4", "r143230"], ranked);
    }

    [Fact]
    public void Release_description_tells_similar_entries_apart()
    {
        Assert.Equal("PS Vita · Spanish · 11 Oct 2025", ReleaseInfo.Describe(Rel("r143230", "2025-10-11", ["psv"], ["es"])));
        Assert.Equal("Windows · Russian · 12 Mar 2026 · Patch, Unofficial, 18+",
            ReleaseInfo.Describe(Rel("r3", "2026-03-12", ["win"], ["ru"], patch: true, official: false, minAge: 18)));
        Assert.Equal("Windows, Linux · English, Japanese · Date unknown", ReleaseInfo.Describe(Rel("r9", "tba", ["win", "lin"], ["ja", "en"])));
        Assert.Equal("Aug 2017", ReleaseInfo.FormatDate("2017-08"));
    }

    [Fact]
    public async Task Release_flags_are_parsed_and_default_safely()
    {
        var h = new FakeVndb
        {
            Respond = (_, _) => FakeVndb.Json("""
                {"more":false,"results":[
                 {"id":"r3","title":"Nebo Konca","alttitle":null,"released":"2026-03-12","languages":[{"lang":"ru","mtl":false}],"platforms":["win"],
                  "extlinks":[],"vns":[{"id":"v28806","title":"Tsui no Sora Remake"}],"patch":true,"official":false,"freeware":true,"minage":18},
                 {"id":"r4","title":"Old shape","released":"2020","languages":[],"platforms":[],"extlinks":[],"vns":[]}]}
                """),
        };
        using var c = new VndbClient(h, "https://api.vndb.org/kana/", null, TimeSpan.Zero);
        var list = await c.ReleasesForVnAsync("v28806");
        Assert.Contains("patch", h.Requests[0].Body!["fields"]!.GetValue<string>());
        Assert.True(list[0].Patch); Assert.False(list[0].Official); Assert.True(list[0].Freeware); Assert.Equal(18, list[0].MinAge);
        Assert.False(list[1].Patch); Assert.True(list[1].Official); Assert.Null(list[1].MinAge);
    }
}

/// <summary>v1.4 one-step VNDB link: only VNDB fields change.</summary>
public class VndbLinkTests
{
    private static VndbDetails Details(bool fromRelease, string? cover, params string[] langs) => new()
    {
        Title = "Tsui no Sora Remake", Description = "A remake of Tsui no Sora.", LanguagesFromRelease = fromRelease,
        Languages = langs.Select(l => new VndbLanguage(l)).ToList(), CoverFile = cover, FetchedUtc = DateTime.UtcNow,
    };

    [Fact]
    public void Switching_a_mistaken_release_to_the_work_keeps_artwork_launch_and_history()
    {
        using var t = new TempDir();
        var store = new LibraryStore(new AppPaths(t.Path));
        var img = Path.Combine(t.Path, "x.jpg"); File.WriteAllBytes(img, [1, 2, 3]);
        var original = new LibraryEntry
        {
            Title = "Tsui no Sora Remake", Edition = "Standalone", Source = EntrySource.Local,
            ExePath = @"C:\Games\tsuinosoraremake2025\tsuinosora_remake2025ver.exe", Arguments = "-w", WorkingDirectory = @"C:\Games\x",
            RemapperEnabled = true, LanguageNote = "Russian fan patch", LanguageOverride = ["ru"],
            VndbId = "v28806", VndbReleaseId = "r143230", PlayTimeSeconds = 3600, LastPlayedUtc = new DateTime(2026, 11, 29, 17, 31, 13, DateTimeKind.Utc),
            BannerFraming = new ArtFraming(0.3, 0.4, ArtFit.Fit), BackgroundFraming = new ArtFraming(0.2, 0.8),
        };
        original.CoverFile = store.ImportArt(original.Id, img, ArtKind.Cover);
        original.BannerFile = store.ImportArt(original.Id, img, ArtKind.Banner);
        original.BackgroundFile = store.ImportArt(original.Id, img, ArtKind.Background);
        var cachedCover = store.ImportArt(original.Id, img, ArtKind.VndbCover);
        original.Vndb = Details(true, cachedCover, "es");

        var updated = original.Clone();
        VndbLink.Apply(updated, original, new VndbLinkResult("v28806", null, Details(false, null, "en", "es", "ja", "ru", "zh-Hans"), null, false, false), store);

        Assert.Equal("v28806", updated.VndbId);
        Assert.Null(updated.VndbReleaseId);
        Assert.False(updated.Vndb!.LanguagesFromRelease);
        Assert.Equal(cachedCover, updated.Vndb.CoverFile); // same work: cached cover kept, nothing downloaded
        Assert.True(File.Exists(store.Paths.ResolveArt(cachedCover)));
        Assert.Equal(original.CoverFile, updated.CoverFile);
        Assert.Equal(original.BannerFile, updated.BannerFile);
        Assert.Equal(original.BackgroundFile, updated.BackgroundFile);
        Assert.Equal(original.BannerFraming, updated.BannerFraming);
        Assert.Equal(original.BackgroundFraming, updated.BackgroundFraming);
        Assert.Equal(original.ExePath, updated.ExePath);
        Assert.Equal(original.Arguments, updated.Arguments);
        Assert.Equal(original.WorkingDirectory, updated.WorkingDirectory);
        Assert.True(updated.RemapperEnabled);
        Assert.Equal(["ru"], updated.LanguageOverride);
        Assert.Equal("Russian fan patch", updated.LanguageNote);
        Assert.Equal(3600, updated.PlayTimeSeconds);
        Assert.Equal(original.LastPlayedUtc, updated.LastPlayedUtc);
        Assert.Equal("Tsui no Sora Remake", updated.Title);
    }

    [Fact]
    public void Linking_a_different_work_drops_the_old_cached_cover_unless_a_new_one_is_given()
    {
        using var t = new TempDir();
        var store = new LibraryStore(new AppPaths(t.Path));
        var img = Path.Combine(t.Path, "x.jpg"); File.WriteAllBytes(img, [1]);
        var original = new LibraryEntry { Title = "Old", VndbId = "v1" };
        original.Vndb = Details(false, store.ImportArt(original.Id, img, ArtKind.VndbCover), "ja");
        var oldCoverPath = store.Paths.ResolveArt(original.Vndb.CoverFile)!;

        var updated = original.Clone();
        VndbLink.Apply(updated, original, new VndbLinkResult("v2", null, Details(false, null, "en"), null, ApplyTitle: true, ApplyCover: false), store);
        Assert.Null(updated.Vndb!.CoverFile);
        Assert.False(File.Exists(oldCoverPath));
        Assert.Equal("Tsui no Sora Remake", updated.Title); // ApplyTitle

        var dl = Path.Combine(t.Path, "dl.jpg"); File.WriteAllBytes(dl, [9]);
        var again = updated.Clone();
        VndbLink.Apply(again, updated, new VndbLinkResult("v3", "r7", Details(true, null, "en"), dl, false, false), store);
        Assert.NotNull(again.Vndb!.CoverFile);
        Assert.Equal("r7", again.VndbReleaseId);
    }

    [Fact]
    public void Users_own_description_is_kept_and_a_copy_of_the_old_vndb_text_follows_vndb()
    {
        using var t = new TempDir();
        var store = new LibraryStore(new AppPaths(t.Path));
        var original = new LibraryEntry { Title = "X", VndbId = "v1", Description = "My own notes." };
        original.Vndb = Details(false, null, "en");
        var u1 = original.Clone();
        VndbLink.Apply(u1, original, new VndbLinkResult("v1", null, Details(false, null, "en"), null, false, false), store);
        Assert.Equal("My own notes.", u1.Description);

        var copied = new LibraryEntry { Title = "X", VndbId = "v1", Description = "A remake of Tsui no Sora.", Vndb = Details(false, null, "en") };
        var u2 = copied.Clone();
        VndbLink.Apply(u2, copied, new VndbLinkResult("v1", null, Details(false, null, "en"), null, false, false), store);
        Assert.Equal("", u2.Description);
    }

    [Fact]
    public void Describe_names_the_current_link()
    {
        var e = new LibraryEntry { VndbId = "v28806", VndbReleaseId = "r143230", Vndb = Details(true, null, "es") };
        Assert.Equal("release r143230 (Spanish)", VndbLink.Describe(e));
        e.VndbReleaseId = null;
        Assert.Equal("the work itself (v28806)", VndbLink.Describe(e));
        Assert.Equal("not linked", VndbLink.Describe(new LibraryEntry()));
    }
}
