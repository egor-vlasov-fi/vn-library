using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VNLibrary.Core;
using VNLibrary.Core.Input;
using VNLibrary.Core.Models;
using VNLibrary.Services;
using VNLibrary.ViewModels;

namespace VNLibrary;

/// <summary>
/// v1.32 Gallery View, a second layout for TV Details opened from Continue, Library and My Collections (TV Mode › Details layout;
/// Legacy View, the v1.29–1.31 layout, stays the default). Left: title, status and total time, last played, a synopsis preview,
/// Play and Read more over a matte fade (Status, Note and the rest are in the game menu, X). Right: My screenshots / VNDB, one
/// large screenshot in its own aspect ratio, its place ("2 / 8"), and a smaller thumbnail strip. The strip is Legacy View's
/// filmstrip moved into the gallery (smaller thumbnails), so lazy loading, Left / Right, A fullscreen, X picture actions and the
/// viewer's way back to the same source and picture are the same code in both layouts. Same data, viewer and actions.
/// </summary>
public partial class MainWindow
{
    /// <summary>The Details on screen uses Gallery View (decided when Details opens).</summary>
    private bool _tvGallery;
    private bool GalleryPreferred => string.Equals(S.Settings.TvDetailsLayout, "Gallery", StringComparison.OrdinalIgnoreCase);
    private DataTemplate? _legacyShotTemplate;
    private int _galVersion, _galIndex = -1;
    private bool _galHooked;

    /// <summary>The screenshots part that comes in with Details and leaves for Read more (the filmstrip or the gallery).</summary>
    private FrameworkElement TvShotsPanel => _tvGallery ? TvGallery : TvDetailsShotsSection;
    private TranslateTransform TvShotsShift => _tvGallery ? TvGalleryShift : TvDetailsStripShift;

    /// <summary>Put the filmstrip, the source tabs and the left column where the chosen layout has them.</summary>
    private void ApplyTvDetailsLayout()
    {
        _tvGallery = GalleryPreferred;
        _legacyShotTemplate ??= TvDetailsShots.ItemTemplate;
        Move(TvDetailsStripClip, _tvGallery ? TvGalleryStripHost : (Panel)TvDetailsStripClipHost, 1);
        Move(TvDetailsShotTabs, _tvGallery ? TvGalleryTabsHost : TvDetailsShotsHeader, _tvGallery ? 0 : 1);
        TvDetailsShots.ItemTemplate = _tvGallery ? (DataTemplate)FindResource("TvGalleryThumb") : _legacyShotTemplate;
        TvDetailsStripClip.Margin = _tvGallery ? new Thickness(-26, 0, -26, 0) : new Thickness(-72, 0, -72, 0);
        Canvas.SetTop(TvDetailsShots, _tvGallery ? 16 : 22);
        TvDetailsTop.Width = _tvGallery ? 640 : 820;
        TvDetailsReadHost.Width = _tvGallery ? 600 : 760;
        TvDetailsTitle.FontSize = _tvGallery ? 60 : 64;
        TvDetailsLastLine.Visibility = _tvGallery ? Visibility.Visible : Visibility.Collapsed;
        TvDetailsArtFrame.Opacity = _tvGallery ? 0.5 : 1; // the gallery's pictures stand out from the backdrop
        _galIndex = -1;
        ShowTvDetailsLayoutParts();
        LayoutTvGallery();
        UpdateTvShotTabGlyphs(); // v1.33
        if (!_galHooked) { _galHooked = true; TvDetails.SizeChanged += (_, _) => { if (TvDetailsOpen && _tvGallery) LayoutTvGallery(); }; }

        static void Move(FrameworkElement el, Panel to, int index)
        {
            if (ReferenceEquals(el.Parent, to)) return;
            (el.Parent as Panel)?.Children.Remove(el);
            to.Children.Insert(Math.Min(index, to.Children.Count), el);
        }
    }

    /// <summary>Which screenshot part shows (Read more hides it separately).</summary>
    private void ShowTvDetailsLayoutParts()
    {
        TvDetailsShotsSection.Visibility = _tvGallery ? Visibility.Collapsed : Visibility.Visible;
        TvGallery.Visibility = _tvGallery ? Visibility.Visible : Visibility.Collapsed;
        if (_tvGallery) TvDetailsMinor.Visibility = Visibility.Collapsed;
    }

    /// <summary>The gallery takes the room right of the text column; the preview gets what the tabs, count and strip leave.</summary>
    private void LayoutTvGallery()
    {
        if (!_tvGallery) return;
        double w = TvDetails.ActualWidth;
        if (w <= 0) return;
        TvGallery.Width = Math.Max(560, w - TvDetailsTop.Width - 20 - 56);
        // the preview's border hugs the picture (natural aspect ratio; portrait pictures stay whole)
        TvGalleryPreview.MaxWidth = TvGallery.Width;
    }

    /// <summary>Read more in Gallery View: the text column widens over the gallery's room for a comfortable line (and back).</summary>
    private void WidenTvReadColumn(bool open)
    {
        if (!_tvGallery) return;
        TvDetailsTop.Width = open ? 1100 : 640;
        TvDetailsReadHost.Width = open ? 1040 : 600;
    }

    /// <summary>Status · "24 h 18 min total" in the info line and "Last played yesterday" under it.</summary>
    private void FillTvGalleryInfo(EntryViewModel vm)
    {
        TvDetailsPlayInfo.Text = PlayTimeText.Total(vm.EffectivePlaySeconds) ?? "Not played yet";
        TvDetailsLastLine.Text = PlayTimeText.LastPlayed(vm.EffectiveLastPlayedUtc, DateTime.UtcNow) ?? "";
        TvDetailsLastLine.Visibility = TvDetailsLastLine.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        System.Windows.Automation.AutomationProperties.SetName(TvDetailsPlayRow, $"Play information: {TvDetailsPlayInfo.Text}. {TvDetailsLastLine.Text}");
    }

    /// <summary>
    /// Show screenshot <paramref name="index"/> large (the thumbnail at once, then the full picture), mark its thumbnail and say its
    /// place; <paramref name="empty"/> is the sentence for a source without pictures. Late pictures of another selection are dropped.
    /// </summary>
    private void SelectTvGalleryShot(int index, string? empty = null)
    {
        int n = _tvFrames.Count;
        for (int i = 0; i < n; i++) _tvFrames[i].IsCurrent = i == index;
        if (n == 0)
        {
            ++_galVersion;
            _galIndex = -1;
            TvGalleryPreview.Source = null;
            TvGalleryFrame.Visibility = Visibility.Collapsed;
            TvGalleryNote.Text = empty ?? TvDetailsNoShots.Text;
            TvGalleryNote.Visibility = Visibility.Visible;
            TvGalleryCount.Text = "";
            TvGalleryStripHost.Visibility = Visibility.Collapsed;
            return;
        }
        index = Math.Clamp(index, 0, n - 1);
        _galPos[_tvShotSource] = index; // v1.33 this source's place, for LB / RB and the tabs
        TvGalleryStripHost.Visibility = Visibility.Visible;
        TvGalleryCount.Text = $"{index + 1} / {n}";
        System.Windows.Automation.AutomationProperties.SetName(TvGalleryCount, $"Screenshot {index + 1} of {n}");
        if (index == _galIndex && TvGalleryPreview.Source is not null) return;
        // v1.34 a new load only now: v1.33 counted the version before the check above, so re-selecting the same picture right
        // after LB / RB cancelled the load that was bringing it, and the other source's picture stayed in the large view.
        int v = ++_galVersion;
        _galIndex = index;
        var shot = _tvFrames[index];
        TvGalleryNote.Visibility = Visibility.Collapsed;
        TvGalleryFrame.Visibility = Visibility.Visible;
        if (shot.Image is not null) TvGalleryPreview.Source = shot.Image; // the thumbnail first: no empty frame while the full one loads
        if (TvDetails.DataContext is not EntryViewModel vm) return;
        // v1.38.1 the full picture decoded before (earlier open / ahead): shown at once, nothing loads
        if (CachedDetailsLarge(vm.Id, shot.Personal, shot.Index) is { } ready) { TvGalleryPreview.Source = ready; TouchDetailsPics(vm.Id); return; }
        var gallery = vm.Gallery.ToList();
        var personal = vm.Personal.ToList();
        var shots = S.Screenshots;
        bool mine = shot.Personal;
        int at = shot.Index;
        Task.Run(async () =>
        {
            string? path = null;
            if (mine) path = at < personal.Count && System.IO.File.Exists(personal[at].Path) ? personal[at].Path : null;
            else if (at < gallery.Count) path = shots.TryGet(gallery[at].Url) ?? await shots.GetAsync(gallery[at].Url);
            return path is not null ? Art.Load(path, 1920) : null;
        }).ContinueWith(t =>
        {
            if (t.IsCompletedSuccessfully && t.Result is BitmapSource kept) KeepDetailsLarge(vm.Id, mine, at, kept); // v1.38.1 for the next open
            if (v != _galVersion || !TvDetailsOpen || !_tvGallery) return; // another picture (or title) by now
            if (t.IsCompletedSuccessfully && t.Result is BitmapSource bmp)
            {
                // v1.38.1 not in the middle of the opening slide (a 1920 px upload there was a visible hitch)
                AfterTvDetailsSettled(() => { if (v == _galVersion && TvDetailsOpen && _tvGallery) TvGalleryPreview.Source = bmp; });
                return;
            }
            if (TvGalleryPreview.Source is null)
            {
                TvGalleryFrame.Visibility = Visibility.Collapsed;
                TvGalleryNote.Text = "Couldn't load this screenshot. It may be offline or missing; the others can still be browsed.";
                TvGalleryNote.Visibility = Visibility.Visible;
            }
            Log.Info($"TV Gallery: screenshot {at + 1} ({(mine ? "mine" : "VNDB")}) {(t.IsFaulted ? "failed: " + t.Exception?.GetBaseException().Message : "unavailable")}; {(TvGalleryPreview.Source is null ? "note shown" : "thumbnail kept")}");
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    /// <summary>
    /// Gallery View focus: Play / Read more on the left; Right from the last of them goes to the selected thumbnail (or the source
    /// tabs when there are none). In the strip Left / Right change the selected screenshot (the preview follows), Left from the first
    /// goes back to the actions, Up to the source tabs; Down from the tabs returns to the strip.
    /// </summary>
    private FrameworkElement? TvGalleryNavMove(FrameworkElement f, NavCommand cmd)
    {
        var actions = PadNavigator.Collect(TvDetailsActions, null).Where(b => b.IsVisible).ToList();
        var tabs = new FrameworkElement[] { TvShotTabMine, TvShotTabVndb }.Where(b => b.IsVisible).ToList();
        bool inStrip = f.DataContext is TvShot && TvDetailsShots.IsAncestorOf(f);
        FrameworkElement? target = null;
        if (inStrip)
        {
            int i = ((TvShot)f.DataContext).Index;
            switch (cmd)
            {
                case NavCommand.Left when i == 0: target = _tvDetailsLastAction is { IsVisible: true } la && actions.Contains(la) ? la : actions.LastOrDefault(); break;
                case NavCommand.Left or NavCommand.Right:
                    int next = i + (cmd == NavCommand.Right ? 1 : -1);
                    if (next >= 0 && next < _tvFrames.Count) FocusTvFrame(next);
                    return null;
                case NavCommand.Up: target = CheckedTab(); break;
            }
        }
        else if (tabs.Contains(f))
        {
            int k = tabs.IndexOf(f);
            switch (cmd)
            {
                case NavCommand.Left when k == 0: target = _tvDetailsLastAction is { IsVisible: true } la2 && actions.Contains(la2) ? la2 : actions.LastOrDefault(); break;
                case NavCommand.Left: target = tabs[k - 1]; break;
                case NavCommand.Right when k < tabs.Count - 1: target = tabs[k + 1]; break;
                case NavCommand.Down: if (_tvFrames.Count > 0) { FocusTvFrame(Math.Max(0, _galIndex)); return null; } break;
            }
        }
        else
        {
            int k = actions.IndexOf(f);
            if (k < 0) { PadNavigator.SetFocus(TvDetailsPlay); return TvDetailsPlay; }
            switch (cmd)
            {
                case NavCommand.Left when k > 0: target = actions[k - 1]; break;
                case NavCommand.Right when k < actions.Count - 1: target = actions[k + 1]; break;
                case NavCommand.Right:
                    _tvDetailsLastAction = f;
                    if (_tvFrames.Count > 0) { FocusTvFrame(Math.Max(0, _galIndex)); return null; }
                    target = CheckedTab();
                    break;
            }
        }
        if (target is null) return null;
        if (actions.Contains(target) is false && actions.Contains(f)) _tvDetailsLastAction = f;
        PadNavigator.SetFocus(target);
        QueueTvHints();
        return target;

        FrameworkElement? CheckedTab() => TvShotTabMine.IsChecked == true ? TvShotTabMine : TvShotTabVndb;
    }
}
