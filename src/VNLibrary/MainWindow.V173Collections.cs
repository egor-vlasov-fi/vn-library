using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using VNLibrary.Core;
using VNLibrary.Core.Input;
using VNLibrary.Core.Models;
using VNLibrary.Services;
using VNLibrary.ViewModels;

namespace VNLibrary;

/// <summary>
/// v1.73 TV Mode › My Collections (Wallpaper view):
/// <list type="bullet">
/// <item><b>Tiles</b>: All games keeps its mosaic; the built-in automatic collections (On this PC, Favorites, Reading…) show their own
/// large icon, so two of them holding the same title never look alike; a manual (or own smart) collection shows its one cover, or a
/// mosaic of up to four different covers (never a repeat), or a plain "Empty" tile.</item>
/// <item><b>Captions below the tile</b> (<c>TvColWallCard</c>): name and count in a fixed 70-unit row, outside the focus outline; the rule
/// text moved off the tile (the heading under the strip keeps it, and the full name).</item>
/// <item><b>Member row</b>: a compact row of the selected collection's covers under the heading; it follows the selection. Down from a
/// tile goes into it and Up returns to that tile; A / Y / X on a cover are the title's own actions (play, Details, game menu). An empty
/// collection says so and Down stays on the tile.</item>
/// </list>
/// </summary>
public partial class MainWindow
{
    private const double ColTileW = 176, ColTileH = 250, ColCapRowH = 70, ColMemberW = 104, ColMemberH = 156, ColMemberGap = 16;
    private const int ColMembersMax = 24;

    private Border? _colMembersHost;
    private ScrollViewer? _colMembersScroll;
    private StackPanel? _colMembersRow;
    private TextBlock? _colMembersEmpty;
    private Guid? _colMembersFor;
    private bool _colMembersBuilt;
    private readonly Dictionary<string, int> _colMemberLast = new();

    /// <summary>The picture part of a collection tile (TV and Desktop share it).</summary>
    private UIElement ColTileArt(CollectionTile t, bool tv)
    {
        bool automatic = t.BuiltIn && t.Id is not null; // All games (Id null) keeps its mosaic
        if (automatic) return ColIconArt(t.Glyph ?? "", tv);
        if (t.Games.Count == 0)
        {
            var empty = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            empty.Children.Add(new TextBlock { Text = "", FontFamily = (FontFamily)FindResource("IconFont"), FontSize = tv ? 46 : 32, Foreground = (Brush)FindResource("MutedBrush"), HorizontalAlignment = HorizontalAlignment.Center, Opacity = 0.8 });
            empty.Children.Add(new TextBlock { Text = "Empty", FontSize = tv ? 19 : 13, Margin = new Thickness(0, 10, 0, 0), Foreground = (Brush)FindResource("MutedBrush"), HorizontalAlignment = HorizontalAlignment.Center });
            return new Border { Background = (Brush)FindResource("T_B30E0A0B"), BorderBrush = new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(0), Child = empty };
        }
        // distinct covers only (a title listed twice, or two editions sharing one picture file, never fills two cells)
        var distinct = t.Games.GroupBy(g => g.Model.EffectiveCoverFile ?? g.Id.ToString()).Select(gr => gr.First()).ToList();
        return BuildMosaic(distinct, tv);
    }

    /// <summary>An automatic collection: its own symbol, large, on the theme's raised surface with a soft accent wash.</summary>
    private UIElement ColIconArt(string glyph, bool tv)
    {
        var accent = (FindResource("AccentBrush") as SolidColorBrush)?.Color ?? Color.FromRgb(0x8F, 0xB8, 0xE8);
        var wash = new LinearGradientBrush(Color.FromArgb(0x40, accent.R, accent.G, accent.B), Color.FromArgb(0x08, accent.R, accent.G, accent.B), 90);
        var icon = new TextBlock { Text = glyph, FontFamily = (FontFamily)FindResource("IconFont"), FontSize = tv ? 78 : 44, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        icon.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
        return new Grid { Background = (Brush)FindResource("T_B30E0A0B"), Children = { new Border { Background = wash }, icon } };
    }

    /// <summary>A Wallpaper-view collection card: the tile (rounded, clipped) over its caption row.</summary>
    private UIElement ColWallFace(CollectionTile t)
    {
        var face = new Grid();
        face.RowDefinitions.Add(new RowDefinition());
        face.RowDefinitions.Add(new RowDefinition { Height = new GridLength(ColCapRowH) });
        var tile = new Grid();
        tile.Children.Add(ColTileArt(t, tv: true));
        if (t.Glyph is { } glyph && !t.BuiltIn) tile.Children.Add(ColBadge(glyph, HorizontalAlignment.Right, (Brush)FindResource("AccentBrush"))); // own smart collection
        if (t.Pinned) tile.Children.Add(ColBadge("", HorizontalAlignment.Left, Brushes.White));
        var clip = new Border { Child = tile, CornerRadius = new CornerRadius(9) };
        Controls.RoundClip.SetRadius(clip, 9);
        face.Children.Add(clip);
        var name = new TextBlock { Text = t.Name, FontSize = 22, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap };
        name.SetResourceReference(TextBlock.ForegroundProperty, "T_FFF8F1EC");
        var count = new TextBlock { Text = CollectionMosaic.CountText(t.Count), FontSize = 18, Margin = new Thickness(0, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, Opacity = 0.85 };
        count.SetResourceReference(TextBlock.ForegroundProperty, "T_FFEADFD9");
        var cap = new StackPanel { Margin = new Thickness(2, 10, 2, 0), Children = { name, count } };
        cap.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 8, ShadowDepth = 0, Opacity = 0.8, Color = Color.FromRgb(0x05, 0x08, 0x10) };
        Grid.SetRow(cap, 1);
        face.Children.Add(cap);
        return face;
    }

    private Border ColBadge(string glyph, HorizontalAlignment side, Brush fg) => new()
    {
        HorizontalAlignment = side, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(10), Width = 36, Height = 36, CornerRadius = new CornerRadius(18),
        Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x10, 0x0C, 0x0E)), BorderBrush = new SolidColorBrush(Color.FromArgb(0xB3, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1.5),
        Child = new TextBlock { Text = glyph, FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 16, Foreground = fg, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
    };

    // ---------- the member row ----------

    private void EnsureColMembers()
    {
        if (_colMembersBuilt || _wallBody is null) return;
        _colMembersBuilt = true;
        _wallBody.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _colMembersRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(14) }; // the outline's room (ring 8 + 4)
        AutomationProperties.SetName(_colMembersRow, "Collection titles");
        _colMembersScroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, CanContentScroll = false, Content = _colMembersRow };
        _colMembersEmpty = new TextBlock { FontSize = 22, Margin = new Thickness(16, 18, 0, 18), TextWrapping = TextWrapping.Wrap, MaxWidth = 900, Visibility = Visibility.Collapsed };
        _colMembersEmpty.SetResourceReference(TextBlock.ForegroundProperty, "T_FFEADFD9");
        _colMembersEmpty.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 8, ShadowDepth = 0, Opacity = 0.8, Color = Color.FromRgb(0x05, 0x08, 0x10) };
        _colMembersHost = new Border { HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Collapsed, Child = new Grid { Children = { _colMembersScroll, _colMembersEmpty } }, Tag = "colmembers" };
        AutomationProperties.SetName(_colMembersHost, "Collection titles row");
        Grid.SetRow(_colMembersHost, 2);
        _wallBody.Children.Add(_colMembersHost);
    }

    /// <summary>Shows (or hides) the member row for the page and the selected tile. Cheap when nothing changed.</summary>
    private void SyncColMembers(bool force = false)
    {
        bool on = _tv && WallPage == "Collections" && _wallHost is { Visibility: Visibility.Visible } && _wallItems.Count > 0;
        // the page's soft bottom fade reaches up past the tiles' captions here (two rows); the other pages keep the 1.57 height
        if (_wallShade is not null) { double h = WallPH + 44 + WallCapH + 200 + (on ? ColCapRowH + ColMemberH + 160 : 0); if (Math.Abs(_wallShade.Height - h) > 0.5) _wallShade.Height = h; }
        if (!on) { if (_colMembersHost is { Visibility: Visibility.Visible }) _colMembersHost.Visibility = Visibility.Collapsed; return; }
        EnsureColMembers();
        _colMembersHost!.Visibility = Visibility.Visible;
        _colMembersHost.LayoutTransform = _mutedWallApplied ? MutedWallScale : Transform.Identity;
        _colMembersHost.MaxWidth = Math.Max(400, (_wallHost!.ActualWidth > 0 ? _wallHost.ActualWidth : 1600) / (_mutedWallApplied ? MutedWallK : 1) - 40);
        if (WallSelectedData is not CollectionTile t) return;
        var key = t.Id ?? Guid.Empty;
        string sig = $"{key}:{t.Count}:{string.Join(",", t.Games.Take(ColMembersMax).Select(g => g.Id.ToString("N")[..6]))}";
        if (!force && _colMembersFor == key && (string?)_colMembersRow!.Tag == sig) return;
        bool hadFocus = _colMembersRow!.IsKeyboardFocusWithin;
        _colMembersFor = key; _colMembersRow.Tag = sig;
        _colMembersRow.Children.Clear();
        foreach (var g in t.Games.Take(ColMembersMax))
        {
            var b = new Button { Style = (Style)FindResource("TvRailCard"), Tag = "colmember", DataContext = g, Width = ColMemberW, Height = ColMemberH, Margin = new Thickness(0, 0, ColMemberGap, 0),
                Content = WallCoverFace(nameof(EntryViewModel.Cover), nameof(EntryViewModel.Title), entryBadges: false) };
            AutomationProperties.SetName(b, $"{g.Title} (in {t.Name})");
            b.Click += (_, _) => { PadNavigator.SetFocus(b); TvCoverAccept(g, b); };
            b.GotFocus += (_, _) => { b.BringIntoView(); _colMemberLast[key.ToString()] = _colMembersRow.Children.IndexOf(b); };
            _colMembersRow.Children.Add(b);
        }
        bool empty = t.Games.Count == 0;
        _colMembersScroll!.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        _colMembersEmpty!.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        _colMembersEmpty.Text = t.BuiltIn && t.Id is not null
            ? "Nothing here right now. Titles appear on their own when they match."
            : "This collection is empty. Add a title from its menu (X › Collections).";
        _colMembersScroll.ScrollToHorizontalOffset(0);
        Log.Info($"My Collections: '{t.Name}' member row {(empty ? "empty" : $"{_colMembersRow.Children.Count} cover(s)")}{(t.Games.Count > ColMembersMax ? $" of {t.Games.Count}" : "")}");
        if (hadFocus) FocusWall(null, "member row rebuilt");
    }

    private bool InColMembers(FrameworkElement? f) => f is not null && _colMembersRow is not null && _colMembersHost is { IsVisible: true } && _colMembersRow.IsAncestorOf(f);

    private List<Button> ColMemberButtons() => _colMembersRow?.Children.OfType<Button>().Where(b => b.IsVisible).ToList() ?? [];

    /// <summary>Down from a collection tile: its member row (the cover visited last in this collection, else the first).</summary>
    private bool ColMembersDown()
    {
        SyncColMembers();
        var list = ColMemberButtons();
        if (list.Count == 0) { Log.Info("My Collections: Down on an empty collection: focus stays on the tile"); return true; }
        int at = _colMembersFor is Guid k && _colMemberLast.TryGetValue(k.ToString(), out var i) ? Math.Clamp(i, 0, list.Count - 1) : 0;
        PadNavigator.SetFocus(list[at]); OnTvFocus(list[at]);
        Cue(UiCue.Navigate, "collection titles");
        Log.Info($"My Collections: Down → member {at + 1} of {list.Count} ({PadNavigator.DescribeFocus(this)})");
        return true;
    }

    private bool ColMembersPad(FrameworkElement f, NavCommand cmd)
    {
        var list = ColMemberButtons();
        int at = list.IndexOf((Button)f);
        switch (cmd)
        {
            case NavCommand.Left or NavCommand.Right:
                int to = at + (cmd == NavCommand.Right ? 1 : -1);
                if (to >= 0 && to < list.Count) { PadNavigator.SetFocus(list[to]); OnTvFocus(list[to]); Cue(UiCue.Navigate, "collection titles"); }
                return true;
            case NavCommand.Up:
            case NavCommand.Back:
                FocusWall(null, cmd == NavCommand.Up ? "Up from the collection's titles" : "B from the collection's titles");
                Log.Info($"My Collections: {cmd} → {PadNavigator.DescribeFocus(this)}");
                return true;
            case NavCommand.Down: return true;
            case NavCommand.Accept: if (f.DataContext is EntryViewModel a) TvCoverAccept(a, f); return true;
            case NavCommand.Details: if (f.DataContext is EntryViewModel d) OpenTvDetails(d, "colmember", "Y on a collection's title"); return true;
            case NavCommand.Menu: OpenTvGameMenu(f); return true;
        }
        return false;
    }

    /// <summary>Back from Details / the game menu opened on a member cover: that cover again (else its tile).</summary>
    private bool ColMemberRestore(EntryViewModel? vm)
    {
        if (WallPage != "Collections") return false;
        SyncColMembers();
        var b = ColMemberButtons().FirstOrDefault(x => ReferenceEquals(x.DataContext, vm) || x.DataContext is EntryViewModel e && e.Id == vm?.Id);
        if (b is null) return FocusWall(null, "restore (member gone)");
        TvRoot.UpdateLayout(); PadNavigator.SetFocus(b); OnTvFocus(b);
        return true;
    }

    private string DescribeColPage()
    {
        var t = WallSelectedData as CollectionTile;
        var members = ColMemberButtons();
        string Rect(FrameworkElement? e) { if (e is null || !e.IsVisible) return "-"; var r = e.TransformToAncestor(this).TransformBounds(new Rect(0, 0, e.ActualWidth, e.ActualHeight)); return $"{r.X:0},{r.Y:0},{r.Width:0},{r.Height:0}"; }
        return $"tile '{t?.Name}' ({t?.Count}) members [{string.Join(", ", members.Select(m => (m.DataContext as EntryViewModel)?.Title))}] empty '{(_colMembersEmpty?.IsVisible == true ? _colMembersEmpty.Text : "")}'; " +
               $"strip {Rect(_wallClip)} heading {Rect(_wallCaption)} members {Rect(_colMembersHost)} window {ActualWidth:0}x{ActualHeight:0}";
    }
}
