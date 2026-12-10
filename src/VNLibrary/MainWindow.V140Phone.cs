using System.Windows;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Inbox;
using VNLibrary.Core.Models;
using VNLibrary.Services;

namespace VNLibrary;

/// <summary>
/// v1.40 Add from phone in TV Mode. Once a connection code is set (TV Settings › Add from phone), VN Library syncs the phone
/// inbox at start-up and says what happened in the footer. Want to read shows a "From phone" button beside the searches, with
/// a badge while links need attention; it opens a sheet: links that need a choice (several works, nothing found) first, each
/// with its candidates, Try again and Dismiss; then what was added recently (A shows the saved title); Sync now at the end.
/// </summary>
public partial class MainWindow
{
    private void InitPhoneInbox()
    {
        PhoneInbox.ExpireKept(); // v1.43 Recently removed keeps entries 30 days, connected or not
        UpdateProfileAvatar();   // v1.43 the header's My Profile avatar
        PhoneInbox.Changed += () => Dispatcher.BeginInvoke(UpdatePhoneButton);
        TvWantScroll.SizeChanged += (_, e) => { if (e.WidthChanged) FitWantToolbar(); };
        UpdatePhoneButton();
        // v1.42 while VN Library runs: a cheap check every 45 s (adds or removals waiting → sync; Want to read changed here → the
        // phone gets the new list), so changes from the phone arrive without a restart
        Wishlist.Changed += PhoneInbox.WantChanged;
        var check = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(45) };
        check.Tick += (_, _) => _ = CheckPhoneAsync();
        check.Start();
        if (!PhoneInbox.Connected) return;
        // at start-up, quietly after the first screen is up (the network may still be connecting)
        var t = new DispatcherTimer(DispatcherPriority.ApplicationIdle) { Interval = TimeSpan.FromSeconds(2.5) };
        t.Tick += (_, _) => { t.Stop(); _ = SyncPhoneAsync("start-up", quietWhenNothing: true); };
        t.Start();
    }

    private async Task CheckPhoneAsync()
    {
        if (!PhoneInbox.Connected) return;
        if (await PhoneInbox.CheckAsync() is { } r) ReportPhoneSync(r, quietWhenNothing: true);
        await CheckGamePhoneAsync(); // v1.45 Game Shelf's own changes (own endpoints)
    }

    private async Task SyncPhoneAsync(string how, bool quietWhenNothing = false)
    {
        var r = await PhoneInbox.SyncAsync(how);
        if (r is null) return;
        ReportPhoneSync(r, quietWhenNothing);
        if (r.Error is null) await SyncGamePhoneAsync(how, force: true); // v1.45
    }

    private void ReportPhoneSync(InboxSyncResult r, bool quietWhenNothing)
    {
        bool nothing = r.Error is null && !r.Changed && r.Waiting == 0;
        if (!(nothing && quietWhenNothing)) _vm.SetStatus(r.Summary, error: r.Error is not null);
        if (r.Imported > 0 && _tv) Cue(UiCue.Confirm, "phone inbox imported");
    }

    private void UpdatePhoneButton()
    {
        bool on = PhoneInbox.Connected;
        int attention = on ? PhoneInbox.State.NeedsAttention.Count() : 0;
        TvWantPhone.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        TvWantPhoneBadge.Visibility = attention > 0 ? Visibility.Visible : Visibility.Collapsed;
        TvWantPhoneBadgeText.Text = attention.ToString();
        FitWantToolbar();
        System.Windows.Automation.AutomationProperties.SetName(TvWantPhone, attention > 0 ? $"Added from phone, {attention} need attention" : "Added from phone");
    }

    private void TvWantPhone_Click(object sender, RoutedEventArgs e) => OpenPhoneSheet(focusKey: null);

    private static string Ago(DateTime utc)
    {
        var d = DateTime.UtcNow - utc;
        return d.TotalMinutes < 1 ? "just now" : d.TotalHours < 1 ? $"{(int)d.TotalMinutes} min ago" : d.TotalDays < 1 ? $"{(int)d.TotalHours} h ago" : $"{(int)d.TotalDays} d ago";
    }

    private static string ShortLink(string url) => url.Replace("https://", "").Replace("store.steampowered.com/app/", "Steam app ").TrimEnd('/');

    private void OpenPhoneSheet(string? focusKey)
    {
        var st = PhoneInbox.State;
        var rows = new List<SheetRow>();
        var attention = st.NeedsAttention.ToList();
        if (attention.Count > 0)
        {
            rows.Add(new SheetRow(null, false, $"Needs attention ({attention.Count})", false, "Needs attention", () => { }) { Heading = true });
            foreach (var r in attention)
                rows.Add(new SheetRow(null, false, ShortLink(r.Url), false, $"Needs attention: {r.Url}. {r.Note}", () => OpenPhoneItemSheet(r))
                { Glyph = "", Note = r.Candidates.Count > 0 ? $"{r.Candidates.Count} matches" : "Not found", Opens = true, Key = $"a{r.Id}" });
        }
        var done = st.Done.Take(12).ToList();
        if (done.Count > 0)
        {
            rows.Add(new SheetRow(null, false, "Recently added", false, "Recently added", () => { }) { Heading = true });
            foreach (var r in done)
            {
                var id = r.VnId;
                rows.Add(new SheetRow(null, false, r.Title ?? (r.VnId is { } v ? Wishlist.Get(v)?.Title : null) ?? ShortLink(r.Url), false, $"{r.Title}: {(r.Status == InboxStatus.Imported ? "added" : "already saved")}",
                    () => { if (id is not null) ShowSavedOnWant(id, "Added from phone"); })
                { Glyph = r.Status == InboxStatus.Imported ? "" : "", Note = (r.Status == InboxStatus.Imported ? "Added " : "Already saved · ") + Ago(r.UpdatedUtc), Key = $"d{r.Id}" });
            }
        }
        // v1.42 titles removed from Want to read on the phone (Restore is on the phone; it brings back the same entry)
        var removed = st.Removals.Where(x => x.Result == "applied" && !RecentlyRemoved.IsFromPc(x)).Take(8).ToList(); // v1.43 not the PC's own
        if (removed.Count > 0)
        {
            rows.Add(new SheetRow(null, false, "Removed from phone", false, "Removed from phone", () => { }) { Heading = true });
            foreach (var r in removed)
                rows.Add(new SheetRow(null, false, r.Title ?? r.VnId, false, $"{r.Title}: removed from Want to read on the phone", () => { })
                { Glyph = "", Note = "Removed " + Ago(r.UpdatedUtc), Key = $"r{r.Id}" });
        }
        rows.Add(new SheetRow(null, false, PhoneInbox.Syncing ? "Syncing…" : "Sync now", false, "Sync now", () => _ = SyncPhoneAndReopen())
        { Glyph = "", Key = "sync", Stay = true, Note = st.LastSyncUtc is { } ls ? $"Last {Ago(ls)}" : null });
        string sub = PhoneInbox.Connection is { } c
            ? $"Links you send to your bot. {(st.LastError is { } err ? $"Last sync failed: {err}" : attention.Count == 0 && done.Count == 0 ? "Nothing has arrived yet." : "")}"
            : "Not connected. TV Settings › Add from phone.";
        if (TvSheetOpen) CloseTvSheet("phone sheet rebuilt", null);
        OpenTvSheet("Added from phone", sub.Trim(), rows, TvWantPhone, "phone inbox", focusKey: focusKey, width: TvMenuWidth + 120);
        Log.Info($"TV Want to read: Added from phone opened ({attention.Count} need attention, {done.Count} recent)");
    }

    private async Task SyncPhoneAndReopen()
    {
        await SyncPhoneAsync("Sync now");
        if (TvSheetOpen && _tvSheetName == "phone inbox") OpenPhoneSheet("sync");
    }

    /// <summary>A link that needs attention: its candidates (choose one to save it), Try again, Dismiss.</summary>
    private void OpenPhoneItemSheet(InboxRecord r)
    {
        var rows = new List<SheetRow>();
        foreach (var c in r.Candidates)
        {
            var cand = c;
            rows.Add(new SheetRow(null, false, c.Title, false, $"Save {c.Title}", () => _ = ResolvePhoneAsync(r, cand.VnId, $"chose {cand.VnId}"))
            { Glyph = "", Note = (c.Released is { Length: >= 4 } y ? y[..4] : "") + (c.Trial ? " · demo release" : ""), Key = c.VnId });
        }
        rows.Add(new SheetRow(null, false, "Try again", false, "Try again", () => _ = ResolvePhoneAsync(r, null, "Try again")) { Glyph = "", Key = "retry" });
        rows.Add(new SheetRow(null, false, "Dismiss this link", false, "Dismiss this link", () => _ = DismissPhoneAsync(r)) { Glyph = "", Key = "dismiss", Note = "Nothing is saved" });
        OpenTvSheet(ShortLink(r.Url), r.Note ?? "", rows, TvWantPhone, "phone item", back: () => OpenPhoneSheet($"a{r.Id}"), width: TvMenuWidth + 120);
    }

    private async Task ResolvePhoneAsync(InboxRecord r, string? vnId, string how)
    {
        var st = await PhoneInbox.ResolveAsync(r, vnId, how);
        var now = PhoneInbox.State.Get(r.Id);
        _vm.SetStatus(st switch
        {
            InboxStatus.Imported => $"“{now?.Title}” saved to Want to read.",
            InboxStatus.Present => $"“{now?.Title}” was already in Want to read.",
            InboxStatus.Attention => $"Still needs attention: {now?.Note}",
            _ => "VNDB couldn't be reached. The link stays in the inbox.",
        });
        if (st is InboxStatus.Imported or InboxStatus.Present && now?.VnId is { } id) ShowSavedOnWant(id, "Added from phone");
        else OpenPhoneSheet($"a{r.Id}");
    }

    private async Task DismissPhoneAsync(InboxRecord r)
    {
        bool acked = await PhoneInbox.DismissAsync(r);
        _vm.SetStatus(acked ? "The link was dismissed." : "Dismissed here; the inbox is told on the next sync.");
        OpenPhoneSheet(null);
    }

    // ---------- TV Settings › Add from phone ----------

    private List<SetRow> PhoneSettingsRows() =>
    [
        new SetRow { Key = "phonestatus", Label = "Status", Kind = SetKind.Note,
            Value = () => PhoneInbox.Connection is { } c ? $"Connected to {c.Display}" : "Not connected",
            Help = () => PhoneInbox.Connection is null
                ? "Send VNDB or Steam links to your private Telegram bot, even while this PC is off. They are added to Want to read the next time VN Library starts online. Connect with the code your inbox service prints (vnl_inbox.py connect-code)."
                : (PhoneInbox.State.LastSyncUtc is { } t ? $"Last sync {Ago(t)}. " : "Not synced yet. ") + (PhoneInbox.LastResult?.Summary ?? "")
                  // v1.41 the Mini App's read-only list: titles, years and VNDB covers only
                  + (PhoneInbox.State.WantSharedUtc is { } w ? $" Want to read (titles, years and VNDB covers) shared with the phone app {Ago(w)}." : " After each sync the phone app gets a read-only copy of Want to read (titles, years and VNDB covers).") },
        new SetRow { Key = "phonepaste", Label = "Paste connection code", Kind = SetKind.Action, Verb = "Paste",
            Run = () => ConnectPhone(ReadClipboardText(), "pasted"),
            Help = () => "Copy the code (vnlinbox1:…) on this PC, then Paste. It is stored encrypted for your Windows account, never in settings or backups." },
        new SetRow { Key = "phonetype", Label = "Type connection code", Kind = SetKind.Action, Verb = "Type",
            Run = () => AskName("Connection code", "", "Connect", code => ConnectPhone(code, "typed"), maxLength: 400, freeText: true),
            Help = () => "The on-screen keyboard (or a keyboard)." },
        new SetRow { Key = "phonesync", Label = "Sync now", Kind = SetKind.Action, Verb = "Sync", Visible = () => PhoneInbox.Connected,
            Run = () => _ = SyncPhoneAsync("TV Settings"), Help = () => "VN Library also syncs every time it starts." },
        new SetRow { Key = "phoneoff", Label = "Disconnect", Kind = SetKind.Action, Verb = "Disconnect", Visible = () => PhoneInbox.Connected,
            Run = () => { PhoneInbox.Disconnect(); _vm.SetStatus("Add from phone disconnected. Links stay in your inbox."); if (TvSettingsOpen) RefreshSetRows(); },
            Help = () => "Forgets the connection on this PC. Links you already sent stay in the inbox until you connect again." },
    ];

    private static string ReadClipboardText()
    {
        try { return Clipboard.ContainsText() ? Clipboard.GetText() : ""; }
        catch (Exception ex) { Log.Warn($"Add from phone: clipboard not read ({ex.GetType().Name})"); return ""; }
    }

    private void ConnectPhone(string code, string how)
    {
        if (PhoneInbox.Connect(code) is not { } c)
        {
            _vm.SetStatus("That isn't a connection code (vnlinbox1:…, HTTPS address).", error: true);
            return;
        }
        _vm.SetStatus($"Add from phone connected to {c.Display}. Syncing…");
        Log.Info($"Add from phone: connection code {how}");
        if (TvSettingsOpen) RefreshSetRows();
        _ = SyncPhoneAsync("just connected");
    }
}
