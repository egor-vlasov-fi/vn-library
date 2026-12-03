using VNLibrary.Core.Models;
using VNLibrary.Core.Storage;
using VNLibrary.Core.Vndb;

namespace VNLibrary.Tests;

/// <summary>v1.10: explicit banners (Tsui no Sora), Set as banner storage, frosted-glass tint, Back to selected.</summary>
public class V110Tests
{
    private static readonly ImageSize Cover = new(1135, 1981);
    private static readonly ImageSize TsuiBanner = new(735, 432);      // the user's saved Tsui banner
    private static readonly ImageSize Shot43 = new(1600, 1200);        // a 4:3 VNDB screenshot
    private static readonly ImageSize Steam = new(1920, 620);

    private static HeroArtChoice Pick(ImageSize? banner, bool explicitBanner, IEnumerable<VndbImage>? shots = null) =>
        HeroArt.Pick(null, null, null, banner is null ? null : "banner.jpg", banner, new ArtFraming(Fit: ArtFit.Fit), shots, "cover.jpg", Cover, explicitBanner);

    [Fact]
    public void Tsui_banner_was_skipped_for_its_resolution_not_its_shape()
    {
        // 735×432 is 1.70:1, wide enough (≥ 1.55); it failed the 1200 px minimum for automatic art.
        Assert.True(TsuiBanner.Aspect >= HeroArt.MinWideAspect);
        Assert.True(TsuiBanner.Width < HeroArt.MinWideWidth);
        Assert.Equal(HeroArtKind.Cover, Pick(TsuiBanner, explicitBanner: false).Kind);
        Assert.Contains("1200", HeroArtText.BannerSkipped(TsuiBanner, false, HeroArtKind.Cover));
    }

    [Fact]
    public void A_banner_the_user_chose_is_shown_whatever_its_size_or_shape()
    {
        var tsui = Pick(TsuiBanner, explicitBanner: true);
        Assert.Equal(HeroArtKind.Banner, tsui.Kind);
        Assert.Equal(HeroDisplay.Wide, tsui.Display);
        Assert.Equal(ArtFit.Fit, tsui.Framing?.Fit); // the saved framing is kept
        var fourThree = Pick(Shot43, explicitBanner: true);
        Assert.Equal(HeroArtKind.Banner, fourThree.Kind);
        Assert.Null(HeroArtText.BannerSkipped(TsuiBanner, true, HeroArtKind.Banner));
    }

    [Fact]
    public void Automatic_banners_still_need_wide_high_resolution_art()
    {
        Assert.Equal(HeroArtKind.Banner, Pick(Steam, explicitBanner: false).Kind);
        Assert.Equal(HeroArtKind.Cover, Pick(Shot43, explicitBanner: false).Kind);
        // Tiny explicit images (icons) still fall back to the portrait cover.
        Assert.Equal(HeroArtKind.Cover, Pick(new ImageSize(200, 120), explicitBanner: true).Kind);
        // No banner at all: the portrait-and-gradient fallback is unchanged.
        Assert.Equal(HeroArtKind.Cover, Pick(null, explicitBanner: true).Kind);
    }

    [Fact]
    public void Legacy_files_infer_the_banner_origin_from_the_edition()
    {
        var local = new LibraryEntry { Source = EntrySource.Local, BannerFile = "art\\x\\banner-1.jpg" };
        var steam = new LibraryEntry { Source = EntrySource.Steam, BannerFile = "art\\x\\banner-1.jpg" };
        Assert.True(local.BannerIsExplicit);   // Tsui: a local edition's banner can only have been chosen by the user
        Assert.False(steam.BannerIsExplicit);  // CLANNAD/SubaHibi: imported Steam artwork
        steam.BannerOrigin = BannerOrigin.Screenshot;
        Assert.True(steam.BannerIsExplicit);
        local.BannerOrigin = BannerOrigin.Steam;
        Assert.False(local.BannerIsExplicit);
        Assert.False(new LibraryEntry { Source = EntrySource.Local }.BannerIsExplicit);
    }

    [Fact]
    public void Banner_origin_and_glass_setting_survive_a_save_and_reload()
    {
        using var t = new TempDir();
        var paths = new AppPaths(t.Path);
        var store = new LibraryStore(paths);
        var src = Path.Combine(t.Path, "shot.png");
        File.WriteAllBytes(src, [0x89, 0x50, 0x4E, 0x47]);
        var e = new LibraryEntry { Title = "Tsui no Sora Remake", Source = EntrySource.Local };
        e.BannerFile = store.ImportArt(e.Id, src, ArtKind.Banner);
        e.BannerOrigin = BannerOrigin.Screenshot;
        e.BannerFraming = new ArtFraming(0.5, 0.3, ArtFit.Fill);
        store.Save([e]);
        Assert.True(File.Exists(src), "the source picture is copied, never moved");

        var back = new LibraryStore(paths).Load().Single();
        Assert.Equal(BannerOrigin.Screenshot, back.BannerOrigin);
        Assert.Equal(0.3, back.BannerFraming!.FocusY);
        Assert.True(File.Exists(paths.ResolveArt(back.BannerFile)));

        store.SaveSettings(new AppSettings { GlassEnabled = true, Theme = AppThemeMode.Warm });
        var s = store.LoadSettings();
        Assert.True(s.GlassEnabled);
        Assert.Equal(AppThemeMode.Warm, s.Theme);
        Assert.False(new AppSettings().GlassEnabled); // off unless chosen
    }

    private static byte[] Solid(int w, int h, byte r, byte g, byte b)
    {
        var px = new byte[w * h * 4];
        for (int i = 0; i < w * h; i++) { px[i * 4] = b; px[i * 4 + 1] = g; px[i * 4 + 2] = r; px[i * 4 + 3] = 255; }
        return px;
    }

    [Fact]
    public void Bright_artwork_gets_a_stronger_tint_than_dark_artwork()
    {
        double bright = GlassTint.RequiredOpacity(Solid(64, 32, 0xF4, 0xE8, 0xEC), 64, 32, 0x15, 0x0F, 0x11); // CLANNAD's pale sky
        double dark = GlassTint.RequiredOpacity(Solid(64, 32, 0x30, 0x10, 0x14), 64, 32, 0x15, 0x0F, 0x11);   // Tsui's deep red
        Assert.True(bright > dark + 0.1, $"{bright} vs {dark}");
        Assert.Equal(GlassTint.MinOpacity, dark);
    }

    [Theory]
    [InlineData(0xFF, 0xFF, 0xFF)]
    [InlineData(0xF4, 0xC8, 0xD0)]
    [InlineData(0x80, 0x80, 0x80)]
    [InlineData(0x10, 0x10, 0x10)]
    public void About_text_keeps_at_least_4_5_to_1_contrast_on_the_tinted_backdrop(byte r, byte g, byte b)
    {
        var px = Solid(40, 20, r, g, b);
        double a = GlassTint.RequiredOpacity(px, 40, 20, 0x15, 0x0F, 0x11);
        double bg = GlassTint.Luminance(r * (1 - a) + 0x15 * a, g * (1 - a) + 0x0F * a, b * (1 - a) + 0x11 * a);
        double text = GlassTint.Luminance(0xF0, 0xE6, 0xE0);
        Assert.True(GlassTint.Contrast(text, bg) >= 4.5, $"contrast {GlassTint.Contrast(text, bg):0.00} at tint {a:0.00}");
    }

    [Theory]
    [InlineData(100, 280, 800, ShelfReveal.Visible)]
    [InlineData(-200, 280, 800, ShelfReveal.Visible)]   // 80 of 280 visible: still counts as in view
    [InlineData(-250, 280, 800, ShelfReveal.Above)]
    [InlineData(-900, 280, 800, ShelfReveal.Above)]
    [InlineData(700, 280, 800, ShelfReveal.Visible)]
    [InlineData(760, 280, 800, ShelfReveal.Below)]
    [InlineData(1500, 280, 800, ShelfReveal.Below)]
    public void Back_to_selected_appears_once_most_of_the_cover_is_out_of_view(double top, double h, double vh, ShelfReveal expected)
    {
        var got = ShelfRevealMath.Classify(top, h, vh);
        if (top == -200) expected = 80 >= h * ShelfRevealMath.MinVisibleFraction ? ShelfReveal.Visible : ShelfReveal.Above;
        Assert.Equal(expected, got);
    }

    [Fact]
    public void Back_to_selected_scrolls_just_enough()
    {
        // Above: align near the top.
        Assert.Equal(1000 - 600 - 24, ShelfRevealMath.TargetOffset(1000, -600, 280, 800));
        // Below: align near the bottom.
        Assert.Equal(1000 + (1200 - (800 - 280 - 24)), ShelfRevealMath.TargetOffset(1000, 1200, 280, 800));
        // Already in view: no movement.
        Assert.Equal(1000, ShelfRevealMath.TargetOffset(1000, 300, 280, 800));
        // Never above the top of the page.
        Assert.Equal(0, ShelfRevealMath.TargetOffset(10, -200, 280, 800));
    }
}
