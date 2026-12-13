using VNLibrary.Core.Models;

namespace VNLibrary.Tests;

/// <summary>
/// v1.54: duplicate-free wallpaper set adds (the add operation itself, not only the picker), the third gallery source (My Artwork),
/// and source guards for the controller paths that broke on the TV (focus after a shelf switch, the poster editor's buttons, the
/// Game menu's routing).
/// </summary>
public class V154Tests
{
    private static WallpaperSetEntry E(string file) => new() { File = file, Width = 3840, Height = 2160 };

    [Fact]
    public void AddUnique_never_adds_the_same_picture_twice()
    {
        var set = new WallpaperSet { Name = "Tsui no Sora Remake" };
        var (first, added1) = WallpaperSetStore.AddUnique(set, E(@"art\rotations\aaaa.png"));
        var (second, added2) = WallpaperSetStore.AddUnique(set, E(@"art\rotations\aaaa.png"));
        Assert.True(added1);
        Assert.False(added2);
        Assert.Same(first, second); // the existing entry comes back (its picture can be shown)
        Assert.Single(set.Entries);
    }

    [Fact]
    public void AddUnique_rapid_repeats_keep_one_copy()
    {
        var set = new WallpaperSet { Name = "S" };
        WallpaperSetStore.AddUnique(set, E(@"art\rotations\bbbb.jpg"));
        for (int i = 0; i < 25; i++) WallpaperSetStore.AddUnique(set, E(@"art\rotations\bbbb.jpg"));
        Assert.Single(set.Entries);
    }

    [Theory]
    [InlineData(@"art\rotations\ABCD.png", @"art/rotations/abcd.png")]
    [InlineData(@"\art\rotations\abcd.png", @"art\rotations\abcd.png")]
    public void AddUnique_matches_the_stored_path_however_it_is_written(string a, string b)
    {
        var set = new WallpaperSet();
        WallpaperSetStore.AddUnique(set, E(a));
        Assert.False(WallpaperSetStore.AddUnique(set, E(b)).Added);
        Assert.NotNull(WallpaperSetStore.Find(set, b));
    }

    [Fact]
    public void AddUnique_same_content_hash_with_another_extension_is_the_same_picture()
    {
        // the picked file kept its ".png" name, the preview's verified copy of the same bytes is ".jpg": one pool hash, one picture
        var set = new WallpaperSet();
        WallpaperSetStore.AddUnique(set, E(@"art\rotations\0123456789abcdef0123.jpg"));
        Assert.False(WallpaperSetStore.AddUnique(set, E(@"art\rotations\0123456789abcdef0123.png")).Added);
        Assert.True(WallpaperSetStore.AddUnique(set, E(@"art\rotations\0123456789abcdef9999.png")).Added);
        Assert.Equal(2, set.Entries.Count);
    }

    [Fact]
    public void The_same_picture_can_be_in_another_set()
    {
        var a = new WallpaperSet { Name = "A" }; var b = new WallpaperSet { Name = "B" };
        Assert.True(WallpaperSetStore.AddUnique(a, E(@"art\rotations\cccc.png")).Added);
        Assert.True(WallpaperSetStore.AddUnique(b, E(@"art\rotations\cccc.png")).Added);
        Assert.Single(a.Entries); Assert.Single(b.Entries);
    }

    [Fact]
    public void Different_pictures_are_added()
    {
        var set = new WallpaperSet();
        Assert.True(WallpaperSetStore.AddUnique(set, E(@"art\rotations\1.png")).Added);
        Assert.True(WallpaperSetStore.AddUnique(set, E(@"art\rotations\2.png")).Added);
        Assert.Equal(2, set.Entries.Count);
    }

    [Theory]
    [InlineData(10, 3, 2, ShotSource.Art, ShotSource.Art)]   // My Artwork chosen and it has pictures
    [InlineData(10, 3, 0, ShotSource.Art, ShotSource.Vndb)]  // chosen but empty for this title: the official screenshots
    [InlineData(0, 3, 0, ShotSource.Art, ShotSource.Mine)]
    [InlineData(10, 3, 2, null, ShotSource.Vndb)]            // nothing chosen: official first, as before
    [InlineData(10, 3, 2, ShotSource.Mine, ShotSource.Mine)]
    public void Gallery_source_with_My_Artwork(int vndb, int mine, int art, ShotSource? choice, ShotSource want) =>
        Assert.Equal(want, ShotSourcePick.Default(vndb, mine, choice, art));

    // ---------- source guards for the TV input paths ----------

    private static string SourceDir()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "src", "VNLibrary"))) dir = Path.GetDirectoryName(dir);
        return Path.Combine(dir!, "src", "VNLibrary");
    }
    private static string Src(string file) => File.ReadAllText(Path.Combine(SourceDir(), file));

    [Fact]
    public void Each_shelf_keeps_its_own_Play_Next_state()
    {
        var s = Src("MainWindow.GameShelf.cs");
        Assert.Contains("public bool QueueOpen;", s);
        Assert.Contains("mem.QueueOpen = _tvQueueOpen;", s);
        Assert.Contains("SetTvQueueOpenQuiet(next.QueueOpen", s);
    }

    [Fact]
    public void Hidden_rail_covers_are_never_focused_and_header_Down_never_stays_in_the_header()
    {
        Assert.Contains("TvRecentClip.Visibility != Visibility.Visible) return false;", Src("MainWindow.V129.cs"));
        var tv = Src("MainWindow.Tv.cs");
        Assert.Contains("if (_tvQueueOpen && _vm.PlayNext.Count > 0) return FocusQueue(", tv);
        var hdr = Src("MainWindow.V130.cs");
        Assert.Contains("FocusTvToolbarBelow(f)", hdr);
        Assert.Contains("found no remembered target", hdr); // the last-resort page target
    }

    [Fact]
    public void Poster_editor_buttons_are_reachable()
    {
        var s = Src("MainWindow.V153MyArt.cs");
        Assert.Contains("case NavCommand.Accept when onFrame:", s);         // A on the picture goes to the buttons, never saves at once
        Assert.Contains("case NavCommand.Accept when f is Button b: PadNavigator.Activate(b);", s);
        Assert.Contains("case NavCommand.Up: PadNavigator.SetFocus(_peFrame!);", s);
        Assert.DoesNotContain("case NavCommand.Accept: SavePoster(\"A\");", s);
    }

    [Fact]
    public void Game_menu_is_routed_before_the_page()
    {
        var tv = Src("MainWindow.Tv.cs");
        Assert.True(tv.IndexOf("HandleGameMenuPad(cmd)", StringComparison.Ordinal) < tv.IndexOf("if (_tvTransition) return true;", tv.IndexOf("private bool HandleTvPad", StringComparison.Ordinal), StringComparison.Ordinal));
        Assert.Contains("OpenGameMenu(vm, anchor, part, rowId, focusKey); return;", Src("MainWindow.TvMenu.cs"));
        Assert.Contains("GameMenuOpen ||", Src("MainWindow.V130.cs")); // the header row is covered while it is open
    }
}
