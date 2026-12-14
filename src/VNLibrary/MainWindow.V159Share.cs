using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using VNLibrary.Core;
using VNLibrary.Core.Models;
using VNLibrary.Services;
using VNLibrary.ViewModels;

namespace VNLibrary;

/// <summary>
/// v1.59 Share a title or a collection from the launcher (TV Game menu, a collection's menu, Desktop: the cover menu and a collection's
/// right click). The link is made by the paired VN Inbox from a snapshot this PC builds with explicit fields only — title, shelf,
/// VNDB / game id, Steam app, year and a public cover address — never notes, paths, launch arguments, saves, play time, statuses,
/// devices or the PC's own artwork. The link is shown with Copy link and Send in Telegram… (Telegram's share dialog: the user picks
/// where it goes) and can be turned off. A collection is a snapshot (later changes aren't sent).
/// Collections someone imported on the phone from a share arrive here once: each becomes a NEW collection (a free name, never an
/// existing one replaced); its VN titles are matched to this library by VNDB id, and a title that isn't here becomes a card without
/// a copy (v1.59 Add to Library); Game Shelf titles are matched to existing cards (the rest stay on Want to play).
/// </summary>
public partial class MainWindow
{
    private void InitSharing()
    {
        PhoneInbox.CollectionImporter = MakeImportedCollection;
        PhoneInbox.CollectionOpApplier = ApplyPhoneCollectionOp; // v1.60
    }

    /// <summary>The fields a share carries for one card (nothing else leaves this PC).</summary>
    private JsonObject ShareTitleNode(EntryViewModel e, bool games)
    {
        var m = e.Model;
        string? cover = m.Vndb?.CoverUrl is { } cu && cu.StartsWith("https://", StringComparison.Ordinal) ? cu
            : m.SteamAppId is int app ? $"https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/{app}/library_600x900_2x.jpg" : null;
        int? year = m.Vndb?.Released is { Length: >= 4 } r && int.TryParse(r[..4], out var y) ? y : games ? MetaOf(e.Id).Year : null;
        string? gameId = games ? (MetaOf(e.Id).CatalogId ?? (m.SteamAppId is int sa ? $"steam:{sa}" : null)) : null;
        return new JsonObject
        {
            ["title"] = e.Title, ["shelf"] = games ? "games" : "vn", ["vnId"] = games ? null : WantToRead.NormalizeId(m.VndbId), ["gameId"] = gameId,
            ["steamAppId"] = m.SteamAppId, ["year"] = year, ["cover"] = cover, ["coverSexual"] = m.Vndb?.CoverSensitive == true ? 2 : 0,
        };
    }

    private void ShareTitle(EntryViewModel vm, FrameworkElement? anchor, string how) =>
        _ = ShareAsync(new JsonObject { ["kind"] = "title", ["title"] = ShareTitleNode(vm, GamesActive) }, vm.Title, anchor, how);

    private void ShareCollection(Guid id, FrameworkElement? anchor, string how)
    {
        if (CollectionTiles().FirstOrDefault(t => t.Id == id) is not { } t || t.Games.Count == 0) { _vm.SetStatus("That collection is empty: nothing to share."); return; }
        var body = new JsonObject
        {
            ["kind"] = "collection", ["name"] = t.Name, ["shelf"] = GamesActive ? "games" : "vn",
            ["items"] = new JsonArray(t.Games.Select(g => (JsonNode)ShareTitleNode(g, GamesActive)).ToArray()),
        };
        _ = ShareAsync(body, $"{t.Name} · {t.Games.Count} title{(t.Games.Count == 1 ? "" : "s")} (a snapshot: later changes aren't sent)", anchor, how);
    }

    private async Task ShareAsync(JsonObject body, string what, FrameworkElement? anchor, string how)
    {
        var from = anchor ?? PadNavigator.FocusOf(this) as FrameworkElement ?? (FrameworkElement)TvRoot;
        Log.Info($"Share: {body["kind"]} '{what}' ({how}); fields: title, shelf, ids, year, public cover");
        _vm.SetStatus("Making a share link…");
        var (share, error) = await PhoneInbox.CreateShareAsync(body);
        string? link = share is null ? null : (string?)share["link"] ?? (string?)share["appLink"] ?? (string?)share["webLink"];
        if (share is null || string.IsNullOrEmpty(link))
        {
            Log.Info($"Share: no link ({error ?? "the service gave none"})");
            _vm.SetStatus(error ?? "The service didn't give a link (its bot name is unknown).", error: true);
            if (_tv) ShowTvToast("Couldn't make a link", ok: false, sub: error ?? "");
            return;
        }
        long id = share["id"]?.GetValue<long>() ?? 0;
        string text = (string?)body["kind"] == "collection" ? $"My VN Library collection “{body["name"]}”" : $"“{body["title"]?["title"]}” from my VN Library";
        Log.Info($"Share: link #{id} made for '{what}'");
        _vm.SetStatus($"Share link ready: {link}");
        void Copy() { var where = ClipboardSink.SetText(S.Paths.Root, link); Log.Info($"Share: link #{id} copied ({(where == "clipboard" ? "clipboard" : System.IO.Path.GetFileName(where))})"); _vm.SetStatus("Link copied."); if (_tv) ShowTvToast("Link copied", ok: true); }
        void Send() => OpenExternal("https://t.me/share/url?url=" + Uri.EscapeDataString(link) + "&text=" + Uri.EscapeDataString(text), "Telegram share");
        async void Off() { bool ok = await PhoneInbox.RevokeShareAsync(id); Log.Info($"Share: link #{id} {(ok ? "turned off" : "not turned off")}"); _vm.SetStatus(ok ? "Link turned off: opening it now says it's no longer available." : "The link couldn't be turned off. Try again when connected.", error: !ok); }
        if (_tv)
        {
            OpenTvSheet("Share", what,
            [
                new(null, false, link, false, $"Share link {link}", () => { }) { Heading = true },
                new(null, false, "Copy link", false, "Copy link", Copy) { Key = "copy", Glyph = "", Primary = true, Stay = true },
                new(null, false, "Send in Telegram…", false, "Send in Telegram", Send) { Key = "send", Glyph = "", Note = "You choose the chat", Stay = true },
                new(null, false, "Turn this link off", false, "Turn this link off", Off) { Key = "off", Glyph = "", Note = "It then says it's no longer available" },
            ], from, "share link", width: Math.Clamp(TvLayoutWidth() - 300, 640, 980), hintColumn: true);
            return;
        }
        var menu = new ContextMenu { Style = (Style)FindResource("VnContextMenu"), PlacementTarget = from, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        menu.Items.Add(new MenuItem { Style = (Style)FindResource("VnMenuTitle"), Header = link });
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Copy link", "", Copy));
        menu.Items.Add(Item("Send in Telegram…", "", Send));
        menu.Items.Add(Item("Turn this link off", "", Off));
        menu.IsOpen = true;
    }

    /// <summary>One collection imported on the phone → a new collection here. Null = later (it belongs to the other shelf).</summary>
    private string? MakeImportedCollection(JsonObject imp)
    {
        string shelf = (string?)imp["shelf"] == "games" ? "games" : "vn";
        if ((shelf == "games") != GamesActive) return null; // made when that shelf is open (the import waits on the service)
        var items = (imp["items"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        string name = ((string?)imp["name"] ?? "Shared collection").Trim();
        var ids = new List<Guid>();
        int made = 0, missing = 0;
        foreach (var it in items)
        {
            EntryViewModel? e = null;
            if (shelf == "vn" && WantToRead.NormalizeId((string?)it["vnId"]) is { } vid)
            {
                e = _vm.Entries.Where(x => WantToRead.NormalizeId(x.Model.VndbId) == vid).OrderBy(x => x.Model.IsDemo).FirstOrDefault();
                if (e is null)
                {
                    var want = Wishlist.Get(vid) ?? new WantToReadItem { VnId = vid, Title = (string?)it["title"] ?? vid, ImageUrl = (string?)it["cover"], AddedUtc = DateTime.UtcNow };
                    e = AddWantItemToLibrary(want, $"imported collection '{name}'");
                    if (e is not null) made++;
                }
            }
            else if (shelf == "games")
            {
                string? gid = (string?)it["gameId"];
                int? app = it["steamAppId"]?.GetValue<int>();
                e = _vm.Entries.FirstOrDefault(x => (gid is not null && MetaOf(x.Id).CatalogId == gid) || (app is not null && x.Model.SteamAppId == app));
            }
            else e = it["steamAppId"]?.GetValue<int>() is int sa ? _vm.Entries.FirstOrDefault(x => x.Model.SteamAppId == sa) : null;
            if (e is null) { missing++; continue; }
            if (!ids.Contains(e.Id)) ids.Add(e.Id);
        }
        var unique = _vm.Collections.UniqueName(name);
        var c = _vm.Collections.Create(unique);
        if (c is null) return "failed: the collection couldn't be made";
        foreach (var id in ids) _vm.Collections.Add(c.Id, id);
        _vm.RaiseCollection();
        if (GamesActive) SaveGameShelf("imported collection"); else SaveLibrary();
        string from = (string?)imp["from"] is { Length: > 0 } f ? $" from {f}" : "";
        Log.Info($"Collections: imported '{unique}'{from} with {ids.Count} of {items.Count} title(s) in order ({made} new card(s) without a copy, {missing} not on this shelf){(unique != name ? $"; '{name}' already existed, so it wasn't replaced" : "")}");
        _vm.SetStatus($"New collection “{unique}”{from}: {ids.Count} title{(ids.Count == 1 ? "" : "s")}{(made > 0 ? $", {made} added to Library without a copy" : "")}.");
        RefreshTvLists("imported collection");
        return $"created '{unique}' with {ids.Count} of {items.Count} titles";
    }
}
