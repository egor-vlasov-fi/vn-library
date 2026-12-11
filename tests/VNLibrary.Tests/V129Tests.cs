using VNLibrary.Core.Input;
using VNLibrary.Core.Models;
using VNLibrary.Core.Storage;
using Xunit;

namespace VNLibrary.Tests;

/// <summary>v1.29 TV Continue rail geometry and My Collections order (pins, name / creation-date sort, undated records).</summary>
public class V129Tests
{
    private static readonly RailLayout Rail = new(Width: 300, Height: 428, Small: 0.74, Gap: 34, Left: 92, Top: 24);

    // ---------- Continue rail ----------

    [Fact]
    public void Selected_cover_is_full_size_at_its_fixed_place()
    {
        for (int sel = 0; sel < 6; sel++)
        {
            var (x, scale, opacity) = Rail.Place(sel, sel);
            Assert.Equal(92, x);
            Assert.Equal(1, scale);
            Assert.Equal(1, opacity);
        }
    }

    [Fact]
    public void Next_covers_follow_on_the_right_and_previous_ones_continue_to_the_left()
    {
        var places = Enumerable.Range(0, 6).Select(i => Rail.Place(i, 2)).ToList();
        for (int i = 1; i < places.Count; i++) Assert.True(places[i].X > places[i - 1].X); // order kept on screen
        Assert.Equal(92 + 300 + 34, places[3].X);                                            // the next cover right after the large one
        Assert.Equal(92 - Rail.SmallPitch, places[1].X);                                     // the previous one peeks in on the left
        Assert.All(places.Where((_, i) => i != 2), p => Assert.Equal(0.74, p.Scale));
        Assert.True(places[3].Opacity > places[4].Opacity && places[4].Opacity >= places[5].Opacity); // further = quieter
        Assert.True(places[1].Opacity < places[3].Opacity);                                   // the one already passed is quieter still
    }

    [Fact]
    public void Moving_right_moves_every_cover_left_by_one_step()
    {
        // Selecting the next cover: the cover that was next takes the large place; all others shift left (the row moves left).
        for (int i = 0; i < 6; i++)
            Assert.True(Rail.Place(i, 3).X < Rail.Place(i, 2).X);
        Assert.Equal(Rail.Place(2, 2).X, Rail.Place(3, 3).X);
    }

    [Fact]
    public void Small_covers_do_not_overlap()
    {
        for (int sel = 0; sel < 5; sel++)
            for (int i = 1; i < 6; i++)
            {
                var a = Rail.Place(i - 1, sel); var b = Rail.Place(i, sel);
                double aRight = a.X + Rail.Width * a.Scale;
                Assert.True(b.X - aRight >= Rail.Gap - 0.001, $"gap between {i - 1} and {i} with {sel} selected");
            }
    }

    // ---------- My Collections order ----------

    private static readonly Guid A = new("c0000000-0000-4000-8000-00000000000a"), B = new("c0000000-0000-4000-8000-00000000000b"),
        C = new("c0000000-0000-4000-8000-00000000000c"), Old1 = new("c0000000-0000-4000-8000-0000000000d1"), Old2 = new("c0000000-0000-4000-8000-0000000000d2");

    private static List<CollectionOrder.Item> Items() =>
    [
        new(A, "Weekend", new DateTime(2026, 11, 30, 9, 0, 0, DateTimeKind.Utc)),
        new(B, "autumn reads", new DateTime(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc)),
        new(C, "Mystery", new DateTime(2026, 10, 5, 9, 0, 0, DateTimeKind.Utc)),
        new(Old2, "Zeta (old)", default),
        new(Old1, "Alpha (old)", default),
    ];

    [Fact]
    public void By_name_ignores_case()
    {
        var order = CollectionOrder.Arrange(Items(), CollectionOrder.ByName, []);
        Assert.Equal([Old1, B, C, A, Old2], order);
    }

    [Fact]
    public void By_creation_date_is_newest_first_and_undated_records_come_last_by_name()
    {
        var order = CollectionOrder.Arrange(Items(), CollectionOrder.ByCreated, []);
        Assert.Equal([B, A, C, Old1, Old2], order);
    }

    [Fact]
    public void Pinned_collections_come_first_in_the_same_sort()
    {
        Assert.Equal([A, Old1, Old2, B, C], CollectionOrder.Arrange(Items(), CollectionOrder.ByCreated, [Old2, A, Old1]));
        Assert.Equal([Old1, A, Old2, B, C], CollectionOrder.Arrange(Items(), CollectionOrder.ByName, [Old2, A, Old1]));
    }

    [Fact]
    public void The_order_is_stable_for_equal_names_and_dates()
    {
        var d = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        var x = new Guid("00000000-0000-4000-8000-000000000001"); var y = new Guid("00000000-0000-4000-8000-000000000002");
        List<CollectionOrder.Item> items = [new(y, "Same", d), new(x, "Same", d)];
        Assert.Equal([x, y], CollectionOrder.Arrange(items, CollectionOrder.ByName, []));
        Assert.Equal([x, y], CollectionOrder.Arrange(items, CollectionOrder.ByCreated, []));
        Assert.Equal(CollectionOrder.Arrange(items, CollectionOrder.ByName, []), CollectionOrder.Arrange(items.AsEnumerable().Reverse(), CollectionOrder.ByName, []));
    }

    [Fact]
    public void Unknown_sort_falls_back_to_name_and_labels_are_honest()
    {
        Assert.Equal(CollectionOrder.ByName, CollectionOrder.Parse(null));
        Assert.Equal(CollectionOrder.ByName, CollectionOrder.Parse("Size"));
        Assert.Equal("Newest first", CollectionOrder.SortLabel(CollectionOrder.ByCreated));
        Assert.Equal("Creation date not recorded", CollectionOrder.CreatedText(default));
        Assert.False(CollectionOrder.HasDate(default));
        Assert.StartsWith("Created ", CollectionOrder.CreatedText(new DateTime(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc)));
    }

    [Fact]
    public void Sort_and_pins_are_preview_settings_the_stable_build_cannot_drop()
    {
        Assert.Contains("collectionSort", PreviewSidecar.SettingsFields);
        Assert.Contains("pinnedCollections", PreviewSidecar.SettingsFields);
        var s = new AppSettings();
        Assert.Equal(CollectionOrder.ByName, s.CollectionSort);
        Assert.Empty(s.PinnedCollections);
    }

    [Fact]
    public void Settings_round_trip_keeps_sort_and_pins()
    {
        var s = new AppSettings { CollectionSort = CollectionOrder.ByCreated, PinnedCollections = [A, B] };
        var json = System.Text.Json.JsonSerializer.Serialize(s, new System.Text.Json.JsonSerializerOptions { PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase });
        Assert.Contains("\"collectionSort\":\"Created\"", json);
        var back = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(json, new System.Text.Json.JsonSerializerOptions { PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase })!;
        Assert.Equal([A, B], back.PinnedCollections);
        Assert.Equal(CollectionOrder.ByCreated, back.CollectionSort);
    }
}
