using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using VNLibrary.Controls;
using VNLibrary.Core;
using VNLibrary.Core.Input;
using VNLibrary.Core.Models;
using VNLibrary.Core.Vndb;
using VNLibrary.Services;
using VNLibrary.ViewModels;

namespace VNLibrary;

/// <summary>
/// v1.17 TV Mode polish: prompts that follow the last deliberate input (Xbox glyphs or keys), a footer that names what each
/// button really does, the on-demand Details panel (Y), and the search + reading-status filter on the TV Library.
/// </summary>
public partial class MainWindow
{
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);

    // ---------- Last deliberate input → prompts ----------

    /// <summary>Show controller prompts (true) or keyboard and mouse prompts (false).</summary>
    private bool _tvPadPrompts = true;
    /// <summary>Cursor position when controller prompts were last chosen; the pointer must really move away to switch back.</summary>
    private POINT? _tvCursorAnchor;
    private const int PointerSwitchDistance = 40; // px: a nudged mouse or a layout change under the cursor doesn't count

    private void InitTvPolish()
    {
        // v1.19: the Details panel's contents (artwork, scrolled text) follow its rounded corners.
        TvDetailsBody.SizeChanged += (_, e) => TvDetailsBody.Clip = new RectangleGeometry(new Rect(0, 0, e.NewSize.Width, e.NewSize.Height), 20.5, 20.5);
        // v1.20: soft edges show that the About / Screenshots part scrolls (top once scrolled, bottom while more is below).
        TvDetailsScroll.ScrollChanged += (_, _) =>
        {
            TvDetailsTopFade.Opacity = TvDetailsScroll.VerticalOffset > 1 ? 1 : 0;
            TvDetailsBottomFade.Opacity = TvDetailsScroll.VerticalOffset < TvDetailsScroll.ScrollableHeight - 1 ? 1 : 0;
        };
        TvDetailsScroll.SizeChanged += (_, e) => { if (TvDetailsOpen && Math.Abs(e.NewSize.Height - e.PreviousSize.Height) > 1) FitTvAbout(); };
        _pad.CommandReceived += (cmd, source) => { if (_tv) SetTvPrompts(true, $"controller {cmd} ({source})"); };
        AddHandler(PreviewKeyDownEvent, new KeyEventHandler((_, e) => { if (_tv && !IsModifierOnly(e)) SetTvPrompts(false, $"key {e.Key}"); }), true);
        AddHandler(PreviewMouseDownEvent, new MouseButtonEventHandler((_, _) => { if (_tv) SetTvPrompts(false, "mouse button"); }), true);
        AddHandler(PreviewMouseWheelEvent, new MouseWheelEventHandler((_, _) => { if (_tv) SetTvPrompts(false, "mouse wheel"); }), true);
        PreviewMouseMove += (_, _) =>
        {
            if (!_tv || !_tvPadPrompts || !GetCursorPos(out var p)) return;
            if (_tvCursorAnchor is not { } a) { _tvCursorAnchor = p; return; }
            if (Math.Abs(p.X - a.X) + Math.Abs(p.Y - a.Y) > PointerSwitchDistance) SetTvPrompts(false, "mouse moved");
        };
        _vm.PropertyChanged += (_, e) =>
        {
            if (!_tv) return;
            if (e.PropertyName is nameof(MainViewModel.SearchText) or nameof(MainViewModel.Filter)) UpdateTvFilterBar();
        };
        ((System.Collections.Specialized.INotifyCollectionChanged)_vm.View).CollectionChanged += (_, _) => { if (_tv) QueueTvListRefresh(); };
    }

    private static bool IsModifierOnly(KeyEventArgs e) =>
        (e.Key == Key.System ? e.SystemKey : e.Key) is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin;

    /// <summary>Starting TV Mode: prompts for whatever was used last (the controller unless a key or the mouse started it).</summary>
    private void InitTvPrompts()
    {
        var dev = InputManager.Current.MostRecentInputDevice;
        _tvPadPrompts = _pad.PadMode || dev is not (KeyboardDevice or MouseDevice);
        _tvCursorAnchor = GetCursorPos(out var p) ? p : null;
        UpdateTvGlyphs();
        Log.Info($"TV prompts: {(_tvPadPrompts ? "controller" : "keyboard and mouse")} (on entry)");
    }

    private void SetTvPrompts(bool pad, string why)
    {
        if (pad) _tvCursorAnchor = GetCursorPos(out var p) ? p : null;
        if (_tvPadPrompts == pad) return;
        _tvPadPrompts = pad;
        Log.Info($"TV prompts: {(pad ? "controller" : "keyboard and mouse")} ({why})");
        UpdateTvGlyphs();
        QueueTvHints();
    }

    /// <summary>Header and footer switch together: bumpers on the tabs (controller) or the Esc key on Desktop Mode (keyboard).</summary>
    private void UpdateTvGlyphs()
    {
        // v1.22: the bumper glyphs sit on the tab each bumper goes to (Library ↔ Continue ↔ Want to read).
        bool onLibrary = _tvPage == LibraryPage.Library, onContinue = _tvPage == LibraryPage.Continue, onWant = _tvPage == LibraryPage.WantToRead;
        TvLbGlyph.Content = _tvPadPrompts && onContinue ? PadGlyph("LB") : null;
        // v1.23: the glyph beside Continue is RB from Library and LB from Want to read (the tab each bumper goes to).
        TvRbGlyphContinue.Content = _tvPadPrompts && onLibrary ? PadGlyph("RB") : _tvPadPrompts && onWant ? PadGlyph("LB") : null;
        TvRbGlyph.Content = _tvPadPrompts && onContinue ? PadGlyph("RB") : null;
        TvEscGlyph.Content = _tvPadPrompts ? null : KeyGlyph("Esc", 0.85);
        TvWindowGlyph.Content = _tvPadPrompts ? PadGlyph("≡", 0.8) : null;
        TvWantMoreGlyph.Content = _tvPadPrompts ? PadGlyph("X", 0.8) : null;
        TvTabLibrary.ToolTip = onLibrary ? "Library" : onContinue ? (_tvPadPrompts ? "Library (LB)" : "Library (Ctrl+Shift+Tab)") : "Library";
        TvTabContinue.ToolTip = onContinue ? "Continue" : _tvPadPrompts ? (onLibrary ? "Continue (RB)" : "Continue (LB)") : (onLibrary ? "Continue (Ctrl+Tab)" : "Continue (Ctrl+Shift+Tab)");
        TvTabWishlist.ToolTip = onWant ? "Want to read" : onContinue ? (_tvPadPrompts ? "Want to read (RB)" : "Want to read (Ctrl+Tab)") : "Want to read";
    }

    // ---------- Glyphs ----------

    private static readonly Color XboxA = Color.FromRgb(0x3F, 0xA3, 0x3A), XboxB = Color.FromRgb(0xD8, 0x3A, 0x34),
        XboxX = Color.FromRgb(0x2B, 0x7B, 0xD6), XboxY = Color.FromRgb(0xE8, 0xB4, 0x16);

    /// <summary>Xbox-style prompt: a round, coloured A/B/X/Y badge, or a compact bumper for LB/RB.</summary>
    private static FrameworkElement PadGlyph(string button, double scale = 1)
    {
        if (button is "LB" or "RB")
        {
            // A bumper: wide, flat, rounded more on the outer top corner (like the shoulder button itself).
            var r = button == "LB" ? new CornerRadius(13, 6, 5, 5) : new CornerRadius(6, 13, 5, 5);
            return new Border
            {
                Width = 46 * scale, Height = 28 * scale, CornerRadius = r, Background = new SolidColorBrush(Color.FromRgb(0x3A, 0x34, 0x36)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0xA0, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1.5),
                Child = new TextBlock { Text = button, FontSize = 14 * scale, FontWeight = FontWeights.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
        }
        if (button is "RS" or "LS")
        {
            // v1.21 a thumbstick: a dark round cap with a concave ring and the stick's name, with up / down notches.
            var cap = new Grid { Width = 40 * scale, Height = 40 * scale };
            cap.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(20 * scale), Background = new SolidColorBrush(Color.FromRgb(0x3A, 0x34, 0x36)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0xA0, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1.5),
            });
            cap.Children.Add(new Border { Margin = new Thickness(6 * scale), CornerRadius = new CornerRadius(14 * scale), BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1) });
            cap.Children.Add(new TextBlock { Text = button, FontSize = 13 * scale, FontWeight = FontWeights.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            var arrows = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 0,4 L 4,0 L 8,4 Z M 0,30 L 8,30 L 4,34 Z"), Fill = new SolidColorBrush(Color.FromArgb(0xD0, 0xFF, 0xFF, 0xFF)),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -2 * scale, 0, 0),
                RenderTransform = new ScaleTransform(scale * 1.05, scale * 1.05), RenderTransformOrigin = new Point(0.5, 0.5),
            };
            cap.Children.Add(arrows);
            return cap;
        }
        if (button == "≡")
        {
            // v1.20 the Menu (Start) button: a small dark round button with three lines, like on the controller.
            return new Border
            {
                Width = 36 * scale, Height = 36 * scale, CornerRadius = new CornerRadius(18 * scale), Background = new SolidColorBrush(Color.FromRgb(0x3A, 0x34, 0x36)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0xA0, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1.5),
                Child = new TextBlock { Text = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 15 * scale, Foreground = Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
        }
        var c = button switch { "A" => XboxA, "B" => XboxB, "X" => XboxX, _ => XboxY };
        return new Border
        {
            Width = 36 * scale, Height = 36 * scale, CornerRadius = new CornerRadius(18 * scale), Background = new SolidColorBrush(c),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x59, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1.5),
            Child = new TextBlock
            {
                Text = button, FontSize = 19 * scale, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Foreground = button == "Y" ? new SolidColorBrush(Color.FromRgb(0x2A, 0x20, 0x00)) : Brushes.White, Margin = new Thickness(0, 0, 0, 1),
            },
        };
    }

    /// <summary>A keycap: one glyph per key ("Menu", "Ctrl+Tab" and "Esc" are each a single cap).</summary>
    private static FrameworkElement KeyGlyph(string key, double scale = 1) => new Border
    {
        MinWidth = 36 * scale, Height = 34 * scale, CornerRadius = new CornerRadius(7 * scale), Padding = new Thickness(10 * scale, 0, 10 * scale, 2 * scale),
        Background = new SolidColorBrush(Color.FromArgb(0x2E, 0xFF, 0xFF, 0xFF)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF)),
        BorderThickness = new Thickness(1, 1, 1, 2.5),
        Child = key == "Menu"
            ? new StackPanel
            {
                Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new TextBlock { Text = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 13 * scale, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 7 * scale, 0) },
                    new TextBlock { Text = "Menu", FontSize = 15 * scale, FontWeight = FontWeights.Bold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center },
                },
            }
            : new TextBlock { Text = key, FontSize = 15 * scale, FontWeight = FontWeights.Bold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center },
    };

    // ---------- Footer ----------

    private sealed record TvHint(string Pad, string Key, string Text, Action Run);

    /// <summary>The buttons that act on what has focus, each labelled with what it really does. Clicking a hint does the same.</summary>
    private void UpdateTvHints()
    {
        if (!_tv) return;
        bool pad = _tvPadPrompts;
        var f = Keyboard.FocusedElement as FrameworkElement ?? PadNavigator.FocusOf(this) as FrameworkElement;
        var hints = new List<TvHint>();
        void Add(string p, string k, string text, Action run) => hints.Add(new TvHint(p, k, text, run));
        Action Cmd(NavCommand c) => () => HandleTvPad(c);

        if (TvWelcomeOpen) // v1.26 welcome screen
        {
            Add("A", "Enter", "Start", () => LeaveTvWelcome("footer"));
            Add("≡", "", "Start", () => LeaveTvWelcome("footer"));
        }
        else if (OskOpen) // v1.25 on-screen keyboard
        {
            Add("A", "", "Type", () => HandleOskPad(NavCommand.Accept));
            Add("X", "Backspace", "Delete", () => HandleOskPad(NavCommand.Menu));
            Add("Y", "Space", "Space", () => HandleOskPad(NavCommand.Details));
            Add("≡", "Enter", "Done", () => HandleOskPad(NavCommand.Window));
            Add("B", "Esc", "Cancel", () => HandleOskPad(NavCommand.Back));
        }
        else if (NoteOverlay.Visibility == Visibility.Visible)
        {
            Add("A", "", "Select", Cmd(NavCommand.Accept));
            if (!pad) Add("", "Ctrl+Enter", "Save note", () => CloseNoteEditor(save: true));
            Add("B", "Esc", "Cancel", () => CloseNoteEditor(save: false));
        }
        else if (ShuffleOpen)
        {
            // v1.24 Pick something
            Add("A", "Enter", "Choose", Cmd(NavCommand.Accept));
            Add("B", "Esc", "Close", () => CloseShuffle("footer"));
        }
        else if (DiscoverOpen && f is not ComboBoxItem)
        {
            // v1.24 Discover page
            Add("A", "Enter", f is TextBox ? "Type (on-screen keyboard)" : "Select", Cmd(NavCommand.Accept));
            Add("B", "Esc", "Back", Cmd(NavCommand.Back));
        }
        else if (TvCollectionsOpen && !TvSheetOpen)
        {
            // v1.24 My Collections
            Add("A", "Enter", f?.Tag is "colmanage" ? "Manage collections" : "Show its games", Cmd(NavCommand.Accept));
            if (f?.DataContext is CollectionTile { Id: Guid tid }) // v1.26
            {
                if (_vm.SmartRules.Get(tid) is not null) Add("X", "Menu", "Edit rule, rename or delete", Cmd(NavCommand.Menu));
                else if (_vm.Collections.Get(tid) is not null) Add("X", "Menu", "Rename or delete", Cmd(NavCommand.Menu));
            }
            Add("B", "Esc", "Back", Cmd(NavCommand.Back));
        }
        else if (TvControllerOpen && f is not ComboBoxItem)
        {
            // v1.24 controller settings page
            Add("A", "Enter", f is CheckBox or RadioButton ? "Select" : "Choose", Cmd(NavCommand.Accept));
            Add("B", "Esc", "Cancel", () => _tvCtl?.Cancel());
        }
        else if (f is MenuItem or ComboBoxItem)
        {
            Add("A", "Enter", "Choose", () => { if (f is MenuItem mi) PadNavigator.Activate(mi); });
            Add("B", "Esc", "Close menu", CloseOpenMenus);
        }
        else if (PickerOverlay.Visibility == Visibility.Visible)
        {
            // v1.18 picker: what A does on the focused control, Y for a result's details, B closes.
            string tag = f?.Tag as string ?? "";
            var row = f?.DataContext as PickRowViewModel;
            string? a = tag switch
            {
                "pshow" => "Details",
                "pplay" or "splay" => "Play",
                "pqueue" or "squeue" => row?.IsQueued == true ? "Remove from Play Next" : "Add to Play Next",
                "psurprise" => "Surprise me",
                "sagain" => "Pick again",
                "preset" => "Reset filters",
                "prelax" => "Loosen this filter",
                "pupdate" => "Update from VNDB",
                "pclose" => "Close",
                _ when tag.StartsWith("pf-") => "Choose",
                _ => null,
            };
            if (a is not null) Add("A", "Enter", a, Cmd(NavCommand.Accept));
            if (row is not null && PickList.IsAncestorOf(f!) && tag != "pshow") Add("Y", "", "Details", () => HandlePickerPad(NavCommand.Details));
            Add("B", "Esc", "Close picker", () => ClosePicker("footer"));
        }
        else if (TvSheetOpen)
        {
            string choose = (f as Button) is { } fb && TvSheetRows.IsAncestorOf(fb) ? System.Windows.Automation.AutomationProperties.GetName(fb) : "";
            Add("A", "Enter", choose.Length is > 0 and <= 28 ? choose : "Choose", Cmd(NavCommand.Accept)); // v1.25: the real action when it's short
            if (_tvSheetShortcuts.ContainsKey("Y")) Add("Y", "I", "Details", Cmd(NavCommand.Details));
            if (_tvSheetShortcuts.ContainsKey("X")) Add("X", "Menu", "More actions", Cmd(NavCommand.Menu));
            Add("B", "Esc", _tvSheetBack is null ? "Close" : "Back", () => HandleTvSheetPad(NavCommand.Back)); // v1.22: sub-pages go back
        }
        else if (DetailsOverlay.Visibility == Visibility.Visible || DescriptionOverlay.Visibility == Visibility.Visible || ViewerOverlay.Visibility == Visibility.Visible
                 || OwnedWindows.OfType<Window>().Any(w => w.IsVisible))
        {
            if (DescriptionOverlay.Visibility == Visibility.Visible && TvCanStickScroll()) Add("RS", "PgUp/PgDn", "Scroll", () => { });
            if (ViewerOverlay.Visibility == Visibility.Visible) // v1.25 the viewer's own actions
            {
                if (!_viewerClean && ViewerToolbar.IsAncestorOf(f ?? this)) Add("A", "Enter", f is null ? "Choose" : System.Windows.Automation.AutomationProperties.GetName(f), Cmd(NavCommand.Accept));
                else if (!_viewerClean) Add("", "↓", "Copy / save", () => HandleViewerPad(NavCommand.Down));
                Add("Y", "H", _viewerClean ? "Show controls" : "Hide controls", () => HandleViewerPad(NavCommand.Details));
            }
            Add("B", "Esc", ViewerOverlay.Visibility == Visibility.Visible && _viewerClean ? "Show controls" : "Close", ViewerOverlay.Visibility == Visibility.Visible ? () => HandleViewerPad(NavCommand.Back) : CloseOverlays);
        }
        else if (TvDetailsOpen)
        {
            string? da = (f?.Tag as string) switch
            {
                "dplay" => "Play", "dclose" => "Close details", "dmore" or "dabout" => "Read the full text", "dshot" => "View screenshot", "dstatus" => "Set status",
                "dnote" => (TvDetails.DataContext as EntryViewModel)?.NoteActionText ?? "Note",
                "dtabv" => TvShotTabVndb.IsChecked == true ? null : "Show VNDB screenshots",
                "dtabm" => TvShotTabMine.IsChecked == true ? null : "Show my screenshots",
                "dall" => "View all screenshots",
                _ => null,
            };
            if (da is not null) Add("A", "Enter", da, Cmd(NavCommand.Accept));
            // v1.21: the right stick reads About and Screenshots without leaving the focused button.
            if (TvCanStickScroll()) Add("RS", "PgUp/PgDn", "Scroll", () => { });
            Add("X", "Menu", f?.Tag is "dshot" ? "Picture actions" : "Game menu", Cmd(NavCommand.Menu)); // v1.25
            Add("B", "Esc", "Close details", () => CloseTvDetails("footer"));
        }
        else
        {
            string tag = f?.Tag as string ?? "";
            bool onGame = TvGameOf(f) is not null;
            var qrow = f?.DataContext as PlayNextRowViewModel;
            string? a = tag switch
            {
                "play" or "cover" or "qplay" => "Play",
                "qup" => "Move up",
                "qdown" => "Move down",
                "qremove" => "Remove from Play Next",
                "pick" => "Pick from my library",
                "discover" => "Discover on VNDB",
                "wishlist" => "Open Want to read",
                "settings" => "Open Settings",
                "note" => (f!.DataContext as EntryViewModel)?.NoteActionText ?? "Note",
                "status" => "Set status",
                "details" => "Details",
                "browse" => "Browse Library",
                "add" => "Add a novel",
                "statusfilter" => "Choose status",
                "collections" => "Choose collection",
                "clearfilter" => "Clear search and status",
                "allgames" => "Show all games",
                // v1.23 Want to read page
                "wcover" => "Choose",
                "wprimary" => (f as Button) is not null ? TvWantPrimaryText.Text : null,
                "wrefresh" => TvWantRefreshText.Text,
                "wvndb" => "Open on VNDB",
                "wmore" => "Manage saved title",
                "wshots" => TvWantShotsText.Text, // v1.25
                "wdiscover" => "Discover on VNDB",
                "search" => pad ? "Type (on-screen keyboard)" : null,
                _ when ReferenceEquals(f, TvDesktopButton) => "Desktop Mode",
                "window" => "Window menu",
                _ when ReferenceEquals(f, TvTabLibrary) => _tvPage == LibraryPage.Library ? null : "Open Library",
                _ when ReferenceEquals(f, TvTabContinue) => _tvPage == LibraryPage.Continue ? null : "Open Continue",
                _ when ReferenceEquals(f, TvTabWishlist) => _tvPage == LibraryPage.WantToRead ? null : "Open Want to read",
                _ => null,
            };
            if (a is not null) Add("A", "Enter", a, Cmd(NavCommand.Accept));
            if (onGame && tag != "details") Add("Y", "I", "Details", Cmd(NavCommand.Details));
            if (onGame) Add("X", "Menu", "Game menu", Cmd(NavCommand.Menu));
            if (_tvPage == LibraryPage.WantToRead && _want is not null && tag is "wcover" or "wprimary" or "wrefresh" or "wvndb" or "wshots") Add("X", "Menu", "Manage saved title", Cmd(NavCommand.Menu)); // v1.25: same sheet as the button
            if (!pad && _tvPage != LibraryPage.WantToRead) Add("", "Ctrl+Tab", _tvPage == LibraryPage.Library ? "Continue" : "Want to read", Cmd(NavCommand.NextTab));
            // (Controller: the tabs show LB / RB on the tab each one goes to, so the footer doesn't repeat them.)
            if (!pad && qrow is not null && tag != "qremove") Add("", "Del", "Remove", () => RemoveFromPlayNext(qrow.Id, "footer", refocus: true, tag));
            string back = tag switch
            {
                // v1.26: B in an opened collection goes back to its My Collections tile (TvBack), so say so.
                "cover" or "allgames" or "noresultsclear" when _tvPage == LibraryPage.Library && _vm.HasActiveCollection => "My Collections",
                "note" or "status" or "details" => "Back to Play",
                "qup" or "qdown" or "qremove" when qrow is { CanPlay: true } => "Back to Play",
                "pick" or "discover" or "wishlist" => "Back to games",
                "wprimary" or "wrefresh" or "wvndb" or "wmore" => "Back to posters",
                "search" or "statusfilter" or "clearfilter" or "collections" or "allgames" => "Back to games",
                _ when ReferenceEquals(f, TvDesktopButton) || ReferenceEquals(f, TvWindowButton) || ReferenceEquals(f, TvSettingsButton) || ReferenceEquals(f, TvTabLibrary) || ReferenceEquals(f, TvTabContinue) || ReferenceEquals(f, TvTabWishlist) => "Back to games",
                _ => "Exit TV Mode…",
            };
            if (pad) Add("B", "", back, Cmd(NavCommand.Back));
            else if (tag == "search") Add("", "Esc", "Back to games", () => TvBack(f, true));
            else Add("", "Esc", "Desktop Mode", () => ExitTvMode("footer"));
            if (!pad && onGame && tag == "cover") Add("", "Ctrl+F", "Search", FocusTvSearch);
            // v1.20: minimize or exit with the controller alone (Menu ≡ opens the Window menu from anywhere).
            if (pad && tag != "window") Add("≡", "", "Minimize / Exit", () => OpenWindowMenu(null, "footer"));
        }

        TvHints.Children.Clear();
        foreach (var h in hints)
        {
            string glyph = pad ? h.Pad : h.Key;
            if (glyph.Length == 0) glyph = pad ? h.Key : h.Pad; // e.g. Ctrl+Enter has no controller button
            if (glyph.Length == 0) continue;
            TvHints.Children.Add(HintView(glyph, h.Text, pad && h.Pad.Length > 0, h.Run));
        }
        System.Windows.Automation.AutomationProperties.SetHelpText(TvHints, string.Join("; ", hints.Select(h => $"{(pad ? h.Pad : h.Key)}: {h.Text}")));
    }

    private FrameworkElement HintView(string glyph, string text, bool padGlyph, Action run)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(padGlyph ? PadGlyph(glyph) : KeyGlyph(glyph));
        row.Children.Add(new TextBlock { Text = text, FontSize = 20, Margin = new Thickness(12, 0, 0, 1), VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)FindResource("TextBrush") });
        var b = new Border { Child = row, Margin = new Thickness(0, 0, 34, 0), Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = text };
        // Mouse: the hint does what the button does (on press: the prompts may switch to keyboard glyphs right after).
        b.MouseLeftButtonDown += (_, e) => { e.Handled = true; Dispatcher.BeginInvoke(run, DispatcherPriority.Input); };
        System.Windows.Automation.AutomationProperties.SetName(b, $"{glyph}: {text}");
        return b;
    }

    private void CloseOpenMenus()
    {
        if (Keyboard.FocusedElement is DependencyObject d && PadNavigator.FindAncestor<ContextMenu>(d) is { } cm) cm.IsOpen = false;
    }

    // ---------- Details panel (Y) ----------

    private bool TvDetailsOpen => TvDetails.Visibility == Visibility.Visible;
    /// <summary>v1.25: set while Details plays its close animation; running it finishes the close at once.</summary>
    private Action? _tvDetailsFinishClose;
    /// <summary>The control that opened the panel (game id, Tag, page): focus goes back to it on close.</summary>
    private (Guid Id, string Part, LibraryPage Page)? _tvDetailsFrom;
    private int _tvDetailsVersion, _tvShotsVersion;

    private void TvDetails_Click(object sender, RoutedEventArgs e)
    {
        if (RowEntry(sender) is { } vm) OpenTvDetails(vm, (sender as FrameworkElement)?.Tag as string ?? "details", "Details button");
    }
    private void TvDetailsPlay_Click(object sender, RoutedEventArgs e) { if (TvDetails.DataContext is EntryViewModel vm) Launch(vm, "TV Mode details"); }
    private void TvDetailsClose_Click(object sender, RoutedEventArgs e) => CloseTvDetails("Close button");

    /// <summary>Y / I on a game: open its details (or close them when open).</summary>
    private void ToggleTvDetails(FrameworkElement? f, string how)
    {
        if (TvDetailsOpen) { CloseTvDetails(how); return; }
        var vm = TvGameOf(f); // v1.18: Play Next rows too (not a deleted game's row)
        if (vm is null) { Log.Info($"TV Mode: Details ({how}) ignored: no game has focus"); return; }
        OpenTvDetails(vm, f!.Tag as string ?? "play", how);
    }

    /// <summary>One screenshot tile in the TV Details panel (opens the shared viewer at its index, in its source).</summary>
    public sealed record TvShot(ImageSource? Image, string Name, int Index, bool Personal, string Label)
    {
        public bool HasLabel => Label.Length > 0;
    }

    private EntryViewModel? _tvDetailsWatched;
    /// <summary>Library: how far the covers slid left so the opening cover stays visible beside the panel.</summary>
    private double _tvGridShift;
    /// <summary>v1.20: the screenshot source shown in TV Details, and the one the user picked (kept while the app runs).</summary>
    private ShotSource _tvShotSource = ShotSource.Vndb;
    private ShotSource? _tvShotChoice;
    private bool _tvSyncingShotTabs;

    private void OpenTvDetails(EntryViewModel vm, string part, string how)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        bool first = !_tvDetailsOpenedOnce;
        _tvDetailsOpenedOnce = true;
        if (TvDetailsOpen) CloseTvDetails("replaced", refocus: false, animate: false);
        _tvDetailsReturn = null; // v1.24: set again by the game menu when it opened Details
        _tvDetailsLastHeader = null;
        _tvDetailsFrom = (vm.Id, part, _tvPage);
        var scroll = _tvPage == LibraryPage.Library ? TvLibraryScroll : TvContinueScroll;
        double offset = scroll.VerticalOffset;
        if (!ReferenceEquals(_vm.Selected, vm)) _vm.Selected = vm;
        TvDetails.DataContext = vm;
        WatchTvDetails(vm);
        FillTvDetailsText(vm);
        RefreshSaves(vm, "TV Details opened"); // v1.23 Phase 5A
        TvDetailsDescription.Text = vm.HasDescription ? vm.Description : "No description yet.";
        TvDetailsDescription.FontStyle = vm.HasDescription ? FontStyles.Normal : FontStyles.Italic;
        TvDetailsMore.Visibility = Visibility.Collapsed;
        TvDetailsWide.Visibility = TvDetailsCoverHost.Visibility = Visibility.Collapsed;
        TvDetailsWide.Source = null; TvDetailsCover.Source = null;
        // The panel shows at once with the game's colours; artwork and screenshots fill in when decoded (never on this thread).
        TvDetailsArtTint.Background = new SolidColorBrush(Color.FromArgb(0xFF, 0x22, 0x1A, 0x1D));
        PrepareTvShots(vm);
        int v = ++_tvDetailsVersion;
        LoadTvDetailsArt(vm, v);
        LoadTvShots(vm, _tvShotSource);
        TvDetailsScroll.ScrollToTop();
        TvDetails.Visibility = Visibility.Visible;
        UpdateTvEmptyStates(); // Continue: the panel replaces the large poster (the rows keep their width)
        TvRoot.UpdateLayout();
        FitTvAbout();
        scroll.ScrollToVerticalOffset(Math.Min(offset, scroll.ScrollableHeight)); // keep the page where it was
        // Library: the covers stay where they are; if the opening cover would sit under the panel, the grid slides left by
        // whole columns so it stays in view (and slides back on close).
        double shift = _tvPage == LibraryPage.Library ? TvGridShiftFor(vm) : 0;
        SlideTvGrid(shift);
        double uiMs = sw.Elapsed.TotalMilliseconds;
        _tvDetailsSettleAt = Environment.TickCount64 + (Animate ? 200 : 0);
        if (Animate)
        {
            var dur = TimeSpan.FromMilliseconds(190);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            // v1.20: the panel slides as one cached bitmap (at screen resolution), so a frame is a texture move instead of a
            // re-render of text, images and shadow; the cache is dropped once it has arrived so text is crisp again.
            if (!LegacyDetails) TvDetails.CacheMode = new BitmapCache(TvScale.ScaleX * VisualTreeHelperDpi()) { SnapsToDevicePixels = true };
            var slide = new DoubleAnimation(48, 0, dur) { EasingFunction = ease };
            slide.Completed += (_, _) => { if (v == _tvDetailsVersion) TvDetails.CacheMode = null; };
            TvDetailsShift.BeginAnimation(TranslateTransform.XProperty, slide);
            TvDetails.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, dur) { EasingFunction = ease });
            MeasureTvTransition($"details open{(first ? " (first)" : "")}", uiMs, 190);
        }
        else { TvDetailsShift.BeginAnimation(TranslateTransform.XProperty, null); TvDetails.BeginAnimation(OpacityProperty, null); TvDetails.Opacity = 1; }
        Dispatcher.BeginInvoke(() =>
        {
            if (TvPart(_tvPage == LibraryPage.Library ? TvLibraryList : TvRecentList, vm, part) is { } opener && _tvPage == LibraryPage.Continue) TvReveal(opener);
            PadNavigator.SetFocus(TvDetailsPlay);
            QueueTvHints();
            Log.Info($"TV Mode: details for '{vm}' opened ({how}) from {part} on {_tvPage}; grid shift {shift:0}; UI work {uiMs:0} ms{(first ? " (first open)" : "")}; focus {PadNavigator.DescribeFocus(this)}");
        }, DispatcherPriority.Loaded);
    }

    private bool _tvDetailsOpenedOnce, _tvDetailsWarm;
    /// <summary>When the opening slide ends (Environment.TickCount64): decoded pictures wait until then, so the slide never stalls.</summary>
    private long _tvDetailsSettleAt;

    /// <summary>Run <paramref name="apply"/> once the panel has finished sliding in (at once if it already has).</summary>
    private void AfterTvDetailsSettled(Action apply)
    {
        long wait = LegacyDetails ? 0 : _tvDetailsSettleAt - Environment.TickCount64;
        if (wait <= 0) { apply(); return; }
        var t = new DispatcherTimer(TimeSpan.FromMilliseconds(wait + 16), DispatcherPriority.Normal, (s, _) => { ((DispatcherTimer)s!).Stop(); apply(); }, Dispatcher);
        t.Start();
    }

    /// <summary>A picture that arrives after the panel is open fades in instead of popping.</summary>
    private void FadeInPicture(UIElement e)
    {
        if (!Animate) return;
        e.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));
    }
    /// <summary>Verification switch (VNLIBRARY_DEBUG_LEGACY_DETAILS=1): no pre-warm and no cached slide, for before/after timing.</summary>
    private static readonly bool LegacyDetails = Environment.GetEnvironmentVariable("VNLIBRARY_DEBUG_LEGACY_DETAILS") == "1";

    /// <summary>
    /// v1.20: build the Details panel's visuals once, invisibly, shortly after TV Mode opens (templates, text layout, the glow
    /// shaders of its buttons), so the first real open costs the same as later ones. Done inside one dispatcher operation, so
    /// nothing is ever drawn and the page doesn't move.
    /// </summary>
    private void WarmTvDetails()
    {
        if (_tvDetailsWarm || !_tv || TvDetailsOpen || TvRoot.ActualWidth <= 0 || LegacyDetails) return;
        _tvDetailsWarm = true;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var vm = _vm.Selected ?? _vm.Entries.FirstOrDefault();
        TvDetails.DataContext = vm;
        TvDetailsDescription.Text = vm?.Description ?? "";
        TvDetails.Opacity = 0;
        TvDetails.Visibility = Visibility.Visible;
        TvDetails.UpdateLayout();
        TvDetails.Visibility = Visibility.Collapsed;
        TvDetails.DataContext = null;
        TvDetails.Opacity = 1;
        Log.Info($"TV Mode: details panel prepared in {sw.Elapsed.TotalMilliseconds:0} ms (first open stays smooth)");
    }

    /// <summary>
    /// Frame timing of a transition (logged): frames drawn during it, the longest gap between two frames, the first frame's
    /// delay, any UI-thread operation over 40 ms (named) and garbage collections meanwhile.
    /// </summary>
    private void MeasureTvTransition(string what, double uiMs, int durationMs)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        double last = 0, worst = 0, firstFrame = -1;
        int frames = 0;
        var gaps = new List<int>();
        int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
        TimeSpan lastStamp = TimeSpan.Zero;
        // Any UI-thread operation over 40 ms meanwhile is named in the log (what blocked the slide).
        var slow = new List<string>();
        var started = new Dictionary<DispatcherOperation, double>();
        var method = typeof(DispatcherOperation).GetField("_method", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        DispatcherHookEventHandler onStart = (_, e) => started[e.Operation] = sw.Elapsed.TotalMilliseconds;
        DispatcherHookEventHandler onDone = (_, e) =>
        {
            if (!started.Remove(e.Operation, out var t0)) return;
            double ms = sw.Elapsed.TotalMilliseconds - t0;
            if (ms > 40) slow.Add($"{(method?.GetValue(e.Operation) as Delegate)?.Method.Name ?? "?"}@{e.Operation.Priority} {ms:0} ms at {t0:0}");
        };
        Dispatcher.Hooks.OperationStarted += onStart;
        Dispatcher.Hooks.OperationCompleted += onDone;
        void OnRendering(object? s, EventArgs e)
        {
            if (e is RenderingEventArgs r) { if (r.RenderingTime == lastStamp) return; lastStamp = r.RenderingTime; }
            double now = sw.Elapsed.TotalMilliseconds;
            if (now > durationMs + 40)
            {
                CompositionTarget.Rendering -= OnRendering;
                Dispatcher.Hooks.OperationStarted -= onStart;
                Dispatcher.Hooks.OperationCompleted -= onDone;
                Log.Info($"Timing: {what}{(LegacyDetails ? " [smoothing off]" : "")}: UI work {uiMs:0} ms, first frame after {firstFrame:0} ms, {frames} frames during the {durationMs} ms slide, longest frame gap {worst:0} ms, GCs {GC.CollectionCount(0) - g0}/{GC.CollectionCount(1) - g1}/{GC.CollectionCount(2) - g2}; gaps {string.Join(" ", gaps)}{(slow.Count > 0 ? $"; slow: {string.Join(", ", slow)}" : "")}");
                return;
            }
            if (firstFrame < 0) firstFrame = now;
            else { worst = Math.Max(worst, now - last); gaps.Add((int)Math.Round(now - last)); }
            last = now;
            frames++;
        }
        CompositionTarget.Rendering += OnRendering;
    }

    /// <summary>Status, edition and play information (refreshed when they change while the panel is open).</summary>
    private void FillTvDetailsText(EntryViewModel vm)
    {
        TvDetailsStatus.Text = vm.HasStatus ? vm.StatusText : "No status";
        TvDetailsEdition.Text = vm.DetailsEditionText;
        TvDetailsPlayInfo.Text = vm.PlayInfoText ?? "Not played yet";
        System.Windows.Automation.AutomationProperties.SetName(TvDetailsPlayRow, $"Play information: {TvDetailsPlayInfo.Text}");
    }

    private void WatchTvDetails(EntryViewModel? vm)
    {
        if (_tvDetailsWatched is not null) _tvDetailsWatched.PropertyChanged -= OnTvDetailsVmChanged;
        _tvDetailsWatched = vm;
        if (vm is not null) vm.PropertyChanged += OnTvDetailsVmChanged;
    }

    private void OnTvDetailsVmChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (sender is not EntryViewModel vm || !TvDetailsOpen || !ReferenceEquals(TvDetails.DataContext, vm)) return;
        FillTvDetailsText(vm);
        // A screenshot taken (or VNDB data arriving) while the panel is open: counts and tiles follow.
        if (e.PropertyName is nameof(EntryViewModel.PersonalThumbs) or nameof(EntryViewModel.ShotThumbs) or nameof(EntryViewModel.HasScreenshots))
        {
            PrepareTvShots(vm, keepSource: true);
            LoadTvShots(vm, _tvShotSource);
        }
    }

    /// <summary>
    /// v1.20 About: as many lines as the scrolling part of the panel has room for (its real height at this resolution), leaving
    /// the Screenshots heading peeking in below so it's clear there's more. Read more appears only when text is really hidden.
    /// </summary>
    private void FitTvAbout()
    {
        var tb = TvDetailsDescription;
        if (TvDetails.DataContext is not EntryViewModel { HasDescription: true })
        {
            tb.MaxHeight = double.PositiveInfinity;
            TvDetailsMore.Visibility = Visibility.Collapsed;
            return;
        }
        double lineH = tb.LineHeight;
        double width = Math.Max(100, TvDetailsScrollContent.ActualWidth > 0 ? TvDetailsScrollContent.ActualWidth : 612);
        var probe = new TextBlock { Text = tb.Text, FontSize = tb.FontSize, FontFamily = tb.FontFamily, LineHeight = lineH,
            LineStackingStrategy = tb.LineStackingStrategy, TextWrapping = TextWrapping.Wrap };
        probe.Measure(new Size(width, double.PositiveInfinity));
        int total = (int)Math.Round(probe.DesiredSize.Height / lineH);
        double viewport = TvDetailsScroll.ViewportHeight > 0 ? TvDetailsScroll.ViewportHeight : TvDetailsScroll.ActualHeight;
        // Above the text: the content's top margin and the About heading; below it: Read more and a peek at Screenshots.
        double above = TvDetailsScrollContent.Margin.Top + TvDetailsAboutHeading.ActualHeight + TvDetailsAbout.Margin.Top;
        double below = 16 + 54 + 14; // Read more (margin + height) and a little air; Screenshots follow below (the bottom fade shows there's more)
        var (lines, hidden) = AboutFit.Lines(viewport - above - below, lineH, total, minLines: 4);
        tb.MaxHeight = lines * lineH + 0.5;
        TvDetailsMore.Visibility = hidden ? Visibility.Visible : Visibility.Collapsed;
        Log.Info($"TV Mode: About shows {lines} of {total} lines ({(hidden ? "Read more" : "complete")}; room {viewport - above - below:0} at {width:0} wide)");
    }

    private void TvDetailsMore_Click(object sender, RoutedEventArgs e)
    {
        if (TvDetails.DataContext is not EntryViewModel vm) return;
        if (!ReferenceEquals(_vm.Selected, vm)) _vm.Selected = vm;
        _focusBeforeOverlay = sender as IInputElement ?? TvDetailsMore; // v1.24: Read more or About's text
        DescriptionScroll.ScrollToTop();
        DescriptionOverlay.Visibility = Visibility.Visible;
        if (Animate) PanelEntrance(DescriptionOverlay, 160, 10); // v1.25
        PadNavigator.SetFocus(DescriptionCloseButton);
        QueueTvHints();
        Log.Info($"TV Mode: Read more for '{vm}'");
    }

    // ---------- Screenshots: VNDB and My screenshots ----------

    /// <summary>Counts on both tabs (no file access) and the source that opens first.</summary>
    private void PrepareTvShots(EntryViewModel vm, bool keepSource = false)
    {
        int vndb = vm.Gallery.Count, mine = vm.Personal.Count;
        if (!keepSource) _tvShotSource = ShotSourcePick.Default(vndb, mine, _tvShotChoice);
        TvShotCountVndb.Text = vndb.ToString();
        TvShotCountMine.Text = mine.ToString();
        System.Windows.Automation.AutomationProperties.SetName(TvShotTabVndb, $"VNDB screenshots, {vndb} (details)");
        System.Windows.Automation.AutomationProperties.SetName(TvShotTabMine, $"My screenshots, {mine} (details)");
        _tvSyncingShotTabs = true;
        TvShotTabVndb.IsChecked = _tvShotSource == ShotSource.Vndb;
        TvShotTabMine.IsChecked = _tvShotSource == ShotSource.Mine;
        _tvSyncingShotTabs = false;
    }

    private void TvShotTab_Checked(object sender, RoutedEventArgs e)
    {
        if (_tvSyncingShotTabs || TvDetails.DataContext is not EntryViewModel vm) return;
        var src = ReferenceEquals(sender, TvShotTabMine) ? ShotSource.Mine : ShotSource.Vndb;
        _tvShotChoice = src;
        if (src == _tvShotSource) return;
        _tvShotSource = src;
        Log.Info($"TV Mode: details screenshots → {(src == ShotSource.Mine ? "My screenshots" : "VNDB")} for '{vm}'");
        LoadTvShots(vm, src);
        QueueTvHints();
    }

    private void TvDetailsViewAll_Click(object sender, RoutedEventArgs e)
    {
        if (TvDetails.DataContext is not EntryViewModel vm) return;
        OpenTvViewer(vm, 0, _tvShotSource == ShotSource.Mine, sender as IInputElement);
    }

    private void TvDetailsShot_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not TvShot shot || TvDetails.DataContext is not EntryViewModel vm) return;
        OpenTvViewer(vm, shot.Index, shot.Personal, sender as IInputElement);
    }

    /// <summary>The shared viewer on the chosen picture and source; closing it puts focus back on the tile or button.</summary>
    private void OpenTvViewer(EntryViewModel vm, int index, bool personal, IInputElement? from)
    {
        if (!ReferenceEquals(_vm.Selected, vm)) _vm.Selected = vm;
        OpenViewer(index, personal);
        if (ViewerOverlay.Visibility != Visibility.Visible) return;
        _focusBeforeOverlay = from;
        PadNavigator.SetFocus(ViewerClose);
        QueueTvHints();
    }

    /// <summary>
    /// Up to four tiles of one source, then View all (N). VNDB: the cached full image or thumbnail (downloaded if needed, the
    /// content filter already applied); mine: the files on this PC (works offline). A plain sentence when a source is empty.
    /// Late results for another game or source are dropped.
    /// </summary>
    private void LoadTvShots(EntryViewModel vm, ShotSource source)
    {
        int v = ++_tvShotsVersion;
        bool mine = source == ShotSource.Mine;
        var gallery = vm.Gallery.ToList();
        var personal = vm.Personal.ToList();
        int total = mine ? personal.Count : gallery.Count;
        string where = mine ? "My screenshots" : "VNDB";
        TvDetailsViewAll.Visibility = total > 0 ? Visibility.Visible : Visibility.Collapsed;
        TvDetailsViewAllText.Text = total > 1 ? $"View all {total}" : "View";
        System.Windows.Automation.AutomationProperties.SetName(TvDetailsViewAll, $"View all {total} {where} (details)");
        TvDetailsNoShots.Visibility = total > 0 ? Visibility.Collapsed : Visibility.Visible;
        TvDetailsNoShots.Text = mine
            ? vm.IsSteam ? "No screenshots of your own yet. Screenshots you take in the game (Steam's F12 or VN Library's capture key) appear here."
                         : "No screenshots of your own yet. Press the capture key in the game (Settings → Screenshots) and they appear here."
            : vm.HasVndb ? "No VNDB screenshots for this edition (or all are hidden by the content filter)." : "No VNDB screenshots: this edition isn't linked to VNDB.";
        TvDetailsShotsCount.Text = total == 0 ? "" : total <= 4 ? $"{total} from {where}" : $"4 of {total} from {where}";
        TvDetailsShotsCount.Visibility = total > 0 ? Visibility.Visible : Visibility.Collapsed;
        // Placeholder tiles at once (same size), so the panel doesn't jump when the pictures arrive.
        int count = Math.Min(4, total);
        TvDetailsShots.ItemsSource = Enumerable.Range(0, count).Select(i => new TvShot(null, mine ? $"My screenshot {i + 1}" : $"Screenshot {i + 1} from VNDB", i, mine,
            mine ? (personal[i].FromSteam ? "Steam" : "VN Library") : "")).ToList();
        TvDetailsShots.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (count == 0) return;
        var shots = S.Screenshots;
        Task.Run(async () =>
        {
            var pics = new List<(BitmapSource? Bmp, int Index)>();
            for (int i = 0; i < count; i++)
            {
                if (v != _tvShotsVersion) return pics; // replaced meanwhile
                BitmapSource? b = null;
                if (mine) { if (System.IO.File.Exists(personal[i].Path)) b = Art.Load(personal[i].Path, 640); }
                else
                {
                    var g = gallery[i];
                    string? p = shots.TryGet(g.Url);
                    if (p is null && g.Thumbnail is { } tu) p = shots.TryGet(tu) ?? await shots.GetAsync(tu);
                    if (p is not null && System.IO.File.Exists(p)) b = Art.Load(p, 640);
                }
                pics.Add((b, i));
            }
            return pics;
        }).ContinueWith(t =>
        {
            if (t.IsFaulted) { Log.Warn($"Details screenshots for '{vm}' failed: {t.Exception?.GetBaseException().Message}"); return; }
            if (v != _tvShotsVersion || !TvDetailsOpen || !ReferenceEquals(TvDetails.DataContext, vm)) return;
            AfterTvDetailsSettled(() => ApplyTvShots(t.Result));
        }, TaskScheduler.FromCurrentSynchronizationContext());

        void ApplyTvShots(List<(BitmapSource? Bmp, int Index)> result)
        {
            if (v != _tvShotsVersion || !TvDetailsOpen || !ReferenceEquals(TvDetails.DataContext, vm)) return;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            // Keep the focused tile focused when its picture arrives (the tiles are re-created).
            int focusedIndex = PadNavigator.FocusOf(this) is FrameworkElement { DataContext: TvShot fs } ? fs.Index : -1;
            var items = result.Select(r => new TvShot(r.Bmp, mine ? $"My screenshot {r.Index + 1}" : $"Screenshot {r.Index + 1} from VNDB", r.Index, mine,
                mine ? (personal[r.Index].FromSteam ? "Steam" : "VN Library") : "")).ToList();
            TvDetailsShots.ItemsSource = items;
            FadeInPicture(TvDetailsShots);
            if (focusedIndex >= 0)
                Dispatcher.BeginInvoke(() =>
                {
                    if (TvDetailsShots.ItemContainerGenerator.ContainerFromIndex(focusedIndex) is DependencyObject c && PadNavigator.Collect(c, null).FirstOrDefault() is { } tile)
                        PadNavigator.SetFocus(tile);
                }, DispatcherPriority.Loaded);
            int missing = items.Count(i => i.Image is null);
            Log.Info($"TV Mode: details screenshots for '{vm}': {where}, {items.Count - missing} of {total} shown{(missing > 0 ? $", {missing} unavailable (offline?)" : "")}; applied in {sw.Elapsed.TotalMilliseconds:0} ms");
        }
    }

    /// <summary>Columns (whole cover widths) the Library grid slides left so <paramref name="vm"/>'s cover isn't under the panel.</summary>
    private double TvGridShiftFor(EntryViewModel vm)
    {
        if (TvPart(TvLibraryList, vm, "cover") is not { } cover || !cover.IsVisible) return 0;
        var at = cover.TransformToAncestor(TvPages).Transform(new Point(_tvGridShift, 0)); // position without the current slide
        double right = at.X + cover.ActualWidth + 30; // room for the focus outline
        double panelLeft = TvPages.ActualWidth - TvDetails.Width - TvDetails.Margin.Left;
        if (right <= panelLeft) return 0;
        const double column = 272; // cover 232 + gap 40
        return Math.Ceiling((right - panelLeft) / column) * column;
    }

    private void SlideTvGrid(double shift)
    {
        if (TvLibraryList.RenderTransform is not TranslateTransform t) TvLibraryList.RenderTransform = t = new TranslateTransform();
        _tvGridShift = shift;
        if (!Animate || Math.Abs(t.X + shift) < 0.5) { t.BeginAnimation(TranslateTransform.XProperty, null); t.X = -shift; return; }
        t.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-shift, TimeSpan.FromMilliseconds(190)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    private void CloseTvDetails(string how, bool refocus = true, bool animate = true)
    {
        if (!TvDetailsOpen) return;
        var from = _tvDetailsFrom;
        _tvDetailsFrom = null;
        var menuReturn = _tvDetailsReturn; // v1.24: opened from the game menu → B goes back to its Details row
        _tvDetailsReturn = null;
        ++_tvDetailsVersion;
        ++_tvShotsVersion;
        WatchTvDetails(null);
        var scroll = _tvPage == LibraryPage.Library ? TvLibraryScroll : TvContinueScroll;
        double offset = scroll.VerticalOffset;
        if (_tvGridShift != 0) SlideTvGrid(0);
        bool finished = false;
        void Finish()
        {
            if (finished) return;
            finished = true;
            _tvDetailsFinishClose = null;
            TvDetails.BeginAnimation(OpacityProperty, null);
            TvDetailsShift.BeginAnimation(TranslateTransform.XProperty, null);
            TvDetails.CacheMode = null;
            TvDetails.Visibility = Visibility.Collapsed;
            TvDetails.DataContext = null;
            TvDetailsShots.ItemsSource = null;
            UpdateTvEmptyStates();
            TvRoot.UpdateLayout();
            scroll.ScrollToVerticalOffset(Math.Min(offset, scroll.ScrollableHeight));
            if (refocus && menuReturn is not null && from is { } mf && mf.Page == _tvPage)
            {
                menuReturn();
                Log.Info($"TV Mode: details closed ({how}); back to the game menu");
            }
            else if (refocus && from is { } f && f.Page == _tvPage)
            {
                FocusTvGame(_vm.Entries.FirstOrDefault(x => x.Id == f.Id), f.Part);
                Log.Info($"TV Mode: details closed ({how}); focus back on {PadNavigator.DescribeFocus(this)}");
            }
            else Log.Info($"TV Mode: details closed ({how})");
            QueueTvHints();
        }
        if (animate && Animate)
        {
            var dur = Ms(140);
            TvDetails.CacheMode = new BitmapCache(TvScale.ScaleX * VisualTreeHelperDpi()) { SnapsToDevicePixels = true };
            var a = new DoubleAnimation(1, 0, dur) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };
            a.Completed += (_, _) => Finish();
            _tvDetailsFinishClose = Finish; // v1.25: a press during the close ends it at once and then acts (Y right after B reopens)
            TvDetailsShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, 36, dur));
            TvDetails.BeginAnimation(OpacityProperty, a);
        }
        else Finish();
    }

    /// <summary>Wide artwork as the header; otherwise the cover at its own proportions over its colours (decoded off the UI thread).</summary>
    private void LoadTvDetailsArt(EntryViewModel vm, int v)
    {
        var entry = vm.Model;
        var paths = S.Paths; var shots = S.Screenshots;
        double headerW = 680 * TvScale.ScaleX * VisualTreeHelperDpi();
        Task.Run(() =>
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var choice = ResolveHeroArt(entry, paths, shots, allowDownload: false);
            BitmapSource? wide = choice.Display == HeroDisplay.Wide && choice.Path is not null ? LoadCached(choice.Path, (int)Math.Clamp(headerW, 700, 1600)) : null;
            string? coverPath = paths.ResolveArt(entry.EffectiveCoverFile) is { } cp && System.IO.File.Exists(cp) ? cp : null;
            BitmapSource? cover = wide is null && coverPath is not null ? Art.LoadCover(coverPath, 520) : null;
            var colors = Palette(choice.Path ?? coverPath);
            return (Wide: wide, Cover: cover, Kind: choice.Kind, Colors: colors, Ms: sw.Elapsed.TotalMilliseconds);
        }).ContinueWith(t =>
        {
            if (t.IsFaulted) { Log.Warn($"Details art for '{vm}' failed: {t.Exception?.GetBaseException().Message}"); return; }
            if (v != _tvDetailsVersion || !TvDetailsOpen || !ReferenceEquals(TvDetails.DataContext, vm)) return; // another game by now
            AfterTvDetailsSettled(() => ApplyTvDetailsArt(vm, v, t.Result));
        }, TaskScheduler.FromCurrentSynchronizationContext());

        static Color Scale(Color c, double k) => Color.FromRgb((byte)(c.R * k), (byte)(c.G * k), (byte)(c.B * k));

        void ApplyTvDetailsArt(EntryViewModel vm, int v, (BitmapSource? Wide, BitmapSource? Cover, HeroArtKind Kind, (Color, Color, Color) Colors, double Ms) r)
        {
            if (v != _tvDetailsVersion || !TvDetailsOpen || !ReferenceEquals(TvDetails.DataContext, vm)) return;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var (l, m, rr) = r.Colors;
            TvDetailsArtTint.Background = new LinearGradientBrush(new GradientStopCollection
            {
                new(ThemeService.Map(Scale(l, 0.6)), 0), new(ThemeService.Map(Scale(m, 0.45)), 0.5), new(ThemeService.Map(Scale(rr, 0.6)), 1),
            }, 0);
            if (r.Wide is not null) { TvDetailsWide.Source = r.Wide; TvDetailsWide.Visibility = Visibility.Visible; FadeInPicture(TvDetailsWide); }
            else
            {
                TvDetailsCover.Source = (ImageSource?)r.Cover ?? vm.Cover;
                TvDetailsCover.Height = TvDetailsArtHost.Height - 20;
                TvDetailsCoverHost.Visibility = Visibility.Visible;
                FadeInPicture(TvDetailsCoverHost);
            }
            Log.Info($"TV Mode: details art for '{vm}': {(r.Wide is not null ? $"wide {r.Kind}" : r.Cover is not null ? "cover (own proportions)" : "generated cover")}, decoded in {r.Ms:0} ms off the UI thread, applied in {sw.Elapsed.TotalMilliseconds:0} ms");
        }
    }

    // ---------- Search and status filter ----------

    private void StatusFilter_Click(object sender, RoutedEventArgs e) => OpenStatusFilterMenu(StatusFilterButton, tv: false);

    /// <summary>The Library status picker (v1.17): reads and sets the shelf filter.</summary>
    private void OpenStatusFilterMenu(FrameworkElement anchor, bool tv) =>
        OpenStatusChoiceMenu(anchor, tv, "Works together with the search", _vm.Filter.StatusPick, c =>
        {
            _vm.Filter = _vm.Filter.WithStatus(c);
            Log.Info($"Status filter: {c.Label}{(tv ? " (TV Mode)" : "")}; search '{_vm.SearchText}'");
        });
    private void StatusFilterClear_Click(object sender, RoutedEventArgs e)
    {
        _vm.Filter = _vm.Filter.WithStatus(StatusChoice.All);
        Log.Info("Status filter cleared");
    }
    private void TvStatusFilter_Click(object sender, RoutedEventArgs e) => OpenTvFilterSheet(TvStatusButton); // v1.26: status + more filters + saved filters

    private void TvClearFilter_Click(object sender, RoutedEventArgs e)
    {
        _vm.SearchText = "";
        _vm.Filter = LibraryFilter.None; // v1.26: every criterion (status, favorites, tags, source, played)
        Log.Info("TV Mode: search and filters cleared");
        Dispatcher.BeginInvoke(() => { RefreshTvLists(null); FocusTvGame(null, "cover"); }, DispatcherPriority.Loaded);
    }

    /// <summary>
    /// All, Reading, On hold, Finished, Plan to read, No status. Filtering never changes a status. v1.18: shared by the Library
    /// status picker and "Pick from my library" (each passes its own current choice and setter, so they stay independent).
    /// </summary>
    private void OpenStatusChoiceMenu(FrameworkElement anchor, bool tv, string subtitle, StatusChoice? current, Action<StatusChoice> apply)
    {
        if (tv && _tv && PickerOverlay.Visibility != Visibility.Visible && TvRoot.IsAncestorOf(anchor)) { OpenTvStatusFilterSheet(anchor, subtitle, current, apply); return; } // v1.21
        var menu = new ContextMenu { Style = (Style)FindResource("VnContextMenu"), PlacementTarget = anchor, Placement = PlacementMode.Bottom };
        if (tv && TvScale.ScaleX * 1.35 > 1) menu.LayoutTransform = new ScaleTransform(TvScale.ScaleX * 1.35, TvScale.ScaleX * 1.35);
        menu.Items.Add(new MenuItem { Style = (Style)FindResource("VnMenuTitle"), Header = "Show", Tag = subtitle });
        MenuItem? currentItem = null;
        foreach (var choice in StatusChoice.Picker)
        {
            var c = choice;
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            if (!c.IsAll && c.Status is not null) sp.Children.Add(new StatusIcon { Status = c.Status, Width = 17, Height = 17, Margin = new Thickness(0, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center });
            sp.Children.Add(new TextBlock { Text = c.Label, VerticalAlignment = VerticalAlignment.Center });
            bool on = current == c;
            var mi = new MenuItem
            {
                Header = sp, Style = (Style)FindResource("VnMenuItem"), FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal,
                Icon = new TextBlock { Style = (Style)FindResource("Icon"), Text = on ? "" : "", FontSize = 13, Foreground = (Brush)FindResource("AccentBrush") },
            };
            mi.Click += (_, _) => apply(c);
            System.Windows.Automation.AutomationProperties.SetName(mi, $"Show: {c.Label}");
            menu.Items.Add(mi);
            if (on) currentItem = mi;
        }
        ShowChoiceMenu(menu, anchor, tv, currentItem);
    }

    /// <summary>Open a choice menu; with the controller (or in TV Mode) the current choice gets focus, and focus returns to the anchor.</summary>
    private void ShowChoiceMenu(ContextMenu menu, FrameworkElement anchor, bool tv, MenuItem? currentItem)
    {
        menu.Closed += (_, _) =>
        {
            if (!(tv && _tv) && !_pad.PadMode) return;
            Dispatcher.BeginInvoke(() =>
            {
                bool inPicker = PickerOverlay.IsAncestorOf(anchor);
                bool otherOverlay = inPicker ? NoteOverlay.Visibility == Visibility.Visible || OwnedWindows.OfType<Window>().Any(w => w.IsVisible) : OverlayOpen;
                if (anchor.IsVisible && !otherOverlay && PadNavigator.FocusOf(this) is not TextBox) PadNavigator.SetFocus(anchor);
                QueueTvHints();
            }, DispatcherPriority.Loaded);
        };
        menu.IsOpen = true;
        if (tv || _pad.PadMode)
            Dispatcher.BeginInvoke(() => PadNavigator.FocusMenuItem(currentItem ?? menu.Items.OfType<MenuItem>().FirstOrDefault(m => m.IsEnabled && m.Tag is null)), DispatcherPriority.Loaded);
    }

    private void FocusTvSearch()
    {
        if (_tvPage != LibraryPage.Library) ShowTvPage(LibraryPage.Library);
        if (TvFilterBar.Visibility != Visibility.Visible) return;
        PadNavigator.SetFocus(TvSearchBox);
        TvSearchBox.CaretIndex = TvSearchBox.Text.Length;
        OnTvFocus(TvSearchBox);
    }

    private void UpdateTvFilterBar()
    {
        bool searching = !string.IsNullOrWhiteSpace(_vm.SearchText);
        TvSearchHint.Visibility = string.IsNullOrEmpty(TvSearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        TvClearFilterButton.Visibility = searching || _vm.HasActiveFilter ? Visibility.Visible : Visibility.Collapsed;
        int shown = _vm.View.Cast<object>().Count(), all = _vm.Entries.Count;
        // v1.26: the criteria besides the status (which its own button shows): favorites, tags, source, played, saved filter name.
        var rest = _vm.Filter with { Statuses = null };
        string criteria = rest.IsActive ? " · " + rest.Describe(_vm.TagName) : "";
        if (_vm.SavedFilters.Get(_vm.ActiveSavedFilterId) is { } savedF) criteria = $" · {savedF.Name}" + criteria;
        TvFilterCount.Text = shown == all && criteria.Length == 0 ? $"{all} {(all == 1 ? "edition" : "editions")}" : $"{shown} of {all}{criteria}";
        TvNoResultsText.Text = searching && _vm.HasStatusFilter ? $"Nothing titled \"{_vm.SearchText.Trim()}\" with status {_vm.StatusFilterLabel}."
            : searching ? $"Nothing matches \"{_vm.SearchText.Trim()}\"."
            : _vm.HasStatusFilter ? $"No editions with status {_vm.StatusFilterLabel}." : "No editions match the current filter.";
        // v1.22: a collection with nothing in it says so, and how to add games (with the controller: X → Collections).
        bool emptyCollection = _vm.HasActiveCollection && !searching && !_vm.HasActiveFilter;
        if (_vm.HasActiveCollection && (searching || _vm.HasActiveFilter)) TvNoResultsText.Text += $" (in the collection “{_vm.CollectionLabel}”)";
        TvNoResultsTitle.Text = emptyCollection ? $"“{_vm.CollectionLabel}” is empty" : "No games match";
        // v1.26: a smart collection fills itself; say which rule nothing matches instead of how to add games.
        string? smartRule = SmartCollections.Get(_vm.ActiveCollectionId)?.Rule ?? _vm.SmartRules.Get(_vm.ActiveCollectionId)?.Filter.RuleText(_vm.TagName);
        if (emptyCollection && smartRule is not null)
            TvNoResultsText.Text = $"No games match its rule yet: {smartRule}. It fills itself as your games change.";
        else if (emptyCollection)
            TvNoResultsText.Text = _tvPadPrompts
                ? "To add a game: choose Show all games, focus a game, press X, choose Collections, then pick this collection."
                : "To add a game: choose Show all games, open a game's menu (Menu key), choose Collections, then pick this collection.";
        TvNoResultsClear.Visibility = emptyCollection ? Visibility.Collapsed : Visibility.Visible;
        TvNoResultsAll.Visibility = _vm.HasActiveCollection ? Visibility.Visible : Visibility.Collapsed;
    }

    private bool _tvListRefreshQueued;

    private void QueueTvListRefresh()
    {
        if (_tvListRefreshQueued) return;
        _tvListRefreshQueued = true;
        Dispatcher.BeginInvoke(() => { _tvListRefreshQueued = false; if (_tv) { RefreshTvLists(null); UpdateTvFilterBar(); } }, DispatcherPriority.Loaded);
    }
}
