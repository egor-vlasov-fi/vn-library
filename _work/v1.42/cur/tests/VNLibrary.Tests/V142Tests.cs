using System.Net;
using System.Text.Json.Nodes;
using VNLibrary.Core.Inbox;
using VNLibrary.Core.Models;
using VNLibrary.Core.Vndb;
using Xunit;

namespace VNLibrary.Tests;

/// <summary>v1.42 removals from the phone: applied once, acknowledged after the change is on disk, restored as the same entry.</summary>
public sealed class V142Tests
{
    private static WantToReadItem Item(string id, string title) => new()
    {
        VnId = id, Title = title, CoverFile = $@"covers\want\{id}.jpg", Reason = "Saved from Discover", Description = "kept synopsis",
        AddedUtc = new DateTime(2026, 11, 1, 10, 0, 0, DateTimeKind.Utc), LinkedEntries = [Guid.NewGuid()],
    };

    private sealed class Api : IInboxApi
    {
        public List<InboxItem> Open = new();
        public List<InboxChange> Changes = new();
        public List<(long Id, string Result)> Acks = new(), ChangeAcks = new();
        public int FailChangeAcks;
        public bool OldService, RestoreOnAck;
        public Task<List<InboxItem>> OpenItemsAsync(CancellationToken ct) => Task.FromResult(Open.ToList());
        public Task AckAsync(long id, string result, string? vnId, string? title, string? note, CancellationToken ct)
        { Acks.Add((id, result)); Open.RemoveAll(i => i.Id == id); return Task.CompletedTask; }
        public Task NoteAsync(long id, string note, CancellationToken ct) => Task.CompletedTask;
        public Task<List<InboxChange>?> PendingChangesAsync(CancellationToken ct) => Task.FromResult(OldService ? null : Changes.ToList());
        public Task<bool> AckChangeAsync(long id, string result, CancellationToken ct)
        {
            if (FailChangeAcks-- > 0) throw new HttpRequestException("connection reset");
            ChangeAcks.Add((id, result));
            var c = Changes.First(x => x.Id == id);
            Changes.Remove(c);
            if (RestoreOnAck) { Open.Add(new InboxItem(900 + id, "vndb", $"vndb:{c.VnId}", $"https://vndb.org/{c.VnId}", "2026-12-10T10:00:00Z", null, 0)); return Task.FromResult(true); }
            return Task.FromResult(false);
        }
        public void Remove(long id, string vid) => Changes.Add(new InboxChange(id, "remove", vid, "T " + vid, "2026-12-10T10:00:00Z"));
    }

    private sealed class Want : IWantSaver
    {
        public Dictionary<string, WantToReadItem> Saved = new();
        public int Removes, Restores, Saves;
        public bool Removable = true;
        public bool Contains(string vnId) => Saved.ContainsKey(vnId);
        public string? TitleOf(string vnId) => Saved.GetValueOrDefault(vnId)?.Title;
        public bool Save(DiscoverVn vn, string reason) { Saves++; return Saved.TryAdd(vn.Id, new WantToReadItem { VnId = vn.Id, Title = vn.Title }); }
        public bool CanRemove => Removable;
        public WantToReadItem? Remove(string vnId) { Removes++; return Saved.Remove(vnId, out var i) ? i : null; }
        public bool Restore(WantToReadItem item) { Restores++; return Saved.TryAdd(item.VnId, item); }
    }

    private sealed class Resolver : IInboxResolver
    {
        public Task<InboxResolution> VndbAsync(string vnId, CancellationToken ct) => Task.FromResult(InboxResolution.One(new DiscoverVn(vnId, "Fresh " + vnId)));
        public Task<InboxResolution> SteamAsync(int appId, CancellationToken ct) => Task.FromResult(InboxResolution.None("none"));
    }

    [Fact]
    public async Task A_removal_is_applied_kept_and_acknowledged_once()
    {
        var api = new Api(); var want = new Want(); var st = new InboxState(); int saves = 0;
        want.Saved["v1"] = Item("v1", "Tsui no Sora");
        api.Remove(5, "v1"); api.Remove(6, "V2"); // v2 isn't saved here
        var r = await new InboxSync(api, new Resolver(), want, st, () => saves++).RunAsync(default);
        Assert.Equal((1, 0), (r.Removed, r.Imported));
        Assert.Contains("1 removed from Want to read", r.Summary);
        Assert.False(want.Contains("v1"));
        Assert.Equal([(5L, "applied"), (6L, "absent")], api.ChangeAcks);
        var rec = st.GetRemoval(5)!;
        Assert.Equal(("v1", "applied", false, "kept synopsis"), (rec.VnId, rec.Result, rec.AckPending, rec.Stash!.Description));
        Assert.Equal("absent", st.GetRemoval(6)!.Result);
        Assert.True(saves >= 2); // recorded on disk before each acknowledgement
    }

    [Fact]
    public async Task A_lost_acknowledgement_is_only_repeated()
    {
        var api = new Api { FailChangeAcks = 1 }; var want = new Want(); var st = new InboxState();
        want.Saved["v1"] = Item("v1", "A");
        api.Remove(5, "v1");
        await new InboxSync(api, new Resolver(), want, st).RunAsync(default);
        Assert.True(st.GetRemoval(5)!.AckPending);
        Assert.Single(api.Changes); // still pending on the service
        want.Saved["v1"] = Item("v1", "A") with { Title = "saved again on the PC" };
        await new InboxSync(api, new Resolver(), want, st).RunAsync(default);
        Assert.Equal(1, want.Removes); // not removed a second time
        Assert.True(want.Contains("v1"));
        Assert.Equal([(5L, "applied")], api.ChangeAcks);
        Assert.False(st.GetRemoval(5)!.AckPending);
    }

    [Fact]
    public async Task A_removal_id_reused_for_another_work_is_not_mistaken_for_a_done_one()
    {
        var api = new Api(); var want = new Want(); var st = new InboxState();
        st.PutRemoval(new InboxRemoval { Id = 5, VnId = "v9", Result = "applied" }); // from an earlier service
        want.Saved["v1"] = Item("v1", "A");
        api.Remove(5, "v1");
        await new InboxSync(api, new Resolver(), want, st).RunAsync(default);
        Assert.False(want.Contains("v1"));
    }

    [Fact]
    public async Task Undo_that_lost_the_race_restores_the_same_entry_in_the_same_sync()
    {
        var api = new Api { RestoreOnAck = true }; var want = new Want(); var st = new InboxState();
        var original = Item("v1", "Tsui no Sora");
        want.Saved["v1"] = original;
        api.Remove(5, "v1");
        var r = await new InboxSync(api, new Resolver(), want, st).RunAsync(default);
        Assert.Same(original, want.Saved["v1"]); // the kept entry, not a fresh copy from VNDB
        Assert.Equal((1, 0, 1), (want.Restores, want.Saves, r.Imported));
        Assert.Equal([(905L, "imported")], api.Acks);
        Assert.Null(st.GetRemoval(5)!.Stash); // used once
    }

    [Fact]
    public async Task Restore_later_from_the_phone_uses_the_kept_entry()
    {
        var api = new Api(); var want = new Want(); var st = new InboxState();
        want.Saved["v1"] = Item("v1", "A");
        api.Remove(5, "v1");
        await new InboxSync(api, new Resolver(), want, st).RunAsync(default);
        api.Open.Add(new InboxItem(1003, "vndb", "vndb:v1", "https://vndb.org/v1", "2026-12-11T10:00:00Z", null, 0)); // Restore on the phone
        await new InboxSync(api, new Resolver(), want, st).RunAsync(default);
        Assert.Equal("kept synopsis", want.Saved["v1"].Description);
        // removed again and restored again: the second removal's entry is used
        api.Remove(6, "v1");
        await new InboxSync(api, new Resolver(), want, st).RunAsync(default);
        api.Open.Add(new InboxItem(1004, "vndb", "vndb:v1", "https://vndb.org/v1", null, null, 0));
        await new InboxSync(api, new Resolver(), want, st).RunAsync(default);
        Assert.True(want.Contains("v1"));
        Assert.Equal(2, want.Restores);
    }

    [Fact]
    public async Task Older_services_and_savers_never_see_removals()
    {
        var api = new Api { OldService = true }; var want = new Want(); var st = new InboxState();
        want.Saved["v1"] = Item("v1", "A");
        await new InboxSync(api, new Resolver(), want, st).RunAsync(default);
        Assert.True(want.Contains("v1"));
        var api2 = new Api(); api2.Remove(5, "v1");
        var old = new Want { Removable = false }; old.Saved["v1"] = Item("v1", "A");
        await new InboxSync(api2, new Resolver(), old, st).RunAsync(default);
        Assert.Equal((0, 1), (old.Removes, api2.Changes.Count)); // left waiting on the service
    }

    [Fact]
    public async Task Unknown_change_actions_are_left_alone()
    {
        var api = new Api(); var want = new Want(); var st = new InboxState();
        api.Changes.Add(new InboxChange(7, "rename", "v1", null, null));
        await new InboxSync(api, new Resolver(), want, st).RunAsync(default);
        Assert.Empty(api.ChangeAcks);
        Assert.Single(api.Changes);
    }

    [Fact]
    public void Kept_entries_expire_after_30_days_and_survive_a_save()
    {
        var st = new InboxState();
        var now = new DateTime(2026, 12, 10, 0, 0, 0, DateTimeKind.Utc);
        st.PutRemoval(new InboxRemoval { Id = 1, VnId = "v1", Stash = Item("v1", "Old"), UpdatedUtc = now.AddDays(-31) });
        st.PutRemoval(new InboxRemoval { Id = 2, VnId = "v2", Stash = Item("v2", "New"), UpdatedUtc = now.AddDays(-2) });
        var dir = Directory.CreateTempSubdirectory().FullName;
        st.Save(dir);
        var back = InboxState.Load(dir);
        Assert.Equal("New", back.GetRemoval(2)!.Stash!.Title);
        Assert.Equal(back.GetRemoval(2)!.Stash!.LinkedEntries, st.GetRemoval(2)!.Stash!.LinkedEntries);
        var gone = back.ExpireStashes(now);
        Assert.Equal(["v1"], gone.Select(i => i.VnId));
        Assert.Null(back.GetRemoval(1)!.Stash);
        Assert.NotNull(back.TakeStash("V2"));
        Assert.Null(back.TakeStash("v2"));
    }

    private sealed class Handler(HttpStatusCode code, string body) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Seen = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Seen.Add(r);
            return Task.FromResult(new HttpResponseMessage(code) { Content = new StringContent(body) });
        }
    }

    private static InboxConnection Conn => new("https://inbox.example.org", new string('t', 32));

    [Fact]
    public async Task Http_changes_contract()
    {
        var h = new Handler(HttpStatusCode.OK, """{"changes":[{"id":3,"action":"remove","vnId":"v3246","title":"Tsui no Sora","createdUtc":"2026-12-10T10:00:00Z"}]}""");
        using var api = new InboxHttpApi(Conn, h);
        var c = (await api.PendingChangesAsync(default))!;
        Assert.Equal(new InboxChange(3, "remove", "v3246", "Tsui no Sora", "2026-12-10T10:00:00Z"), c.Single());
        Assert.Equal("https://inbox.example.org/v1/changes", h.Seen[0].RequestUri!.ToString());
        Assert.Equal("1", h.Seen[0].Headers.GetValues("X-VNL-Removals").Single()); // so the service may queue removals for this PC
        Assert.Contains("VNLibrary-PhoneInbox/2", h.Seen[0].Headers.UserAgent.ToString());
        using var old = new InboxHttpApi(Conn, new Handler(HttpStatusCode.NotFound, "{}"));
        Assert.Null(await old.PendingChangesAsync(default)); // a v1.41 service
        using var ack = new InboxHttpApi(Conn, new Handler(HttpStatusCode.OK, """{"ok":true,"changed":true,"restoreQueued":true}"""));
        Assert.True(await ack.AckChangeAsync(3, "applied", default));
        using var health = new InboxHttpApi(Conn, new Handler(HttpStatusCode.OK, """{"ok":true,"version":1,"open":2}""")); // no "changes": older service
        Assert.Equal((2, 0), await health.WaitingAsync(default));
    }

    [Fact]
    public void Summary_mentions_removals()
    {
        Assert.Equal("Add from phone: 1 added to Want to read, 2 removed from Want to read.", new InboxSyncResult(1, 0, 0, 0, null, 2).Summary);
        Assert.False(new InboxSyncResult(0, 0, 0, 0, null).Changed);
    }
}
