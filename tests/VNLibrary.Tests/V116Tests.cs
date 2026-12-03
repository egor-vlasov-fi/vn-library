using System.Text.Json.Nodes;
using VNLibrary.Core.Models;
using VNLibrary.Core.Storage;

namespace VNLibrary.Tests;

/// <summary>v1.16: preview-only fields survive a save by the stable build (which drops fields it does not know).</summary>
public class V116Tests
{
    /// <summary>What the stable 1.2 build does on save: rewrite library.json without the fields it doesn't know.</summary>
    private static void StableSave(AppPaths p, Action<JsonObject>? edit = null)
    {
        var doc = JsonNode.Parse(File.ReadAllText(p.LibraryFile))!;
        foreach (var e in doc["entries"]!.AsArray().OfType<JsonObject>())
        {
            foreach (var f in PreviewSidecar.EntryFields) e.Remove(f);
            edit?.Invoke(e);
        }
        File.WriteAllText(p.LibraryFile, doc.ToJsonString());
    }

    private static LibraryEntry Fresh(AppPaths p, Guid id) => new LibraryStore(p).Load().Single(e => e.Id == id);

    [Fact]
    public void Notes_duration_and_flags_survive_a_stable_save()
    {
        using var t = new TempDir();
        var p = new AppPaths(t.Path);
        var played = new DateTime(2026, 11, 30, 10, 0, 0, DateTimeKind.Utc);
        var e = new LibraryEntry { Title = "A", ReadingNote = "Ch. 3", LastPlayedUtc = played, LastSessionSeconds = 1800,
                                   Favorite = true, Pinned = true, ReadingStatus = ReadingStatus.OnHold, PlayTimeSeconds = 5000, Aliases = ["x"] };
        new LibraryStore(p).Save([e]);

        StableSave(p);
        Assert.DoesNotContain("readingNote", File.ReadAllText(p.LibraryFile));

        var r = Fresh(p, e.Id);
        Assert.Equal("Ch. 3", r.ReadingNote);
        Assert.Equal(1800, r.LastSessionSeconds);
        Assert.True(r.Favorite); Assert.True(r.Pinned);
        Assert.Equal(ReadingStatus.OnHold, r.ReadingStatus);
        Assert.Equal(5000, r.PlayTimeSeconds);
        Assert.Equal(["x"], r.Aliases!);
    }

    [Fact]
    public void Migration_from_v115_adopts_existing_values_and_a_stale_copy_never_resurrects_a_cleared_note()
    {
        using var t = new TempDir();
        var p = new AppPaths(t.Path);
        var id = Guid.NewGuid();
        // A v1.15 library: the fields only live in library.json, no sidecar yet.
        File.WriteAllText(p.LibraryFile, $$"""
            { "version": 1, "entries": [ { "id": "{{id}}", "title": "A", "lastPlayedUtc": "2026-11-30T10:00:00Z",
              "readingNote": "Old note", "lastSessionSeconds": 900, "favorite": true } ] }
            """);
        var v115 = File.ReadAllText(p.LibraryFile);

        var store = new LibraryStore(p);
        var e = store.Load().Single();
        Assert.Equal("Old note", e.ReadingNote);
        Assert.Equal(900, e.LastSessionSeconds);
        Assert.True(File.Exists(Path.Combine(t.Path, PreviewSidecar.FileName))); // migration recorded at once

        // Retry: loading again (library.json untouched) gives the same result.
        Assert.Equal("Old note", Fresh(p, id).ReadingNote);

        // Clear the note in this build, then the old v1.15 copy of library.json comes back (e.g. restored .bak / crash).
        e.ReadingNote = null;
        store.Save([e]);
        File.WriteAllText(p.LibraryFile, v115);
        Assert.Null(Fresh(p, id).ReadingNote);

        // Edit, then a stale copy with the previous value must not overwrite the newer edit.
        var s2 = new LibraryStore(p); var e2 = s2.Load().Single();
        e2.ReadingNote = "New note";
        s2.Save([e2]);
        File.WriteAllText(p.LibraryFile, v115);
        Assert.Equal("New note", Fresh(p, id).ReadingNote);
    }

    [Fact]
    public void A_new_value_written_by_an_older_preview_is_adopted()
    {
        using var t = new TempDir();
        var p = new AppPaths(t.Path);
        var e = new LibraryEntry { Title = "A", ReadingNote = "one" };
        new LibraryStore(p).Save([e]);
        var doc = JsonNode.Parse(File.ReadAllText(p.LibraryFile))!;
        doc["entries"]![0]!["readingNote"] = "edited in v1.15";
        File.WriteAllText(p.LibraryFile, doc.ToJsonString());
        Assert.Equal("edited in v1.15", Fresh(p, e.Id).ReadingNote);
    }

    [Fact]
    public void A_launch_by_the_stable_build_invalidates_the_session_length()
    {
        using var t = new TempDir();
        var p = new AppPaths(t.Path);
        var e = new LibraryEntry { Title = "A", LastPlayedUtc = new DateTime(2026, 11, 30, 10, 0, 0, DateTimeKind.Utc), LastSessionSeconds = 600, ReadingNote = "n" };
        new LibraryStore(p).Save([e]);
        StableSave(p, o => o["lastPlayedUtc"] = "2026-11-30T12:00:00Z");
        var r = Fresh(p, e.Id);
        Assert.Null(r.LastSessionSeconds); // belongs to the earlier launch
        Assert.Equal("n", r.ReadingNote);
        Assert.Equal(new DateTime(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc), r.LastPlayedUtc!.Value.ToUniversalTime());
    }

    [Fact]
    public void Preview_settings_survive_a_stable_settings_save_and_stable_fields_still_win()
    {
        using var t = new TempDir();
        var p = new AppPaths(t.Path);
        var store = new LibraryStore(p);
        var s = new AppSettings { TextScale = 1.3, Theme = AppThemeMode.FollowArtwork, ControllerNavigation = false, WindowWidth = 1000 };
        store.SaveSettings(s);
        var node = JsonNode.Parse(File.ReadAllText(p.SettingsFile))!.AsObject();
        foreach (var f in PreviewSidecar.SettingsFields) node.Remove(f);
        node["windowWidth"] = 1234; // changed by the stable build
        File.WriteAllText(p.SettingsFile, node.ToJsonString());

        var r = new LibraryStore(p).LoadSettings();
        Assert.Equal(1.3, r.TextScale);
        Assert.Equal(AppThemeMode.FollowArtwork, r.Theme);
        Assert.False(r.ControllerNavigation);
        Assert.Equal(1234, r.WindowWidth);
    }

    [Fact]
    public void Deleting_an_entry_forgets_its_preview_fields()
    {
        using var t = new TempDir();
        var p = new AppPaths(t.Path);
        var store = new LibraryStore(p);
        var e = new LibraryEntry { Title = "A", ReadingNote = "n" };
        store.Save([e]);
        store.DeleteEntryData(e.Id);
        Assert.DoesNotContain(e.Id.ToString(), File.ReadAllText(Path.Combine(t.Path, PreviewSidecar.FileName)));
    }
}
