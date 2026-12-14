using System.Text.Json.Nodes;
using VNLibrary.Core;
using VNLibrary.Core.Models;
using VNLibrary.Services;
using VNLibrary.ViewModels;

namespace VNLibrary;

/// <summary>
/// v1.60 collections made or edited on the phone, applied here at the next sync. A new collection keeps the phone's id (so later phone
/// edits find it) and a free name; an edit replaces the name and the ordered titles only when this PC's collection still has the
/// revision the phone saw (<see cref="CollectionSet.Rev"/>), otherwise nothing is changed and the phone is told "conflict". Titles come
/// as this library's ids, or as a VNDB / game id: a VN not in the library becomes a card without a copy (as for imported collections);
/// a game is matched to an existing card. Smart and built-in collections are never edited from the phone.
/// </summary>
public partial class MainWindow
{
    private (string Result, string Note)? ApplyPhoneCollectionOp(JsonObject op)
    {
        string shelf = (string?)op["shelf"] == "games" ? "games" : "vn";
        if ((shelf == "games") != GamesActive) return null; // applied when that shelf is open
        string kind = (string?)op["kind"] ?? "";
        if (!Guid.TryParseExact((string?)op["colId"], "N", out var colId)) return ("failed", "bad collection id");
        string? baseRev = (string?)op["baseRev"];
        var existing = _vm.Collections.Get(colId);
        string name = ((string?)op["name"] ?? "").Trim();
        (string, string)? result;
        switch (kind)
        {
            case "create":
                if (existing is not null) { result = ("applied", "already made"); break; }
                var made = _vm.Collections.CreateWithId(colId, name);
                if (made is null) { result = ("failed", "no name"); break; }
                var (ids, missing, cards) = ResolvePhoneTitles(op, shelf, made.Name);
                _vm.Collections.SetEntries(colId, ids);
                result = ("applied", $"'{made.Name}' with {ids.Count} title(s){(cards > 0 ? $", {cards} new card(s) without a copy" : "")}{(missing > 0 ? $", {missing} not on this PC" : "")}");
                break;
            case "update":
                if (existing is null) { result = ("gone", "the collection isn't on this PC any more"); break; }
                if (baseRev is { Length: > 0 } && baseRev != CollectionSet.Rev(existing)) { result = ("conflict", "It was changed on this PC too, so the PC kept its version."); break; }
                var (uids, umissing, ucards) = ResolvePhoneTitles(op, shelf, existing.Name);
                if (name.Length > 0) _vm.Collections.Rename(colId, name);
                _vm.Collections.SetEntries(colId, uids);
                result = ("applied", $"'{existing.Name}' now {uids.Count} title(s){(umissing > 0 ? $", {umissing} not on this PC" : "")}{(ucards > 0 ? $", {ucards} new card(s)" : "")}");
                break;
            case "delete":
                if (existing is null) { result = ("applied", "already gone"); break; }
                if (baseRev is { Length: > 0 } && baseRev != CollectionSet.Rev(existing)) { result = ("conflict", "It was changed on this PC, so it wasn't deleted."); break; }
                _vm.Collections.Delete(colId);
                result = ("applied", $"'{existing.Name}' deleted (its titles stay in the library)");
                break;
            default:
                return ("failed", "unknown edit");
        }
        if (result.Value.Item1 == "applied")
        {
            _vm.RaiseCollection();
            if (GamesActive) SaveGameShelf("phone collection edit"); else SaveLibrary();
            RefreshTvLists("phone collection edit");
            _vm.SetStatus($"Collection changed on your phone: {result.Value.Item2}.");
        }
        Log.Info($"Collections: phone {kind} → {result.Value.Item1} ({result.Value.Item2})");
        return result;
    }

    /// <summary>The op's titles as this shelf's cards, in order: (ids, not found, new cards without a copy).</summary>
    private (List<Guid> Ids, int Missing, int Cards) ResolvePhoneTitles(JsonObject op, string shelf, string label)
    {
        var ids = new List<Guid>();
        int missing = 0, cards = 0;
        foreach (var it in (op["items"] as JsonArray ?? []).OfType<JsonObject>())
        {
            EntryViewModel? e = null;
            if (Guid.TryParseExact((string?)it["libId"], "N", out var lid)) e = _vm.Entries.FirstOrDefault(x => x.Id == lid);
            else if (shelf == "vn" && WantToRead.NormalizeId((string?)it["vnId"]) is { } vid)
            {
                e = _vm.Entries.Where(x => WantToRead.NormalizeId(x.Model.VndbId) == vid).OrderBy(x => x.Model.IsDemo).FirstOrDefault();
                if (e is null)
                {
                    var want = Wishlist.Get(vid) ?? new WantToReadItem { VnId = vid, Title = (string?)it["title"] ?? vid, ImageUrl = (string?)it["cover"], AddedUtc = DateTime.UtcNow };
                    e = AddWantItemToLibrary(want, $"phone collection '{label}'");
                    if (e is not null) cards++;
                }
            }
            else if (shelf == "games")
            {
                string? gid = (string?)it["gameId"];
                int? app = it["steamAppId"]?.GetValue<int>();
                e = _vm.Entries.FirstOrDefault(x => (gid is not null && MetaOf(x.Id).CatalogId == gid) || (app is not null && x.Model.SteamAppId == app));
            }
            if (e is null) { missing++; continue; }
            if (!ids.Contains(e.Id)) ids.Add(e.Id);
        }
        return (ids, missing, cards);
    }
}
