using System.Text.Json.Nodes;
using VNLibrary.Core;
using VNLibrary.Core.Models;
using VNLibrary.Core.Storage;

namespace VNLibrary.Tests;

/// <summary>v1.36: the Details gallery's strip and viewport, the TV Library and Want to read sort orders and their persistence.</summary>
public class V136Tests
{
    // ---------- Gallery strip ----------

    [Fact]
    public void The_strip_fits_four_cells_where_three_used_to_leave_room_for_a_fourth()
    {
        // 1080p Default, rail layout: the gallery column is ~937 wide (two 34-pixel chevron columns), cells capped at 278
        var (k, w) = GalleryStrip.Fit(937 - 68, 18, 160, 278);
        Assert.Equal(4, k);
        Assert.True(w >= 160 && w <= 278);
        Assert.True(k * w + (k - 1) * 18 <= 937 - 68);
    }

    [Theory]
    [InlineData(700, 150)]  // Large UI: narrow column, low height cap
    [InlineData(1200, 300)] // a wide column
    [InlineData(400, 300)]
    public void Cells_always_fit_whole_and_are_never_wider_than_the_cap(double room, double cap)
    {
        var (k, w) = GalleryStrip.Fit(room, 18, 160, cap);
        Assert.InRange(k, 1, GalleryStrip.MaxCells);
        Assert.True(w <= cap);
        Assert.True(k * w + (k - 1) * 18 <= room + 0.5);
    }

    [Fact]
    public void The_cell_size_depends_only_on_the_room_not_on_the_title()
    {
        // the same room gives the same cells whatever the screenshot count: nothing about a title is an input
        Assert.Equal(GalleryStrip.Fit(869, 18, 160, 278), GalleryStrip.Fit(869, 18, 160, 278));
    }

    [Theory]
    [InlineData(4, 4, 0, 0)]  // Letters to Venus: 1 / 4 with four cells: all of them
    [InlineData(9, 4, 7, 5)]  // 8 / 9: the last four, the selected one third
    [InlineData(9, 4, 8, 5)]  // 9 / 9
    [InlineData(9, 4, 0, 0)]
    [InlineData(9, 4, 1, 0)]
    [InlineData(9, 4, 2, 0)]  // still inside the first window with a neighbour after it
    [InlineData(1, 4, 0, 0)]
    public void The_window_keeps_the_selection_in_view(int n, int visible, int selected, int wantStart)
    {
        int start = 0;
        for (int i = 0; i <= selected; i++) start = GalleryStrip.Window(n, visible, i, start); // browsing forward one by one
        Assert.Equal(wantStart, start);
        Assert.InRange(selected, start, start + visible - 1);
    }

    [Fact]
    public void Browsing_back_moves_the_window_one_step_at_a_time()
    {
        int start = GalleryStrip.Window(9, 4, 8, 0);
        Assert.Equal(5, start);
        start = GalleryStrip.Window(9, 4, 6, start); // still in view with a neighbour before it
        Assert.Equal(5, start);
        start = GalleryStrip.Window(9, 4, 5, start); // at the left edge with more before: one step back
        Assert.Equal(4, start);
    }

    [Theory]
    [InlineData(937, 460, 817, 459)]
    [InlineData(700, 500, 700, 393)]
    public void The_viewport_is_the_widest_16_by_9_box_that_fits(double w, double h, double vw, double vh)
    {
        var (a, b) = GalleryStrip.Viewport(w, h);
        Assert.Equal(vw, a);
        Assert.Equal(vh, b);
    }

    // ---------- Sort ----------

    private sealed record E(string Title, string? Edition, bool Pinned, DateTime? Played, DateTime? Added, Guid Id);

    private static List<string> Lib(IEnumerable<E> items, string mode) =>
        TvSort.Library(items, mode, e => e.Title, e => e.Edition, e => e.Pinned, e => e.Played, e => e.Added, e => e.Id).Select(e => e.Title + (e.Edition is null ? "" : $" ({e.Edition})")).ToList();

    private static readonly DateTime D1 = new(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc), D2 = D1.AddDays(5), D3 = D1.AddDays(9);

    private static List<E> Sample() =>
    [
        new("Clannad", null, false, null, D1, Guid.Parse("00000000-0000-0000-0000-000000000001")),
        new("Subahibi", null, false, D3, D2, Guid.Parse("00000000-0000-0000-0000-000000000002")),
        new("Tsui no Sora", null, true, D1, D1, Guid.Parse("00000000-0000-0000-0000-000000000003")),
        new("Doki Doki", null, false, null, default(DateTime), Guid.Parse("00000000-0000-0000-0000-000000000004")),
        new("FLOWERS", "Steam", false, D2, D3, Guid.Parse("00000000-0000-0000-0000-000000000005")),
        new("FLOWERS", "DLsite", false, D2, D3, Guid.Parse("00000000-0000-0000-0000-000000000006")),
    ];

    [Fact]
    public void Recently_played_puts_never_played_titles_last_A_to_Z_and_pinned_first()
        => Assert.Equal(["Tsui no Sora", "Subahibi", "FLOWERS (DLsite)", "FLOWERS (Steam)", "Clannad", "Doki Doki"], Lib(Sample(), TvSort.RecentlyPlayed));

    [Fact]
    public void Recently_added_never_invents_a_date_for_a_title_without_one()
        => Assert.Equal(["Tsui no Sora", "FLOWERS (DLsite)", "FLOWERS (Steam)", "Subahibi", "Clannad", "Doki Doki"], Lib(Sample(), TvSort.RecentlyAdded));

    [Fact]
    public void Title_orders_use_the_library_title_comparison_both_ways()
    {
        Assert.Equal(["Tsui no Sora", "Clannad", "Doki Doki", "FLOWERS (DLsite)", "FLOWERS (Steam)", "Subahibi"], Lib(Sample(), TvSort.TitleAsc));
        Assert.Equal(["Tsui no Sora", "Subahibi", "FLOWERS (Steam)", "FLOWERS (DLsite)", "Doki Doki", "Clannad"], Lib(Sample(), TvSort.TitleDesc));
    }

    [Fact]
    public void The_order_does_not_depend_on_the_input_order()
    {
        var a = Sample();
        var b = Enumerable.Reverse(Sample()).ToList();
        foreach (var m in TvSort.LibraryModes) Assert.Equal(Lib(a, m), Lib(b, m));
    }

    [Theory]
    [InlineData(null, LibrarySort.Title, TvSort.TitleAsc)]
    [InlineData(null, LibrarySort.LastPlayed, TvSort.RecentlyPlayed)]
    [InlineData("recentlyadded", LibrarySort.Title, TvSort.RecentlyAdded)]
    [InlineData("nonsense", LibrarySort.LastPlayed, TvSort.RecentlyPlayed)]
    public void A_never_chosen_TV_order_follows_the_Library_order(string? saved, LibrarySort lib, string want)
        => Assert.Equal(want, TvSort.LibraryMode(saved, lib));

    private static WantToReadItem W(string id, string title, DateTime added) => new() { VnId = id, Title = title, AddedUtc = added };

    [Fact]
    public void Want_to_read_orders_and_titles_without_a_saved_date()
    {
        var items = new[] { W("v1", "Letters to Venus", D2), W("v2", "Higurashi", D3), W("v3", "Ever17", default), W("v4", "Air", D1), W("v5", "Rewrite", default) };
        List<string> Order(string m) => TvSort.Want(items, m).Select(i => i.Title).ToList();
        Assert.Equal(["Higurashi", "Letters to Venus", "Air", "Ever17", "Rewrite"], Order(TvSort.RecentlySaved));
        Assert.Equal(["Air", "Letters to Venus", "Higurashi", "Ever17", "Rewrite"], Order(TvSort.OldestSaved));
        Assert.Equal(["Air", "Ever17", "Higurashi", "Letters to Venus", "Rewrite"], Order(TvSort.TitleAsc));
        Assert.Equal(["Rewrite", "Letters to Venus", "Higurashi", "Ever17", "Air"], Order(TvSort.TitleDesc));
        Assert.Equal(TvSort.RecentlySaved, TvSort.WantMode(null));
        Assert.Equal("Title Z–A", TvSort.Label(TvSort.TitleDesc));
    }

    [Fact]
    public void Both_sort_choices_are_saved_independently_and_survive_a_stable_settings_save()
    {
        using var t = new TempDir();
        var p = new AppPaths(t.Path);
        var store = new LibraryStore(p);
        store.SaveSettings(new AppSettings { TvLibrarySort = TvSort.RecentlyAdded, TvWantSort = TvSort.TitleDesc });
        var node = JsonNode.Parse(File.ReadAllText(p.SettingsFile))!.AsObject();
        foreach (var f in PreviewSidecar.SettingsFields) node.Remove(f); // what the stable build writes back
        File.WriteAllText(p.SettingsFile, node.ToJsonString());

        var r = new LibraryStore(p).LoadSettings();
        Assert.Equal(TvSort.RecentlyAdded, r.TvLibrarySort);
        Assert.Equal(TvSort.TitleDesc, r.TvWantSort);
        Assert.Contains("tvLibrarySort", PreviewSidecar.SettingsFields);
        Assert.Contains("tvWantSort", PreviewSidecar.SettingsFields);
    }
}
