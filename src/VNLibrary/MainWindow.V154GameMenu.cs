using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Input;
using VNLibrary.Core.Games;
using VNLibrary.Core.Models;
using VNLibrary.Core.Saves;
using VNLibrary.Services;
using VNLibrary.ViewModels;
using VNLibrary.Views;

namespace VNLibrary;

/// <summary>
/// v1.54 the TV Game menu (X on a title, More actions in the launch menu and in Game Shelf Details): one two-column panel instead of
/// nested sheets. The header has the title and its real poster; the sections stay listed on the left (Artwork, Wallpaper rotation,
/// Organization, Notes &amp; bookmarks, Game settings) and the selected section's controls are on the right, usable in place: the
/// rotation's pictures, Effect / Change every / Order as ‹ value › rows, Change on poster focus as a switch, status, Play Next,
/// collections and tags as toggles, the note and bookmarks. Search, crop editing and other full-screen flows open from here and come
/// back to the same section and control; B from the controls goes to the sections, B there closes the menu and focus goes back to
/// the title. Before (v1.22–v1.53), changing a rotation effect took Game menu → Artwork &amp; more → Wallpaper rotation → Edit set →
/// Effect.
/// <para>Controller: Up / Down move; Right or A enters the controls; Left leaves them (on a ‹ value › row Left / Right change the
/// value, so B or LB / RB are the way out there); LB / RB switch sections from anywhere. Keyboard: arrows, Enter, Esc, Ctrl+Tab /
/// Ctrl+Shift+Tab. Mouse: click a section or a control; the ‹ › halves of a value row step it; a click outside closes.</para>
/// </summary>
public partial class MainWindow
{
    private enum GmSec { Artwork, Rotation, Organization, Notes, Settings }
    private static readonly GmSec[] GmOrder = [GmSec.Artwork, GmSec.Rotation, GmSec.Organization, GmSec.Notes, GmSec.Settings];
    private string GmName(GmSec s) => s switch
    {
        GmSec.Artwork => "Artwork", GmSec.Rotation => "Wallpaper rotation", GmSec.Organization => "Organization",
        GmSec.Notes => GamesActive ? "Notes" : "Notes & bookmarks", _ => "Game settings",
    };

    private sealed class GmCtx
    {
        public required EntryViewModel Vm;
        public required FrameworkElement Anchor;
        public required string Part;
        public Guid? RowId;
        public required Action Restore;
        /// <summary>B on the sections goes here instead of closing (opened from the launch menu's More actions).</summary>
        public Action? Parent;
        /// <summary>Opened from Game Shelf Details (More actions): its catalog actions are offered too.</summary>
        public bool FromGsDetails;
    }

    private Grid? _gm;
    private Border? _gmCard;
    private Image? _gmPoster;
    private TextBlock? _gmTitle, _gmSub;
    private StackPanel? _gmSide, _gmBody, _gmHints;
    private ScrollViewer? _gmScroll;
    private GmCtx? _gmCtx;
    private GmSec _gmSec = GmSec.Artwork;
    private readonly Dictionary<string, Button> _gmControls = new();
    private readonly Dictionary<Button, Action<int>> _gmValues = new();
    private readonly Dictionary<GmSec, string> _gmLastKey = new();
    private bool GameMenuOpen => _gm is { Visibility: Visibility.Visible };
    private static Style? _gmSideStyle, _gmRowStyle;

    private static readonly Dictionary<string, GmSec> GmKeySection = new()
    {
        ["artwork"] = GmSec.Artwork, ["findbg"] = GmSec.Artwork, ["autobg"] = GmSec.Artwork, ["findposter"] = GmSec.Artwork, ["editposter"] = GmSec.Artwork, ["editwp"] = GmSec.Artwork,
        ["myart"] = GmSec.Artwork, ["savecur"] = GmSec.Artwork, ["more"] = GmSec.Artwork, ["refreshart"] = GmSec.Artwork,
        ["rotation"] = GmSec.Rotation, ["changeset"] = GmSec.Rotation, ["addwp"] = GmSec.Rotation, ["effect"] = GmSec.Rotation, ["timer"] = GmSec.Rotation,
        ["open"] = GmSec.Rotation, ["order"] = GmSec.Rotation, ["editset"] = GmSec.Rotation, ["unassign"] = GmSec.Rotation, ["newset"] = GmSec.Rotation,
        ["status"] = GmSec.Organization, ["collections"] = GmSec.Organization, ["tags"] = GmSec.Organization, ["playnext"] = GmSec.Organization,
        ["pin"] = GmSec.Organization, ["fav"] = GmSec.Organization, ["newcol"] = GmSec.Organization, ["newtag"] = GmSec.Organization, ["managetags"] = GmSec.Organization,
        ["note"] = GmSec.Notes, ["bookmarks"] = GmSec.Notes, ["addmark"] = GmSec.Notes,
        ["play"] = GmSec.Settings, ["details"] = GmSec.Settings, ["edit"] = GmSec.Settings, ["save"] = GmSec.Settings, ["controller"] = GmSec.Settings,
        ["demo"] = GmSec.Settings, ["match"] = GmSec.Settings, ["gsremove"] = GmSec.Settings, ["morelike"] = GmSec.Settings, ["vndb"] = GmSec.Settings,
        ["share"] = GmSec.Settings, ["shots"] = GmSec.Settings, ["tech"] = GmSec.Settings, ["refresh"] = GmSec.Settings, ["want"] = GmSec.Settings, ["igdb"] = GmSec.Settings,
    };

    /// <summary>The section an old menu key (or a control key of this menu) belongs to.</summary>
    private static GmSec? GmSectionOf(string? key)
    {
        if (key is null) return null;
        if (GmKeySection.TryGetValue(key, out var s)) return s;
        if (key.StartsWith("col:") || key.StartsWith("tag:") || key.StartsWith('q')) return GmSec.Organization;
        if (key.StartsWith("mark:")) return GmSec.Notes;
        if (key.StartsWith("thumb:")) return GmSec.Rotation;
        return null;
    }

    // ---------- open / close ----------

    /// <summary>Opens (or reopens, after a sub-flow) the Game menu for <paramref name="vm"/>.</summary>
    private void OpenGameMenu(EntryViewModel vm, FrameworkElement anchor, string part, Guid? rowId, string? focusKey = null, GmSec? section = null, bool? focusBody = null, bool fromGsDetails = false, bool resume = false)
    {
        bool reopen = resume && _gmCtx is { } old && old.Vm.Id == vm.Id; // only a sub-flow's way back keeps where B goes (a fresh X never reuses it)
        var parent = reopen ? _gmCtx!.Parent : _tvGameMenuParent;
        bool gsd = fromGsDetails || (reopen && _gmCtx!.FromGsDetails);
        _tvGameMenuParent = null;
        Action restore = gsd ? () => Dispatcher.BeginInvoke(() => { if (GsDetailsOpen) { _gdFocusKey = "gda-more"; RenderGsDetails(); FocusGdAction("gda-more"); } }, DispatcherPriority.Loaded) : TvGameRestore(vm, part, rowId);
        _gmCtx = new GmCtx { Vm = vm, Anchor = anchor, Part = part, RowId = rowId, Restore = restore, Parent = parent, FromGsDetails = gsd };
        if (TvSheetOpen) CloseTvSheet("game menu", null);
        EnsureGameMenu();
        _gmSec = section ?? GmSectionOf(focusKey) ?? _gmSec;
        _gmPoster!.DataContext = vm;
        _gmTitle!.Text = vm.Title;
        _gmTitle.ToolTip = vm.Title;
        _gmTitle.FontSize = vm.Title.Length > 34 ? 36 : 44;
        _gmSub!.Text = vm.Edition is { Length: > 0 } ed ? $"Game menu  ·  {ed}" : "Game menu";
        FitGameMenu();
        bool wasOpen = GameMenuOpen;
        _gm!.Visibility = Visibility.Visible;
        if (!wasOpen && !reopen) Cue(UiCue.Confirm, "game menu opened");
        GmRenderSide();
        GmRenderBody(focusKey);
        bool body = focusBody ?? focusKey is not null;
        _gm.UpdateLayout();
        if (body && GmFocusControl(focusKey)) { }
        else GmFocusSide();
        Log.Info($"Game menu: '{vm.Title}' ({part}{(gsd ? ", Game Shelf Details" : "")}) on {GmName(_gmSec)} → {PadNavigator.DescribeFocus(this)}");
        QueueTvHints();
    }

    /// <summary>Hides the menu for a sub-flow (it is opened again on its way back); no restore.</summary>
    private void HideGameMenu(string why)
    {
        if (!GameMenuOpen) return;
        _gm!.Visibility = Visibility.Collapsed;
        Log.Info($"Game menu: hidden for {why}");
    }

    /// <summary>B on the sections, a click outside or Esc there: closed, focus back on the title (or the launch menu).</summary>
    private void CloseGameMenu(string how)
    {
        if (_gm is null || _gmCtx is not { } ctx) return;
        _gm.Visibility = Visibility.Collapsed;
        _gmCtx = null;
        Log.Info($"Game menu: closed ({how})");
        Cue(UiCue.Back, "game menu closed");
        if (ctx.Parent is { } p) p(); else Dispatcher.BeginInvoke(ctx.Restore, DispatcherPriority.Loaded);
        QueueTvHints();
    }

    /// <summary>A sub-flow's way back: the menu again, on this section and control.</summary>
    private Action GmBack(string key)
    {
        var ctx = _gmCtx!;
        var sec = _gmSec;
        return () => Dispatcher.BeginInvoke(() =>
        {
            if (!_tv) return;
            _gmCtx = ctx;
            OpenGameMenu(ctx.Vm, ctx.Anchor, ctx.Part, ctx.RowId, key, sec, focusBody: true, fromGsDetails: ctx.FromGsDetails, resume: true);
        }, DispatcherPriority.Loaded);
    }

    /// <summary>Runs a sub-flow from a control: the menu steps aside first.</summary>
    private void GmGo(string key, Action run)
    {
        _gmLastKey[_gmSec] = key;
        HideGameMenu(key);
        run();
    }

    // ---------- building ----------

    private void EnsureGameMenu()
    {
        if (_gm is not null) return;
        _gmSideStyle ??= ParseStyle("""
            <Style TargetType="Button" xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
              <Setter Property="FocusVisualStyle" Value="{x:Null}" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" />
              <Setter Property="FontSize" Value="30" />
              <Setter Property="MinHeight" Value="72" />
              <Setter Property="Margin" Value="0,0,0,10" />
              <Setter Property="Cursor" Value="Hand" />
              <Setter Property="HorizontalContentAlignment" Value="Left" />
              <Setter Property="Foreground" Value="{DynamicResource T_FFF8F1EC}" />
              <Setter Property="Template"><Setter.Value>
                <ControlTemplate TargetType="Button">
                  <Grid>
                    <Border x:Name="Bd" CornerRadius="14" Background="Transparent" Padding="22,8,18,8" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"><ContentPresenter VerticalAlignment="Center" /></Border>
                    <Border x:Name="Ring" Margin="-6" CornerRadius="19" BorderThickness="4" BorderBrush="White" Opacity="0" IsHitTestVisible="False" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" />
                  </Grid>
                  <ControlTemplate.Triggers>
                    <Trigger Property="Tag" Value="active">
                      <Setter TargetName="Bd" Property="Background" Value="{DynamicResource AccentBrush}" />
                      <Setter Property="Foreground" Value="{DynamicResource OnAccentBrush}" />
                    </Trigger>
                    <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Ring" Property="Opacity" Value="0.35" /></Trigger>
                    <Trigger Property="IsFocused" Value="True"><Setter TargetName="Ring" Property="Opacity" Value="1" /></Trigger>
                  </ControlTemplate.Triggers>
                </ControlTemplate>
              </Setter.Value></Setter>
            </Style>
            """);
        _gmRowStyle ??= ParseStyle("""
            <Style TargetType="Button" xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
              <Setter Property="FocusVisualStyle" Value="{x:Null}" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" />
              <Setter Property="FontSize" Value="27" />
              <Setter Property="MinHeight" Value="66" />
              <Setter Property="Margin" Value="0,0,0,10" />
              <Setter Property="Cursor" Value="Hand" />
              <Setter Property="HorizontalContentAlignment" Value="Stretch" />
              <Setter Property="Foreground" Value="{DynamicResource T_FFF8F1EC}" />
              <Setter Property="Template"><Setter.Value>
                <ControlTemplate TargetType="Button">
                  <Grid>
                    <Border x:Name="Bd" CornerRadius="12" Background="#33FFFFFF" BorderBrush="#26FFFFFF" BorderThickness="1.5" Padding="24,8,22,8" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"><ContentPresenter VerticalAlignment="Center" /></Border>
                    <Border x:Name="Ring" Margin="-5" CornerRadius="16" BorderThickness="4" BorderBrush="White" Opacity="0" IsHitTestVisible="False" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" />
                  </Grid>
                  <ControlTemplate.Triggers>
                    <Trigger Property="Tag" Value="accent"><Setter TargetName="Bd" Property="BorderBrush" Value="{DynamicResource AccentBrush}" /></Trigger>
                    <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Bd" Property="BorderBrush" Value="#8CFFFFFF" /></Trigger>
                    <Trigger Property="IsFocused" Value="True">
                      <Setter TargetName="Ring" Property="Opacity" Value="1" />
                      <Setter TargetName="Bd" Property="Background" Value="#4DFFFFFF" />
                    </Trigger>
                    <Trigger Property="IsEnabled" Value="False"><Setter Property="Opacity" Value="0.4" /></Trigger>
                  </ControlTemplate.Triggers>
                </ControlTemplate>
              </Setter.Value></Setter>
            </Style>
            """);
        _gm = new Grid { Visibility = Visibility.Collapsed };
        AutomationProperties.SetName(_gm, "Game menu");
        var scrim = new Border { Background = new SolidColorBrush(Color.FromArgb(0x99, 0x08, 0x05, 0x06)) };
        scrim.MouseLeftButtonDown += (_, e) => { e.Handled = true; CloseGameMenu("click outside"); };
        _gm.Children.Add(scrim);

        _gmPoster = new Image { Width = 104, Height = 156, Stretch = Stretch.UniformToFill };
        _gmPoster.SetBinding(Image.SourceProperty, new System.Windows.Data.Binding(nameof(EntryViewModel.Cover)));
        RenderOptions.SetBitmapScalingMode(_gmPoster, BitmapScalingMode.HighQuality);
        var posterBox = new Border { Width = 104, Height = 156, CornerRadius = new CornerRadius(10), ClipToBounds = true, Child = _gmPoster, VerticalAlignment = VerticalAlignment.Center };
        Controls.RoundClip.SetRadius(posterBox, 10);
        AutomationProperties.SetName(posterBox, "Poster");
        _gmTitle = new TextBlock { FontSize = 44, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.WordEllipsis, MaxHeight = 104, LineHeight = 50, LineStackingStrategy = LineStackingStrategy.BlockLineHeight };
        _gmTitle.SetResourceReference(TextBlock.ForegroundProperty, "T_FFF8F1EC");
        AutomationProperties.SetName(_gmTitle, "Game menu title");
        _gmSub = new TextBlock { FontSize = 24, Margin = new Thickness(0, 4, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        _gmSub.SetResourceReference(TextBlock.ForegroundProperty, "T_FFEADFD9");
        var titleCol = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(28, 0, 0, 0), Children = { _gmTitle, _gmSub } };
        var divider = new Border { Width = 1.5, Margin = new Thickness(28, 6, 0, 6), Background = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)) };
        var head = new Grid { Margin = new Thickness(0, 0, 0, 22) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.Children.Add(posterBox);
        Grid.SetColumn(divider, 1); head.Children.Add(divider);
        Grid.SetColumn(titleCol, 2); head.Children.Add(titleCol);

        _gmSide = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
        AutomationProperties.SetName(_gmSide, "Game menu sections");
        _gmBody = new StackPanel { Margin = new Thickness(30, 22, 30, 24) };
        AutomationProperties.SetName(_gmBody, "Game menu controls");
        _gmScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Content = _gmBody, Margin = new Thickness(0, -18, 0, -18) };
        var sideHost = new Border { Child = _gmSide, Width = 380, Padding = new Thickness(0, 0, 28, 0) };
        var colLine = new Border { Width = 1.5, Background = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)) };
        var cols = new Grid();
        cols.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        cols.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        cols.Children.Add(sideHost);
        Grid.SetColumn(colLine, 1); cols.Children.Add(colLine);
        Grid.SetColumn(_gmScroll, 2); cols.Children.Add(_gmScroll);

        _gmHints = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 18, 0, 0) };
        var foot = new Border { BorderThickness = new Thickness(0, 1.5, 0, 0), BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)), Margin = new Thickness(0, 18, 0, 0), Child = _gmHints };
        foot.Name = "GmFoot"; AutomationProperties.SetName(foot, "Game menu hints"); // v1.61.3 verification
        foot.Visibility = ControlGuide ? Visibility.Visible : Visibility.Collapsed; // v1.61.3 hidden from the first frame with Controller hints off

        var layout = new Grid();
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.Children.Add(head);
        Grid.SetRow(cols, 1); layout.Children.Add(cols);
        Grid.SetRow(foot, 2); layout.Children.Add(foot);
        _gmCard = new Border { CornerRadius = new CornerRadius(28), Padding = new Thickness(44, 32, 44, 22), BorderThickness = new Thickness(1.5), Child = layout,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, LayoutTransform = TvScale };
        _gmCard.SetResourceReference(Border.BackgroundProperty, "T_F51D1518");
        _gmCard.SetResourceReference(Border.BorderBrushProperty, "T_40F2A488");
        _gmCard.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 40, ShadowDepth = 8, Direction = 270, Opacity = 0.55, Color = Colors.Black };
        _gmCard.MouseLeftButtonDown += (_, e) => e.Handled = true; // clicks inside never reach the scrim
        _gm.Children.Add(_gmCard);
        Panel.SetZIndex(_gm, 880);
        Grid.SetRowSpan(_gm, 2);
        TvRoot.Children.Add(_gm);
        TvRoot.SizeChanged += (_, _) => { if (GameMenuOpen) FitGameMenu(); };

        static Style ParseStyle(string xaml)
        {
            var ctx = new ParserContext();
            ctx.XmlnsDictionary.Add("", "http://schemas.microsoft.com/winfx/2006/xaml/presentation");
            ctx.XmlnsDictionary.Add("x", "http://schemas.microsoft.com/winfx/2006/xaml");
            return (Style)XamlReader.Parse(xaml, ctx);
        }
    }

    /// <summary>The card fills most of the TV layout (in its own units), the same at every TV UI size.</summary>
    private void FitGameMenu()
    {
        if (_gmCard is null) return;
        double s = Math.Max(0.1, TvScale.ScaleX);
        double w = TvRoot.ActualWidth > 0 ? TvRoot.ActualWidth / s : 1920, h = TvRoot.ActualHeight > 0 ? TvRoot.ActualHeight / s : 1080;
        _gmCard.Width = Math.Clamp(w - 220, 1000, 1560);
        _gmCard.Height = Math.Clamp(h - 130, 640, 940);
    }

    private void GmRenderSide()
    {
        _gmSide!.Children.Clear();
        foreach (var sec in GmOrder)
        {
            var s = sec;
            var label = new TextBlock { Text = GmName(s), TextWrapping = TextWrapping.Wrap, FontWeight = s == _gmSec ? FontWeights.SemiBold : FontWeights.Normal };
            var b = new Button { Style = _gmSideStyle, Content = label, Tag = s == _gmSec ? "active" : null, Name = "gmsec_" + s };
            AutomationProperties.SetName(b, $"Section {GmName(s)}{(s == _gmSec ? " (shown)" : "")}");
            b.Click += (_, _) => GmSelect(s, focusSide: true, "click");
            _gmSide.Children.Add(b);
        }
    }

    private Button GmSideButton(GmSec s) => _gmSide!.Children.OfType<Button>().ElementAt(Array.IndexOf(GmOrder, s));

    private void GmSelect(GmSec s, bool focusSide, string how)
    {
        if (_gmCtx is null) return;
        bool changed = s != _gmSec;
        _gmSec = s;
        if (changed)
        {
            GmRenderSide();
            GmRenderBody(null);
            Cue(UiCue.Navigate, "game menu section");
            Log.Info($"Game menu: section {GmName(s)} ({how})");
        }
        _gm!.UpdateLayout();
        if (focusSide) GmFocusSide(); else GmFocusControl(null);
        QueueTvHints();
    }

    private void GmFocusSide()
    {
        var b = GmSideButton(_gmSec);
        PadNavigator.SetFocus(b);
        GmRenderHints();
    }

    /// <summary>The control with this key (else the one used last in this section, else the first).</summary>
    private bool GmFocusControl(string? key)
    {
        Button? target = null;
        if (key is not null) _gmControls.TryGetValue(key, out target);
        if (target is null && _gmLastKey.TryGetValue(_gmSec, out var last)) _gmControls.TryGetValue(last, out target);
        target ??= PadNavigator.Collect(_gmBody!, null).OfType<Button>().FirstOrDefault();
        if (target is null || !target.IsEnabled) target = PadNavigator.Collect(_gmBody!, null).OfType<Button>().FirstOrDefault(b => b.IsEnabled);
        if (target is null) return false;
        PadNavigator.SetFocus(target);
        GmReveal(target);
        GmRenderHints();
        return true;
    }

    private void GmReveal(FrameworkElement el) => Dispatcher.BeginInvoke(() =>
    {
        if (!el.IsVisible || _gmScroll is null || !_gmBody!.IsAncestorOf(el)) return;
        try
        {
            double top = el.TransformToAncestor(_gmBody).Transform(new Point()).Y + _gmBody.Margin.Top;
            double target = ScrollLogic.RevealOffset(_gmScroll.VerticalOffset, _gmScroll.ViewportHeight, _gmScroll.ScrollableHeight, top, top + el.ActualHeight, TvRevealPad, false);
            if (Math.Abs(target - _gmScroll.VerticalOffset) > 0.5) _gmScroll.ScrollToVerticalOffset(target);
        }
        catch (InvalidOperationException) { }
    }, DispatcherPriority.Loaded);

    private void GmRenderHints()
    {
        if (_gmHints is null) return;
        _gmHints.Children.Clear();
        // v1.61.3 the footer follows Controller hints (TV Settings › TV Mode): off = no A / B / LB / RB row (the bindings work the same)
        if (_gmHints.Parent is Border gmFoot) Vis(gmFoot, ControlGuide);
        if (!ControlGuide) return;
        bool pad = _tvPadPrompts;
        bool inBody = PadNavigator.FocusOf(this) is FrameworkElement f && _gmBody!.IsAncestorOf(f);
        bool value = inBody && PadNavigator.FocusOf(this) is Button vb && _gmValues.ContainsKey(vb);
        void H(string padGlyph, string key, string text, Action run) => _gmHints.Children.Add(HintView(pad && padGlyph.Length > 0 ? padGlyph : key, text, pad && padGlyph.Length > 0, run));
        if (value) H("", "←/→", "Change", () => { });
        H("A", "Enter", "Select", () => HandleGameMenuPad(NavCommand.Accept));
        H("B", "Esc", inBody ? "Sections" : _gmCtx?.Parent is not null ? "Back" : "Close", () => HandleGameMenuPad(NavCommand.Back));
        H("LB", "Ctrl+Shift+Tab", "Previous section", () => HandleGameMenuPad(NavCommand.PrevTab));
        H("RB", "Ctrl+Tab", "Next section", () => HandleGameMenuPad(NavCommand.NextTab));
    }

    // ---------- controls ----------

    private void GmRenderBody(string? keepKey)
    {
        _gmBody!.Children.Clear();
        _gmControls.Clear();
        _gmValues.Clear();
        var ctx = _gmCtx!;
        var vm = ctx.Vm;
        switch (_gmSec)
        {
            case GmSec.Artwork: GmArtwork(vm); break;
            case GmSec.Rotation: GmRotation(vm); break;
            case GmSec.Organization: GmOrganization(vm); break;
            case GmSec.Notes: GmNotes(vm); break;
            default: GmSettings(vm); break;
        }
        _gmScroll!.ScrollToTop();
    }

    /// <summary>Redraws the controls after a change in place; focus stays on the same control.</summary>
    private void GmRefresh(string key)
    {
        if (!GameMenuOpen) return;
        _gmLastKey[_gmSec] = key;
        double offset = _gmScroll!.VerticalOffset;
        GmRenderBody(key);
        _gm!.UpdateLayout();
        _gmScroll.ScrollToVerticalOffset(offset);
        GmFocusControl(key);
    }

    private void GmHeading(string text, string? sub = null, Button? right = null)
    {
        var g = new Grid { Margin = new Thickness(0, _gmBody!.Children.Count == 0 ? 0 : 18, 0, 14) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var col = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var t = new TextBlock { Text = text, FontSize = _gmBody.Children.Count == 0 ? 40 : 28, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        t.SetResourceReference(TextBlock.ForegroundProperty, _gmBody.Children.Count == 0 ? "T_FFF8F1EC" : "AccentBrush");
        col.Children.Add(t);
        if (sub is { Length: > 0 })
        {
            var st = new TextBlock { Text = sub, FontSize = 23, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.WordEllipsis, MaxHeight = 64 };
            st.SetResourceReference(TextBlock.ForegroundProperty, "T_FFEADFD9");
            AutomationProperties.SetName(st, "Section detail");
            col.Children.Add(st);
        }
        g.Children.Add(col);
        if (right is not null) { right.Margin = new Thickness(24, 0, 4, 0); right.VerticalAlignment = VerticalAlignment.Top; Grid.SetColumn(right, 1); g.Children.Add(right); }
        _gmBody.Children.Add(g);
    }

    private void GmText(string text, bool muted = true)
    {
        var t = new TextBlock { Text = text, FontSize = 24, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 0, 4, 16) };
        t.SetResourceReference(TextBlock.ForegroundProperty, muted ? "T_FFEADFD9" : "T_FFF8F1EC");
        _gmBody!.Children.Add(t);
    }

    private Button GmRegister(string key, Button b, string automation)
    {
        b.Name = "gm_" + new string(key.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray());
        AutomationProperties.SetName(b, automation);
        _gmControls[key] = b;
        b.GotFocus += (_, _) => { _gmLastKey[_gmSec] = key; GmRenderHints(); };
        return b;
    }

    /// <summary>An action row: icon, label (whole words wrap, never cut into pieces), an optional note on the right, a chevron when it opens a page.</summary>
    private Button GmAction(string key, string label, string? glyph, Action run, string? note = null, bool opens = false, bool enabled = true, bool primary = false, bool add = true)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Auto) });
        if (glyph is not null)
        {
            var ic = new TextBlock { Text = glyph, FontSize = 26, Width = 36, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 18, 0) };
            ic.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
            ic.SetResourceReference(TextBlock.ForegroundProperty, primary ? "AccentBrush" : "T_FFF8F1EC");
            g.Children.Add(ic);
        }
        var lt = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, FontWeight = primary ? FontWeights.SemiBold : FontWeights.Normal, MinWidth = 220 };
        Grid.SetColumn(lt, 1); g.Children.Add(lt);
        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 0, 0, 0) };
        if (note is { Length: > 0 })
        {
            var nt = new TextBlock { Text = note, FontSize = 22, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 340, TextAlignment = TextAlignment.Right };
            nt.SetResourceReference(TextBlock.ForegroundProperty, "T_FFEADFD9");
            right.Children.Add(nt);
        }
        if (opens) right.Children.Add(GmChevron("", 14));
        Grid.SetColumn(right, 2); g.Children.Add(right);
        var b = new Button { Style = _gmRowStyle, Content = g, IsEnabled = enabled }; // the primary row: accent icon and semibold (a coloured border read like focus)
        b.Click += (_, _) => run();
        GmRegister(key, b, note is { Length: > 0 } ? $"{label}: {note}" : label);
        if (add) _gmBody!.Children.Add(b);
        return b;
    }

    private TextBlock GmChevron(string glyph, double leftMargin)
    {
        var c = new TextBlock { Text = glyph, FontSize = 20, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(leftMargin, 0, 0, 0) };
        c.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        c.SetResourceReference(TextBlock.ForegroundProperty, "T_FFF8F1EC");
        return c;
    }

    /// <summary>A ‹ value › row: Left / Right (and the ‹ › halves with the mouse) step it; A steps forward.</summary>
    private Button GmValue(string key, string label, string value, Action<int> step, string? sub = null)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap });
        if (sub is { Length: > 0 })
        {
            var st = new TextBlock { Text = sub, FontSize = 20, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
            st.SetResourceReference(TextBlock.ForegroundProperty, "T_FFEADFD9");
            left.Children.Add(st);
        }
        g.Children.Add(left);
        var prev = GmChevron("", 0); prev.Padding = new Thickness(10, 6, 10, 6); prev.Background = Brushes.Transparent; prev.Cursor = Cursors.Hand;
        var next = GmChevron("", 0); next.Padding = new Thickness(10, 6, 10, 6); next.Background = Brushes.Transparent; next.Cursor = Cursors.Hand;
        var vt = new TextBlock { Text = value, MinWidth = 200, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold, Margin = new Thickness(6, 0, 6, 0) };
        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 0, 0, 0), Children = { prev, vt, next } };
        Grid.SetColumn(right, 1); g.Children.Add(right);
        var b = new Button { Style = _gmRowStyle, Content = g };
        prev.MouseLeftButtonUp += (_, e) => { e.Handled = true; PadNavigator.SetFocus(b); step(-1); };
        next.MouseLeftButtonUp += (_, e) => { e.Handled = true; PadNavigator.SetFocus(b); step(1); };
        prev.MouseLeftButtonDown += (_, e) => e.Handled = true;
        next.MouseLeftButtonDown += (_, e) => e.Handled = true;
        b.Click += (_, _) => step(1);
        GmRegister(key, b, $"{label}: {value}");
        _gmValues[b] = step;
        _gmBody!.Children.Add(b);
        return b;
    }

    /// <summary>An on / off row with a switch; A (or a click) flips it.</summary>
    private Button GmToggle(string key, string label, bool on, Action flip, string? sub = null, string? glyph = null)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        if (glyph is not null)
        {
            var ic = new TextBlock { Text = glyph, FontSize = 26, Width = 36, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 18, 0) };
            ic.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
            g.Children.Add(ic);
        }
        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap });
        if (sub is { Length: > 0 })
        {
            var st = new TextBlock { Text = sub, FontSize = 20, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
            st.SetResourceReference(TextBlock.ForegroundProperty, "T_FFEADFD9");
            left.Children.Add(st);
        }
        Grid.SetColumn(left, 1); g.Children.Add(left);
        var knob = new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Background = Brushes.White, HorizontalAlignment = on ? HorizontalAlignment.Right : HorizontalAlignment.Left, Margin = new Thickness(4) };
        var track = new Border { Width = 66, Height = 34, CornerRadius = new CornerRadius(17), Child = knob, Margin = new Thickness(18, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        if (on) track.SetResourceReference(Border.BackgroundProperty, "AccentBrush"); else track.Background = new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF));
        Grid.SetColumn(track, 2); g.Children.Add(track);
        var b = new Button { Style = _gmRowStyle, Content = g };
        b.Click += (_, _) => flip();
        GmRegister(key, b, $"{label}: {(on ? "On" : "Off")}");
        _gmBody!.Children.Add(b);
        return b;
    }

    /// <summary>A small framed button for a section header (Change set).</summary>
    private Button GmChip(string key, string label, Action run)
    {
        var b = new Button { Style = (Style)FindResource("TvButton"), Height = 58, FontSize = 24, Padding = new Thickness(26, 0, 26, 0), Content = new TextBlock { Text = label, TextWrapping = TextWrapping.NoWrap } };
        b.Click += (_, _) => run();
        GmRegister(key, b, label);
        return b;
    }

    // ---------- Artwork ----------

    private void GmArtwork(EntryViewModel vm)
    {
        var ctx = _gmCtx!;
        GmHeading("Artwork", "Poster, background and the pictures you keep for this title");
        string? coverPath = S.Paths.ResolveArt(vm.Model.CoverFile);
        bool canEdit = coverPath is not null && File.Exists(coverPath);
        GmAction("editposter", "Edit poster", "", () => GmGo("editposter", () => OpenPosterEditor(vm, vm.Model.CoverFile!, "current poster", GmBack("editposter"), saved: GmBack("editposter"))),
            canEdit ? "Move and zoom the current cover" : "No poster file yet: find one first", enabled: canEdit, primary: true);
        GmAction("findposter", "Find a poster", "", () => GmGo("findposter", () => OpenPosterFind(vm, ctx.Anchor, GmBack("findposter"))),
            "This edition's covers, fan art, a file", opens: true);
        GmAction("viewwp", "View current wallpaper", MenuGlyphs.Picture, () => GmGo("viewwp", () => OpenWallpaperViewer(vm)), "Full screen, rotation paused · Y hides the interface", opens: true); // v1.55
        GmAction("editwp", "Edit current wallpaper", "", () => GmGo("editwp", () => OpenWallpaperEditor(vm, GmBack("editwp"))), "Move and zoom it as the Library shows it", opens: true); // v1.71
        GmAction("findbg", "Find a background", "", () => GmGo("findbg", () => OpenBgFind(vm, ctx.Anchor, GmBack("findbg"))), "Large wallpapers", opens: true);
        int mc = MyArtCount(vm);
        GmAction("myart", "My Artwork", "", () => GmGo("myart", () => OpenMyArtwork(vm, ctx.Anchor, GmBack("myart"))), mc > 0 ? $"{mc} kept" : "Pictures you keep for this title", opens: true);
        var cbg = CurrentBackgroundOf(vm);
        GmAction("savecur", "Save current background", "", () => SaveCurrentBackgroundToMyArtwork(vm, () => GmRefresh("savecur")),
            cbg is { } c ? "Keeps it in My Artwork" : "No custom background now", enabled: cbg is not null);
        GmAction("autobg", "Use automatic background", "", () => { ResetBgToAutomatic(vm); ShowTvToast("Automatic background", ok: true); GmRefresh("autobg"); },
            string.IsNullOrEmpty(vm.Model.BackgroundFile) ? "Already automatic" : "Removes the custom background", enabled: !string.IsNullOrEmpty(vm.Model.BackgroundFile));
        if (GamesActive && SteamViewGame(vm.Id) is null && vm.Model.SteamAppId is int)
            GmAction("refreshart", "Refresh artwork", "", () => { _ = RefreshGameArtwork(vm, "game menu"); GmRefresh("refreshart"); }, "Steam art again; your choices stay");
        GmAction("artwork", "More artwork settings", "", () => GmGo("artwork", () =>
        {
            if (GamesActive) EditGame(vm, EditSection.Artwork, GmBack("artwork"));
            else { EditEntry(vm, EditSection.Artwork); ReturnToTvMenu(GmBack("artwork"), "Artwork"); }
        }), "Cover and background files, framing", opens: true);
    }

    // ---------- Wallpaper rotation ----------

    private void GmRotation(EntryViewModel vm)
    {
        var ctx = _gmCtx!;
        var set = Rot.SetOf(vm.Id);
        var change = GmChip("changeset", set is null ? "Choose a set" : "Change set", () => GmGo("changeset", () => OpenRotationSheet(vm, ctx.Anchor, GmBack("changeset"))));
        if (set is null)
        {
            GmHeading("Wallpaper rotation", $"{vm.Title} · no set: it shows {(string.IsNullOrEmpty(vm.Model.BackgroundFile) ? "its automatic artwork" : "its own background")}", change);
            // v1.55 the set this title played last comes back with one action (a single background stops the set, it doesn't forget it)
            var (resume, inferred, removed) = WallpaperSetStore.ResumeCandidate(Rot.Doc, vm.Id, vm.Title);
            if (resume is not null)
            {
                GmText($"“{resume.Name}” ({resume.Entries.Count} wallpaper{(resume.Entries.Count == 1 ? "" : "s")}) {(inferred ? "is this title's set" : "was this title's set")}. Resume puts it back; the single background stays saved.");
                GmAction("resume", $"Resume “{resume.Name}”", MenuGlyphs.Play, () =>
                {
                    Assign(vm.Id, resume, inferred ? "game menu: resume (set named like the title)" : "game menu: resume last set");
                    ShowTvToast($"Resumed “{resume.Name}”", ok: true, sub: $"{resume.Entries.Count} wallpaper{(resume.Entries.Count == 1 ? "" : "s")} · {vm.Title}");
                    GmRefresh("changeset");
                }, $"{resume.Entries.Count} wallpaper{(resume.Entries.Count == 1 ? "" : "s")} · plays again for this title", primary: true);
            }
            else if (removed)
            {
                GmText("The set this title used last was deleted. Choose another set, or make a new one.");
                GmAction("choose", "Choose a set", MenuGlyphs.Picture, () => GmGo("choose", () => OpenRotationSheet(vm, ctx.Anchor, GmBack("choose"))), "Any of your wallpaper sets", opens: true, primary: Rot.Doc.Sets.Count > 0);
            }
            else GmText("A wallpaper set changes this title's background now and then. Choose an existing set, or make a new one and add pictures to it.");
            GmAction("newset", "New set", "", () => GmGo("newset", () => AskName("New wallpaper set", vm.Title, "Create", name =>
            {
                var s = new WallpaperSet { Name = name.Trim().Length > 0 ? name.Trim() : vm.Title };
                Rot.Doc.Sets.Add(s);
                Assign(vm.Id, s, "game menu: new set");
                Log.Info($"Wallpaper rotation: set “{s.Name}” created from the game menu");
                GmBack("addwp")();
            }, GmBack("newset"), maxLength: 60)), "Name it, then add pictures", primary: resume is null && !(removed && Rot.Doc.Sets.Count > 0));
            return;
        }
        int n = set.Entries.Count;
        GmHeading("Wallpaper rotation", $"{set.Name}  ·  {n} wallpaper{(n == 1 ? "" : "s")}{(Rot.UsedBy(set.Id) > 1 ? $"  ·  used by {Rot.UsedBy(set.Id)} titles" : "")}", change);
        GmThumbs(set, vm);
        GmAction("addwp", "Add wallpaper", "", () => GmGo("addwp", () => OpenGmAddWallpaper(vm, set)), "Search, files, screenshots", opens: true);
        GmValue("effect", "Effect", WallpaperSetStore.EffectName(set.Effect), d =>
        {
            set.Effect = (RotationEffect)((((int)set.Effect + d) % 3 + 3) % 3);
            Rot.Save();
            Log.Info($"Wallpaper rotation: “{set.Name}” effect → {WallpaperSetStore.EffectName(set.Effect)} (game menu)");
            GmRefresh("effect");
        }, WallpaperSetStore.EffectHelp(set.Effect));
        GmValue("timer", "Change every", WallpaperSetStore.IntervalName(set.IntervalSeconds), d =>
        {
            var iv = WallpaperSetStore.Intervals; int at = Math.Max(0, Array.IndexOf(iv, set.IntervalSeconds));
            set.IntervalSeconds = iv[Math.Clamp(at + d, 0, iv.Length - 1)];
            Rot.Save();
            Log.Info($"Wallpaper rotation: “{set.Name}” timer → {WallpaperSetStore.IntervalName(set.IntervalSeconds)} (game menu)");
            if (_rotSubject is Guid sid && Rot.SetOf(sid) == set) { _rotSubject = null; NoteRotationSubject(sid); }
            GmRefresh("timer");
        }, "While the title is shown");
        GmToggle("open", "Change on poster focus", set.ChangeOnOpen, () =>
        {
            set.ChangeOnOpen = !set.ChangeOnOpen; Rot.Save();
            Log.Info($"Wallpaper rotation: “{set.Name}” change on poster focus → {(set.ChangeOnOpen ? "on" : "off")} (game menu)");
            GmRefresh("open");
        }, "The next picture each time you come back to this title");
        GmValue("order", "Order", set.Order == RotationOrder.Shuffle ? "Shuffle" : "In order", _ =>
        {
            set.Order = set.Order == RotationOrder.Shuffle ? RotationOrder.Ordered : RotationOrder.Shuffle; Rot.Save();
            Log.Info($"Wallpaper rotation: “{set.Name}” order → {set.Order} (game menu)");
            GmRefresh("order");
        });
        int unsaved = SetPicturesNotInMyArt(set, vm);
        GmAction("saveset", "Save set to My Artwork", MenuGlyphs.Save, () => SaveSetToMyArtwork(set, vm), // v1.55
            set.Entries.Count == 0 ? "No pictures yet" : unsaved == 0 ? "All of them are in My Artwork" : $"{unsaved} of {set.Entries.Count} not saved yet", enabled: set.Entries.Count > 0);
        GmAction("editset", "Edit set", "", () => GmGo("editset", () => OpenRotationSetSheet(set, vm, ctx.Anchor, GmBack("editset"), null, setBack: GmBack("editset"))),
            "Rename, reorder, frame, remove pictures, delete", opens: true);
        GmAction("unassign", "Stop using this set", "", () => { Assign(vm.Id, null, "game menu"); ShowTvToast($"{vm.Title} uses its own background", ok: true); GmRefresh("changeset"); },
            "The set itself is kept");
    }

    /// <summary>v1.55 how many of the set's pictures this title's My Artwork doesn't have yet (same pool file).</summary>
    private int SetPicturesNotInMyArt(WallpaperSet set, EntryViewModel vm)
    {
        static string N(string f) => f.Replace('/', '\\').ToLowerInvariant();
        var have = MyArt.For(ArtOwner(vm)).Select(i => N(i.File)).ToHashSet();
        return set.Entries.Count(e => !have.Contains(N(e.File)));
    }

    /// <summary>v1.55 every picture of the set into this title's My Artwork in one action: the pool files are reused (no copies), pictures
    /// already there are skipped, and the count added is reported. The set's own framing stays with the set entries.</summary>
    private void SaveSetToMyArtwork(WallpaperSet set, EntryViewModel vm, Action? after = null)
    {
        int added = 0, skipped = 0, missing = 0;
        foreach (var e in set.Entries)
        {
            if (!Rot.Available(e)) { missing++; continue; }
            var (_, existed) = MyArt.Add(ArtOwner(vm), e.File, e.Width, e.Height, e.Source ?? $"wallpaper set “{set.Name}”", e.Page);
            if (existed) skipped++; else added++;
        }
        if (added > 0) MyArt.Save();
        Log.Info($"My Artwork: '{vm.Title}' Save set to My Artwork from “{set.Name}”: {added} added, {skipped} already there, {missing} missing ({MyArtCount(vm)} item(s))");
        string msg = added == 0 ? $"All {skipped} picture{(skipped == 1 ? " is" : "s are")} already in My Artwork" : $"{added} picture{(added == 1 ? "" : "s")} added to My Artwork";
        ShowTvToast(msg, ok: missing == 0, sub: $"“{set.Name}”{(skipped > 0 && added > 0 ? $" · {skipped} already there" : "")}{(missing > 0 ? $" · {missing} missing" : "")}");
        _vm.SetStatus($"{msg} for {vm.Title}.");
        if (after is not null) after(); else GmRefresh("saveset"); // v1.56 also from Choose a set › its actions
    }

    /// <summary>The set's pictures as large thumbnails (the one on screen now is marked). A: move, frame or remove it.</summary>
    private void GmThumbs(WallpaperSet set, EntryViewModel vm)
    {
        if (set.Entries.Count == 0) { GmText("No pictures yet. Add wallpaper finds or picks some."); return; }
        var cur = WallpaperSetStore.CurrentOf(set, Rot.Doc.Current.TryGetValue(vm.Id, out var c) ? c : null, Rot.Available);
        var wrap = new WrapPanel { Margin = new Thickness(-8, 0, -8, 12) };
        double bodyW = Math.Max(600, (_gmCard!.Width - 88 - 380 - 2 - 60));
        int per = 4;
        double tw = Math.Floor((bodyW - per * 16) / per), th = Math.Round(tw * 9 / 16);
        int i = 0;
        foreach (var e in set.Entries)
        {
            var entry = e; int index = ++i;
            var path = Rot.Resolve(e);
            bool ok = path is not null && File.Exists(path);
            var img = WallThumbImage(e.Framing); // v1.61.2 drawn with the entry's saved turn, crop and framing (as the wallpaper)
            var grid = new Grid { Width = tw, Height = th, Children = { img } };
            if (!ok) grid.Children.Add(new TextBlock { Text = "Missing", Foreground = Brushes.White, FontSize = 20, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            bool now = cur?.Id == e.Id;
            if (now)
            {
                var badge = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 2, 10, 4), Margin = new Thickness(8), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                    Child = new TextBlock { Text = "Now", FontSize = 18, FontWeight = FontWeights.SemiBold } };
                badge.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
                ((TextBlock)badge.Child).SetResourceReference(TextBlock.ForegroundProperty, "OnAccentBrush");
                grid.Children.Add(badge);
            }
            var b = new Button { Style = (Style)FindResource("TvShotFrame"), Content = grid, Margin = new Thickness(8, 8, 8, 8) };
            b.Click += (_, _) => GmGo("thumb:" + entry.Id.ToString("N"), () => OpenRotationEntrySheet(set, entry, vm, _gmCtx!.Anchor, GmBack("thumb:" + entry.Id.ToString("N")),
                toMenu: k => GmBack(k.StartsWith('e') ? "thumb:" + k[1..] : "addwp")()));
            GmRegister("thumb:" + e.Id.ToString("N"), b, $"Wallpaper {index} of {set.Entries.Count}{(now ? " (shown now)" : "")}{(e.Width > 0 ? $", {e.Width}×{e.Height}" : "")}");
            wrap.Children.Add(b);
            if (ok) _ = GmLoadThumb(img, path!, (int)(tw * 1.6));
        }
        _gmBody!.Children.Add(wrap);
    }

    private static async Task GmLoadThumb(Controls.FramedImage img, string path, int width)
    {
        var bmp = await Task.Run(() => Art.LoadUpTo(path, Math.Max(200, width)));
        if (bmp is not null) img.Source = bmp;
    }

    private static async Task GmLoadThumb(Image img, string path, int width)
    {
        var bmp = await Task.Run(() => Art.LoadUpTo(path, Math.Max(200, width)));
        if (bmp is not null) img.Source = bmp;
    }

    /// <summary>Add wallpaper: the ways a picture gets into the shown set; each comes back to the menu.</summary>
    private void OpenGmAddWallpaper(EntryViewModel vm, WallpaperSet set)
    {
        var anchor = _gmCtx!.Anchor;
        var back = GmBack("addwp");
        var rows = new List<SheetRow>
        {
            new(null, false, "Search for wallpapers", false, "Search for wallpapers", () => OpenBgFind(vm, anchor, back)) { Glyph = MenuGlyphs.Search, Key = "search", Opens = true, Note = "Preview, then Add to current rotation" },
            new(null, false, "A picture file on this PC", false, "A picture file on this PC", () => AddRotationFile(set, vm, back)) { Glyph = MenuGlyphs.Picture, Key = "file", Note = "PNG, JPEG, WebP…" },
            new(null, false, "This title's screenshots", false, "This title's screenshots", () => OpenRotationShots(set, vm, anchor, back, null)) { Glyph = "", Key = "shots", Opens = true, Note = "Captures and store screenshots" },
            new(null, false, "My Artwork", false, "My Artwork", () => OpenMyArtwork(vm, anchor, back)) { Glyph = "", Key = "myart", Opens = true, Note = "Pictures you kept: Add to rotation" },
        };
        OpenTvSheet("Add wallpaper", $"To “{set.Name}” · {set.Entries.Count} picture{(set.Entries.Count == 1 ? "" : "s")}", rows, anchor, "wallpaper add from menu", back: back, onCancel: back,
            width: Math.Clamp(TvLayoutWidth() - 300, 640, 980), hintColumn: true);
    }

    // ---------- Organization ----------

    private void GmOrganization(EntryViewModel vm)
    {
        var ctx = _gmCtx!;
        GmHeading("Organization", "Status, Play Next, favorites, collections and tags");
        {
            // v1.69 Game Shelf too: the same manual status (saved with the game in games.json) under game labels (Playing, Plan to play)
            bool games = GamesActive;
            var all = new List<ReadingStatus?> { null };
            all.AddRange(ReadingStatusText.All.Cast<ReadingStatus?>());
            GmValue("status", games ? "Game status" : "Reading status", vm.Status is null ? "Not set" : ReadingStatusText.Name(vm.Status, games), d =>
            {
                int at = Math.Max(0, all.IndexOf(vm.Status));
                SetReadingStatus(vm, all[((at + d) % all.Count + all.Count) % all.Count]);
                GmRefresh("status");
            }, "Set by you; launching never changes it");
        }
        int queued = _queue.IndexOf(vm.Id);
        if (ctx.RowId is Guid qid && TvQueueRows(qid, vm.Title).ToList() is { Count: > 0 } qrows)
            foreach (var r in qrows) GmAction(r.Key ?? "q" + r.Label, r.Label, r.Glyph, () => GmGo(r.Key ?? "q", r.Choose), r.Note, enabled: r.Enabled);
        else
            GmToggle("playnext", "In Play Next", queued >= 0, () => { TogglePlayNext(vm, "TV game menu"); GmRefresh("playnext"); }, queued >= 0 ? $"#{queued + 1} of {_queue.Count}" : "Queue it to play soon", "");
        GmToggle("fav", "Favorite", vm.IsFavorite, () => { ToggleFavorite(vm); GmRefresh("fav"); }, null, "");
        GmToggle("pin", "Pinned to top", vm.IsPinned, () => { TogglePin(vm); GmRefresh("pin"); }, "First on the Library shelf", "");
        GmHeading("Collections");
        foreach (var c in _vm.Collections.Items.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var id = c.Id;
            GmToggle("col:" + id.ToString("N"), c.Name, _vm.Collections.Contains(id, vm.Id), () => { ToggleInCollection(id, vm); GmRefresh("col:" + id.ToString("N")); }, glyph: "");
        }
        GmAction("newcol", "New collection", "", () => GmGo("newcol", () => AskName("New collection", _vm.Collections.UniqueName("New collection"), "Create", name =>
        {
            var c = _vm.Collections.Create(name);
            if (c is not null)
            {
                _vm.Collections.Add(c.Id, vm.Id); _vm.RaiseCollection();
                Log.Info($"Collection created: '{c.Name}' with '{vm.Title}' (game menu)");
                ShowTvToast($"Created “{c.Name}”", ok: true, sub: $"with {vm.Title}");
                GmBack("col:" + c.Id.ToString("N"))();
            }
            else GmBack("newcol")();
        }, GmBack("newcol"))), $"With {vm.Title} in it");
        GmHeading("Tags");
        foreach (var t in _vm.Tags.Sorted)
        {
            var id = t.Id;
            GmToggle("tag:" + id.ToString("N"), "#" + t.Name, _vm.Tags.Has(id, vm.Id), () => { ToggleTag(id, vm); GmRefresh("tag:" + id.ToString("N")); }, glyph: "");
        }
        GmAction("newtag", "New tag", "", () => GmGo("newtag", () => NewTag(vm, GmBack("newtag"))), "Your own label, kept on this PC");
        if (_vm.Tags.Items.Count > 0) GmAction("managetags", "Rename or delete a tag", "", () => GmGo("managetags", () => OpenTvManageTags(GmBack("managetags"))), opens: true);
    }

    // ---------- Notes & bookmarks ----------

    private void GmNotes(EntryViewModel vm)
    {
        var ctx = _gmCtx!;
        GmHeading(GmName(GmSec.Notes), "Where you left off, in your own words");
        var noteBox = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(24, 16, 24, 18), Margin = new Thickness(0, 0, 0, 12), Background = new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF)) };
        var nt = new TextBlock { Text = vm.HasNote ? vm.Model.ReadingNote : "No note yet.", FontSize = 25, TextWrapping = TextWrapping.Wrap, MaxHeight = 240, TextTrimming = TextTrimming.WordEllipsis };
        nt.SetResourceReference(TextBlock.ForegroundProperty, vm.HasNote ? "T_FFF8F1EC" : "T_FFEADFD9");
        AutomationProperties.SetName(nt, "Note text");
        noteBox.Child = nt;
        _gmBody!.Children.Add(noteBox);
        GmAction("note", vm.HasNote ? "Edit note" : "Add note", "", () => GmGo("note", () => { _noteThen = GmBack("note"); OpenNoteEditor(vm, null); }), primary: !vm.HasNote);
        if (GamesActive) return;
        GmHeading("Bookmarks", _marks.Count(vm.Id) is int bn and > 0 ? $"{bn} bookmark{(bn == 1 ? "" : "s")}" : "Your places in this game");
        var restore = ctx.Restore;
        foreach (var b in _marks.Of(vm.Id))
        {
            var id = b.Id;
            string when = (b.UpdatedUtc ?? b.CreatedUtc).ToLocalTime().ToString("d MMM");
            GmAction("mark:" + id.ToString("N"), b.Title, "", () => GmGo("mark:" + id.ToString("N"), () => OpenTvBookmarkPage(vm, id, ctx.Anchor, GmBack("mark:" + id.ToString("N")), restore)),
                b.Note is { } n ? (n.Length > 40 ? n[..40] + "…" : n).Replace('\n', ' ') : when, opens: true);
        }
        GmAction("addmark", "Add bookmark", "", () => GmGo("addmark", () => AskName("New bookmark: title", "", "Next", title =>
        {
            SaveBookmark(vm, null, title, null);
            var added = _marks.Of(vm.Id).FirstOrDefault();
            if (added is null) { GmBack("addmark")(); return; }
            OpenTvBookmarkPage(vm, added.Id, ctx.Anchor, GmBack("mark:" + added.Id.ToString("N")), restore);
        }, GmBack("addmark"), maxLength: BookmarkSet.MaxTitleLength)), primary: _marks.Count(vm.Id) == 0);
    }

    // ---------- Game settings ----------

    private void GmSettings(EntryViewModel vm)
    {
        var ctx = _gmCtx!;
        GmHeading("Game settings", "Launch, controller, saves and this title's own actions");
        string detailsPart = ctx.Part.StartsWith('d') ? "play" : ctx.Part;
        GmAction("play", vm.PlayLabel, "", () => { HideGameMenu("play"); _gmCtx = null; Launch(vm, "TV game menu"); }, primary: true); // v1.59 Link a copy… on a card without one
        if (!ctx.FromGsDetails) GmAction("details", "Details", "", () => { HideGameMenu("details"); _gmCtx = null; if (GamesActive) OpenGsDetailsForEntry(vm, null, "game menu"); else OpenTvDetails(vm, detailsPart, "game menu"); }, "Y / I on the poster");
        GmAction("share", "Share…", "", () => { HideGameMenu("share"); _gmCtx = null; ShareTitle(vm, null, "TV game menu"); }, "A link for Telegram"); // v1.59
        if (SaveDetection.LocationFor(vm.Model, SteamInstallDirCached, DebugSaveDir) is not null && !GamesActive)
        {
            string note = _saves is { } known && known.Id == vm.Id && known.Summary.Newest is { } nw ? SaveDetection.WhenText(nw, DateTime.Now) : "Date, label, picture";
            GmAction("save", "Newest save", "", () => { HideGameMenu("save"); _gmCtx = null; _tvFocusSaveWhenReady = true; OpenTvDetails(vm, detailsPart, "game menu: Newest save"); FocusTvSaveSection(); }, note);
        }
        if (SteamViewGame(vm.Id) is null)
            GmAction("controller", "Controller settings", "", () => GmGo("controller", () => OpenTvController(vm, GmBack("controller"))), "Buttons and remapping", opens: true);
        GmAction("edit", "Game settings", "", () => GmGo("edit", () =>
        {
            if (GamesActive) EditGame(vm, EditSection.Details, GmBack("edit"));
            else { EditEntry(vm, EditSection.Details); ReturnToTvMenu(GmBack("edit"), "Game settings"); }
        }), "Launch, title, description", opens: true);
        if (!GamesActive)
        {
            var demo = DemoMenuText(vm);
            GmAction("demo", demo.Label, "", () => { ToggleDemo(vm, "TV menu"); GmRefresh("demo"); }, demo.Note);
            bool linked = !string.IsNullOrWhiteSpace(vm.Model.VndbId);
            GmAction("morelike", "More like this on VNDB", "", () => { HideGameMenu("morelike"); _gmCtx = null; OpenDiscover(vm.Model.VndbId, "More like this (TV)"); }, linked ? null : "Link to VNDB first", enabled: linked);
            var vback = GmBack("vndb");
            GmAction("vndb", VndbMenuText(vm).Label, "", () => GmGo("vndb", () => LinkVndb(vm, () => ReturnToTvMenu(vback, VndbMenuText(vm).Label))), VndbMenuText(vm).Note, opens: true); // v1.67 was Find on VNDB
        }
        else
        {
            var meta = FindMeta(vm.Id);
            GmAction("match", meta?.CatalogId is null ? "Match to catalog" : "Change catalog match", MenuGlyphs.Search, () => GmGo("match", () => StartGsMatch(vm, "game menu")), "Details, cover, screenshots", opens: true);
            if (ctx.FromGsDetails && GdId() is { } gid)
            {
                if (!GameIds.IsManual(gid)) GmAction("refresh", "Refresh details", "", () => { _ = RefreshGd(gid); GmRefresh("refresh"); });
                var want = GameWant(gid);
                if (want is not null) GmAction("want", "Remove from Want to play", MenuGlyphs.Remove, () => { RemoveWantGame(want.Id, "Game menu"); GmRefresh("want"); }, "The game stays in your library");
                else GmAction("want", "Save to Want to play", MenuGlyphs.Save, () => { SaveWantGame(null, _gdInfo ?? S.Games.ReadInfo(gid), "Game menu"); GmRefresh("want"); });
                if (_gdInfo?.SourceUrl is { } eu) GmAction("igdb", "Open on IGDB", MenuGlyphs.Open, () => WantOpenUrl(eu, "www.igdb.com"));
            }
        }
        GmAction("shots", "Open screenshot folder", "", () => OpenShotsFolder(vm));
        if (!GamesActive) GmAction("tech", "Technical details", "", () => GmGo("tech", () => { ShowDetails(vm); _tvOverlayReturn = GmBack("tech"); }), opens: true);
        if (SteamViewGame(vm.Id) is null)
        {
            // v1.64 a game added to the wrong shelf moves with everything it has (same record: artwork, play time, settings, AppID)
            var other = GamesActive ? Shelf.Vn : Shelf.Games;
            GmAction("moveshelf", $"Move to {ShelfNames.Name(other)}", "", () =>
            {
                HideGameMenu("moveshelf"); _gmCtx = null;
                if (MoveBlocked(vm, other) is null)
                {
                    if (GsDetailsOpen) CloseGsDetails("moved to the other shelf", refocus: false);
                    if (TvDetailsOpen) CloseTvDetails("moved to the other shelf", refocus: false, animate: false);
                }
                MoveEntryToShelf(vm, other, "game menu");
                if (PadNavigator.FocusOf(this) is not FrameworkElement { IsVisible: true }) EnsureTvFocus();
            }, "Artwork, play time and settings go with it");
        }
        if (!GamesActive) // v1.70 VN Library's own removal (Game Shelf has Remove from Game Shelf below)
            GmAction("vnremove", "Remove from Library", "", () => GmGo("vnremove", () => ConfirmRemoveFromLibrary(vm, ctx.Anchor, "game menu")), "Game files, Steam and saves stay", opens: true);
        if (GamesActive && SteamViewGame(vm.Id) is null)
            GmAction("gsremove", "Remove from Game Shelf", "", () => GmGo("gsremove", () => ConfirmRemoveFromGameShelf(vm, ctx.Anchor, "game menu")), "Files and saves stay", opens: true);
    }

    // ---------- input ----------

    /// <summary>Controller (and the keyboard through it) while the menu is open.</summary>
    private bool HandleGameMenuPad(NavCommand cmd)
    {
        if (!GameMenuOpen || _gmCtx is null) return false;
        var f = PadNavigator.FocusOf(this) as FrameworkElement;
        bool inSide = f is not null && _gmSide!.IsAncestorOf(f);
        bool inBody = f is not null && _gmBody!.IsAncestorOf(f);
        if (!inSide && !inBody) { GmFocusSide(); if (cmd is not NavCommand.Back) return true; inSide = true; }
        cmd = cmd.Plain();
        switch (cmd)
        {
            case NavCommand.PrevTab or NavCommand.NextTab:
            {
                int at = Array.IndexOf(GmOrder, _gmSec), to = Math.Clamp(at + (cmd == NavCommand.NextTab ? 1 : -1), 0, GmOrder.Length - 1);
                if (to != at) GmSelect(GmOrder[to], focusSide: inSide, cmd == NavCommand.NextTab ? "RB" : "LB");
                return true;
            }
            case NavCommand.Back:
                if (inBody) { Cue(UiCue.Back, "game menu: to the sections"); GmFocusSide(); }
                else CloseGameMenu("B");
                return true;
            case NavCommand.Menu or NavCommand.Details or NavCommand.Window:
                return true;
        }
        if (inSide)
        {
            int at = Array.IndexOf(GmOrder, _gmSec);
            switch (cmd)
            {
                case NavCommand.Up when at > 0: GmSelect(GmOrder[at - 1], focusSide: true, "Up"); break;
                case NavCommand.Down when at < GmOrder.Length - 1: GmSelect(GmOrder[at + 1], focusSide: true, "Down"); break;
                case NavCommand.Right or NavCommand.Accept:
                    if (!GmFocusControl(null)) Log.Info($"Game menu: {GmName(_gmSec)} has no controls");
                    else Cue(UiCue.Navigate, "game menu: into the controls");
                    break;
            }
            QueueTvHints();
            return true;
        }
        // in the controls
        var fb = f as Button;
        if (fb is not null && _gmValues.TryGetValue(fb, out var step) && cmd is NavCommand.Left or NavCommand.Right)
        {
            step(cmd == NavCommand.Right ? 1 : -1);
            return true;
        }
        switch (cmd)
        {
            case NavCommand.Accept:
                if (fb is not null) PadNavigator.Activate(fb);
                return true;
            case NavCommand.Up or NavCommand.Down or NavCommand.Left or NavCommand.Right:
            {
                var moved = PadNavigator.Move(_gmBody!, cmd, null, (sv, d) => { });
                if (moved is not null) { GmReveal(moved); Cue(UiCue.Navigate, "game menu move"); }
                else if (cmd == NavCommand.Left) { Cue(UiCue.Back, "game menu: to the sections"); GmFocusSide(); }
                else if (cmd == NavCommand.Up) _gmScroll!.ScrollToTop();
                GmRenderHints();
                return true;
            }
        }
        return true;
    }

    /// <summary>Keyboard extras: Ctrl+Tab / Ctrl+Shift+Tab switch sections, Page Up / Page Down scroll the controls.</summary>
    private bool GameMenuKey(KeyEventArgs e)
    {
        if (!GameMenuOpen) return false;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        switch (key)
        {
            case Key.Tab when Keyboard.Modifiers.HasFlag(ModifierKeys.Control):
                HandleGameMenuPad(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? NavCommand.PrevTab : NavCommand.NextTab); return true;
            case Key.PageUp: _gmScroll!.ScrollToVerticalOffset(_gmScroll.VerticalOffset - 300); return true;
            case Key.PageDown: _gmScroll!.ScrollToVerticalOffset(_gmScroll.VerticalOffset + 300); return true;
            case Key.Escape or Key.Back: HandleGameMenuPad(NavCommand.Back); return true;
            case Key.Up: HandleGameMenuPad(NavCommand.Up); return true;
            case Key.Down: HandleGameMenuPad(NavCommand.Down); return true;
            case Key.Left: HandleGameMenuPad(NavCommand.Left); return true;
            case Key.Right: HandleGameMenuPad(NavCommand.Right); return true;
            case Key.Enter or Key.Space: HandleGameMenuPad(NavCommand.Accept); return true;
        }
        return false;
    }

    // ---------- toast ----------

    private Border? _toast;
    private TextBlock? _toastText, _toastSub, _toastIcon;
    private DispatcherTimer? _toastTimer;

    /// <summary>v1.54 a clear confirmation near the top of the TV screen ("Poster saved", "Already in this rotation"); fades after ~2.6 s.</summary>
    private void ShowTvToast(string text, bool ok = true, string? sub = null)
    {
        Log.Info($"Toast: {text}{(sub is null ? "" : $" ({sub})")}");
        if (!_tv) { _vm.SetStatus(sub is null ? text : $"{text} · {sub}", error: !ok); return; }
        if (_toast is null)
        {
            _toastIcon = new TextBlock { FontSize = 30, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 18, 0) };
            _toastIcon.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
            _toastText = new TextBlock { FontSize = 30, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White };
            _toastSub = new TextBlock { FontSize = 22, Foreground = new SolidColorBrush(Color.FromRgb(0xEA, 0xDF, 0xD9)), Margin = new Thickness(0, 2, 0, 0) };
            _toast = new Border
            {
                CornerRadius = new CornerRadius(22), Padding = new Thickness(30, 16, 36, 18), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 14, 0, 0), BorderThickness = new Thickness(2), Background = new SolidColorBrush(Color.FromArgb(0xF2, 0x1D, 0x15, 0x18)), IsHitTestVisible = false,
                Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { _toastIcon, new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _toastText, _toastSub } } } },
                LayoutTransform = TvScale, Visibility = Visibility.Collapsed,
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 30, ShadowDepth = 6, Direction = 270, Opacity = 0.5, Color = Colors.Black },
            };
            AutomationProperties.SetName(_toast, "Confirmation");
            Panel.SetZIndex(_toast, 990);
            Grid.SetRowSpan(_toast, 2);
            TvRoot.Children.Add(_toast);
        }
        _toastIcon!.Text = ok ? "" : "";
        if (ok) _toastIcon.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush"); else _toastIcon.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x8A, 0x80));
        if (ok) _toast.SetResourceReference(Border.BorderBrushProperty, "AccentBrush"); else _toast.BorderBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0x8A, 0x80));
        _toastText!.Text = text;
        _toastSub!.Text = sub ?? "";
        _toastSub.Visibility = sub is null ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetHelpText(_toast, sub is null ? text : $"{text} · {sub}");
        _toast.Visibility = Visibility.Visible;
        _toast.BeginAnimation(OpacityProperty, Animate ? new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)) : null);
        if (!Animate) _toast.Opacity = 1;
        _toastTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(2600), DispatcherPriority.Background, (_, _) =>
        {
            _toastTimer!.Stop();
            if (_toast is null) return;
            if (!Animate) { _toast.Visibility = Visibility.Collapsed; return; }
            var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(320));
            fade.Completed += (_, _) => { if (_toast.Opacity < 0.05) _toast.Visibility = Visibility.Collapsed; };
            _toast.BeginAnimation(OpacityProperty, fade);
        }, Dispatcher);
        _toastTimer.Stop(); _toastTimer.Start();
    }
}
