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
        TvLbGlyph.Content = _tvPadPrompts ? PadGlyph("LB") : null;
        TvRbGlyph.Content = _tvPadPrompts ? PadGlyph("RB") : null;
        TvEscGlyph.Content = _tvPadPrompts ? null : KeyGlyph("Esc", 0.85);
        TvTabLibrary.ToolTip = _tvPadPrompts ? "Library (LB)" : "Library (Ctrl+Tab)";
        TvTabContinue.ToolTip = _tvPadPrompts ? "Continue (RB)" : "Continue (Ctrl+Tab)";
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

        if (NoteOverlay.Visibility == Visibility.Visible)
        {
            Add("A", "", "Select", Cmd(NavCommand.Accept));
            if (!pad) Add("", "Ctrl+Enter", "Save note", () => CloseNoteEditor(save: true));
            Add("B", "Esc", "Cancel", () => CloseNoteEditor(save: false));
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
        else if (DetailsOverlay.Visibility == Visibility.Visible || DescriptionOverlay.Visibility == Visibility.Visible || ViewerOverlay.Visibility == Visibility.Visible
                 || OwnedWindows.OfType<Window>().Any(w => w.IsVisible))
        {
            Add("B", "Esc", "Close", CloseOverlays);
        }
        else if (TvDetailsOpen)
        {
            if (ReferenceEquals(f, TvDetailsPlay)) Add("A", "Enter", "Play", Cmd(NavCommand.Accept));
            else if (ReferenceEquals(f, TvDetailsClose)) Add("A", "Enter", "Close details", Cmd(NavCommand.Accept));
            Add("X", "Menu", "Game menu", Cmd(NavCommand.Menu));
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
                "note" => (f!.DataContext as EntryViewModel)?.NoteActionText ?? "Note",
                "status" => "Set status",
                "details" => "Details",
                "browse" => "Browse Library",
                "add" => "Add a novel",
                "statusfilter" => "Choose status",
                "clearfilter" => "Clear search and status",
                "search" => pad ? "Search (keyboard)" : null,
                _ when ReferenceEquals(f, TvDesktopButton) => "Desktop Mode",
                _ when ReferenceEquals(f, TvTabLibrary) => _tvPage == LibraryPage.Library ? null : "Open Library",
                _ when ReferenceEquals(f, TvTabContinue) => _tvPage == LibraryPage.Continue ? null : "Open Continue",
                _ => null,
            };
            if (a is not null) Add("A", "Enter", a, Cmd(NavCommand.Accept));
            if (onGame && tag != "details") Add("Y", "I", "Details", Cmd(NavCommand.Details));
            if (onGame) Add("X", "Menu", "Game menu", Cmd(NavCommand.Menu));
            if (!pad) Add("", "Ctrl+Tab", _tvPage == LibraryPage.Library ? "Continue" : "Library", Cmd(_tvPage == LibraryPage.Library ? NavCommand.NextTab : NavCommand.PrevTab));
            // (Controller: the tabs already show LB / RB, so the footer doesn't repeat them.)
            if (!pad && qrow is not null && tag != "qremove") Add("", "Del", "Remove", () => RemoveFromPlayNext(qrow.Id, "footer", refocus: true, tag));
            string back = tag switch
            {
                "note" or "status" or "details" => "Back to Play",
                "qup" or "qdown" or "qremove" when qrow is { CanPlay: true } => "Back to Play",
                "pick" => "Back to games",
                "search" or "statusfilter" or "clearfilter" => "Back to games",
                _ when ReferenceEquals(f, TvDesktopButton) || ReferenceEquals(f, TvTabLibrary) || ReferenceEquals(f, TvTabContinue) => "Back to games",
                _ => "Exit TV Mode…",
            };
            if (pad) Add("B", "", back, Cmd(NavCommand.Back));
            else if (tag == "search") Add("", "Esc", "Back to games", () => TvBack(f, true));
            else Add("", "Esc", "Desktop Mode", () => ExitTvMode("footer"));
            if (!pad && onGame && tag == "cover") Add("", "Ctrl+F", "Search", FocusTvSearch);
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
    /// <summary>The control that opened the panel (game id, Tag, page): focus goes back to it on close.</summary>
    private (Guid Id, string Part, LibraryPage Page)? _tvDetailsFrom;
    private int _tvDetailsVersion;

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

    private void OpenTvDetails(EntryViewModel vm, string part, string how)
    {
        if (TvDetailsOpen) CloseTvDetails("replaced", refocus: false, animate: false);
        _tvDetailsFrom = (vm.Id, part, _tvPage);
        var scroll = _tvPage == LibraryPage.Library ? TvLibraryScroll : TvContinueScroll;
        double offset = scroll.VerticalOffset;
        if (!ReferenceEquals(_vm.Selected, vm)) _vm.Selected = vm;
        TvDetails.DataContext = vm;
        TvDetailsStatus.Text = vm.HasStatus ? vm.StatusText : "No status";
        TvDetailsDescription.Text = vm.HasDescription ? vm.Description : "No description yet.";
        TvDetailsDescription.FontStyle = vm.HasDescription ? FontStyles.Normal : FontStyles.Italic;
        TvDetailsWide.Visibility = TvDetailsCover.Visibility = Visibility.Collapsed;
        TvDetailsShots.Visibility = Visibility.Collapsed;
        TvDetailsShot1.Source = TvDetailsShot2.Source = null;
        LoadTvDetailsArt(vm);
        TvDetailsScroll.ScrollToTop();
        TvDetails.Visibility = Visibility.Visible;
        UpdateTvEmptyStates(); // Library: the covers make room; Continue: the panel replaces the large poster
        TvRoot.UpdateLayout();
        scroll.ScrollToVerticalOffset(Math.Min(offset, scroll.ScrollableHeight)); // keep the page where it was
        if (Animate)
        {
            var dur = TimeSpan.FromMilliseconds(220);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            TvDetailsShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(48, 0, dur) { EasingFunction = ease });
            TvDetails.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, dur) { EasingFunction = ease });
        }
        else { TvDetailsShift.BeginAnimation(TranslateTransform.XProperty, null); TvDetails.BeginAnimation(OpacityProperty, null); TvDetails.Opacity = 1; }
        Dispatcher.BeginInvoke(() =>
        {
            if (TvPart(_tvPage == LibraryPage.Library ? TvLibraryList : TvRecentList, vm, part) is { } opener) TvReveal(opener);
            PadNavigator.SetFocus(TvDetailsPlay);
            TvDetailsPlay.BringIntoView();
            QueueTvHints();
            Log.Info($"TV Mode: details for '{vm}' opened ({how}) from {part} on {_tvPage}; focus {PadNavigator.DescribeFocus(this)}");
        }, DispatcherPriority.Loaded);
    }

    private void CloseTvDetails(string how, bool refocus = true, bool animate = true)
    {
        if (!TvDetailsOpen) return;
        var from = _tvDetailsFrom;
        _tvDetailsFrom = null;
        ++_tvDetailsVersion;
        var scroll = _tvPage == LibraryPage.Library ? TvLibraryScroll : TvContinueScroll;
        double offset = scroll.VerticalOffset;
        void Finish()
        {
            TvDetails.BeginAnimation(OpacityProperty, null);
            TvDetailsShift.BeginAnimation(TranslateTransform.XProperty, null);
            TvDetails.Visibility = Visibility.Collapsed;
            TvDetails.DataContext = null;
            UpdateTvEmptyStates();
            TvRoot.UpdateLayout();
            scroll.ScrollToVerticalOffset(Math.Min(offset, scroll.ScrollableHeight));
            if (refocus && from is { } f && f.Page == _tvPage)
            {
                FocusTvGame(_vm.Entries.FirstOrDefault(x => x.Id == f.Id), f.Part);
                Log.Info($"TV Mode: details closed ({how}); focus back on {PadNavigator.DescribeFocus(this)}");
            }
            else Log.Info($"TV Mode: details closed ({how})");
            QueueTvHints();
        }
        if (animate && Animate)
        {
            var a = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(150)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };
            a.Completed += (_, _) => Finish();
            TvDetailsShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, 32, TimeSpan.FromMilliseconds(150)));
            TvDetails.BeginAnimation(OpacityProperty, a);
        }
        else Finish();
    }

    /// <summary>Wide artwork as the banner; otherwise the cover at its own proportions. Up to two screenshots already on disk.</summary>
    private void LoadTvDetailsArt(EntryViewModel vm)
    {
        int v = ++_tvDetailsVersion;
        var entry = vm.Model;
        var paths = S.Paths; var shots = S.Screenshots;
        var personal = vm.Personal.Select(p => p.Path).ToList();
        Task.Run(() =>
        {
            var choice = ResolveHeroArt(entry, paths, shots, allowDownload: false);
            BitmapSource? wide = choice.Display == HeroDisplay.Wide && choice.Path is not null ? LoadCached(choice.Path, 1100) : null;
            BitmapSource? cover = wide is null && paths.ResolveArt(entry.EffectiveCoverFile) is { } cp && System.IO.File.Exists(cp) ? Art.Load(cp, 640) : null;
            var cached = ScreenshotPicker.Gallery(entry.Vndb?.Screenshots).Select(s => shots.TryGet(s.Url)).Where(p => p is not null).Cast<string>();
            var pics = cached.Concat(personal).Where(System.IO.File.Exists).Take(2).Select(p => Art.Load(p, 520)).Where(b => b is not null).Cast<BitmapSource>().ToList();
            return (Wide: wide, Cover: cover, Shots: pics, Kind: choice.Kind);
        }).ContinueWith(t =>
        {
            if (t.IsFaulted) { Log.Warn($"Details art for '{vm}' failed: {t.Exception?.GetBaseException().Message}"); return; }
            if (v != _tvDetailsVersion || !TvDetailsOpen) return;
            var r = t.Result;
            if (r.Wide is not null) { TvDetailsWide.Source = r.Wide; TvDetailsWide.Visibility = Visibility.Visible; }
            else { TvDetailsCover.Source = (ImageSource?)r.Cover ?? vm.Cover; TvDetailsCover.Visibility = Visibility.Visible; }
            TvDetailsShot1.Source = r.Shots.ElementAtOrDefault(0);
            TvDetailsShot2.Source = r.Shots.ElementAtOrDefault(1);
            TvDetailsShots.Visibility = r.Shots.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            TvDetailsShots.Columns = Math.Max(1, r.Shots.Count);
            Log.Info($"TV Mode: details art for '{vm}': {(r.Wide is not null ? $"wide {r.Kind}" : r.Cover is not null ? "cover (own proportions)" : "generated cover")}, {r.Shots.Count} screenshot(s)");
        }, TaskScheduler.FromCurrentSynchronizationContext());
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
    private void TvStatusFilter_Click(object sender, RoutedEventArgs e) => OpenStatusFilterMenu(TvStatusButton, tv: true);

    private void TvClearFilter_Click(object sender, RoutedEventArgs e)
    {
        _vm.SearchText = "";
        _vm.Filter = _vm.Filter.WithStatus(StatusChoice.All);
        Log.Info("TV Mode: search and status filter cleared");
        Dispatcher.BeginInvoke(() => { RefreshTvLists(null); FocusTvGame(null, "cover"); }, DispatcherPriority.Loaded);
    }

    /// <summary>
    /// All, Reading, On hold, Finished, Plan to read, No status. Filtering never changes a status. v1.18: shared by the Library
    /// status picker and "Pick from my library" (each passes its own current choice and setter, so they stay independent).
    /// </summary>
    private void OpenStatusChoiceMenu(FrameworkElement anchor, bool tv, string subtitle, StatusChoice? current, Action<StatusChoice> apply)
    {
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
            Dispatcher.BeginInvoke(() => (currentItem ?? menu.Items.OfType<MenuItem>().FirstOrDefault(m => m.IsEnabled && m.Tag is null))?.Focus(), DispatcherPriority.Loaded);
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
        TvClearFilterButton.Visibility = searching || _vm.HasStatusFilter ? Visibility.Visible : Visibility.Collapsed;
        int shown = _vm.View.Cast<object>().Count(), all = _vm.Entries.Count;
        TvFilterCount.Text = shown == all ? $"{all} {(all == 1 ? "edition" : "editions")}"
            : $"{shown} of {all}{(_vm.Filter.FavoritesOnly ? " · favorites only" : "")}";
        TvNoResultsText.Text = searching && _vm.HasStatusFilter ? $"Nothing titled \"{_vm.SearchText.Trim()}\" with status {_vm.StatusFilterLabel}."
            : searching ? $"Nothing matches \"{_vm.SearchText.Trim()}\"."
            : _vm.HasStatusFilter ? $"No editions with status {_vm.StatusFilterLabel}." : "No editions match the current filter.";
    }

    private bool _tvListRefreshQueued;

    private void QueueTvListRefresh()
    {
        if (_tvListRefreshQueued) return;
        _tvListRefreshQueued = true;
        Dispatcher.BeginInvoke(() => { _tvListRefreshQueued = false; if (_tv) { RefreshTvLists(null); UpdateTvFilterBar(); } }, DispatcherPriority.Loaded);
    }
}
