using VNLibrary.Core.Models;
using VNLibrary.Core.Storage;

namespace VNLibrary.Tests;

/// <summary>v1.15 (roadmap Phase 2): recent games in Continue, "Where I left off" notes, reading statuses, smooth scrolling.</summary>
public class V115Tests
{
    private static readonly DateTime Now = new(2026, 11, 30, 18, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Recent_list_is_distinct_newest_first_and_capped_at_five()
    {
        var entries = Enumerable.Range(0, 8).Select(i => new LibraryEntry { Title = $"G{i}", LastPlayedUtc = Now.AddHours(-i) }).ToList();
        entries.Add(new LibraryEntry { Title = "Never played" });
        entries.Add(entries[3]); // the same entry twice never makes two rows
        var picks = RecentPlays.Pick(entries);
        Assert.Equal(["G0", "G1", "G2", "G3", "G4"], picks.Select(e => e.Title));

        // A new confirmed launch (LastPlayedUtc written on confirmation) moves the existing entry to the top, no duplicate.
        entries[4].LastPlayedUtc = Now.AddMinutes(1);
        picks = RecentPlays.Pick(entries);
        Assert.Equal(["G4", "G0", "G1", "G2", "G3"], picks.Select(e => e.Title));
        Assert.Equal(picks.Count, picks.Select(e => e.Id).Distinct().Count());
    }

    [Fact]
    public void Recent_meta_shows_a_session_length_only_when_it_was_recorded()
    {
        var old = new LibraryEntry { LastPlayedUtc = Now.AddDays(-3), PlayTimeSeconds = 9000 }; // pre-v1.15 data: timestamp only
        Assert.Equal("Played 3 days ago", RecentPlays.Meta(old, Now));
        var timed = new LibraryEntry { LastPlayedUtc = Now.AddMinutes(-90), LastSessionSeconds = 4800 };
        Assert.Equal("Today · 1 h 20 min session", RecentPlays.Meta(timed, Now));
        Assert.Null(RecentPlays.Meta(new LibraryEntry(), Now));
    }

    [Fact]
    public void Statuses_read_old_and_new_names_and_are_written_in_the_old_format()
    {
        using var t = new TempDir();
        var store = new LibraryStore(new AppPaths(t.Path));
        File.WriteAllText(store.Paths.LibraryFile, """
            {"version":1,"entries":[
              {"id":"00000000-0000-0000-0000-000000000001","title":"A","readingStatus":"NotStarted"},
              {"id":"00000000-0000-0000-0000-000000000002","title":"B","readingStatus":"Completed"},
              {"id":"00000000-0000-0000-0000-000000000003","title":"C","readingStatus":"Finished"},
              {"id":"00000000-0000-0000-0000-000000000004","title":"D","readingStatus":"SomethingFromTheFuture"},
              {"id":"00000000-0000-0000-0000-000000000005","title":"E"}]}
            """);
        var back = store.Load();
        Assert.Equal(5, back.Count); // an unknown value never loses the library
        Assert.Equal([ReadingStatus.PlanToRead, ReadingStatus.Finished, ReadingStatus.Finished, null, null], back.Select(e => e.ReadingStatus));

        back[0].ReadingStatus = ReadingStatus.PlanToRead;
        back[1].ReadingStatus = ReadingStatus.Finished;
        store.Save(back);
        var json = File.ReadAllText(store.Paths.LibraryFile);
        // v1.14 and older builds only know these names; they can still open a v1.15 library.
        Assert.Contains("\"readingStatus\": \"NotStarted\"", json);
        Assert.Contains("\"readingStatus\": \"Completed\"", json);
        Assert.DoesNotContain("PlanToRead", json);
        Assert.DoesNotContain("\"Finished\"", json);
        var again = store.Load();
        Assert.Equal(ReadingStatus.PlanToRead, again[0].ReadingStatus);
        Assert.Equal(ReadingStatus.Finished, again[1].ReadingStatus);
    }

    [Fact]
    public void Notes_and_session_length_persist_and_older_files_load_without_them()
    {
        using var t = new TempDir();
        var store = new LibraryStore(new AppPaths(t.Path));
        var e = new LibraryEntry { Title = "SubaHibi", Pinned = true, ReadingStatus = ReadingStatus.Reading, ReadingNote = "Ch. 3 — Sky route\nslot 12", LastPlayedUtc = Now, LastSessionSeconds = 3600 };
        store.Save([e]);
        var r = Assert.Single(new LibraryStore(new AppPaths(t.Path)).Load());
        Assert.Equal("Ch. 3 — Sky route\nslot 12", r.ReadingNote);
        Assert.Equal(3600, r.LastSessionSeconds);
        Assert.True(r.Pinned); // status and pinning are independent
        Assert.Equal(ReadingStatus.Reading, r.ReadingStatus);

        File.WriteAllText(store.Paths.LibraryFile, """{"version":1,"entries":[{"id":"8c43853a-29ab-46aa-9cec-561d21908e0f","title":"W","pinned":true,"lastPlayedUtc":"2026-11-29T17:36:56Z","playTimeSeconds":120}]}""");
        var old = Assert.Single(store.Load());
        Assert.Null(old.ReadingNote); Assert.Null(old.LastSessionSeconds); Assert.Null(old.ReadingStatus); // no status is invented
        Assert.True(old.Pinned);
    }

    [Fact]
    public void Note_text_is_normalized()
    {
        Assert.Null(ReadingNotes.Normalize("   \r\n  "));
        Assert.Equal("Route A\nSave 4", ReadingNotes.Normalize("\r\nRoute A   \r\nSave 4\n\n"));
        Assert.Equal(ReadingNotes.MaxLength, ReadingNotes.Normalize(new string('x', 900))!.Length);
    }

    [Fact]
    public void Status_filter_and_labels_use_the_new_set()
    {
        Assert.Equal(["Reading", "On hold", "Finished", "Plan to read"], ReadingStatusText.All.Select(s => ReadingStatusText.Name(s)));
        var f = new LibraryFilter(Statuses: new HashSet<ReadingStatus?> { ReadingStatus.PlanToRead, ReadingStatus.Finished });
        Assert.True(f.Matches(new LibraryEntry { ReadingStatus = ReadingStatus.Finished }));
        Assert.False(f.Matches(new LibraryEntry { ReadingStatus = ReadingStatus.Reading }));
        Assert.Equal("Finished, Plan to read", f.Describe());
    }

    [Fact]
    public void Smooth_scroll_eases_without_overshoot_and_reverses_immediately()
    {
        double pos = 0, target = 300;
        var seen = new List<double>();
        for (int i = 0; i < 30 && pos != target; i++) { pos = SmoothScrollMath.Step(pos, target, 16.7); seen.Add(pos); }
        Assert.Equal(target, pos); // ends exactly on target (no snap from elsewhere)
        Assert.All(seen, p => Assert.InRange(p, 0, target)); // never past it
        Assert.True(seen.Zip(seen.Skip(1)).All(z => z.Second >= z.First)); // monotonic
        int frames150 = (int)Math.Ceiling(150 / 16.7);
        double at150 = 0; for (int i = 0; i < frames150; i++) at150 = SmoothScrollMath.Step(at150, 300, 16.7);
        Assert.True(at150 > 285, $"most of the way after ~150 ms (was {at150:0.0})");

        // Wheel ticks add up from the current target; reversing starts from where the page is.
        double t1 = SmoothScrollMath.WheelTarget(double.NaN, 100, -120, 48, 1000);
        Assert.Equal(148, t1);
        double t2 = SmoothScrollMath.WheelTarget(t1, 110, -120, 48, 1000);
        Assert.Equal(196, t2);
        double back = SmoothScrollMath.WheelTarget(t2, 120, +120, 48, 1000);
        Assert.Equal(72, back); // 120 − 48, not 196 − 48
        Assert.Equal(0, SmoothScrollMath.WheelTarget(10, 10, +360, 48, 1000)); // both ends clamp
        Assert.Equal(1000, SmoothScrollMath.WheelTarget(990, 990, -360, 48, 1000));
    }
}
