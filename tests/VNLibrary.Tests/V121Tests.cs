using VNLibrary.Core.Input;
using VNLibrary.Core.Models;
using VNLibrary.Core.Storage;
using VNLibrary.Core.Vndb;

namespace VNLibrary.Tests;

public class V121StickScrollTests
{
    [Fact]
    public void Dead_zone_and_drift_never_scroll()
    {
        Assert.Equal(0, StickScroll.Velocity(0, 0));
        Assert.Equal(0, StickScroll.Velocity(0.05f, 0.18f));
        Assert.Equal(0, StickScroll.Velocity(0, -0.21f));
    }

    [Fact]
    public void Speed_grows_with_the_push_and_keeps_its_direction()
    {
        double light = StickScroll.Velocity(0, 0.35f), half = StickScroll.Velocity(0, 0.6f), full = StickScroll.Velocity(0, 1f);
        Assert.True(light > 0 && light < half && half < full);
        Assert.Equal(StickScroll.MaxSpeed, full, 3);
        Assert.Equal(-full, StickScroll.Velocity(0, -1f), 3); // up scrolls up
        Assert.True(StickScroll.Velocity(0, 0.23f) >= StickScroll.MinSpeed); // just outside the dead zone visibly moves
    }

    [Fact]
    public void Sideways_push_does_not_scroll()
    {
        Assert.Equal(0, StickScroll.Velocity(0.9f, 0.4f));
        Assert.NotEqual(0, StickScroll.Velocity(0.3f, 0.8f));
    }

    [Fact]
    public void A_stalled_frame_never_jumps()
    {
        Assert.Equal(StickScroll.MaxSpeed * 0.05, StickScroll.Step(StickScroll.MaxSpeed, 2.0), 6);
        Assert.Equal(0, StickScroll.Step(StickScroll.MaxSpeed, -1));
    }
}

public class V121GameUiTests
{
    /// <summary>A soft gradient picture, optionally with a row of outlined "buttons" along the bottom.</summary>
    private static byte[] Picture(int w, int h, bool bar, bool textBoxEdge = false)
    {
        var px = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4;
                byte v = (byte)(60 + 80 * y / h + 20 * x / w);
                px[i] = px[i + 1] = px[i + 2] = v; px[i + 3] = 255;
                if (textBoxEdge && y >= (int)(h * 0.7)) { px[i] = px[i + 1] = px[i + 2] = 220; }
                if (bar && y >= (int)(h * 0.94) && y < h - 2)
                {
                    // outlined buttons with "text" strokes: many sharp steps per row
                    bool stroke = x % 9 is 0 or 1 || (x % 40 < 2);
                    if (stroke) { px[i] = px[i + 1] = px[i + 2] = 245; }
                }
            }
        return px;
    }

    [Fact]
    public void A_clean_picture_has_no_ui() => Assert.False(GameUiDetector.Analyze(Picture(320, 240, false), 320, 240).HasUi);

    [Fact]
    public void A_menu_bar_along_the_bottom_is_found()
    {
        var r = GameUiDetector.Analyze(Picture(320, 240, true), 320, 240);
        Assert.True(r.HasUi);
        Assert.InRange(r.UiTop, 0.85, 0.95);
        Assert.Equal(0, GameUiDetector.CropAway(r).FocusY); // crop from the top: the bar falls outside
    }

    [Fact]
    public void A_text_box_edge_is_found() => Assert.True(GameUiDetector.Analyze(Picture(320, 240, false, textBoxEdge: true), 320, 240).HasUi);

    [Fact]
    public void Tiny_or_broken_input_is_clean() => Assert.False(GameUiDetector.Analyze(new byte[16], 2, 2).HasUi);
}

public class V121WantToReadTests
{
    private static WantToReadItem Item(string id, string title = "Work", params int[] steam) => new()
    {
        VnId = id, Title = title, AddedUtc = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc),
        Releases = steam.Length == 0 ? new() : new() { new WantRelease { Id = "r1", SteamAppIds = steam.ToList(), Languages = new() { "en" }, Platforms = new() { "win" } } },
    };

    [Theory]
    [InlineData("v123", "v123")]
    [InlineData(" V123 ", "v123")]
    [InlineData("r123", null)]
    [InlineData("v", null)]
    [InlineData(null, null)]
    public void Ids_are_normalized(string? input, string? expected) => Assert.Equal(expected, WantToRead.NormalizeId(input));

    [Fact]
    public void Saving_twice_keeps_one_entry_and_its_added_date_and_links()
    {
        var link = Guid.NewGuid();
        var list = WantToRead.Upsert(new List<WantToReadItem>(), Item("v1", "First") with { LinkedEntries = new() { link } }, out bool a1);
        list = WantToRead.Upsert(list, Item("V1", "First (renamed)") with { AddedUtc = DateTime.UtcNow }, out bool a2);
        Assert.True(a1);
        Assert.False(a2);
        var only = Assert.Single(list);
        Assert.Equal("First (renamed)", only.Title);
        Assert.Equal(new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), only.AddedUtc);
        Assert.Contains(link, only.LinkedEntries);
    }

    [Fact]
    public void Newest_first_and_remove_by_id()
    {
        var list = WantToRead.Upsert(new List<WantToReadItem>(), Item("v1"), out _);
        list = WantToRead.Upsert(list, Item("v2"), out _);
        Assert.Equal(new[] { "v2", "v1" }, list.Select(i => i.VnId));
        list = WantToRead.Remove(list, "V2");
        Assert.Equal("v1", Assert.Single(list).VnId);
        Assert.True(WantToRead.Contains(list, "v1"));
        Assert.False(WantToRead.Contains(list, "v2"));
    }

    [Fact]
    public void Matches_vndb_link_steam_appid_and_explicit_link_as_separate_editions()
    {
        var steam = new LibraryEntry { Title = "Steam copy", Source = EntrySource.Steam, SteamAppId = 500 };
        var local = new LibraryEntry { Title = "Local copy", Source = EntrySource.Local, VndbId = "V9" };
        var linked = new LibraryEntry { Title = "Fan TL", Source = EntrySource.Local };
        var other = new LibraryEntry { Title = "Other", Source = EntrySource.Steam, SteamAppId = 501 };
        var item = Item("v9", "Work", 500) with { LinkedEntries = new() { linked.Id } };
        var m = WantToRead.Match(item, new[] { steam, local, linked, other });
        Assert.Equal(3, m.Count);
        Assert.Contains(m, x => x.EntryId == steam.Id && x.Kind == WantLinkKind.SteamAppId);
        Assert.Contains(m, x => x.EntryId == local.Id && x.Kind == WantLinkKind.VndbLink);
        Assert.Contains(m, x => x.EntryId == linked.Id && x.Kind == WantLinkKind.Linked);
    }

    [Fact]
    public void A_local_copy_with_the_same_appid_is_not_a_steam_match()
    {
        var local = new LibraryEntry { Title = "Local", Source = EntrySource.Local, SteamAppId = 500 };
        Assert.Empty(WantToRead.Match(Item("v9", "Work", 500), new[] { local }));
    }

    [Fact]
    public void Patches_and_unofficial_releases_never_give_a_steam_link()
    {
        var item = Item("v1") with
        {
            Releases = new()
            {
                new WantRelease { Id = "r1", SteamAppIds = new() { 10 }, Patch = true },
                new WantRelease { Id = "r2", SteamAppIds = new() { 11 }, Official = false },
                new WantRelease { Id = "r3", SteamAppIds = new() { 12, 12 } },
            },
        };
        Assert.Equal(new[] { 12 }, item.SteamAppIds);
    }

    [Fact]
    public void Offers_import_only_for_installed_appids_not_already_in_the_library()
    {
        var item = Item("v1", "W", 500, 600, 700);
        var lib = new[] { new LibraryEntry { Source = EntrySource.Steam, SteamAppId = 600 } };
        Assert.Equal(new[] { 500 }, WantToRead.InstalledNotImported(item, new[] { 500, 600, 999 }, lib));
    }

    [Fact]
    public void Flagged_covers_are_hidden_and_urls_are_safe()
    {
        using var filter = VNLibrary.Core.Vndb.ArtFilter.Override(true); // v1.39 the rule with Hide NSFW artwork on
        Assert.True((Item("v1") with { ImageSexual = 1.2 }).CoverHidden);
        Assert.True((Item("v1") with { ImageViolence = 1.6 }).CoverHidden);
        Assert.False((Item("v1") with { ImageSexual = 0.4 }).CoverHidden);
        Assert.Equal("https://store.steampowered.com/app/500/", WantToRead.SteamStoreUrl(500));
        Assert.Equal("https://vndb.org/v1", Item("v1").VndbUrl);
    }

    [Fact]
    public void Details_remove_spoilers_and_keep_only_this_works_releases()
    {
        var vn = new VndbVn("v1", "Title", "Alt", "2020-01-01", "Intro. [spoiler]The twist.[/spoiler] End.", new[] { "ja", "en" }, null, Array.Empty<VndbImage>());
        var rel = new[]
        {
            new VndbRelease("r1", "Steam release", null, "2021-02-02", new[] { new VndbLanguage("en"), new VndbLanguage("ru", Mtl: true) }, new[] { "win" }, new[] { 777 }, new[] { ("v1", "Title") }),
            new VndbRelease("r2", "Other work", null, null, Array.Empty<VndbLanguage>(), Array.Empty<string>(), new[] { 888 }, new[] { ("v2", "Other") }),
        };
        var item = WantToRead.WithDetails(Item("v1"), vn, rel, DateTime.UtcNow);
        Assert.DoesNotContain("twist", item.Description);
        Assert.Equal(new[] { 777 }, item.SteamAppIds);
        Assert.Equal(new[] { "en" }, item.Releases[0].Languages); // machine translations left out
        Assert.Contains("English", WantToRead.ReleaseSummary(item));
        Assert.NotNull(item.DetailsUtc);
    }

    [Fact]
    public void Sidecar_round_trip_survives_restart_and_drops_duplicates()
    {
        var dir = Path.Combine(Path.GetTempPath(), "vnlib-v121-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var sc = new PreviewSidecar(dir);
            var a = Item("v1", "A", 500) with { Description = "Synopsis", CoverFile = @"art\wishlist\v1.jpg", Reason = "Shares Mystery" };
            sc.WriteWantToRead(new[] { a, Item("V1", "dup"), Item("v2", "B") });
            sc.Save();
            var back = new PreviewSidecar(dir).ReadWantToRead();
            Assert.Equal(new[] { "v1", "v2" }, back.Select(i => i.VnId));
            Assert.Equal("Synopsis", back[0].Description);
            Assert.Equal(new[] { 500 }, back[0].SteamAppIds);
            Assert.Equal("Shares Mystery", back[0].Reason);
            // The library file is untouched by the list (another build's save can't drop it).
            Assert.False(File.Exists(Path.Combine(dir, "library.json")));
        }
        finally { Directory.Delete(dir, true); }
    }
}
