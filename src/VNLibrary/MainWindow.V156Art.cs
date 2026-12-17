using System.Windows;
using System.Windows.Input;
using VNLibrary.Core;
using VNLibrary.Core.Models;
using VNLibrary.Services;
using VNLibrary.ViewModels;

namespace VNLibrary;

/// <summary>
/// v1.56 Details › My Artwork opens in the full-screen screenshot viewer (both shelves): A / Enter or a click on a picture opens it,
/// Left / Right browse the tab's pictures, and the viewer's own Copy image, Save image as… (the original kept file, not a resized
/// copy) and Hide controls work as for screenshots. The picture actions (use as background, add to a rotation, use as poster,
/// remove) stay one press away: Menu (≡) or X, or the toolbar's Picture actions… button. B / Esc returns to the My Artwork tab on
/// the frame of the picture shown last (the v1.29 rule for screenshots).
/// </summary>
public partial class MainWindow
{
    /// <summary>Set while the viewer shows My Artwork: the picture actions for item i, and the way back to frame i.</summary>
    private Action<int>? _viewerArtActions, _viewerArtClose;

    private void OpenArtViewer(Guid entryId, string title, List<ViewerItem> items, int index, Action<int> actions, Action<int> close)
    {
        if (items.Count == 0) return;
        _focusBeforeOverlay = Keyboard.FocusedElement;
        _viewerEntryId = entryId;
        _viewerWantId = null; UpdateViewerArtActions();
        _viewerArtActions = actions; _viewerArtClose = close;
        ViewerSetBanner.Visibility = Visibility.Collapsed;
        ViewerArtMenu.Visibility = Visibility.Visible;
        _viewerItems = items;
        _viewerIndex = Math.Clamp(index, 0, items.Count - 1);
        ViewerOverlay.Visibility = Visibility.Visible;
        if (_tv && Animate) PanelEntrance(ViewerOverlay, 150, 0);
        ResetViewerChrome();
        ViewerClose.Focus();
        if (_tv) PadNavigator.SetFocus(ViewerClose);
        ShowViewerImage();
        Log.Info($"Viewer: My Artwork {_viewerIndex + 1}/{items.Count} for '{title}'");
        if (_tv) QueueTvHints();
    }

    private void EndArtViewer()
    {
        _viewerArtActions = _viewerArtClose = null;
        ViewerArtMenu.Visibility = Visibility.Collapsed;
    }

    /// <summary>≡ / X / the toolbar button: the shown picture's actions (the viewer closes first; B from them returns to its frame).</summary>
    private void OpenViewerArtActions(string how)
    {
        if (_viewerArtActions is not { } act) return;
        int at = _viewerIndex;
        Log.Info($"Viewer: My Artwork {at + 1} → picture actions ({how})");
        EndArtViewer();
        CloseOverlays();
        act(at);
    }

    private void ViewerArtMenu_Click(object sender, RoutedEventArgs e) => OpenViewerArtActions("button");

    /// <summary>VN Details: the My Artwork frames in the viewer, starting at <paramref name="index"/>.</summary>
    private void OpenTvArtViewer(EntryViewModel vm, int index, IInputElement? from)
    {
        var frames = _tvFrames.Where(f => f.ArtPath is not null).ToList();
        var items = frames.Select(f => new ViewerItem(null, null, f.ArtPath, f.Label, f.ArtTurn)).ToList();
        _galPos[ShotSource.Art] = index;
        OpenArtViewer(vm.Id, vm.Title, items, index,
            i => { if (FocusTvFrame(i) && _tvFrames.ElementAtOrDefault(i) is { ArtPath: not null } shot) OpenTvArtFrame(vm, shot); },
            i =>
            {
                _galPos[ShotSource.Art] = i;
                if (TvDetailsOpen && FocusTvFrame(Math.Min(i, _tvFrames.Count - 1))) { }
                else if (from is FrameworkElement { IsVisible: true } u) PadNavigator.SetFocus(u);
                Log.Info($"Viewer: My Artwork closed → frame {i + 1} of {_tvFrames.Count}; focus {PadNavigator.DescribeFocus(this)}");
                QueueTvHints();
            });
    }

    /// <summary>Game Details: the My Artwork thumbnails in the viewer.</summary>
    private void OpenGdArtViewer(int index)
    {
        if (GdEntry() is not { } ge || index < 0 || index >= _gdArtItems.Count) return;
        var items = _gdArtItems.Select(a => S.Paths.ResolveArt(a.File)).Select((p, i) => new ViewerItem(null, null, p, _gdArtItems[i].Source ?? "Kept", MyArtTurn(ge.Id, _gdArtItems[i].File))).Where(x => x.File is not null).ToList();
        OpenArtViewer(ge.Id, ge.Title, items, index,
            i => { if (GsDetailsOpen) { SelectGdShot(i, focus: true); OpenGdArtItem(i); } },
            i =>
            {
                if (GsDetailsOpen) SelectGdShot(Math.Min(i, _gdArtItems.Count - 1), focus: true);
                Log.Info($"Viewer: My Artwork closed (Game Details) → thumbnail {i + 1}; focus {PadNavigator.DescribeFocus(this)}");
                QueueTvHints();
            });
    }
}
