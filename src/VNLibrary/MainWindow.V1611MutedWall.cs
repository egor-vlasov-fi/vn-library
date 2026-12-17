using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using VNLibrary.Core;
using VNLibrary.Core.Models;
using VNLibrary.Services;
using VNLibrary.ViewModels;

namespace VNLibrary;

/// <summary>
/// v1.61.1 Muted + Wallpaper (the "After the Rain" mockup). Only when the Muted theme and a page's Wallpaper view are both chosen
/// (Minimal / Browse and every other theme or view are unchanged):
/// <list type="bullet">
/// <item>One header row on the Library page: VN Library | Game Shelf, the plain-text tabs (underline = the open page, a separate light
/// outline = controller focus), Search, Filters, the avatar, Settings (icon) and the ≡ Window menu (Minimize, Desktop Mode, Exit). The
/// brand, the clock and the Desktop Mode button give way; the header fit hides the Search / Filters labels before any tab label.</item>
/// <item>The second row (search, status, collection, view, sort, clear, count) is gone: Search shows the search box alone under the header
/// (it stays while there is a query), Filters opens one menu with the existing status, collection, view and sort choices, and closing any of
/// them returns focus to Filters. The selections themselves are the same settings as before.</item>
/// <item>A compact poster strip at the lower left (×0.86, half the width), the selected title on one large line under it with its
/// progress line, and Details / Play beside it (the existing actions: Play is the cover action, so the launch menu setting still applies;
/// Details returns to the button it was opened from). Down from a poster reaches the buttons, Up comes back.</item>
/// <item>The wallpaper's colours stay: Muted's local gradients (top, lower left) carry the text; the strip's own warm fade is not drawn.</item>
/// </list>
/// </summary>
public partial class MainWindow
{
    private const double MutedWallK = 0.86;
    private static readonly ScaleTransform MutedWallScale = Frozen(new ScaleTransform(MutedWallK, MutedWallK));
    private static ScaleTransform Frozen(ScaleTransform t) { t.Freeze(); return t; }

    private bool _mutedSearch, _mutedWallApplied, _mutedLibApplied, _mutedSearchHooked;

    /// <summary>A page shown in the Wallpaper view (not Minimal) under Muted.</summary>
    private bool MutedWallCompact => MutedOn && WallPage is { } p && PageView(p) == "Wallpaper";

    /// <summary>v1.61.2 the Library page under Muted (any view but Minimal) with nothing covering it: Search and Filters in the header.
    /// (1.61.1: the Wallpaper view only.)</summary>
    private bool MutedLibChrome => MutedUnderPage() == "Library" && !MutedCovered && !MinChrome;

    /// <summary>Called after RefreshWall, ApplyTvMuted, the filter bar update, page builds and every hints pass; idempotent.</summary>
    private void SyncMutedWall()
    {
        if (!_mutedSearchHooked)
        {
            _mutedSearchHooked = true;
            TvSearchBox.LostKeyboardFocus += (_, _) => Dispatcher.BeginInvoke(() =>
            {
                if (!_mutedSearch || TvSearchBox.IsKeyboardFocusWithin || OskOpen || !string.IsNullOrWhiteSpace(_vm.SearchText)) return;
                _mutedSearch = false; SyncMutedWall(); Log.Info("Muted Wallpaper: search box closed (empty)");
            }, System.Windows.Threading.DispatcherPriority.Background);
            TvHeadSearch.Click += (_, _) => OpenMutedSearch("Search button");
            TvHeadFilters.Click += (_, _) => OpenMutedFilters("Filters button");
            HookMutedChrome(); // v1.61.2 + New collection, Want to read's search
        }
        bool compact = MutedWallCompact && _wallHost is { Visibility: Visibility.Visible } && !MinChrome;
        if (_wallHost is not null && (compact != _mutedWallApplied || compact)) ApplyMutedStrip(compact);
        // v1.61.2 one header on every page under Muted. The page under a full-screen page (Details, My Profile, Settings) keeps its own
        // state while covered, so closing that page shows it as it was (1.61.1 restored the old header and second row underneath, and
        // they flashed during Details' exit).
        string? page = _tv ? MutedUnderPage() : null;
        bool covered = page is null || MutedCovered || MinChrome;
        SyncMutedHeader(page, covered);
        bool lib = page == "Library";
        if (lib)
        {
            bool showSearch = !MinChrome && (_mutedSearch || !string.IsNullOrWhiteSpace(_vm.SearchText));
            var bar = showSearch && _tvPage == LibraryPage.Library && !TvCollectionsOpen ? Visibility.Visible : Visibility.Collapsed;
            if (TvFilterBar.Visibility != bar) TvFilterBar.Visibility = bar;
            foreach (var b in MutedMenuButtons) if (b.Visibility != Visibility.Collapsed) b.Visibility = Visibility.Collapsed;
            TvHeadFiltersDot.Visibility = _vm.HasActiveFilter ? Visibility.Visible : Visibility.Collapsed;
            AutomationProperties.SetItemStatus(TvHeadFilters, _vm.HasActiveFilter ? "filters on" : "");
            // focus left on a control that just went into the menu: the Filters button takes it
            if (!covered && PadNavigator.FocusOf(this) is FrameworkElement f && TvFilterBar.IsAncestorOf(f) && !f.IsVisible) { PadNavigator.SetFocus(TvHeadFilters); OnTvFocus(TvHeadFilters); }
        }
        else if (_mutedLibApplied)
        {
            foreach (var b in MutedMenuButtons) b.Visibility = Visibility.Visible;
            _mutedSearch = false;
            TvHeadFiltersDot.Visibility = Visibility.Collapsed;
            if (_tvPage == LibraryPage.Library && !TvCollectionsOpen && !DiscoverOpen && !GsPageShown && !MinChrome && (_vm.Entries.Count > 0 || GamesActive)) TvFilterBar.Visibility = Visibility.Visible;
        }
        if (lib != _mutedLibApplied)
        {
            _mutedLibApplied = lib;
            Log.Info(lib ? "Muted: Library row in the header (Search, Filters; the second row is in Filters)" : "Muted: Library row back (not the Library page, or Muted off)");
        }
        MutedPageChrome(page);
        ApplyWallPresentation(); // v1.61.3 this page's Carousel / Single poster (1.61.2: one switch for every page)
        UpdateQuickOpener(); // v1.61.3
    }

    /// <summary>The second row's controls that live in the Filters menu in this layout.</summary>
    private Button[] MutedMenuButtons => [TvStatusButton, TvCollectionButton, TvLibViewButton, TvLibSortButton];

    /// <summary>The compact strip and the caption beside its actions (on), or the regular strip (off).</summary>
    private void ApplyMutedStrip(bool on)
    {
        if (_wallClip is null || _wallTitle is null) return;
        if (!MtWallWanted(on)) MtApplyWall(false); // v1.69 muted TEST's caption gives the actions back before the Muted caption is rebuilt
        bool changed = on != _mutedWallApplied;
        _mutedWallApplied = on;
        if (on && WallPage != "Collections" && _wallShade is { Visibility: Visibility.Visible }) _wallShade.Visibility = Visibility.Collapsed; // Muted's own gradients carry the text (v1.74 not My Collections: two rows of labels)
        if (on) FitMutedCaptionWidth(); // v1.61.2 the title's room follows the screen
        double lane = on ? MutedCapH : WallCapH; // v1.61.2 two title lines, then the metadata line with Details / Play
        if (_wallBody!.RowDefinitions[1].Height.Value != lane && _wallCapLane!.Visibility == Visibility.Visible) _wallBody.RowDefinitions[1].Height = new GridLength(lane);
        if (_wallCapLane!.Height != lane) _wallCapLane.Height = lane;
        if (!changed) { MtApplyWall(on); return; } // v1.69
        _wallClip.LayoutTransform = on ? MutedWallScale : Transform.Identity;
        // v1.61.2 complete names: up to two lines (1.61.1: one line, cut at 560 units: "Sakura no Uta -To Danc..."), a step smaller
        // before anything is cut (TitleFit, never under 40)
        _wallTitle.FontSize = on ? 52 : 36;
        _wallTitle.LineHeight = on ? 58 : 42;
        _wallTitle.MaxHeight = on ? 118 : 84;
        _wallTitle.TextWrapping = TextWrapping.Wrap;
        _wallTitle.TextTrimming = TextTrimming.WordEllipsis;
        Controls.TitleFit.SetMinFontSize(_wallTitle, on ? 40 : 28);
        _wallLine!.FontSize = on ? 23 : 22;
        _wallLine.Margin = new Thickness(0, on ? 6 : 4, 0, 0);
        _wallLine.VerticalAlignment = VerticalAlignment.Center;
        if (!on) _wallText!.Width = WallCapW;
        // the mockup's order: Details, then Play. v1.61.2 they sit on the metadata line under the title (1.61.1: beside a one-line
        // title, which left the title half the width)
        _wallActions!.Children.Clear();
        // v1.73 Play (Resume) first, Details second in every theme (1.61.1–1.72 Muted: Details, Play); Left / Right follow this order
        _wallActions.Children.Add(_wallPlay); _wallActions.Children.Add(_wallDetails);
        var capRow = (StackPanel)_wallText!.Parent;
        _wallMeta ??= new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
        capRow.Children.Remove(_wallActions); _wallText.Children.Remove(_wallLine); _wallMeta.Children.Clear();
        if (on) { _wallMeta.Children.Add(_wallLine); _wallMeta.Children.Add(_wallActions); _wallText.Children.Add(_wallMeta); }
        else { _wallText.Children.Remove(_wallMeta); _wallText.Children.Add(_wallLine); capRow.Children.Add(_wallActions); }
        _wallActions.VerticalAlignment = on ? VerticalAlignment.Center : VerticalAlignment.Top;
        _wallActions.Margin = new Thickness(on ? 28 : 24, 0, 0, 0);
        if (on) _wallText.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 8, ShadowDepth = 0, Opacity = 0.7, Color = Color.FromRgb(0x05, 0x08, 0x10) };
        else _wallText.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 10, ShadowDepth = 0, Opacity = 0.85, Color = Color.FromRgb(0x08, 0x05, 0x06) };
        _wallCaption!.Background = on ? Brushes.Transparent : WallGlow;
        FitWallStrip();
        UpdateWallCaption();
        WallScrollTo(_wallIndex, animate: false);
        Log.Info(on ? $"Muted Wallpaper: compact strip ×{MutedWallK} at the lower left, caption with Details / Play" : "Muted Wallpaper: regular strip");
        MtApplyWall(on); // v1.69 muted TEST: caption at the lower left, strip at the lower right
    }

    private StackPanel? _wallMeta;
    private const double MutedCapH = 188;

    /// <summary>v1.61.2 the compact caption's width: most of the screen's left part (the title wraps there, not at 560 units).</summary>
    private void FitMutedCaptionWidth()
    {
        double host = _wallHost is { ActualWidth: > 0 } h ? h.ActualWidth : 1776;
        double w = Math.Round(Math.Clamp(host * 0.62, 560, 1240));
        if (Math.Abs(_wallText!.Width - w) > 0.5) _wallText.Width = w;
    }

    private Brush? _wallGlowBrush;
    private Brush WallGlow => _wallGlowBrush ??= new RadialGradientBrush(new GradientStopCollection
    {
        new(Color.FromArgb(0x58, 0x0C, 0x08, 0x0A), 0), new(Color.FromArgb(0x30, 0x0C, 0x08, 0x0A), 0.5), new(Color.FromArgb(0x10, 0x0C, 0x08, 0x0A), 0.8), new(Color.FromArgb(0x00, 0x0C, 0x08, 0x0A), 1),
    }) { RadiusX = 0.75, RadiusY = 0.95 };

    // ---------- Search and Filters ----------

    private void OpenMutedSearch(string how)
    {
        if (MutedUnderPage() == "Want" && !MutedCovered) { OpenMutedWantSearch(how); return; } // v1.61.2
        if (MutedUnderPage() == "Library" && !MutedCovered && how == "Search button") { OpenQuickSearch(TvHeadSearch, how); return; } // v1.62 Quick Search (Ctrl+F still filters the page)
        if (!MutedLibChrome) return;
        _mutedSearch = true;
        SyncMutedWall();
        TvRoot.UpdateLayout();
        FocusTvSearch();
        Log.Info($"Muted Wallpaper: search box opened ({how}); focus {PadNavigator.DescribeFocus(this)}");
        QueueTvHints();
    }

    /// <summary>Filters: the second row's choices in one menu. Each opens the same sheet as before (anchored on Filters, so closing it
    /// comes back here); Clear empties the search and the filters.</summary>
    private void OpenMutedFilters(string how, string? focusKey = null)
    {
        if (MutedUnderPage() is { } other && other != "Library" && !MutedCovered) { OpenMutedPageFilters(other, how); return; } // v1.61.2 the other pages
        if (!MutedLibChrome) return;
        var a = (FrameworkElement)TvHeadFilters;
        var rows = new List<SheetRow>
        {
            new(null, false, "Show", false, $"Status filter: {_vm.StatusFilterLabel}", () => OpenTvFilterSheet(a)) { Glyph = "", Note = _vm.StatusFilterLabel, Opens = true, Key = "status" },
            new(null, false, "Collection", false, "Collection", () => OpenTvCollectionsPage(_vm.ActiveCollectionId, "Filters menu")) { Glyph = "", Note = _vm.CollectionButtonLabel, Opens = true, Key = "collection" },
            new(null, false, "View", false, $"Library view: {PageView("Library")}", () => OpenPageViewSheet("Library", a)) { Glyph = "", Note = PageView("Library"), Opens = true, Key = "view" },
            new(null, false, "Sort", false, $"Sort library: {TvSort.Label(TvLibSortMode)}", () => OpenTvSortSheet(library: true, anchor: a)) { Glyph = "", Note = TvSort.Label(TvLibSortMode), Opens = true, Key = "sort" },
        };
        // any other control the toolbar has on this shelf (Game Shelf adds its own), so nothing becomes unreachable
        foreach (var b in TvFilterBar.Children.OfType<Button>().Where(b => !MutedMenuButtons.Contains(b) && !ReferenceEquals(b, TvClearFilterButton) && b.Visibility != Visibility.Collapsed))
        {
            var btn = b;
            rows.Add(new(null, false, AutomationProperties.GetName(btn), false, AutomationProperties.GetName(btn), () => PadNavigator.Activate(btn)) { Glyph = "", Key = btn.Tag as string });
        }
        if (!string.IsNullOrWhiteSpace(_vm.SearchText) || _vm.HasActiveFilter)
            rows.Add(new(null, false, "Clear search and filters", false, "Clear search and filters", () => { TvClearFilter_Click(a, new RoutedEventArgs()); _mutedSearch = false; SyncMutedWall(); }) { Glyph = "", Key = "clear" });
        string sub = $"{_tvLibrary.Count} of {(_vm.ActiveCollectionId is null ? _vm.Entries.Count : _tvLibrary.Count)} shown{(string.IsNullOrWhiteSpace(_vm.SearchText) ? "" : $" · search “{_vm.SearchText}”")}";
        OpenTvSheet("Filters", sub, rows, a, "muted filters", focusKey: focusKey ?? "status", width: TvMenuWidth);
        Log.Info($"Muted Wallpaper: Filters opened ({how}): status {_vm.StatusFilterLabel}, collection {_vm.CollectionButtonLabel}, view {PageView("Library")}, sort {TvLibSortMode}");
    }
}
