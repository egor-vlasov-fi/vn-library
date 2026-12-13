using System.Net;
using VNLibrary.Core.Games;
using VNLibrary.Core.Input;
using VNLibrary.Core.Models;
using VNLibrary.Core.Steam;

namespace VNLibrary.Tests;

/// <summary>v1.48: typing in text fields, poster fit, and Game Shelf's Steam games view (Installed / All owned).</summary>
public class V148Tests
{
    // ---------- text entry ----------

    [Theory]
    [InlineData(TextKey.Char, false, false, false, true)]   // i / I (Shift is only a modifier of the letter)
    [InlineData(TextKey.Char, false, false, true, true)]
    [InlineData(TextKey.Space, false, false, false, true)]
    [InlineData(TextKey.Backspace, false, false, false, true)]
    [InlineData(TextKey.Delete, false, false, false, true)]
    [InlineData(TextKey.Home, false, false, false, true)]
    [InlineData(TextKey.Enter, false, false, false, false)]  // the field's own rule (Search) runs
    [InlineData(TextKey.Escape, false, false, false, false)]
    [InlineData(TextKey.Down, false, false, false, false)]
    [InlineData(TextKey.Up, false, false, false, false)]
    [InlineData(TextKey.Function, false, false, false, false)]
    [InlineData(TextKey.Char, false, true, false, false)]   // Alt+letter: system
    [InlineData(TextKey.Char, true, true, false, true)]     // AltGr letter
    public void Field_keeps_typing_keys(TextKey key, bool ctrl, bool alt, bool shift, bool owns) =>
        Assert.Equal(owns, TextEntryRules.FieldOwns(key, ctrl, alt, shift, caretAtStart: false, caretAtEnd: false, hasSelection: false));

    [Theory]
    [InlineData('V', true)] [InlineData('C', true)] [InlineData('X', true)] [InlineData('A', true)] [InlineData('Z', true)]
    [InlineData('F', false)] // Ctrl+F stays the page's "go to search"
    public void Ctrl_editing_keys(char letter, bool owns) =>
        Assert.Equal(owns, TextEntryRules.FieldOwns(TextKey.Char, true, false, false, false, false, false, letter));

    [Fact]
    public void Arrows_stay_in_the_field_while_the_caret_can_move()
    {
        Assert.True(TextEntryRules.FieldOwns(TextKey.Left, false, false, false, caretAtStart: false, caretAtEnd: true, hasSelection: false));
        Assert.False(TextEntryRules.FieldOwns(TextKey.Left, false, false, false, caretAtStart: true, caretAtEnd: false, hasSelection: false));
        Assert.True(TextEntryRules.FieldOwns(TextKey.Right, false, false, false, caretAtStart: true, caretAtEnd: false, hasSelection: false));
        Assert.False(TextEntryRules.FieldOwns(TextKey.Right, false, false, false, caretAtStart: false, caretAtEnd: true, hasSelection: false)); // → the Search button
        Assert.True(TextEntryRules.FieldOwns(TextKey.Right, false, false, false, caretAtStart: false, caretAtEnd: true, hasSelection: true));
    }

    [Fact]
    public void Typing_Silent_Hill_reaches_the_field_letter_by_letter()
    {
        foreach (char ch in "Silent Hill")
        {
            var k = ch == ' ' ? TextKey.Space : TextKey.Char;
            Assert.True(TextEntryRules.FieldOwns(k, false, false, char.IsUpper(ch), false, true, false), $"'{ch}'");
        }
    }

    // ---------- posters and backdrops ----------

    [Fact]
    public void Portrait_cover_fills_the_tile_and_wide_art_is_contained()
    {
        Assert.Equal(PosterFit.Fit, GameArtRules.Poster(810, 1080, 208, 312));    // v1.52 a 3:4 catalog cover (crop 11%) shows whole
        Assert.Equal(PosterFit.Fill, GameArtRules.Poster(810, 1080, 208, 312, GameArtRules.CustomCrop)); // a chosen cover keeps the v1.48 fill
        Assert.Equal(PosterFit.Fill, GameArtRules.Poster(600, 900, 208, 312));    // Steam capsule: exact
        Assert.Equal(PosterFit.Contain, GameArtRules.Poster(1920, 1080, 208, 312)); // Cyberpunk Arena's wide art
        Assert.Equal(PosterFit.Contain, GameArtRules.Poster(500, 500, 208, 312));   // square box art: not cropped by a third
        Assert.Equal(PosterFit.Contain, GameArtRules.Poster(0, 0, 208, 312));
    }

    [Fact]
    public void Backdrop_scales_moderately()
    {
        Assert.True(GameArtRules.BackdropCovers(1920, 1080, 3840, 2160, 2.2));
        Assert.False(GameArtRules.BackdropCovers(1280, 720, 3840, 2160, 2.2)); // 3× would be blurry: drawn whole, edges blended
        Assert.False(GameArtRules.BackdropCovers(1920, 640, 3840, 2160, 2.2)); // 3:1 would lose most of itself
        Assert.False(GameArtRules.BackdropCovers(810, 1080, 1920, 1080));       // a portrait cover never covers the page
    }

    // ---------- Steam games view ----------

    private static SteamApp App(int id, string name, bool tool = false) => new(id, name, name, $@"C:\S\common\{name}", @"C:\S", true, true, tool, 1);

    private static GameInfo Tf2Info => new() { Id = "wd:Q382108", Title = "Team Fortress 2", Year = 2007, SteamAppId = 440 };

    [Fact]
    public void Off_shows_nothing()
    {
        var r = SteamShelfView.Build(SteamShelfMode.Off, [App(108600, "Project Zomboid")], [new SteamOwnedGame(440, "Team Fortress 2")], [], [], [], [], _ => null);
        Assert.Empty(r.Shown);
    }

    [Fact]
    public void Installed_skips_vn_titles_tools_and_saved_cards()
    {
        var saved = new LibraryEntry { Title = "NieR:Automata", Source = EntrySource.Steam, SteamAppId = 524220 };
        var local = new LibraryEntry { Title = "Defilade" };
        var meta = new GameEntryMeta { EntryId = local.Id, CatalogId = "igdb:1", AlsoIds = ["steam:999"] };
        var r = SteamShelfView.Build(SteamShelfMode.Installed,
            [App(108600, "Project Zomboid"), App(524220, "NieR:Automata™"), App(331470, "Everlasting Summer"), App(228980, "Steamworks Common Redistributables", tool: true), App(999, "Defilade Demo")],
            [new SteamOwnedGame(440, "Team Fortress 2")], [saved, local], [meta], [331470], [], _ => null);
        Assert.Equal([108600], r.Shown.Select(g => g.AppId));
        Assert.True(r.Shown[0].Installed);
        Assert.Equal([524220, 999], r.CoveredBySaved.Order().Reverse());
        Assert.Contains(331470, r.InVnLibrary);
    }

    [Fact]
    public void All_owned_adds_uninstalled_games_and_links_TF2_to_want_to_play_by_appid()
    {
        var want = new List<GameWantItem> { new() { Id = "wd:Q382108", Title = "Team Fortress 2", Year = 2007 }, new() { Id = "steam:220", Title = "Half-Life 2", Year = 2004 } };
        var r = SteamShelfView.Build(SteamShelfMode.Owned, [App(108600, "Project Zomboid")],
            [new SteamOwnedGame(440, "Team Fortress 2", 120), new SteamOwnedGame(108600, "Project Zomboid"), new SteamOwnedGame(220, "Half-Life 2")],
            [], [], [], want, id => id == "wd:Q382108" ? Tf2Info : null);
        Assert.Equal(3, r.Shown.Count); // Project Zomboid once (installed wins)
        var tf2 = r.Shown.Single(g => g.AppId == 440);
        Assert.False(tf2.Installed);
        Assert.Equal("wd:Q382108", tf2.WantId);
        Assert.Equal("steam:220", r.Shown.Single(g => g.AppId == 220).WantId);
        Assert.True(r.Shown.Single(g => g.AppId == 108600).Installed);
        Assert.Equal(2, want.Count); // Want to play is never changed
    }

    [Fact]
    public void Refresh_gives_the_same_ids_and_never_duplicates()
    {
        SteamShelfResult Run() => SteamShelfView.Build(SteamShelfMode.Owned, [App(108600, "Project Zomboid")], [new SteamOwnedGame(440, "TF2"), new SteamOwnedGame(440, "TF2")], [], [], [], [], _ => null);
        var a = Run(); var b = Run();
        Assert.Equal(a.Shown.Select(g => g.EntryId), b.Shown.Select(g => g.EntryId));
        Assert.Equal(2, a.Shown.Count);
        Assert.Equal(SteamShelfView.EntryIdFor(440), a.Shown.Single(g => g.AppId == 440).EntryId);
        Assert.NotEqual(SteamShelfView.EntryIdFor(440), SteamShelfView.EntryIdFor(441));
    }

    [Fact]
    public void A_kept_card_covers_its_app_on_the_next_refresh()
    {
        var kept = new LibraryEntry { Id = SteamShelfView.EntryIdFor(440), Title = "Team Fortress 2", Source = EntrySource.Steam, SteamAppId = 440 };
        var r = SteamShelfView.Build(SteamShelfMode.Owned, [], [new SteamOwnedGame(440, "Team Fortress 2")], [kept], [], [], [], _ => null);
        Assert.Empty(r.Shown);
        Assert.Contains(440, r.CoveredBySaved);
    }

    [Fact]
    public void Mode_names_round_trip()
    {
        foreach (var m in Enum.GetValues<SteamShelfMode>()) Assert.Equal(m, SteamShelfView.Parse(SteamShelfView.Setting(m)));
        Assert.Equal(SteamShelfMode.Off, SteamShelfView.Parse(null));
        Assert.Equal("All owned", SteamShelfView.Name(SteamShelfMode.Owned));
    }

    // ---------- the account list ----------

    [Fact]
    public void Owned_games_answer_parses()
    {
        var (games, state) = SteamOwnedService.Parse("""{"response":{"game_count":2,"games":[{"appid":440,"name":"Team Fortress 2","playtime_forever":95,"rtime_last_played":1700000000},{"appid":220,"name":"Half-Life 2"},{"appid":0}]}}""");
        Assert.Equal(SteamOwnedState.Ok, state);
        Assert.Equal([440, 220], games.Select(g => g.AppId));
        Assert.Equal(95, games[0].PlaytimeMinutes);
        Assert.NotNull(games[0].LastPlayedUtc);
        Assert.Equal(SteamOwnedState.PrivateProfile, SteamOwnedService.Parse("""{"response":{}}""").State);
        Assert.Equal(SteamOwnedState.BadAnswer, SteamOwnedService.Parse("<html>").State);
    }

    private sealed class FakeSteam(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<string> Asked { get; } = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) { Asked.Add(request.RequestUri!.ToString()); return Task.FromResult(answer(request)); }
    }

    [Fact]
    public async Task No_key_means_installed_only_and_the_last_good_list_is_kept()
    {
        var dir = Path.Combine(Path.GetTempPath(), "v148-steam-" + Guid.NewGuid().ToString("N"));
        try
        {
            bool fail = false;
            var fake = new FakeSteam(_ => fail ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"response":{"game_count":1,"games":[{"appid":440,"name":"Team Fortress 2"}]}}""") });
            var svc = new SteamOwnedService(dir, fake, "http://fake.local");
            var (list0, s0, _) = await svc.RefreshAsync(76561198267654781UL);
            Assert.Null(list0);
            Assert.Equal(SteamOwnedState.NoKey, s0);
            Assert.Empty(fake.Asked); // nothing is asked without a key
            Assert.Throws<ArgumentException>(() => svc.SaveKey("not a key"));
            svc.SaveKey("0123456789abcdef0123456789ABCDEF");
            Assert.DoesNotContain("0123456789", File.ReadAllText(svc.KeyPath)); // DPAPI, never plain text
            var (list1, s1, fresh1) = await svc.RefreshAsync(76561198267654781UL);
            Assert.Equal(SteamOwnedState.Ok, s1);
            Assert.True(fresh1);
            Assert.Equal(440, list1!.Games.Single().AppId);
            Assert.Contains("steamid=76561198267654781", fake.Asked.Last());
            Assert.Contains("include_appinfo=1", fake.Asked.Last());
            fail = true;
            var (list2, s2, fresh2) = await svc.RefreshAsync(76561198267654781UL);
            Assert.Equal(SteamOwnedState.Unreachable, s2);
            Assert.False(fresh2);
            Assert.Equal(440, list2!.Games.Single().AppId); // the last successful list
            var (list3, s3, _) = await svc.RefreshAsync(null);
            Assert.Equal(SteamOwnedState.NoAccount, s3);
            svc.ForgetKey();
            Assert.False(svc.HasKey);
            Assert.Contains("Installed games still show", SteamOwnedService.Explain(SteamOwnedState.NoKey));
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }

    [Fact]
    public async Task A_refused_key_is_reported()
    {
        var dir = Path.Combine(Path.GetTempPath(), "v148-steam-" + Guid.NewGuid().ToString("N"));
        try
        {
            var svc = new SteamOwnedService(dir, new FakeSteam(_ => new HttpResponseMessage(HttpStatusCode.Forbidden)), "http://fake.local");
            svc.SaveKey("0123456789ABCDEF0123456789ABCDEF");
            Assert.Equal(SteamOwnedState.InvalidKey, (await svc.RefreshAsync(76561198267654781UL)).State);
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }
}
