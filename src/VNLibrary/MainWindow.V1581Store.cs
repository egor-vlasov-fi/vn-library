using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using VNLibrary.Core;
using VNLibrary.Core.Steam;
using VNLibrary.Services;
using VNLibrary.ViewModels;

namespace VNLibrary;

/// <summary>
/// v1.58.1 Steam store details for an entry VNDB has nothing for (Sakura no Uta's installed demo, 5167480): the cached answer shows at
/// once, the store is asked again in the background (a day while the game is coming, a week otherwise), and Details follows when it
/// arrives. A demo's empty page is filled from its full game (4818880, the parent Steam's appinfo already recorded). The entry's own
/// title, launch, install state and play time never change: this only feeds Details (description, screenshots, release line, and a
/// Steam button with the trailer, news and store page).
/// </summary>
public partial class MainWindow
{
    private readonly HashSet<int> _storeAsked = new();

    /// <summary>Fills <paramref name="vm"/> from the cache now; asks the store (once per app and session, or when forced).</summary>
    private void LoadStoreFor(EntryViewModel? vm, string how, bool force = false)
    {
        if (vm is null || !vm.WantsStore || vm.StoreAppId is not int app) return;
        int? parent = vm.Model.Demo?.FullSteamAppId;
        if (vm.Store is null && S.SteamStore.Cached(app) is { } cached) { vm.SetStore(cached); Log.Info($"Steam store: '{vm.Title}' ({app}) from the cache ({how})"); }
        if (!force && !_storeAsked.Add(app)) return;
        _storeAsked.Add(app);
        _ = Task.Run(async () =>
        {
            var info = await S.SteamStore.GetAsync(app, parent, force).ConfigureAwait(false);
            if (info is null) return;
            await Dispatcher.InvokeAsync(() =>
            {
                if (vm.Store is { } had && had.FetchedUtc == info.FetchedUtc && had.AppId == info.AppId) return;
                vm.SetStore(info);
                Log.Info($"Steam store: '{vm.Title}' ({app}) updated ({how}): {(vm.DescriptionFromStore ? "description" : "no description")}, {vm.Gallery.Count} screenshot(s), {vm.StoreReleaseLine ?? "no release line"}");
            });
        });
    }

    /// <summary>Details is open on <paramref name="vm"/> and its store data changed: synopsis, screenshots and the Steam button follow.</summary>
    private void StoreArrivedInDetails(EntryViewModel vm)
    {
        if (!TvDetailsOpen || !ReferenceEquals(TvDetails.DataContext, vm)) return;
        if (!_tvReadMore)
        {
            _tvDescFull = TvDetailsDescription.Text = vm.HasDescription ? vm.Description : "No description yet.";
            TvDetailsDescription.FontStyle = vm.HasDescription ? FontStyles.Normal : FontStyles.Italic;
            ResetReadMoreVisuals();
            FitTvAbout();
        }
        UpdateTvDetailsSteam(vm);
    }

    /// <summary>The Steam button beside Play / Read more / Series: trailer, Steam news and the store page.</summary>
    private void UpdateTvDetailsSteam(EntryViewModel? vm)
    {
        foreach (var old in TvDetailsActions.Children.OfType<Button>().Where(b => b.Tag is "dsteam").ToList())
        {
            if (old.IsKeyboardFocusWithin) PadNavigator.SetFocus(TvDetailsPlay.IsVisible ? TvDetailsPlay : TvDetailsClose);
            TvDetailsActions.Children.Remove(old);
        }
        if (vm?.Store is not { } s || !vm.HasStoreExtras) return;
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new TextBlock { Style = (Style)FindResource("Icon"), Text = "", FontSize = 22, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 12, 0) });
        row.Children.Add(new TextBlock { Text = s.Trailer is not null ? "Trailer & news" : "Steam news", FontSize = 27, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(new TextBlock { Text = "→", FontSize = 24, Margin = new Thickness(12, -2, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        var b = new Button { Style = (Style)FindResource("TvQuietButton"), Tag = "dsteam", Content = row, Height = 72, Padding = new Thickness(26, 0, 26, 0), Margin = new Thickness(0, 0, 22, 14) };
        AutomationProperties.SetName(b, "Trailer and news (details)");
        AutomationProperties.SetHelpText(b, "The trailer, Steam news and the store page");
        b.Click += (_, _) => OpenStoreSheet(vm, b);
        TvDetailsActions.Children.Add(b);
    }

    private void OpenStoreSheet(EntryViewModel vm, FrameworkElement anchor)
    {
        if (vm.Store is not { } s) return;
        int page = s.BaseAppId ?? s.AppId;
        var rows = new List<SheetRow>();
        if (s.Trailer is { } t)
            rows.Add(new(null, false, "Watch the trailer", false, "Watch the trailer", () => OpenSteamUrl(t.StoreUrl, "trailer")) { Glyph = "", Note = $"{Short(t.Name, 34)} · Steam store page", Key = "trailer", Primary = true });
        if (s.News.Count > 0)
        {
            rows.Add(new(null, false, "Steam news", false, "", () => { }) { Heading = true });
            int i = 0;
            foreach (var n in s.News.Take(4))
            {
                var item = n; int k = i++;
                rows.Add(new(null, false, Short(item.Title, 52), false, $"News: {item.Title}", () => OpenSteamUrl(SteamNewsUrl(item.Url, page), "news")) { Glyph = "", Note = item.DateUtc.ToLocalTime().ToString("d MMM yyyy", System.Globalization.CultureInfo.GetCultureInfo("en-GB")), Key = $"news{k}" });
            }
            rows.Add(new(null, false, "All news", false, "All Steam news", () => OpenSteamUrl($"https://store.steampowered.com/news/app/{page}", "news hub")) { Glyph = "", Key = "allnews" });
        }
        rows.Add(new(null, false, "Steam store page", false, "Steam store page", () => OpenSteamUrl(s.StoreUrl, "store page")) { Glyph = "", Note = s.BaseName is { Length: > 0 } bn && s.BaseAppId is not null ? Short(bn, 30) : $"AppID {page}", Key = "store" });
        string sub = s.BaseAppId is int ba && ba != s.AppId ? $"From the full game's page (AppID {ba}) · {vm.Title} stays as it is" : $"Steam AppID {s.AppId}";
        Log.Info($"Steam store: sheet for '{vm.Title}' ({rows.Count(r => !r.Heading)} rows, page {page})");
        OpenTvSheet("Trailer & news", sub, rows, anchor, "steam store", focusKey: s.Trailer is not null ? "trailer" : "news0", width: 760,
            onCancel: () => { if (anchor.IsVisible) PadNavigator.SetFocus(anchor); QueueTvHints(); });
        static string Short(string x, int n) => x.Length <= n ? x : x[..(n - 1)].TrimEnd() + "…";
    }

    private static string SteamNewsUrl(string url, int app) => SteamStoreInfo.NewsUrl(url, app);
    private static bool SteamPageHost(string host) => SteamStoreInfo.IsSteamPage(host);

    /// <summary>Opening a page is an explicit action: https on Steam's own pages only.</summary>
    private void OpenSteamUrl(string url, string what)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != "https" || !SteamPageHost(u.Host)) { Log.Warn($"Steam store: {what} link refused ({url})"); return; }
        Log.Info($"Steam store: opening the {what} ({u.AbsoluteUri})");
        if (Environment.GetEnvironmentVariable("VNLIBRARY_DEBUG_NO_LAUNCH") == "1") { Log.Info("Debug: page not opened (VNLIBRARY_DEBUG_NO_LAUNCH)"); return; }
        try { Process.Start(new ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true })?.Dispose(); } catch (Exception ex) { Log.Warn(ex.Message); }
    }
}
