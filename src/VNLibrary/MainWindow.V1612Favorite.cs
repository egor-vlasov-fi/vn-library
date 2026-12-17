using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Input;
using VNLibrary.Core.Models;
using VNLibrary.Services;
using VNLibrary.ViewModels;

namespace VNLibrary;

/// <summary>
/// v1.61.2 the Favorite VN (Favorite Game) picker, redesigned from the centred stack of heavy buttons: a TV list on the left (one line per
/// work; the saved favorite has a small star and "Current favorite"; the focused row its own outline) and a floating preview on the right
/// (the real poster, the full title, a compact line of metadata and a short description) over soft local shading, not a card.
/// Moving focus only changes the preview. A / Enter / a click chooses (the profile background follows, as before); B / Esc leaves without
/// changing anything and returns to where the picker was opened. Clear Favorite stays at the end of the list.
/// </summary>
public partial class MainWindow
{
    private Grid? _fpRoot;
    private StackPanel? _fpList;
    private ScrollViewer? _fpScroll;
    private Image? _fpPoster;
    private Border? _fpPosterBox, _fpPosterBlank;
    private TextBlock? _fpTitle, _fpMeta, _fpDesc, _fpHead;
    private readonly List<(Button Row, string? Key, EntryViewModel? Vm)> _fpRows = new();
    private Action? _fpBack;
    private int _fpIndex = -1;

    private bool FavPickerOpen => _fpRoot is { Visibility: Visibility.Visible };

    private void EnsureFavPicker()
    {
        if (_fpRoot is not null || _profRoot is null) return;
        _fpRoot = new Grid { Visibility = Visibility.Collapsed };
        AutomationProperties.SetName(_fpRoot, "Favorite picker");
        // soft shading: darker behind the list, clear towards the preview (the profile backdrop stays visible)
        _fpRoot.Background = Frozen(new LinearGradientBrush(new GradientStopCollection
        {
            new(Color.FromArgb(0xF0, 0x0C, 0x11, 0x1D), 0), new(Color.FromArgb(0xE4, 0x0C, 0x11, 0x1D), 0.42), new(Color.FromArgb(0xC4, 0x0C, 0x11, 0x1D), 1),
        }, 0));
        _fpRoot.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(720) });
        _fpRoot.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var left = new Grid { Margin = new Thickness(72, 64, 24, 72) };
        left.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        left.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _fpHead = new TextBlock { FontFamily = (FontFamily)FindResource("SerifDisplayFont"), FontWeight = FontWeights.SemiBold, FontSize = 44, Margin = new Thickness(18, 0, 0, 22) };
        _fpHead.SetResourceReference(TextBlock.ForegroundProperty, "T_FFF8F1EC");
        left.Children.Add(_fpHead);
        _fpList = new StackPanel();
        _fpScroll = new ScrollViewer { Content = _fpList, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Padding = new Thickness(6) };
        Grid.SetRow(_fpScroll, 1); left.Children.Add(_fpScroll);
        _fpRoot.Children.Add(left);

        // the floating preview: poster, full title, one line of metadata, a short description
        var prev = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(56, 40, 72, 40), MaxWidth = 760 };
        _fpPoster = new Image { Stretch = Stretch.UniformToFill };
        RenderOptions.SetBitmapScalingMode(_fpPoster, BitmapScalingMode.HighQuality);
        var blankText = new TextBlock { Text = "No poster", FontSize = 22, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        blankText.SetResourceReference(TextBlock.ForegroundProperty, "T_FFEADFD9");
        _fpPosterBlank = new Border { Background = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)), Child = blankText, Visibility = Visibility.Collapsed };
        var pg = new Grid(); pg.Children.Add(_fpPosterBlank); pg.Children.Add(_fpPoster);
        _fpPosterBox = new Border { Width = 300, Height = 450, CornerRadius = new CornerRadius(14), Child = pg, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 26),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 30, ShadowDepth = 6, Opacity = 0.55, Color = Colors.Black } };
        _fpPosterBox.Clip = new RectangleGeometry(new Rect(0, 0, 300, 450), 14, 14);
        prev.Children.Add(_fpPosterBox);
        _fpTitle = new TextBlock { FontFamily = (FontFamily)FindResource("SerifDisplayFont"), FontWeight = FontWeights.SemiBold, FontSize = 44, LineHeight = 50, LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.WordEllipsis, MaxHeight = 102 };
        _fpTitle.SetResourceReference(TextBlock.ForegroundProperty, "T_FFF8F1EC");
        Controls.TitleFit.SetMinFontSize(_fpTitle, 32);
        AutomationProperties.SetName(_fpTitle, "Favorite preview title");
        _fpMeta = new TextBlock { FontSize = 22, Margin = new Thickness(0, 10, 0, 0), TextWrapping = TextWrapping.Wrap };
        _fpMeta.SetResourceReference(TextBlock.ForegroundProperty, "AccentHoverBrush");
        _fpDesc = new TextBlock { FontSize = 21, LineHeight = 31, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, Margin = new Thickness(0, 16, 0, 0), TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.WordEllipsis, MaxHeight = 31 * 5 };
        _fpDesc.SetResourceReference(TextBlock.ForegroundProperty, "T_FFEADFD9");
        prev.Children.Add(_fpTitle); prev.Children.Add(_fpMeta); prev.Children.Add(_fpDesc);
        foreach (var t in new[] { _fpTitle, _fpMeta, _fpDesc }) t.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 12, ShadowDepth = 0, Opacity = 0.8, Color = Color.FromRgb(0x05, 0x08, 0x10) };
        // local shading behind the preview text only (no card edge)
        var shade = new Border { Margin = new Thickness(0), IsHitTestVisible = false,
            Background = Frozen(new RadialGradientBrush(new GradientStopCollection { new(Color.FromArgb(0x80, 0x0C, 0x11, 0x1D), 0), new(Color.FromArgb(0x00, 0x0C, 0x11, 0x1D), 1) }) { RadiusX = 0.6, RadiusY = 0.7, Center = new Point(0.35, 0.55), GradientOrigin = new Point(0.35, 0.55) }) };
        Grid.SetColumn(shade, 1); Grid.SetColumn(prev, 1);
        _fpRoot.Children.Add(shade); _fpRoot.Children.Add(prev);
        AutomationProperties.SetName(prev, "Favorite preview");
        Panel.SetZIndex(_fpRoot, 50);
        _profRoot.Children.Add(_fpRoot);
        // while the picker is open it keeps focus: a deferred restore from the sheet it was opened from (or a click on the page behind)
        // never leaves focus under it
        AddHandler(GotFocusEvent, new RoutedEventHandler((_, e) =>
        {
            if (!FavPickerOpen || _fpIndex < 0 || e.OriginalSource is not DependencyObject d || _fpRoot.IsAncestorOf(d)) return;
            Dispatcher.BeginInvoke(() => { if (FavPickerOpen && _fpIndex >= 0 && _fpIndex < _fpRows.Count) PadNavigator.SetFocus(_fpRows[_fpIndex].Row); }, DispatcherPriority.Input);
        }), true);
    }

    /// <summary>Opens the picker (Edit profile › Favorite VN, or the empty favorite tile). <paramref name="back"/>: where B returns.</summary>
    private void OpenFavoritePicker(Action? back)
    {
        EnsureFavPicker();
        if (_fpRoot is null) { return; }
        _fpBack = back;
        var current = ProfileFavoriteKey;
        var works = _vm.Entries.GroupBy(e => ProfileStats.WorkKey(e.Model), StringComparer.OrdinalIgnoreCase)
            .Select(g => (Key: g.Key, Vm: g.OrderBy(e => e.Model.IsDemo).ThenByDescending(e => e.EffectiveLastPlayedUtc ?? DateTime.MinValue).First()))
            .OrderByDescending(w => w.Vm.EffectiveLastPlayedUtc ?? w.Vm.Model.AddedUtc).Take(80).ToList();
        _fpHead!.Text = FavoriteLabel;
        _fpList!.Children.Clear(); _fpRows.Clear();
        int focusAt = 0;
        foreach (var (key, vm) in works.Select(w => (w.Key, w.Vm)))
        {
            bool cur = string.Equals(key, current, StringComparison.OrdinalIgnoreCase);
            if (cur) focusAt = _fpRows.Count;
            AddFavRow(vm.Title, cur ? "Current favorite" : null, cur ? "" : null, key, vm, $"{FavoriteLabel}: {vm.Title}{(cur ? ", current favorite" : "")}");
        }
        if (works.Count == 0) AddFavRow("Your library is empty", null, null, null, null, "No titles").IsEnabled = false;
        if (!string.IsNullOrWhiteSpace(current)) AddFavRow($"Clear {FavoriteLabel}", null, "", "clear", null, $"Clear {FavoriteLabel}");
        _fpRoot.Visibility = Visibility.Visible;
        _fpIndex = -1;
        _fpRoot.UpdateLayout();
        FavFocus(Math.Clamp(focusAt, 0, Math.Max(0, _fpRows.Count - 1)), "opened");
        Log.Info($"My Profile: {FavoriteLabel} picker opened ({works.Count} works, current {(current is null ? "none" : $"'{works.FirstOrDefault(w => string.Equals(w.Key, current, StringComparison.OrdinalIgnoreCase)).Vm?.Title}'")})");
        QueueTvHints();
    }

    private Button AddFavRow(string text, string? note, string? glyph, string? key, EntryViewModel? vm, string spoken)
    {
        var g = new Grid { Margin = new Thickness(18, 0, 18, 0) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        if (glyph is not null)
        {
            var ic = new TextBlock { Style = (Style)FindResource("Icon"), Text = glyph, FontSize = 20, VerticalAlignment = VerticalAlignment.Center };
            ic.SetResourceReference(TextBlock.ForegroundProperty, note is null ? "MutedBrush" : "AccentHoverBrush");
            g.Children.Add(ic);
        }
        var t = new TextBlock { Text = text, FontSize = 25, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        Grid.SetColumn(t, 1); g.Children.Add(t);
        if (note is not null)
        {
            var n = new TextBlock { Text = note, FontSize = 18, Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            n.SetResourceReference(TextBlock.ForegroundProperty, "AccentHoverBrush");
            Grid.SetColumn(n, 2); g.Children.Add(n);
        }
        var b = new Button { Style = (Style)FindResource("TvSheetRow"), Content = g, Height = 64, Margin = new Thickness(0, 0, 0, 6), Tag = key == "clear" ? "fpclear" : "fprow", HorizontalContentAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(b, spoken);
        if (note is not null) AutomationProperties.SetItemStatus(b, "current favorite");
        int index = _fpRows.Count;
        b.Click += (_, _) => FavChoose(index, "click");
        b.GotFocus += (_, _) => FavFocus(index, "focus", move: false);
        _fpRows.Add((b, key, vm));
        _fpList!.Children.Add(b);
        return b;
    }

    private void FavFocus(int i, string how, bool move = true)
    {
        if (i < 0 || i >= _fpRows.Count) return;
        var (row, key, vm) = _fpRows[i];
        if (move && !ReferenceEquals(PadNavigator.FocusOf(this), row)) PadNavigator.SetFocus(row);
        row.BringIntoView();
        if (i == _fpIndex) return;
        _fpIndex = i;
        // the preview follows focus (nothing is chosen until A / Enter / a click)
        if (vm is null)
        {
            _fpTitle!.Text = key == "clear" ? $"No {FavoriteLabel}" : "";
            _fpMeta!.Text = key == "clear" ? "Your profile shows no favorite" : "";
            _fpDesc!.Text = ""; _fpPoster!.Source = null; _fpPosterBlank!.Visibility = Visibility.Visible; _fpPosterBox!.Visibility = key == "clear" ? Visibility.Collapsed : Visibility.Visible;
            return;
        }
        _fpPosterBox!.Visibility = Visibility.Visible;
        bool blank = vm.Cover is null || !vm.HasRealCover;
        _fpPoster!.Source = blank ? null : vm.Cover;
        _fpPosterBlank!.Visibility = blank ? Visibility.Visible : Visibility.Collapsed;
        _fpTitle!.Text = vm.Title;
        var meta = new List<string>();
        if (vm.Released is { Length: >= 4 } rel) meta.Add(rel[..4]);
        if (vm.HasStatus) meta.Add(vm.StatusText);
        if (vm.CoverPlayDisplayText is { Length: > 0 } play) meta.Add(play);
        if (vm.Model.IsDemo) meta.Add("Demo");
        _fpMeta!.Text = string.Join("  ·  ", meta);
        string d = vm.Description.Trim();
        _fpDesc!.Text = d.Length == 0 ? "No description saved for this title." : Shorten(d, 360);
        _fpDesc.FontStyle = d.Length == 0 ? FontStyles.Italic : FontStyles.Normal;
        if (how != "opened") Cue(UiCue.Navigate, "favorite picker");
        if (DebugHooks) Log.Info($"My Profile: favorite picker focus {i + 1} of {_fpRows.Count} '{vm.Title}' ({how}); preview only");
    }

    private void FavChoose(int i, string how)
    {
        if (i < 0 || i >= _fpRows.Count) return;
        var (_, key, vm) = _fpRows[i];
        if (key is null) return;
        CloseFavPicker();
        Log.Info($"My Profile: favorite picker chose {(key == "clear" ? "Clear" : $"'{vm?.Title}'")} ({how})");
        if (key == "clear") SetProfileFavorite(null, null); else SetProfileFavorite(key, vm!.Title);
        Cue(UiCue.Confirm, "favorite chosen");
    }

    private void CloseFavPicker()
    {
        if (_fpRoot is null) return;
        _fpRoot.Visibility = Visibility.Collapsed;
        _fpPoster!.Source = null;
        _fpIndex = -1;
    }

    /// <summary>B / Esc: nothing changes; back where it was opened (Edit profile's Favorite row, or the favorite tile).</summary>
    private void CancelFavPicker(string how)
    {
        CloseFavPicker();
        Log.Info($"My Profile: favorite picker closed ({how}); {FavoriteLabel} unchanged ({ProfileFavoriteKey ?? "none"})");
        Cue(UiCue.Back, "favorite picker");
        if (_fpBack is { } b) b(); else Dispatcher.BeginInvoke(() => { FocusProfile("fav"); QueueTvHints(); }, DispatcherPriority.Loaded);
    }

    /// <summary>The controller while the picker is open (it owns every command).</summary>
    private bool FavPickerPad(NavCommand cmd)
    {
        if (!FavPickerOpen) return false;
        switch (cmd)
        {
            case NavCommand.Up: FavFocus(Math.Max(0, _fpIndex - 1), "Up"); break;
            case NavCommand.Down: FavFocus(Math.Min(_fpRows.Count - 1, _fpIndex + 1), "Down"); break;
            case NavCommand.Accept: FavChoose(_fpIndex, "A"); break;
            case NavCommand.Back: CancelFavPicker("B"); break;
        }
        QueueTvHints();
        return true;
    }

    private bool FavPickerKey(KeyEventArgs e)
    {
        if (!FavPickerOpen) return false;
        switch (e.Key)
        {
            case Key.Up: FavPickerPad(NavCommand.Up); break;
            case Key.Down: FavPickerPad(NavCommand.Down); break;
            case Key.Enter or Key.Space: FavPickerPad(NavCommand.Accept); break;
            case Key.Escape or Key.Back: FavPickerPad(NavCommand.Back); break;
            case Key.PageDown: FavFocus(Math.Min(_fpRows.Count - 1, _fpIndex + 6), "PageDown"); break;
            case Key.PageUp: FavFocus(Math.Max(0, _fpIndex - 6), "PageUp"); break;
            default: return false;
        }
        e.Handled = true;
        return true;
    }
}
