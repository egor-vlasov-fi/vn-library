using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Input;
using VNLibrary.Core.Models;
using VNLibrary.Services;
using VNLibrary.ViewModels;

namespace VNLibrary;

/// <summary>
/// v1.54 the Details gallery has three tabs in both halves of the launcher: Official screenshots (VNDB / Steam and the catalog),
/// My screenshots (the title's own captures) and My Artwork (the pictures kept for it). My Artwork was a separate button that opened
/// a sheet (VN Library) or sat above the Steam screenshots out of the controller's reach (Game Shelf); now its pictures are frames of
/// the same filmstrip, reached like the others, and A on one opens its actions (open, background, rotation, poster, remove). Back
/// from those actions returns to the same frame of the same tab.
/// </summary>
public partial class MainWindow
{
    private static string ShotSourceName(ShotSource s) => s switch { ShotSource.Mine => "My screenshots", ShotSource.Art => "My Artwork", _ => "Official screenshots" };

    /// <summary>The VN Details source tabs, left to right (visible ones).</summary>
    private List<FrameworkElement> TvShotTabs() => new FrameworkElement[] { TvShotTabVndb, TvShotTabMine, TvMyArtTab }.Where(b => b.IsVisible).ToList();

    private FrameworkElement CheckedShotTab() => TvMyArtTab.IsChecked == true ? TvMyArtTab : TvShotTabMine.IsChecked == true ? TvShotTabMine : TvShotTabVndb;

    private int ShotSourceCount(EntryViewModel vm, ShotSource s) => s switch { ShotSource.Mine => vm.Personal.Count, ShotSource.Art => MyArtCount(vm), _ => vm.Gallery.Count };

    /// <summary>My Artwork as filmstrip frames (the order kept in my-artwork.json).</summary>
    private void LoadTvArtFrames(EntryViewModel vm)
    {
        ++_tvShotsVersion;
        var items = MyArt.For(ArtOwner(vm)).ToList();
        int total = items.Count;
        TvDetailsNoShots.Visibility = total > 0 ? Visibility.Collapsed : Visibility.Visible;
        TvDetailsNoShots.Text = "No artwork kept for this title yet. Save a background or a picture you found to My Artwork (Game menu › Artwork, or Save to My Artwork in a background preview) and it appears here.";
        TvDetailsStripClip.Visibility = total > 0 ? Visibility.Visible : Visibility.Collapsed;
        _tvFrames = items.Select((it, i) => new TvShot(null, $"My Artwork {i + 1} of {total}, {it.SizeText}", i, false, it.Source ?? "Kept")
            { ArtPath = S.Paths.ResolveArt(it.File), ArtItem = it.Id, ArtTurn = MyArtTurn(vm.Id, it.File) }).ToList();
        if (_tvFrames.Any(f => f.ArtTurn != 0)) Log.Info($"TV Mode: My Artwork orientation for '{vm}': {string.Join(", ", _tvFrames.Select(f => $"{f.Index + 1}:{f.ArtTurn}°"))}");
        TvDetailsShots.ItemsSource = _tvFrames;
        int startAt = total > 0 && _galPos.TryGetValue(ShotSource.Art, out var kept) ? Math.Clamp(kept, 0, total - 1) : 0;
        _tvStripStart = 0;
        _tvStripFocus = startAt;
        TvDetailsShots.BeginAnimation(Canvas.LeftProperty, null);
        Canvas.SetLeft(TvDetailsShots, StripLeft);
        UpdateTvStripCount();
        if (_tvGallery) { _galIndex = -1; TvGalleryPreview.Source = null; SelectTvGalleryShot(startAt, total == 0 ? TvDetailsNoShots.Text : null); }
        if (total == 0) return;
        Dispatcher.BeginInvoke(() => FollowTvStrip(startAt, animate: false), DispatcherPriority.Loaded);
        Log.Info($"TV Mode: details filmstrip for '{vm}': My Artwork, {total} frame(s)");
    }

    /// <summary>A on a My Artwork frame: the item's actions; back to the same frame (or the nearest one when it was removed).</summary>
    private void OpenTvArtFrame(EntryViewModel vm, TvShot shot)
    {
        var item = MyArt.For(ArtOwner(vm)).FirstOrDefault(i => i.Id == shot.ArtItem);
        if (item is null) return;
        var anchor = PadNavigator.FocusOf(this) as FrameworkElement ?? TvDetailsShots;
        int at = shot.Index;
        _galPos[ShotSource.Art] = at;
        OpenMyArtworkItem(vm, item, anchor, () => Dispatcher.BeginInvoke(() =>
        {
            if (!TvDetailsOpen || !ReferenceEquals(TvDetails.DataContext, vm)) return;
            PrepareTvShots(vm, keepSource: true);
            LoadTvShots(vm, _tvShotSource);
            Dispatcher.BeginInvoke(() => { if (_tvFrames.Count > 0) FocusTvFrame(Math.Min(at, _tvFrames.Count - 1)); else PadNavigator.SetFocus(CheckedShotTab()); QueueTvHints(); }, DispatcherPriority.Loaded);
            Log.Info($"TV Mode: back from My Artwork item → frame {Math.Min(at, _tvFrames.Count - 1) + 1} of {_tvFrames.Count}");
        }, DispatcherPriority.Loaded));
    }

    /// <summary>
    /// Gallery View Details: LB / RB step to the previous / next source that has pictures (Official, My screenshots, My Artwork), each
    /// back at its own last picture; focus stays on the same kind of control. Legacy View keeps LB / RB as tab switches (false).
    /// </summary>
    private bool TvGallerySourceKey(NavCommand cmd)
    {
        if (!_tvGallery) return false;
        string key = cmd == NavCommand.PrevTab ? "LB" : "RB";
        if (_tvReadMore) { Log.Info($"TV Gallery: {key} ignored (full synopsis open)"); return true; }
        if (TvDetails.DataContext is not EntryViewModel vm) return true;
        var order = new[] { ShotSource.Vndb, ShotSource.Mine, ShotSource.Art };
        var usable = order.Where(s => s == _tvShotSource || ShotSourceCount(vm, s) > 0).ToList();
        int at = usable.IndexOf(_tvShotSource), to = at + (cmd == NavCommand.NextTab ? 1 : -1);
        if (to < 0 || to >= usable.Count) { Log.Info($"TV Gallery: {key} ignored ({ShotSourceName(_tvShotSource)} is the {(to < 0 ? "first" : "last")} source with pictures)"); return true; }
        var src = usable[to];
        var f = PadNavigator.FocusOf(this) as FrameworkElement;
        bool inStrip = f is { DataContext: TvShot } && TvDetailsShots.IsAncestorOf(f);
        bool onTab = TvShotTabs().Contains(f!);
        var tab = src == ShotSource.Mine ? TvShotTabMine : src == ShotSource.Art ? (System.Windows.Controls.Primitives.ToggleButton)TvMyArtTab : TvShotTabVndb;
        tab.IsChecked = true; // TvShotTab_Checked loads the source at its remembered picture
        Cue(UiCue.Navigate, "screenshot source");
        Dispatcher.BeginInvoke(() =>
        {
            if (!TvDetailsOpen) return;
            if (inStrip && !FocusTvFrame(_galIndex < 0 ? 0 : _galIndex)) PadNavigator.SetFocus(tab);
            else if (onTab) PadNavigator.SetFocus(tab);
            Log.Info($"TV Gallery: {key} → {ShotSourceName(src)} at {(_galIndex < 0 ? "none" : $"{_galIndex + 1} / {_tvFrames.Count}")}; focus {PadNavigator.DescribeFocus(this)}");
            QueueTvHints();
        }, DispatcherPriority.Loaded);
        return true;
    }

    // ---------- Game Shelf Details: the same three tabs ----------

    /// <summary>The tab row: counts on each; a tab that can't apply (no saved card: My screenshots / My Artwork) is left out (−1).</summary>
    private void BuildGdTabs(int official, int mine, int art, string officialName)
    {
        if (_gdTabs is null) return;
        _gdTabs.Children.Clear();
        void Tab(ShotSource src, string text, int count, string tag)
        {
            if (count < 0) return;
            var rb = new RadioButton { Style = (Style)FindResource("TvTextTab"), GroupName = "GdShotSource", Tag = tag, IsChecked = _gdSrc == src, Margin = new Thickness(0, 0, 6, 0),
                Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { new TextBlock { Text = text }, new TextBlock { Text = count.ToString(), Margin = new Thickness(9, 0, 0, 0), Opacity = 0.7 } } } };
            AutomationProperties.SetName(rb, $"{text}, {count} (game details){(_gdSrc == src ? ", shown" : "")}");
            rb.Checked += (_, _) =>
            {
                if (_gdSrc == src) return;
                _gdSrc = src; _gdShotIdx = -1; _gdSrcChosen = true;
                Log.Info($"Game Details: gallery → {ShotSourceName(src)} ({count})");
                BuildGdShots(_gdInfo);
                Dispatcher.BeginInvoke(() => { SizeGdGallery(); if (GdTabButtons().FirstOrDefault(t => t.Tag as string == tag) is { } me && PadNavigator.FocusOf(this) is not FrameworkElement { Tag: "gdshot" }) PadNavigator.SetFocus(me); QueueTvHints(); }, DispatcherPriority.Loaded);
            };
            _gdTabs.Children.Add(rb);
        }
        Tab(ShotSource.Vndb, officialName == "Official" ? "Official screenshots" : $"Official ({officialName})", official, "gdtab-off");
        Tab(ShotSource.Mine, "My screenshots", mine, "gdtab-mine");
        Tab(ShotSource.Art, "My Artwork", art, "gdtab-art");
    }

    private List<FrameworkElement> GdTabButtons() => _gdTabs?.Children.OfType<FrameworkElement>().Where(t => t.IsVisible).ToList() ?? new();

    /// <summary>Focus the shown tab (false when there is no tab row).</summary>
    private bool FocusGdTab()
    {
        var tabs = GdTabButtons();
        var t = tabs.OfType<RadioButton>().FirstOrDefault(r => r.IsChecked == true) ?? tabs.FirstOrDefault() as RadioButton;
        if (t is null) return false;
        PadNavigator.SetFocus(t);
        return true;
    }

    /// <summary>A on a My Artwork thumbnail in Game Details: its actions; back to the same thumbnail (or the nearest after a removal).</summary>
    private void OpenGdArtItem(int index)
    {
        if (GdEntry() is not { } ge || index < 0 || index >= _gdArtItems.Count) return;
        var item = _gdArtItems[index];
        var anchor = PadNavigator.FocusOf(this) as FrameworkElement ?? _gdShots!;
        OpenMyArtworkItem(ge, item, anchor, () => Dispatcher.BeginInvoke(() =>
        {
            if (!GsDetailsOpen || GdEntry()?.Id != ge.Id) return;
            BuildGdShots(_gdInfo);
            Dispatcher.BeginInvoke(() =>
            {
                SizeGdGallery();
                var thumbs = _gdShots!.Children.OfType<Button>().ToList();
                if (thumbs.Count > 0) SelectGdShot(Math.Min(index, thumbs.Count - 1), focus: true); else FocusGdTab();
                QueueTvHints();
            }, DispatcherPriority.Loaded);
        }, DispatcherPriority.Loaded));
    }
}
