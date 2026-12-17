using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Games;
using VNLibrary.Core.Models;
using VNLibrary.Core.Steam;
using VNLibrary.Services;
using VNLibrary.ViewModels;

namespace VNLibrary;

/// <summary>
/// v1.63 news articles (hands-on findings on 1.62 with the Bokuten sale article):
/// <list type="bullet">
/// <item>The publication date sits directly under the headline beside the author ("2 February 2026 · by kouryuu9"), as a readable
/// second line; the news list shows each post's date first. Article, cards, metadata and links use the shared theme colours.</item>
/// <item>A Steam game card or link in an article that resolves by its exact AppID to an entry of the active library (Library, Want to read
/// or Want to play) opens that entry's own Details inside the launcher, labelled "View Details". B from those Details comes back to the
/// same article, scrolled where it was, with the card focused; the Details page that was under the article (the one Trailer &amp; news was
/// opened from) is put back first, so B from the article and from Trailer &amp; news still lead where they did. Games without an entry keep
/// the Steam store page ("Opens in Steam", ↗); Open in Steam stays in the footer.</item>
/// </list>
/// </summary>
public partial class MainWindow
{
    private static readonly System.Globalization.CultureInfo NewsCulture = System.Globalization.CultureInfo.GetCultureInfo("en-GB");

    private static string NewsDate(DateTime utc) => utc.ToLocalTime().ToString("d MMMM yyyy", NewsCulture);

    /// <summary>"2 February 2026 · by kouryuu9 · Community Announcements" (date and author first: they are what the line is for).</summary>
    private static string NewsByline(SteamStoreNews n) =>
        string.Join("  ·  ", new[] { NewsDate(n.DateUtc), string.IsNullOrWhiteSpace(n.Author) ? null : $"by {n.Author!.Trim()}", n.Feed }.Where(x => !string.IsNullOrWhiteSpace(x)));

    /// <summary>The news list's second line: the date, then the feed.</summary>
    private static string NewsListLine(SteamStoreNews n) =>
        NewsDate(n.DateUtc) + (n.Feed is { Length: > 0 } f ? $"  ·  {f}" : "") + (string.IsNullOrWhiteSpace(n.Author) ? "" : $"  ·  by {n.Author!.Trim()}");

    // ---------- resolving a linked game ----------

    /// <summary>The active library's entry for a linked game, by its exact Steam AppID (see <see cref="NewsLinks"/>).</summary>
    private NewsLinkTarget NewsLinkFor(int app)
    {
        // v1.64 both shelves (the shown one first) and both Want lists; no entry anywhere: a preview inside the launcher
        var other = GamesActive ? Shelf.Vn : Shelf.Games;
        var lib = _vm.Entries.Where(e => !_steamView.ContainsKey(e.Id)).Select(e => (e.Id.ToString("N"), e.Model.SteamAppId, e.Title));
        var olib = ShelfCards(other).Select(e => (e.Id.ToString("N"), e.Model.SteamAppId, e.Title));
        var vnWant = Wishlist.Items().Select(w => (w.VnId, w.SteamAppIds, w.Title));
        var gWant = _gdoc.Want.Select(w => (w.Id, w.Title));
        var none = Enumerable.Empty<(string, IReadOnlyList<int>, string)>();
        var noPlay = Enumerable.Empty<(string, string)>();
        return GamesActive ? NewsLinks.ResolveAcross(app, lib, none, gWant, olib, vnWant, noPlay)
                           : NewsLinks.ResolveAcross(app, lib, vnWant, noPlay, olib, none, gWant);
    }

    /// <summary>v1.64 the card's second line: View Details (the other shelf named when it's there), or the preview's.</summary>
    private string NewsCardLabel(NewsLinkTarget t) =>
        NewsLinks.ActionLabel(t) + (t.OtherShelf ? $" · {ShelfNames.Name(GamesActive ? Shelf.Vn : Shelf.Games)}" : "");

    // ---------- the detour: article → Details → back to the article ----------

    private sealed class NewsDetour
    {
        public required double Scroll;
        public required string CardTag;
        public required NewsLinkTarget Target;
        /// <summary>Puts back the Details page that was under the article (null: nothing was).</summary>
        public Action? RestoreUnder;
        public string? AnchorTag;
        /// <summary>v1.64 runs first on the way back (the shelf the article was read on comes back).</summary>
        public Action? BeforeRestore;
    }

    private NewsDetour? _newsDetour;

    /// <summary>A news card that resolved to an entry: its Details, over the article (which steps aside, kept as it is).</summary>
    private void OpenNewsLinkDetails(NewsLinkTarget t, Button card)
    {
        if (!MediaOpen || _mediaKind != "news" || _mNewsScroll is null) return;
        var d = new NewsDetour { Scroll = _mNewsScroll.VerticalOffset, CardTag = card.Tag as string ?? "", Target = t, AnchorTag = _hubFrom?.Anchor.Tag as string };
        // what is under the article now, and how to put it back after the linked Details close
        if (TvDetailsOpen && TvDetails.DataContext is EntryViewModel under)
        {
            var part = _tvDetailsFrom?.Part ?? "cover"; var ret = _tvDetailsReturn; bool prof = _detailsFromProfile;
            d.RestoreUnder = () => { OpenTvDetails(under, part, "back from a news link"); _tvDetailsReturn = ret; _detailsFromProfile = prof; };
        }
        else if (GsDetailsOpen && _gd is { } gs)
        {
            var anchor = _gdAnchor; var back = _gdBack;
            d.RestoreUnder = () => OpenGsDetails(gs, anchor, "back from a news link", back);
        }
        else if (TvDdOpen)
        {
            var (list, index, order, want, standalone, ret, fromVs) = (_ddList, _ddIndex, _ddOrder, _ddWant, _ddStandalone, _ddReturn, _ddFromVs);
            var trail = _ddTrail.ToArray();
            if (t.Kind is NewsLinkKind.WantToRead or NewsLinkKind.Preview) // v1.64 the preview uses the same Details page
                d.RestoreUnder = () =>
                {
                    _ddTrail.Clear(); foreach (var x in trail.Reverse()) _ddTrail.Push(x);
                    _ddList = list; _ddIndex = index; _ddOrder = order; _ddWant = want; _ddStandalone = standalone; _ddReturn = ret; _ddFromVs = fromVs;
                    OpenDdPage();
                };
            else
            {
                // a different page (Library Details) goes over Want to read's Details: that page only steps aside, untouched
                TvDdPage.Visibility = Visibility.Collapsed;
                d.RestoreUnder = () => TvDdPage.Visibility = Visibility.Visible;
            }
        }
        _newsDetour = d;
        _media!.Visibility = Visibility.Collapsed; // the article, Trailer & news behind it and the player state are all kept
        Log.Info($"News: '{card.Tag}' → {t.Kind} '{t.Title}' (AppID {t.AppId}) Details inside VN Library; the article waits at scroll {d.Scroll:0}{(d.RestoreUnder is null ? "" : ", the Details under it come back after")}");
        Action toArticle = () => ReturnToNewsArticle(d, "B from the linked Details");
        if (t.OtherShelf)
        {
            // v1.64 its own Details on its own shelf: that shelf's data for the visit, the article's shelf again on the way back
            var home = _shelf;
            PeekShelf(GamesActive ? Shelf.Vn : Shelf.Games, "news link on the other shelf");
            d.BeforeRestore = () => PeekShelf(home, "back from a news link");
        }
        switch (t.Kind)
        {
            case NewsLinkKind.Library when GamesActive:
                if (_vm.Entries.FirstOrDefault(e => e.Id.ToString("N") == t.Key) is { } gvm) OpenGsDetailsForEntry(gvm, null, "news link", toArticle);
                break;
            case NewsLinkKind.Library:
                if (_vm.Entries.FirstOrDefault(e => e.Id.ToString("N") == t.Key) is { } vm)
                {
                    OpenTvDetails(vm, "cover", "news link");
                    _tvDetailsReturn = toArticle; _detailsFromProfile = false;
                }
                break;
            case NewsLinkKind.WantToRead:
                if (Wishlist.Get(t.Key!) is { } w)
                {
                    _ddStandalone = true; _ddReturn = toArticle; _ddFromVs = false;
                    _ddTrail.Clear();
                    _ddList = [WantDdRow(w)]; _ddIndex = 0; _ddOrder = [0]; _ddWant = false;
                    OpenDdPage();
                    Dispatcher.BeginInvoke(FocusDdActions, DispatcherPriority.Loaded);
                }
                break;
            case NewsLinkKind.WantToPlay:
                OpenGsDetails(new GdSubject { Id = t.Key }, null, "news link", toArticle);
                break;
            case NewsLinkKind.Preview: // v1.64 not saved anywhere: its store information inside the launcher
                OpenSteamPreview(t.AppId, t.Title ?? NewsCardTitle(card), "NEWS  /  DETAILS", toArticle, "news card");
                break;
        }
    }

    /// <summary>The linked Details closed: the page that was under the article, then the article itself (same scroll, the card focused),
    /// in one pass so no frame of the library or the old page shows in between.</summary>
    private void ReturnToNewsArticle(NewsDetour d, string how)
    {
        if (!ReferenceEquals(_newsDetour, d) || _media is null || _mediaKind != "news" || _mNewsScroll is null)
        {
            if (ReferenceEquals(_newsDetour, d)) _newsDetour = null;
            Log.Info($"News: linked Details closed ({how}); the article is gone, focus back on the page");
            Dispatcher.BeginInvoke(EnsureTvFocus, DispatcherPriority.Loaded);
            return;
        }
        _newsDetour = null;
        d.BeforeRestore?.Invoke();
        d.RestoreUnder?.Invoke();
        // Trailer & news returns to its opener in the page that came back (a rebuilt Details has a new button with the same tag)
        if (_hubFrom is { } hf && !hf.Anchor.IsVisible && d.AnchorTag is { } at && FindTaggedButton(TvRoot, at) is { } na) _hubFrom = (hf.Subj, na);
        _media.Visibility = Visibility.Visible;
        _media.UpdateLayout();
        _mNewsScroll.ScrollToVerticalOffset(d.Scroll);
        void Focus()
        {
            if (!MediaOpen || _mediaKind != "news" || _mNewsScroll is null) return;
            var card = FindTaggedButton(_mNewsScroll, d.CardTag);
            if (card is null) { PadNavigator.SetFocus(_mSteam!); return; }
            if (Math.Abs(_mNewsScroll.VerticalOffset - d.Scroll) > 0.5) _mNewsScroll.ScrollToVerticalOffset(d.Scroll);
            PadNavigator.SetFocus(card);
        }
        Focus();
        // the page put back under the article focuses itself at Loaded priority: the card takes it back after that
        Dispatcher.BeginInvoke(Focus, DispatcherPriority.ContextIdle);
        Log.Info($"News: back on the article ({how}); scroll {d.Scroll:0}, focus {d.CardTag}");
        QueueTvHints();
    }

    private static Button? FindTaggedButton(DependencyObject root, string tag)
    {
        int n = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < n; i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is Button b && b.Tag as string == tag && b.IsVisible) return b;
            if (FindTaggedButton(c, tag) is { } deeper) return deeper;
        }
        return null;
    }

    /// <summary>Verification: the article's cards (tag, label, where they lead) and its byline.</summary>
    private string DescribeNewsArticle()
    {
        if (!MediaOpen || _mediaKind != "news" || _mNewsScroll?.Content is not Border { Child: StackPanel col }) return $"no article (media {(MediaOpen ? _mediaKind : "closed")}{(_newsDetour is null ? "" : ", detour open")})";
        var cards = col.Children.OfType<Button>().Select(b => $"[{b.Tag}] {AutomationProperties.GetName(b)}");
        return $"'{_mTitle?.Text}' byline '{_mSub?.Text}' ({_mSub?.FontSize:0} px); scroll {_mNewsScroll.VerticalOffset:0}; cards {string.Join(" | ", cards)}; focus {PadNavigator.DescribeFocus(this)}";
    }

    /// <summary>v1.64 the card's own title text (the store's name once it arrived).</summary>
    private static string? NewsCardTitle(Button card) =>
        card.Content is Grid g && g.Children.OfType<StackPanel>().FirstOrDefault()?.Children.OfType<TextBlock>().FirstOrDefault() is { Text: { Length: > 0 } t } ? t : null;
}
