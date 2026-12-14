using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Models;
using VNLibrary.Services;
using VNLibrary.ViewModels;
using VNLibrary.Views;

namespace VNLibrary;

/// <summary>
/// v1.59 the screenshot viewer's artwork actions. Set as banner moved from the top corner into the action row under the picture, beside
/// a new Artwork actions… button (≡ / X on a controller): Save to My Artwork (the title's kept pictures; the same picture twice is one
/// item), Add to wallpaper set… and Crop / Adjust framing…, which open the screenshot in the background preview with its framing and
/// crop controls (D-pad between buttons, left stick pans), and Set as banner…. The screenshot file itself is never changed; My Artwork
/// and the wallpaper set keep their own copy with the source ("VNDB screenshot", "Steam screenshot", "VN Library capture"). Cancel,
/// Apply, Add to set, Save and B all come back to the same screenshot in the viewer. Copy image, Save image as… and Hide controls stay.
/// </summary>
public partial class MainWindow
{
    private void ViewerArtwork_Click(object sender, RoutedEventArgs e) => _ = OpenShotArtworkActions("button");

    /// <summary>v1.60 Set as game background: the screenshot in the background preview with its framing controls; Apply makes it this
    /// title's fullscreen background (the one Wallpaper and Minimal show), with its source kept; Cancel / B come back to the same picture.</summary>
    private void ViewerSetGameBg_Click(object sender, RoutedEventArgs e) => _ = SetShotAsGameBackground("button");

    private async Task SetShotAsGameBackground(string how)
    {
        if (ViewerOverlay.Visibility != Visibility.Visible || _viewerWantId is not null || _viewerEntryId == Guid.Empty) return;
        if (_vm.Entries.FirstOrDefault(x => x.Id == _viewerEntryId) is not { } vm || _viewerItems.ElementAtOrDefault(_viewerIndex) is not { } item) return;
        var items = _viewerItems.ToList();
        int index = _viewerIndex;
        ViewerSetBanner.IsEnabled = false;
        ViewerLoading.Visibility = Visibility.Visible; ViewerLoading.Text = "Getting the full-size picture…";
        (string Path, string Source, string? Page)? got;
        try { got = await ViewerShotFile(item, vm); }
        finally { ViewerSetBanner.IsEnabled = true; ViewerLoading.Visibility = Visibility.Collapsed; }
        if (got is not { } g || Art.PixelSize(g.Path) is not { } px)
        {
            ViewerLoading.Visibility = Visibility.Visible; ViewerLoading.Text = "Couldn't get the full-size picture. You may be offline.";
            Log.Warn($"Viewer: Set as game background ({how}) — no full-size file for picture {index + 1}");
            return;
        }
        string label = $"{g.Source} {index + 1} of {items.Count}";
        Log.Info($"Viewer: Set as game background ({how}) for '{vm.Title}' {label} ({px.Width}×{px.Height})");
        CloseViewerQuietly();
        PreviewShotArt(vm, g.Path, g.Source, g.Page, px, label, rotation: false, () => Dispatcher.BeginInvoke(() => ReopenViewer(vm.Id, items, index, "game background"), DispatcherPriority.Loaded));
    }

    /// <summary>The picture behind a viewer item: its full-size file (VNDB through the screenshot cache), where it came from, its page.</summary>
    private async Task<(string Path, string Source, string? Page)?> ViewerShotFile(ViewerItem item, EntryViewModel vm)
    {
        if (item.Vndb is { } shot)
        {
            var p = await S.Screenshots.GetAsync(shot.Url);
            return p is null ? null : (p, "VNDB screenshot", vm.Model.VndbId is { Length: > 0 } id ? $"https://vndb.org/{id}" : null);
        }
        if (item.Personal is { } ps) return File.Exists(ps.Path) ? (ps.Path, ps.FromSteam ? "Steam screenshot" : "VN Library capture", null) : null;
        return item.File is { } f && File.Exists(f) ? (f, item.Label ?? "picture", null) : null;
    }

    private async Task OpenShotArtworkActions(string how)
    {
        if (ViewerOverlay.Visibility != Visibility.Visible || _viewerArtActions is not null || _viewerWantId is not null || _viewerEntryId == Guid.Empty) return;
        if (_vm.Entries.FirstOrDefault(x => x.Id == _viewerEntryId) is not { } vm || _viewerItems.ElementAtOrDefault(_viewerIndex) is not { } item) return;
        var items = _viewerItems.ToList();
        int index = _viewerIndex;
        ViewerLoading.Visibility = Visibility.Visible; ViewerLoading.Text = "Getting the full-size picture…";
        var got = await ViewerShotFile(item, vm);
        ViewerLoading.Visibility = Visibility.Collapsed;
        if (got is not { } g || Art.PixelSize(g.Path) is not { } px)
        {
            ViewerLoading.Visibility = Visibility.Visible; ViewerLoading.Text = "Couldn't get the full-size picture. You may be offline.";
            Log.Warn($"Viewer: artwork actions ({how}) — no full-size file for picture {index + 1}");
            return;
        }
        string label = $"{g.Source} {index + 1} of {items.Count}";
        Log.Info($"Viewer: artwork actions ({how}) for '{vm.Title}' {label} ({px.Width}×{px.Height})");
        bool chosen = false; // a chosen action brings the viewer back itself; only B / Cancel on the sheet does it here
        void Back(string why) => Dispatcher.BeginInvoke(() => ReopenViewer(vm.Id, items, index, why), DispatcherPriority.Loaded);
        var actions = new List<(string Key, string Label, string Glyph, string Note, Action Run, bool Primary)>
        {
            ("keep", "Save to My Artwork", MenuGlyphs.Save, "Kept with this title; nothing is applied", () => { SaveToMyArtwork(vm, g.Path, px.Width, px.Height, g.Source, g.Page, "screenshot viewer"); Back("Save to My Artwork"); }, true),
            ("rotate", "Add to wallpaper set…", "", "Choose the set; frame it first if you like", () => PreviewShotArt(vm, g.Path, g.Source, g.Page, px, label, rotation: true, () => Back("wallpaper set")), false),
            ("frame", "Crop / Adjust framing…", "", "Preview, crop and frame, then Apply as background or add to a set", () => PreviewShotArt(vm, g.Path, g.Source, g.Page, px, label, rotation: false, () => Back("framing")), false),
            ("banner", "Set as banner…", "", "Frame it in the banner editor", () => SetShotAsBanner(vm, g.Path, label, px, () => Back("banner")), false),
        };
        if (!_tv)
        {
            var menu = new ContextMenu { Style = (Style)FindResource("VnContextMenu"), PlacementTarget = ViewerArtwork, Placement = System.Windows.Controls.Primitives.PlacementMode.Top };
            foreach (var a in actions)
            {
                var mi = new MenuItem { Header = a.Label, FontWeight = a.Primary ? FontWeights.SemiBold : FontWeights.Normal };
                var run = a.Run;
                mi.Click += (_, _) => { menu.IsOpen = false; CloseViewerQuietly(); run(); };
                System.Windows.Automation.AutomationProperties.SetName(mi, a.Label);
                menu.Items.Add(mi);
            }
            menu.IsOpen = true;
            return;
        }
        CloseViewerQuietly();
        var rows = actions.Select(a => new SheetRow(null, false, a.Label, false, a.Label, () => { chosen = true; a.Run(); }) { Key = a.Key, Glyph = a.Glyph, Note = a.Note, Primary = a.Primary, Opens = a.Key != "keep" }).ToList();
        OpenTvSheet("Artwork actions", $"{vm.Title} · {label} · {px.Width}×{px.Height}", rows, TvDetailsOpen ? TvDetailsPlay : TvRoot, "screenshot artwork",
            onCancel: () => { if (!chosen) Back("B"); }, width: Math.Clamp(TvLayoutWidth() - 300, 640, 920), hintColumn: true,
            preview: new Image { Height = 160, Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 0, 14), Source = Art.Load(g.Path, 560), HorizontalAlignment = HorizontalAlignment.Center });
        QueueTvHints();
    }

    /// <summary>Hides the viewer without the usual way back (the artwork actions bring it back on the same picture).</summary>
    private void CloseViewerQuietly()
    {
        ViewerOverlay.Visibility = Visibility.Collapsed;
        ++_viewerVersion;
        ViewerImage.Source = null;
    }

    /// <summary>The viewer again on picture <paramref name="index"/> of the same list (back from the artwork actions).</summary>
    private void ReopenViewer(Guid entryId, List<ViewerItem> items, int index, string why)
    {
        if (items.Count == 0 || _vm.Entries.All(x => x.Id != entryId)) { if (_tv) EnsureTvFocus(); return; }
        _viewerEntryId = entryId;
        _viewerWantId = null; UpdateViewerArtActions();
        _viewerArtActions = _viewerArtClose = null; ViewerArtMenu.Visibility = Visibility.Collapsed;
        ViewerSetBanner.Visibility = Visibility.Visible; // Artwork actions follows it (binding)
        _viewerItems = items;
        _viewerIndex = Math.Clamp(index, 0, items.Count - 1);
        ViewerOverlay.Visibility = Visibility.Visible;
        ResetViewerChrome();
        PadNavigator.SetFocus(ViewerArtwork);
        ShowViewerImage();
        Log.Info($"Viewer: back on picture {_viewerIndex + 1}/{items.Count} ({why})");
        if (_tv) QueueTvHints();
    }

    private void PreviewShotArt(EntryViewModel vm, string path, string source, string? page, (int Width, int Height) px, string label, bool rotation, Action back)
    {
        if (TvSheetOpen) CloseTvSheet("screenshot preview", null);
        var anchor = TvDetailsOpen ? (FrameworkElement)TvDetailsPlay : TvRoot;
        var f = new BgFind
        {
            Vm = vm, Anchor = anchor, Back = back, Vn = !GamesActive, Query = vm.Title, DefaultQuery = vm.Title, Sources = [BgSource.Wallhaven],
            ShotSource = source, BackAfterApply = true,
        };
        _bgFind = f;
        Log.Info($"Viewer: {label} → background preview ({(rotation ? "Add to wallpaper set" : "Crop / Adjust framing")})");
        StartBgPreview(f, new BgHit(BgSource.File, label, path, path, page ?? "", px.Width, px.Height, null), "rotation");
        _bgAfterReady = rotation ? () => OpenAddToRotation(f, null) : () => EnterBgFraming(f);
    }

    private void SetShotAsBanner(EntryViewModel vm, string path, string label, (int Width, int Height) px, Action back)
    {
        if (TvSheetOpen) CloseTvSheet("set as banner", null);
        Log.Info($"Set as banner: {label} ({px.Width}x{px.Height}) for {vm.Id} ('{vm}') (artwork actions)");
        EditEntry(vm, EditSection.Artwork, new BannerPreset(path, $"{label} · {px.Width}×{px.Height}"));
        back();
    }
}
