using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Input;
using VNLibrary.Core.Models;
using VNLibrary.Services;
using VNLibrary.ViewModels;

namespace VNLibrary;

/// <summary>
/// v1.16 TV Mode: VN Library fills the display it is on with a couch-readable layout (large covers and text, one strong focus
/// outline, a footer of the buttons that apply). It reuses the controller navigation, launch and return-from-game paths; the
/// desktop window's size, position and state come back when leaving. "--tv" on the command line starts in it.
/// </summary>
public partial class MainWindow
{
    [StructLayout(LayoutKind.Sequential)] private struct TvRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MONITORINFOEX { public int cbSize; public TvRect rcMonitor, rcWork; public uint dwFlags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice; }
    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint hwnd, uint flags);
    [DllImport("user32.dll")] private static extern nint MonitorFromPoint(POINT pt, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(nint hMonitor, ref MONITORINFOEX info);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint h, nint after, int x, int y, int cx, int cy, uint flags);
    private const uint MONITOR_DEFAULTTONEAREST = 2, SWP_NOZORDER = 0x0004, SWP_NOACTIVATE = 0x0010, SWP_FRAMECHANGED = 0x0020;
    private const int WM_DISPLAYCHANGE = 0x007E, DWMWCP_DONOTROUND = 1;

    /// <summary>"--tv" (the TV Mode shortcut): open straight into TV Mode.</summary>
    private static readonly bool StartInTv = Environment.GetCommandLineArgs().Skip(1).Any(a => string.Equals(a, "--tv", StringComparison.OrdinalIgnoreCase));

    private bool _tv;
    public bool IsTvMode => _tv;
    private LibraryPage _tvPage = LibraryPage.Continue;
    /// <summary>The desktop window to restore: normal bounds (DIPs) and state.</summary>
    private (Rect Bounds, WindowState State)? _tvDesktop;
    private double _tvDesktopScroll;
    /// <summary>Centre of the display TV Mode fills (physical pixels), so a display change re-fits the same display.</summary>
    private POINT _tvMonitorPoint;
    private string _tvMonitorName = "";
    private readonly ObservableCollection<EntryViewModel> _tvRecent = new(), _tvLibrary = new();
    /// <summary>The TV control that last had focus (game id + Tag), kept across list rebuilds and game launches.</summary>
    private (Guid? Id, string Part)? _tvFocus;
    private DispatcherTimer? _tvClockTimer;
    private bool _tvTransition;
    private int _tvArtVersion;
    private bool _tvArtFrontA;

    private void InitTv()
    {
        TvRecentList.ItemsSource = _tvRecent;
        // TV Mode is sized for the couch at every resolution; the desktop Text size setting would push it off screen.
        TextScale.SetExclude(TvRoot, true);
        TvLibraryList.ItemsSource = _tvLibrary;
        PadNavigator.OwnsFocusVisual = fe => _tv && (TvRoot.IsAncestorOf(fe) || ReferenceEquals(fe, TvRoot));
        _pad.PadModeChanged += () => { if (_tv) QueueTvHints(); };
        _vm.RecentChanged += () => { if (_tv) RefreshTvLists("Continue changed"); };
        _vm.EntryDataChanged += () => { if (_tv) RefreshTvLists("library changed"); };
        _vm.Entries.CollectionChanged += (_, _) => { if (_tv) RefreshTvLists("library changed"); };
        TvRoot.GotKeyboardFocus += (_, e) => OnTvFocus(e.NewFocus as FrameworkElement);
        EventManager.RegisterClassHandler(typeof(UIElement), Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, _) => { if (_tv) QueueTvHints(); }), true);
        TvRoot.SizeChanged += (_, _) => UpdateTvScale();
        // Back in front (a game closed, or the user switched back by hand while it may still run): focus ready for the controller.
        Activated += (_, _) => { if (_tv && !_tvTransition) Dispatcher.BeginInvoke(EnsureTvFocus, DispatcherPriority.Loaded); };
        SourceInitialized += (_, _) => (PresentationSource.FromVisual(this) as HwndSource)?.AddHook(TvHook);
        if (StartInTv)
            Loaded += (_, _) => Dispatcher.BeginInvoke(() => EnterTvMode("--tv shortcut"), DispatcherPriority.Loaded);
    }

    private nint TvHook(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        // A game may change the display mode (or the user its scaling): keep filling the same display.
        if (msg == WM_DISPLAYCHANGE && _tv) Dispatcher.BeginInvoke(() => FitTvToMonitor("display changed"), DispatcherPriority.Background);
        return 0;
    }

    private void TvMode_Click(object sender, RoutedEventArgs e) => EnterTvMode("TV Mode button");
    private void TvDesktop_Click(object sender, RoutedEventArgs e) => ExitTvMode("Desktop Mode button");

    // ---------- Enter / leave ----------

    private static bool Animate => SystemParameters.ClientAreaAnimation; // Windows "Animation effects"

    public void EnterTvMode(string origin, Action? afterEnter = null)
    {
        if (_tv || _tvTransition) return;
        CloseOverlays();
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == 0) return;
        _tvDesktop = (WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds,
                      WindowState == WindowState.Minimized ? WindowState.Normal : WindowState);
        _tvDesktopScroll = PageScroll.VerticalOffset;
        var mon = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        var info = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
        if (!GetMonitorInfo(mon, ref info)) { Log.Warn("TV Mode: couldn't read the display"); return; }
        _tvMonitorPoint = new POINT { X = (info.rcMonitor.Left + info.rcMonitor.Right) / 2, Y = (info.rcMonitor.Top + info.rcMonitor.Bottom) / 2 };
        _tv = true;
        if (WindowChrome.GetWindowChrome(this) is { } chrome) { chrome.CaptionHeight = 0; chrome.ResizeBorderThickness = new Thickness(0); }
        int square = DWMWCP_DONOTROUND;
        DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref square, sizeof(int));
        if (WindowState != WindowState.Normal) WindowState = WindowState.Normal;
        FitTvToMonitor(null);
        RootGrid.Margin = new Thickness(0);
        TopBar.Visibility = Visibility.Collapsed;
        ContentGrid.Visibility = Visibility.Collapsed;
        TvRoot.Visibility = Visibility.Visible;
        ApplyTvOverlayScale();
        RefreshTvLists(null);
        _tvClockTimer ??= new DispatcherTimer(TimeSpan.FromSeconds(15), DispatcherPriority.Background, (_, _) => TvClock.Text = DateTime.Now.ToString("t"), Dispatcher);
        TvClock.Text = DateTime.Now.ToString("t");
        _tvClockTimer.Start();
        UpdateTvArt();
        UpdateTvScale();
        Log.Info($"TV Mode on ({origin}) on {info.szDevice} {info.rcMonitor.Right - info.rcMonitor.Left}x{info.rcMonitor.Bottom - info.rcMonitor.Top} at {info.rcMonitor.Left},{info.rcMonitor.Top}, scale {VisualTreeHelperDpi():0.##}; desktop window {_tvDesktop.Value.Bounds} {_tvDesktop.Value.State}");
        _tvMonitorName = info.szDevice;
        Dispatcher.BeginInvoke(() =>
        {
            if (afterEnter is not null) afterEnter();
            else OpenTvStart();
        }, DispatcherPriority.Loaded);
        Fade(TvRoot, 0, 1, 220, zoom: true, done: null);
    }

    /// <summary>Continue with the first row's Play; no recent games: Library with a cover; empty library: Add.</summary>
    private void OpenTvStart()
    {
        if (_tvRecent.Count > 0) { ShowTvPage(LibraryPage.Continue); FocusTvGame(_tvRecent[0], "play"); }
        else { ShowTvPage(LibraryPage.Library); FocusTvGame(null, "cover"); }
        Log.Info($"TV Mode opened on {_tvPage}: focus {PadNavigator.DescribeFocus(this)}");
    }

    public void ExitTvMode(string origin)
    {
        if (!_tv || _tvTransition) return;
        Log.Info($"TV Mode off ({origin})");
        Fade(TvRoot, 1, 0, 160, zoom: true, done: () =>
        {
            _tv = false;
            _tvClockTimer?.Stop();
            TvRoot.Visibility = Visibility.Collapsed;
            TopBar.Visibility = Visibility.Visible;
            ContentGrid.Visibility = Visibility.Visible;
            ApplyTvOverlayScale();
            var hwnd = new WindowInteropHelper(this).Handle;
            int round = DWMWCP_ROUND;
            DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
            if (WindowChrome.GetWindowChrome(this) is { } chrome) { chrome.CaptionHeight = 52; chrome.ResizeBorderThickness = new Thickness(6); }
            if (_tvDesktop is { } d)
            {
                Left = d.Bounds.Left; Top = d.Bounds.Top; Width = d.Bounds.Width; Height = d.Bounds.Height;
                if (d.State == WindowState.Maximized) WindowState = WindowState.Maximized;
                Log.Info($"TV Mode: desktop window restored to {d.Bounds} {d.State}");
            }
            _tvDesktop = null;
            UpdateChromeState();
            UpdateHero();
            Dispatcher.BeginInvoke(() =>
            {
                UpdateMainLayout();
                _smooth.JumpTo(_tvDesktopScroll);
                if (_vm.Page == LibraryPage.Library && _vm.Selected is { } sel && _vm.View.Contains(sel)) FocusCover(sel);
                else FocusCover(null);
                Log.Info($"Desktop Mode: focus {PadNavigator.DescribeFocus(this)}");
            }, DispatcherPriority.Loaded);
            ContentGrid.Opacity = 0; TopBar.Opacity = 0;
            Fade(ContentGrid, 0, 1, 180, zoom: false, done: null);
            Fade(TopBar, 0, 1, 180, zoom: false, done: null);
        });
    }

    /// <summary>A short fade (and a slight zoom for the TV layer); instant when Windows animation effects are off.</summary>
    private void Fade(UIElement el, double from, double to, int ms, bool zoom, Action? done)
    {
        if (!Animate)
        {
            el.BeginAnimation(OpacityProperty, null);
            el.Opacity = to;
            done?.Invoke();
            return;
        }
        _tvTransition = done is not null || _tvTransition;
        var dur = TimeSpan.FromMilliseconds(ms);
        var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };
        var a = new DoubleAnimation(from, to, dur) { EasingFunction = ease };
        a.Completed += (_, _) =>
        {
            el.BeginAnimation(OpacityProperty, null);
            el.Opacity = to;
            if (done is not null) { _tvTransition = false; done(); }
        };
        if (zoom)
        {
            double s0 = to > from ? 0.965 : 1, s1 = to > from ? 1 : 0.975;
            var z = new DoubleAnimation(s0, s1, dur) { EasingFunction = ease, FillBehavior = FillBehavior.Stop };
            TvZoom.BeginAnimation(ScaleTransform.ScaleXProperty, z);
            TvZoom.BeginAnimation(ScaleTransform.ScaleYProperty, z);
        }
        el.BeginAnimation(OpacityProperty, a);
    }

    /// <summary>Cover the whole display TV Mode was opened on (over the taskbar), in physical pixels.</summary>
    private void FitTvToMonitor(string? why)
    {
        if (!_tv) return;
        var hwnd = new WindowInteropHelper(this).Handle;
        var mon = MonitorFromPoint(_tvMonitorPoint, MONITOR_DEFAULTTONEAREST);
        var info = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
        if (hwnd == 0 || !GetMonitorInfo(mon, ref info)) return;
        var r = info.rcMonitor;
        if (WindowState != WindowState.Normal) WindowState = WindowState.Normal;
        SetWindowPos(hwnd, 0, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top, SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
        _tvMonitorPoint = new POINT { X = (r.Left + r.Right) / 2, Y = (r.Top + r.Bottom) / 2 };
        if (why is not null) Log.Info($"TV Mode: re-fitted to {info.szDevice} {r.Right - r.Left}x{r.Bottom - r.Top} ({why})");
    }

    /// <summary>The layout is designed at 1920×1080 and scaled to the window (so 1080p and 4K look the same, only sharper).</summary>
    private void UpdateTvScale()
    {
        if (TvRoot.ActualWidth <= 0 || TvRoot.ActualHeight <= 0) return;
        double s = Math.Max(0.6, Math.Min(TvRoot.ActualWidth / 1920, TvRoot.ActualHeight / 1080));
        if (Math.Abs(TvScale.ScaleX - s) < 0.001) return;
        TvScale.ScaleX = TvScale.ScaleY = s;
        ApplyTvOverlayScale();
    }

    /// <summary>Editors, panels and menus opened from TV Mode are enlarged to match it.</summary>
    private void ApplyTvOverlayScale()
    {
        double s = _tv ? Math.Max(1, TvScale.ScaleX * 1.35) : 1;
        Transform t = s == 1 ? Transform.Identity : new ScaleTransform(s, s);
        foreach (var o in new FrameworkElement[] { NoteOverlay, DetailsOverlay, DescriptionOverlay })
        {
            o.LayoutTransform = t;
            // The (hidden) top bar's row keeps its minimum height: in TV Mode the panels cover the whole screen.
            Grid.SetRow(o, _tv ? 0 : 1);
            Grid.SetRowSpan(o, _tv ? 2 : 1);
        }
        foreach (var key in new[] { "PosterMenu", "AddMenu" })
            if (TryFindResource(key) is ContextMenu m) m.LayoutTransform = t;
    }

    // ---------- Lists and pages ----------

    /// <summary>TV lists ignore the desktop search and filter: Continue = the five most recent games, Library = every edition.</summary>
    private void RefreshTvLists(string? why)
    {
        var recent = RecentPlays.Pick(_vm.Entries.Select(e => e.Model)).Select(m => _vm.Entries.First(e => e.Id == m.Id)).ToList();
        var all = _vm.Entries.OrderByDescending(e => e.IsPinned)
            .ThenByDescending(e => _vm.Sort == LibrarySort.LastPlayed ? e.LastPlayedSort : DateTime.MinValue)
            .ThenBy(e => e.Title, StringComparer.CurrentCultureIgnoreCase).ThenBy(e => e.Edition, StringComparer.CurrentCultureIgnoreCase).ToList();
        bool changed = !recent.SequenceEqual(_tvRecent) || !all.SequenceEqual(_tvLibrary);
        if (!changed) { UpdateTvEmptyStates(); return; }
        var keep = TvFocusKey();
        bool hadFocus = TvRoot.IsKeyboardFocusWithin || (keep is not null && PadNavigator.FocusOf(this) is null or Window);
        Replace(_tvRecent, recent);
        Replace(_tvLibrary, all);
        UpdateTvEmptyStates();
        if (why is not null) Log.Info($"TV Mode: lists updated ({why}): {_tvRecent.Count} recent, {_tvLibrary.Count} in library");
        if (hadFocus && keep is { } k)
            Dispatcher.BeginInvoke(() => { if (_tv && !OverlayOpen) FocusTvGame(_vm.Entries.FirstOrDefault(x => x.Id == k.Id), k.Part); }, DispatcherPriority.Loaded);

        static void Replace(ObservableCollection<EntryViewModel> target, List<EntryViewModel> items)
        {
            target.Clear();
            foreach (var i in items) target.Add(i);
        }
    }

    private void UpdateTvEmptyStates()
    {
        bool cont = _tvPage == LibraryPage.Continue;
        TvContinueScroll.Visibility = cont && _tvRecent.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        TvContinueEmpty.Visibility = cont && _tvRecent.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        TvFeature.Visibility = TvContinueScroll.Visibility;
        TvLibraryScroll.Visibility = !cont && _tvLibrary.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        TvLibraryEmpty.Visibility = !cont && _tvLibrary.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        TvTabContinue.Tag = cont ? "active" : "";
        TvTabLibrary.Tag = cont ? "" : "active";
    }

    private void ShowTvPage(LibraryPage page)
    {
        _tvPage = page;
        UpdateTvEmptyStates();
        TvRoot.UpdateLayout();
        QueueTvHints();
    }

    private void TvSwitch(LibraryPage page, string how)
    {
        if (_tvPage != page) Log.Info($"TV Mode: {page} ({how})");
        ShowTvPage(page);
        Dispatcher.BeginInvoke(() =>
        {
            var sel = _vm.Selected;
            FocusTvGame(sel, page == LibraryPage.Continue ? "play" : "cover");
        }, DispatcherPriority.Loaded);
    }

    private void TvTab_Click(object sender, RoutedEventArgs e) =>
        TvSwitch(ReferenceEquals(sender, TvTabContinue) ? LibraryPage.Continue : LibraryPage.Library, "tab");

    private void TvBrowse_Click(object sender, RoutedEventArgs e) => TvSwitch(LibraryPage.Library, "Browse Library");
    private void TvAdd_Click(object sender, RoutedEventArgs e) => OpenAddMenu((FrameworkElement)sender);

    private void TvPlay_Click(object sender, RoutedEventArgs e) { if (RowEntry(sender) is { } vm) Launch(vm, "TV Mode Continue"); }
    private void TvCover_Click(object sender, RoutedEventArgs e) { if (RowEntry(sender) is { } vm) Launch(vm, "TV Mode Library"); }
    private void TvNote_Click(object sender, RoutedEventArgs e) { if (RowEntry(sender) is { } vm) OpenNoteEditor(vm, sender as FrameworkElement); }
    private void TvStatus_Click(object sender, RoutedEventArgs e) { if (RowEntry(sender) is { } vm && sender is FrameworkElement fe) OpenStatusMenu(vm, fe); }

    // ---------- Focus ----------

    private bool OverlayOpen => NoteOverlay.Visibility == Visibility.Visible || DetailsOverlay.Visibility == Visibility.Visible
        || DescriptionOverlay.Visibility == Visibility.Visible || ViewerOverlay.Visibility == Visibility.Visible
        || OwnedWindows.OfType<Window>().Any(w => w.IsVisible);

    private (Guid? Id, string Part)? TvFocusKey()
    {
        if (PadNavigator.FocusOf(this) is FrameworkElement f && TvRoot.IsAncestorOf(f) && f.Tag is string part && part.Length > 0 && part != "active")
            return ((f.DataContext as EntryViewModel)?.Id, part);
        return _tvFocus;
    }

    private void OnTvFocus(FrameworkElement? f)
    {
        if (f is null || !_tv) return;
        if (f.DataContext is EntryViewModel vm && f.Tag is string part && (TvRecentList.IsAncestorOf(f) || TvLibraryList.IsAncestorOf(f)))
        {
            _tvFocus = (vm.Id, part);
            if (!ReferenceEquals(_vm.Selected, vm)) _vm.Selected = vm; // the background and the game menu follow the focus
        }
        else if (f.Tag is string other && other.Length > 0 && other != "active") _tvFocus = (null, other);
        QueueTvHints();
    }

    /// <summary>A Continue row's button or a Library cover (default: the selected game, else the first); else the page's own button.</summary>
    private bool FocusTvGame(EntryViewModel? vm, string part)
    {
        FrameworkElement? target = null;
        if (_tvPage == LibraryPage.Continue)
        {
            if (_tvRecent.Count == 0) target = TvBrowseButton;
            else
            {
                vm = vm is not null && _tvRecent.Contains(vm) ? vm : _vm.Selected is { } s && _tvRecent.Contains(s) ? s : _tvRecent[0];
                if (part is not ("play" or "note" or "status")) part = "play";
                target = TvPart(TvRecentList, vm, part) ?? TvPart(TvRecentList, vm, "play");
            }
        }
        else
        {
            if (_tvLibrary.Count == 0) target = TvAddButton;
            else
            {
                vm = vm is not null && _tvLibrary.Contains(vm) ? vm : _vm.Selected is { } s && _tvLibrary.Contains(s) ? s : _tvLibrary[0];
                target = TvPart(TvLibraryList, vm, "cover");
            }
        }
        if (target is null) { Log.Warn($"TV Mode: no control to focus on {_tvPage}"); return false; }
        PadNavigator.SetFocus(target);
        OnTvFocus(target); // also when the window isn't active (logical focus raises no event)
        TvReveal(target);
        return true;
    }

    /// <summary>Scroll just enough to show the whole Continue row (or the cover with its caption) plus room for the outline.</summary>
    private void TvReveal(FrameworkElement el)
    {
        Dispatcher.BeginInvoke(() =>
        {
            FrameworkElement show = el;
            if (TvRecentList.IsAncestorOf(el)) show = FindCard(el) ?? el;
            else if (TvLibraryList.IsAncestorOf(el) && VisualTreeHelper.GetParent(el) is FrameworkElement caption) show = caption;
            if (!show.IsVisible) return;
            show.BringIntoView(new Rect(-24, -28, show.ActualWidth + 48, show.ActualHeight + 56));
        }, DispatcherPriority.Loaded);

        static FrameworkElement? FindCard(DependencyObject d)
        {
            while (d is not null and not ContentPresenter) { if (d is Border { Name: "Card" } b) return b; d = VisualTreeHelper.GetParent(d); }
            return null;
        }
    }

    /// <summary>Nothing further up or down: scroll the page a little (long lists), never past its ends.</summary>
    private static void TvEdgeScroll(ScrollViewer sv, NavCommand dir) => sv.ScrollToVerticalOffset(sv.VerticalOffset + (dir == NavCommand.Up ? -160 : 160));

    private static FrameworkElement? TvPart(ItemsControl list, EntryViewModel vm, string part)
    {
        if (list.ItemContainerGenerator.ContainerFromItem(vm) is not DependencyObject c)
        {
            list.UpdateLayout();
            if (list.ItemContainerGenerator.ContainerFromItem(vm) is not DependencyObject again) return null;
            c = again;
        }
        return PadNavigator.Collect(c, null).FirstOrDefault(b => b.Tag as string == part);
    }

    /// <summary>Focus is somewhere outside TV Mode's controls (start, return from a game, a closed dialog): put it back.</summary>
    private void EnsureTvFocus()
    {
        if (!_tv || OverlayOpen) return;
        if (PadNavigator.FocusOf(this) is FrameworkElement f && TvRoot.IsAncestorOf(f) && f.IsVisible) return;
        if (Keyboard.FocusedElement is MenuItem) return;
        RestoreTvFocus(_tvFocus);
    }

    private void RestoreTvFocus((Guid? Id, string Part)? key)
    {
        if (key is { Id: null, Part: var p })
        {
            FrameworkElement? el = p switch { "browse" => TvBrowseButton, "add" => TvAddButton, _ => null };
            if (el is { IsVisible: true }) { PadNavigator.SetFocus(el); OnTvFocus(el); return; }
            if (ReferenceEquals(PadNavigator.FocusOf(this), TvDesktopButton) || p == "desktop") { PadNavigator.SetFocus(TvDesktopButton); return; }
        }
        FocusTvGame(key?.Id is Guid id ? _vm.Entries.FirstOrDefault(x => x.Id == id) : null, key?.Part ?? "play");
    }

    // ---------- Controller and keyboard ----------

    /// <summary>Controller commands in TV Mode (menus, message boxes, dialogs and the note editor are handled before this).</summary>
    private bool HandleTvPad(NavCommand cmd)
    {
        if (_tvTransition) return true;
        var f = PadNavigator.FocusOf(this) as FrameworkElement;
        bool inTv = f is not null && TvRoot.IsAncestorOf(f) && f.IsVisible;
        switch (cmd)
        {
            case NavCommand.PrevTab: TvSwitch(LibraryPage.Library, "LB"); return true;
            case NavCommand.NextTab: TvSwitch(LibraryPage.Continue, "RB"); return true;
            case NavCommand.Menu: OpenTvGameMenu(f); return true;
            case NavCommand.Accept:
                if (inTv) PadNavigator.Activate(f!);
                else EnsureTvFocus();
                return true;
            case NavCommand.Back:
                TvBack(f, inTv);
                return true;
            default:
                if (!inTv) { EnsureTvFocus(); return true; }
                var moved = PadNavigator.Move(TvRoot, cmd, null, TvEdgeScroll);
                if (moved is not null) { OnTvFocus(moved); TvReveal(moved); }
                return true;
        }
    }

    /// <summary>
    /// B: from a row's Note or Status back to its Play; from the header back to the games; from a game to Desktop Mode
    /// (focus only — A then leaves, so a stray B never drops out of TV Mode).
    /// </summary>
    private void TvBack(FrameworkElement? f, bool inTv)
    {
        if (!inTv) { EnsureTvFocus(); return; }
        if (f!.Tag is "note" or "status" && f.DataContext is EntryViewModel vm) { FocusTvGame(vm, "play"); return; }
        if (ReferenceEquals(f, TvDesktopButton) || ReferenceEquals(f, TvTabLibrary) || ReferenceEquals(f, TvTabContinue))
        {
            RestoreTvFocus(_tvFocus is { Part: not "desktop" } k ? k : null);
            return;
        }
        PadNavigator.SetFocus(TvDesktopButton);
        QueueTvHints();
    }

    /// <summary>X: the focused game's menu (the same menu as a cover's), beside it.</summary>
    private void OpenTvGameMenu(FrameworkElement? f)
    {
        var vm = f is not null && TvRoot.IsAncestorOf(f) ? f.DataContext as EntryViewModel : null;
        if (vm is null) return;
        var anchor = f!;
        var part = f.Tag as string ?? "play";
        var menu = (ContextMenu)FindResource("PosterMenu");
        menu.DataContext = vm;
        menu.PlacementTarget = anchor;
        menu.Placement = PlacementMode.Right;
        menu.HorizontalOffset = 16;
        void Closed(object? s, RoutedEventArgs e)
        {
            menu.Closed -= Closed;
            Dispatcher.BeginInvoke(() =>
            {
                if (_tv && !OverlayOpen && PadNavigator.FocusOf(this) is not TextBox)
                    FocusTvGame(_vm.Entries.FirstOrDefault(x => x.Id == vm.Id), part);
            }, DispatcherPriority.Loaded);
        }
        menu.Closed += Closed;
        menu.IsOpen = true;
        Dispatcher.BeginInvoke(() => menu.Items.OfType<MenuItem>().FirstOrDefault(m => m.IsVisible && m.IsEnabled)?.Focus(), DispatcherPriority.Loaded);
        Log.Info($"TV Mode: game menu for '{vm}'");
    }

    /// <summary>Keyboard in TV Mode: arrows move like the D-pad, Enter activates, Esc / F11 leave, Ctrl+Tab switches pages.</summary>
    private bool TvKey(KeyEventArgs e)
    {
        if (!_tv) return false;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        switch (key)
        {
            case Key.F11 or Key.Escape: ExitTvMode(key == Key.F11 ? "F11" : "Esc"); return true;
            case Key.Up: HandleTvPad(NavCommand.Up); return true;
            case Key.Down: HandleTvPad(NavCommand.Down); return true;
            case Key.Left: HandleTvPad(NavCommand.Left); return true;
            case Key.Right: HandleTvPad(NavCommand.Right); return true;
            case Key.Enter or Key.Space: HandleTvPad(NavCommand.Accept); return true;
            case Key.Apps: HandleTvPad(NavCommand.Menu); return true;
            case Key.Tab when Keyboard.Modifiers.HasFlag(ModifierKeys.Control):
                TvSwitch(_tvPage == LibraryPage.Continue ? LibraryPage.Library : LibraryPage.Continue, "Ctrl+Tab"); return true;
        }
        return false;
    }

    // ---------- Footer hints ----------

    private bool _tvHintsQueued;

    private void QueueTvHints()
    {
        if (_tvHintsQueued || !_tv) return;
        _tvHintsQueued = true;
        Dispatcher.BeginInvoke(() => { _tvHintsQueued = false; UpdateTvHints(); }, DispatcherPriority.Loaded);
    }

    private static readonly Color PadA = Color.FromRgb(0x5D, 0xBB, 0x4C), PadB = Color.FromRgb(0xE0, 0x4E, 0x46), PadX = Color.FromRgb(0x3A, 0x8D, 0xE6);

    /// <summary>The buttons that do something for what has focus (controller glyphs, or keys after keyboard use).</summary>
    private void UpdateTvHints()
    {
        if (!_tv) return;
        bool pad = _pad.PadMode || !(InputManager.Current.MostRecentInputDevice is KeyboardDevice);
        var f = Keyboard.FocusedElement as FrameworkElement ?? PadNavigator.FocusOf(this) as FrameworkElement;
        var hints = new List<(string Btn, string Text)>();
        string Accept(string t) => pad ? "A" : "Enter";
        if (NoteOverlay.Visibility == Visibility.Visible)
        {
            hints.Add((Accept(""), "Select")); hints.Add((pad ? "B" : "Esc", "Cancel"));
            if (!pad) hints.Add(("Ctrl+Enter", "Save"));
        }
        else if (f is MenuItem || f is ComboBoxItem)
        {
            hints.Add((Accept(""), "Choose")); hints.Add((pad ? "B" : "Esc", "Close"));
        }
        else if (OverlayOpen)
        {
            hints.Add((pad ? "B" : "Esc", "Close"));
        }
        else
        {
            string? a = f?.Tag switch
            {
                "play" or "cover" => "Play",
                "note" => (f.DataContext as EntryViewModel)?.NoteActionText ?? "Note",
                "status" => "Set status",
                "browse" => "Browse Library",
                "add" => "Add a novel",
                _ when ReferenceEquals(f, TvDesktopButton) => "Desktop Mode",
                _ when ReferenceEquals(f, TvTabLibrary) || ReferenceEquals(f, TvTabContinue) => "Open",
                _ => null,
            };
            if (a is not null) hints.Add((Accept(""), a));
            if (f?.DataContext is EntryViewModel && (TvRecentList.IsAncestorOf(f) || TvLibraryList.IsAncestorOf(f))) hints.Add((pad ? "X" : "Menu key", "Game menu"));
            hints.Add((pad ? "LB RB" : "Ctrl+Tab", "Library / Continue"));
            if (pad) hints.Add(("B", f?.Tag is "note" or "status" ? "Back" : ReferenceEquals(f, TvDesktopButton) ? "Back to games" : "Back"));
            else hints.Add(("Esc", "Desktop Mode"));
        }
        TvHints.Children.Clear();
        foreach (var (btn, text) in hints) TvHints.Children.Add(Hint(btn, text, pad));
        System.Windows.Automation.AutomationProperties.SetHelpText(TvHints, string.Join("; ", hints.Select(h => $"{h.Btn}: {h.Text}")));
    }

    private FrameworkElement Hint(string btn, string text, bool pad)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 34, 0), VerticalAlignment = VerticalAlignment.Center };
        foreach (var b in btn.Split(' '))
        {
            FrameworkElement glyph;
            if (pad && b.Length == 1)
            {
                var c = b switch { "A" => PadA, "B" => PadB, "X" => PadX, _ => Colors.Gray };
                glyph = new Border
                {
                    Width = 32, Height = 32, CornerRadius = new CornerRadius(16), Background = new SolidColorBrush(Color.FromArgb(0x33, c.R, c.G, c.B)),
                    BorderBrush = new SolidColorBrush(c), BorderThickness = new Thickness(2),
                    Child = new TextBlock { Text = b, FontSize = 16, FontWeight = FontWeights.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                };
            }
            else
            {
                glyph = new Border
                {
                    CornerRadius = new CornerRadius(7), Padding = new Thickness(9, 2, 9, 3), Background = new SolidColorBrush(Color.FromArgb(0x26, 255, 255, 255)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 255, 255, 255)), BorderThickness = new Thickness(1), MinHeight = 32,
                    Child = new TextBlock { Text = b, FontSize = 15, FontWeight = FontWeights.Bold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center },
                };
            }
            glyph.Margin = new Thickness(0, 0, 6, 0);
            row.Children.Add(glyph);
        }
        row.Children.Add(new TextBlock { Text = text, FontSize = 19, Margin = new Thickness(6, 0, 0, 1), VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)FindResource("TextBrush") });
        return row;
    }

    // ---------- Artwork ----------

    /// <summary>The focused game's artwork behind TV Mode: wide art fills the screen; a cover or no art gives its colours as a gradient.</summary>
    private void UpdateTvArt()
    {
        if (!_tv) return;
        int v = ++_tvArtVersion;
        var entry = _vm.Selected?.Model;
        var paths = S.Paths; var shots = S.Screenshots;
        double w = Math.Max(1920, TvRoot.ActualWidth * VisualTreeHelperDpi());
        Task.Run(() =>
        {
            if (entry is null) return (Choice: (HeroArtChoice?)null, Bmp: (BitmapSource?)null, Colors: Palette(null));
            var choice = ResolveHeroArt(entry, paths, shots, allowDownload: false);
            var bmp = choice.Display == HeroDisplay.Wide && choice.Path is not null ? LoadCached(choice.Path, (int)Math.Min(3840, w)) : null;
            return (Choice: (HeroArtChoice?)choice, Bmp: bmp, Colors: Palette(choice.Path));
        }).ContinueWith(t =>
        {
            if (t.IsFaulted || v != _tvArtVersion || !_tv) return;
            var (choice, bmp, (l, m, r)) = t.Result;
            TvArtGradient.Background = new LinearGradientBrush(new GradientStopCollection
            {
                new(ThemeService.Map(Darken(l)), 0), new(ThemeService.Map(Darken(m)), 0.55), new(ThemeService.Map(Darken(r)), 1),
            }, 0);
            var front = _tvArtFrontA ? TvArtA : TvArtB;
            var back = _tvArtFrontA ? TvArtB : TvArtA;
            back.Source = bmp;
            back.Framing = choice?.Framing;
            CrossFade(back, bmp is null ? 0 : 1);
            CrossFade(front, 0);
            _tvArtFrontA = !_tvArtFrontA;
        }, TaskScheduler.FromCurrentSynchronizationContext());

        static Color Darken(Color c) => Color.FromRgb((byte)(c.R * 0.55), (byte)(c.G * 0.55), (byte)(c.B * 0.55));
        static void CrossFade(UIElement e, double to)
        {
            if (!Animate) { e.BeginAnimation(OpacityProperty, null); e.Opacity = to; return; }
            e.BeginAnimation(OpacityProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(320)));
        }
    }
}
