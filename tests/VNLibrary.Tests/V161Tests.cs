using System.Text.Json.Nodes;
using VNLibrary.Core.Inbox;
using VNLibrary.Core.Models;
using VNLibrary.Core.Storage;
using Xunit;

namespace VNLibrary.Tests;

/// <summary>v1.61 Muted theme colours, the tvTheme preview setting, and the Friends list's live title and pending links.</summary>
public class V161Tests
{
    private static double L((byte A, byte R, byte G, byte B) c) => TvAppearance.Luminance((c.R, c.G, c.B));

    [Fact]
    public void Muted_keeps_text_on_surface_contrast()
    {
        // the warm design pairs: titles / secondary text on the page and card surfaces
        var surfaces = new[] { (0xFF, 0x0B, 0x08, 0x09), (0xB3, 0x15, 0x0F, 0x11), (0xFF, 0x1E, 0x15, 0x18) };
        var texts = new[] { (0xFF, 0xF8, 0xF1, 0xEC), (0xFF, 0xEA, 0xDF, 0xD9) };
        foreach (var (sa, sr, sg, sb) in surfaces)
        foreach (var (ta, tr, tg, tb) in texts)
        {
            var s0 = ((byte)sr, (byte)sg, (byte)sb); var t0 = ((byte)tr, (byte)tg, (byte)tb);
            var s1 = TvAppearance.MutedMap((byte)sa, (byte)sr, (byte)sg, (byte)sb);
            var t1 = TvAppearance.MutedMap((byte)ta, (byte)tr, (byte)tg, (byte)tb);
            double before = TvAppearance.Contrast(t0, s0), after = TvAppearance.Contrast((t1.R, t1.G, t1.B), (s1.R, s1.G, s1.B));
            Assert.True(after >= before * 0.85 && after >= 7, $"text {t0} on {s0}: {before:0.0} -> {after:0.0}");
        }
    }

    [Fact]
    public void Muted_surfaces_are_cool_and_translucent_ones_lighter_weight()
    {
        var s = TvAppearance.MutedMap(0xB3, 0x15, 0x0F, 0x11);
        Assert.True(s.B > s.R && s.B > s.G, "slate is blue-leaning");
        Assert.True(s.A < 0xB3, "a translucent surface gets a little more see-through");
        Assert.Equal(0xFF, TvAppearance.MutedMap(0xFF, 0x0B, 0x08, 0x09).A); // opaque pages stay opaque
        Assert.True(L(TvAppearance.MutedMap(0xFF, 0xF8, 0xF1, 0xEC)) > 0.8, "titles stay near white");
    }

    [Fact]
    public void TvTheme_is_a_preview_setting()
    {
        Assert.Contains("tvTheme", PreviewSidecar.SettingsFields);
        Assert.Equal(TvAppearance.ThemeMuted, new AppSettings().TvTheme); // v1.63 Muted is the default (was "" = the old Default look)
    }

    [Fact]
    public void Friend_live_title_is_read_only_when_sent()
    {
        var plain = FriendPerson.From(JsonNode.Parse("""{"id":2,"name":"Joseph","handle":"joseph"}""")!.AsObject());
        Assert.Null(plain.Live);
        var empty = FriendPerson.From(JsonNode.Parse("""{"id":2,"name":"Joseph","live":[]}""")!.AsObject());
        Assert.Null(empty.Live);
        var playing = FriendPerson.From(JsonNode.Parse("""{"id":2,"name":"Joseph","live":[{"title":"Silent Hill 2","shelf":"games","gameId":"igdb:481","cover":"https://x/c.jpg"}]}""")!.AsObject());
        Assert.Equal(("Silent Hill 2", "games", "igdb:481"), (playing.Live!.Title, playing.Live.Shelf, playing.Live.GameId));
    }

    [Fact]
    public void Pending_links_only()
    {
        var st = FriendsState.From(JsonNode.Parse("""{"handle":"kei","friends":[],"requests":{"incoming":[],"outgoing":[]},"privacy":{},"links":[{"id":3,"state":"pending","expiresUtc":"2026-12-28T10:00:00Z"},{"id":2,"state":"cancelled","expiresUtc":"2026-12-20T10:00:00Z"},{"id":1,"state":"accepted"}]}""")!.AsObject());
        var l = Assert.Single(st.Links);
        Assert.Equal(3, l.Id);
        Assert.Equal(new DateTime(2026, 12, 28, 10, 0, 0, DateTimeKind.Utc), l.ExpiresUtc);
    }
}
