using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Input;
using VNLibrary.Core.Launch;
using VNLibrary.Core.Models;
using VNLibrary.Core.Steam;
using VNLibrary.Services;
using VNLibrary.ViewModels;

namespace VNLibrary;

/// <summary>
/// v1.14 controller navigation in the main window and the return from a game: where focus goes for each controller command,
/// keeping focus on the same game when the shelf re-sorts, and restoring the page, scroll position, selection and focus after
/// a launch fails or a game closes.
/// </summary>
public partial class MainWindow : IPadHost
{
    private PadNavigator _pad = null!;
    /// <summary>The cover that last had keyboard focus, and whether focus should stay on covers (not moved to another control).</summary>
    private Guid? _focusedCoverId;
    private bool _coverFocusWanted;

    /// <summary>Verification hook (VNLIBRARY_DEBUG_WINDOW only): WM_APP+0x54 with wParam = <see cref="NavCommand"/> acts like a controller press.</summary>
    private const int WM_APP_DEBUG_NAV = 0x8000 + 0x54;

    private void InitPad()
    {
        _pad = new PadNavigator(this, this);
        Loaded += (_, _) => _pad.Enabled = S.Settings.ControllerNavigation;
        Library.GotKeyboardFocus += (_, e) =>
        {
            if (e.NewFocus is ListBoxItem { DataContext: EntryViewModel vm }) { _focusedCoverId = vm.Id; _coverFocusWanted = true; }
        };
        Library.LostKeyboardFocus += (_, e) =>
        {
            // Focus moved to another control in this window: stop following covers. Focus lost because a cover was
            // re-created (sort, filter), or moved into a menu or dialog, keeps it.
            if (e.NewFocus is Visual v && !ReferenceEquals(v, this) && IsAncestorOf(v) && !Library.IsAncestorOf(v) && !ReferenceEquals(v, Library))
                _coverFocusWanted = false;
        };
        ((System.Collections.Specialized.INotifyCollectionChanged)Library.Items).CollectionChanged += (_, _) => QueueRefocusCover();
        if (DebugHooks)
            SourceInitialized += (_, _) => (PresentationSource.FromVisual(this) as HwndSource)?.AddHook(DebugNavHook);
    }

    private IntPtr DebugNavHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WM_APP_DEBUG_NAV) return IntPtr.Zero;
        handled = true;
        var cmd = (NavCommand)(int)wParam;
        Dispatcher.BeginInvoke(() => _pad.Handle(cmd, "debug"), DispatcherPriority.Input);
        return IntPtr.Zero;
    }

    public void ApplyControllerSettings() => _pad.Enabled = S.Settings.ControllerNavigation;

    // ---------- Commands ----------

    public bool HandlePad(NavCommand cmd)
    {
        if (ViewerOverlay.Visibility == Visibility.Visible)
        {
            if (cmd == NavCommand.Left) StepViewer(-1);
            else if (cmd == NavCommand.Right) StepViewer(+1);
            else if (cmd is NavCommand.Back or NavCommand.Menu) CloseOverlays();
            return true;
        }
        if (DescriptionOverlay.Visibility == Visibility.Visible)
        {
            if (cmd == NavCommand.Up) DescriptionScroll.LineUp();
            else if (cmd == NavCommand.Down) DescriptionScroll.LineDown();
            else if (cmd is NavCommand.Back or NavCommand.Accept or NavCommand.Menu) CloseOverlays();
            return true;
        }
        if (DetailsOverlay.Visibility == Visibility.Visible)
        {
            if (cmd is NavCommand.Back or NavCommand.Menu) CloseOverlays();
            else PadNavigator.Generic(DetailsOverlay, cmd, null);
            return true;
        }

        switch (cmd)
        {
            case NavCommand.PrevTab or NavCommand.NextTab:
                SwitchPageByPad(cmd == NavCommand.NextTab ? LibraryPage.Continue : LibraryPage.Library);
                return true;
            case NavCommand.Menu:
                OpenCoverMenuByPad();
                return true;
            case NavCommand.Back:
                PadBack();
                return true;
            case NavCommand.Accept:
                PadAccept();
                return true;
            default:
                PadMove(cmd);
                return true;
        }
    }

    private bool IsCaptionButton(FrameworkElement e) => ReferenceEquals(e, MinButton) || ReferenceEquals(e, MaxButton) || ReferenceEquals(e, CloseButton);

    private bool FocusIsOnCoverOrNowhere(out ListBoxItem? cover)
    {
        var f = PadNavigator.FocusOf(this);
        cover = f as ListBoxItem;
        return cover is not null || f is null or Window or ListBox or ScrollViewer;
    }

    private void PadMove(NavCommand dir)
    {
        if (FocusIsOnCoverOrNowhere(out var cover) && cover is null) { FocusCover(null); return; }
        var moved = PadNavigator.Move(this, dir, IsCaptionButton);
        if (moved is null) return;
        if (moved is ListBoxItem { DataContext: EntryViewModel vm })
        {
            if (!ReferenceEquals(_vm.Selected, vm)) _vm.Selected = vm; // selection follows the controller, like arrow keys
            _focusedCoverId = vm.Id;
            _coverFocusWanted = true;
        }
        else _coverFocusWanted = false;
        EnsureVisibleInPage(moved);
    }

    private void PadAccept()
    {
        if (FocusIsOnCoverOrNowhere(out var cover))
        {
            if (cover is { DataContext: EntryViewModel vm }) Launch(vm, "controller (A)");
            else FocusCover(null);
            return;
        }
        if (PadNavigator.FocusOf(this) is FrameworkElement f) PadNavigator.Activate(f);
    }

    /// <summary>B: close the hidden-selection notice, else return focus to the selected cover.</summary>
    private void PadBack()
    {
        if (HiddenNotice.Visibility == Visibility.Visible) { HiddenKeep_Click(this, new RoutedEventArgs()); return; }
        if (PadNavigator.FocusOf(this) is ListBoxItem) return;
        FocusCover(null);
    }

    private void SwitchPageByPad(LibraryPage page)
    {
        if (_vm.Page != page)
        {
            _vm.Page = page;
            Log.Info($"Navigate to {page} (controller)");
        }
        Dispatcher.BeginInvoke(() => FocusCover(null), DispatcherPriority.Loaded);
    }

    /// <summary>X: the focused cover's menu (or the selected game's), beside the cover like the Menu key.</summary>
    private void OpenCoverMenuByPad()
    {
        var item = PadNavigator.FocusOf(this) as ListBoxItem;
        if (item is null && _vm.Selected is { } sel && _vm.View.Contains(sel))
            item = Library.ItemContainerGenerator.ContainerFromItem(sel) as ListBoxItem;
        if (item is not { DataContext: EntryViewModel vm } || item.ContextMenu is not { } menu) return;
        PadNavigator.SetFocus(item);
        EnsureVisibleInPage(item);
        menu.PlacementTarget = item;
        menu.Placement = PlacementMode.Right;
        menu.HorizontalOffset = 8;
        menu.DataContext = vm;
        item.Tag = "menu";
        void Closed(object? s, RoutedEventArgs e) { menu.Closed -= Closed; item.Tag = null; }
        menu.Closed += Closed;
        menu.IsOpen = true;
        Dispatcher.BeginInvoke(() =>
        {
            var first = menu.Items.OfType<MenuItem>().FirstOrDefault(m => m.IsVisible && m.IsEnabled);
            first?.Focus();
        }, DispatcherPriority.Loaded);
        Log.Info($"Poster menu for '{vm}' opened with the controller");
    }

    /// <summary>Focus a cover (default: the selected game if it's on the shelf, else the first) and scroll it into view.</summary>
    private bool FocusCover(EntryViewModel? vm)
    {
        var shown = _vm.View.Cast<EntryViewModel>().ToList();
        if (shown.Count == 0)
        {
            // Empty shelf (search, filter, nothing played): land on the first control instead.
            PadNavigator.Move(this, NavCommand.Down, IsCaptionButton);
            return false;
        }
        vm = vm is not null && shown.Contains(vm) ? vm : _vm.Selected is { } s && shown.Contains(s) ? s : shown[0];
        if (Library.ItemContainerGenerator.ContainerFromItem(vm) is not ListBoxItem item)
        {
            Library.UpdateLayout();
            if (Library.ItemContainerGenerator.ContainerFromItem(vm) is not ListBoxItem again) return false;
            item = again;
        }
        if (!ReferenceEquals(_vm.Selected, vm)) _vm.Selected = vm;
        PadNavigator.SetFocus(item);
        _focusedCoverId = vm.Id;
        _coverFocusWanted = true;
        if (_pad.PadMode) EnsureVisibleInPage(item);
        return true;
    }

    /// <summary>Scroll the page so a control is in view with some room around it (the banner's controls bring the banner back).</summary>
    private void EnsureVisibleInPage(FrameworkElement el)
    {
        if (!PageScroll.IsAncestorOf(el) || PageScroll.ViewportHeight <= 0) return;
        if (HeroHost.IsAncestorOf(el)) { PageScroll.ScrollToVerticalOffset(0); return; }
        Dispatcher.BeginInvoke(() =>
        {
            if (!PageScroll.IsAncestorOf(el)) return;
            double top;
            try { top = el.TransformToAncestor(PageScroll).Transform(new Point()).Y; }
            catch (InvalidOperationException) { return; }
            double target = ShelfRevealMath.TargetOffset(PageScroll.VerticalOffset, top, el.ActualHeight, PageScroll.ViewportHeight, margin: 36);
            if (Math.Abs(target - PageScroll.VerticalOffset) > 0.5) PageScroll.ScrollToVerticalOffset(target);
        }, DispatcherPriority.Loaded);
    }

    /// <summary>
    /// The shelf re-sorted or re-filtered (a launch moved a game under Last played, a filter changed): its covers are re-created,
    /// so put focus back on the same game (or the selected one) if focus was on a cover.
    /// </summary>
    private void QueueRefocusCover()
    {
        if (!_coverFocusWanted) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (!_coverFocusWanted || _focusedCoverId is not Guid id) return;
            var now = PadNavigator.FocusOf(this);
            if (now is ListBoxItem { DataContext: EntryViewModel f } && f.Id == id) return;
            if (now is FrameworkElement other && IsAncestorOf(other) && other is not ListBox && other is not ListBoxItem) return;
            if (OwnedWindows.OfType<Window>().Any(w => w.IsVisible)) return; // never take focus from an open dialog
            var vm = _vm.Entries.FirstOrDefault(x => x.Id == id);
            if (vm is null || !_vm.View.Contains(vm)) return;
            if (FocusCover(vm)) Log.Info($"Focus kept on '{vm}' after the shelf changed");
        }, DispatcherPriority.Loaded);
    }

    // ---------- Returning from a game ----------

    /// <summary>Where the user was when they launched a game: restored after a failed launch or a confirmed exit.</summary>
    private sealed record ReturnContext(Guid EntryId, string Title, LibraryPage Page, Guid? SelectedId, double ScrollOffset,
        Guid? FocusedCoverId, string? FocusedName, string Origin, int? SteamAppId)
    {
        public ReturnWatch Watch { get; } = new();
        public bool Tracked { get; set; }
        /// <summary>Tick count when the game's processes were first seen gone (null while it runs).</summary>
        public uint? GoneTick { get; set; }
    }

    private ReturnContext? _awaiting;
    private DispatcherTimer? _returnTimer;

    private ReturnContext CaptureReturnContext(EntryViewModel vm, string origin)
    {
        var focus = PadNavigator.FocusOf(this);
        Guid? cover = focus is ListBoxItem { DataContext: EntryViewModel f } ? f.Id
            : _coverFocusWanted ? _focusedCoverId : null;
        string? name = cover is null && focus is FrameworkElement { Name.Length: > 0 } fe && IsAncestorOf(fe) ? fe.Name : null;
        if (cover is null && name is null && origin.Contains("menu")) cover = vm.Id; // launched from a cover's menu
        return new ReturnContext(vm.Id, vm.Title, _vm.Page, _vm.Selected?.Id, PageScroll.VerticalOffset, cover, name, origin,
            vm.IsSteam ? vm.Model.SteamAppId : null);
    }

    /// <summary>The launch was handed off: watch the foreground until the game ends, and make held buttons inert.</summary>
    private void BeginAwaitReturn(ReturnContext ctx, bool tracked)
    {
        ctx.Tracked = tracked;
        _awaiting = ctx;
        _pad.Disarm();
        _returnTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (_, _) => WatchForeground(), Dispatcher);
        _returnTimer.Start();
        Log.Info($"Return: waiting for '{ctx.Title}' to close ({(tracked ? "process tracking" : "Steam RunningAppID only")}; return to launcher {(S.Settings.ReturnToLauncherOnExit ? "on" : "off")}; from {ctx.Origin}, page {ctx.Page}, scroll {ctx.ScrollOffset:0})");
    }

    private void WatchForeground()
    {
        if (_awaiting is not { } ctx) { _returnTimer?.Stop(); return; }
        var session = S.ActiveSession is { } s && s.Entry.Id == ctx.EntryId ? s : _trackOnly is { } t && t.Entry.Id == ctx.EntryId ? t : null;
        bool alive = session is not null ? !session.HasEnded && session.Tracker.TrackedPids.Count > 0
            : ctx.SteamAppId is int app && SteamLauncher.GetRunningAppId() == app;
        ctx.Watch.Tick(WindowActivation.Classify(session?.Tracker.TrackedPids), alive, 0.25);
        if (alive) ctx.GoneTick = null;
        else if (ctx.GoneTick is null && (session is null || session.Tracker.IsConfirmed)) ctx.GoneTick = (uint)Environment.TickCount;
    }

    /// <summary>A launch failed before handing off: stay on the same page and game with focus where it was.</summary>
    private void RestoreAfterFailedLaunch(ReturnContext ctx)
    {
        Log.Info($"Return: launch of '{ctx.Title}' failed; restoring the selection and focus");
        RestoreContext(ctx);
        _pad.Disarm();
    }

    /// <summary>A tracked session ended (UI thread). Only a confirmed exit brings VN Library back.</summary>
    private void OnGameEnded(Guid entryId, GameExitKind kind, string how)
    {
        if (_awaiting is not { } ctx || ctx.EntryId != entryId) return;
        _awaiting = null;
        _returnTimer?.Stop();
        var vm = _vm.Entries.FirstOrDefault(x => x.Id == entryId);
        string title = vm?.Title ?? ctx.Title;
        var owner = WindowActivation.Classify(null);
        WindowActivation.LogForeground($"Return: '{title}' ended ({kind}, {how})");
        switch (kind)
        {
            case GameExitKind.NeverStarted:
                Log.Info("Return: the game never started; nothing to return from");
                return;
            case GameExitKind.Unconfirmed:
                _vm.SetStatus($"\"{title}\" exited after a few seconds without showing a window. If it starts the game through another program, set Tracked executable in Edit so VN Library can follow it.", error: true);
                RestoreContext(ctx);
                return;
        }

        uint gone = ctx.GoneTick ?? (uint)Environment.TickCount;
        bool typedElsewhere = ReturnPolicy.TickAfter(WindowActivation.LastInputTick(), gone + 300);
        var action = ReturnPolicy.Decide(S.Settings.ReturnToLauncherOnExit, kind, ctx.Watch.UserBusyElsewhere, owner, typedElsewhere);
        Log.Info($"Return: decision {action} (setting {(S.Settings.ReturnToLauncherOnExit ? "on" : "off")}, front {owner}, busy elsewhere during the game {ctx.Watch.UserBusyElsewhere}, keyboard/mouse input since the game closed {typedElsewhere})");
        bool userMoved = _vm.Page != ctx.Page || _vm.Selected?.Id != ctx.SelectedId;
        if (ctx.Watch.LauncherUsedDuringGame && userMoved)
            Log.Info("Return: VN Library was used while the game ran and the page or selection changed; keeping the current view");
        else
            RestoreContext(ctx);
        _pad.Disarm();
        switch (action)
        {
            case ReturnAction.Activate:
                bool ok = WindowActivation.Activate(this);
                Log.Info($"Return: brought VN Library to the front: {(ok ? "yes" : "no (taskbar button flashes instead)")}");
                _vm.SetStatus($"\"{title}\" closed. Welcome back.");
                break;
            case ReturnAction.StayBehind:
                WindowActivation.Flash(this);
                Log.Info("Return: another app is in use; VN Library stays behind it (taskbar button flashes)");
                _vm.SetStatus($"\"{title}\" closed. VN Library stayed in the background because you were using another app.");
                break;
            default:
                _vm.SetStatus($"\"{title}\" closed.");
                Log.Info(S.Settings.ReturnToLauncherOnExit ? "Return: VN Library is already in front" : "Return: Return to launcher is off; VN Library stays where it is");
                break;
        }
    }

    private void RestoreContext(ReturnContext ctx)
    {
        if (_vm.Page != ctx.Page) _vm.Page = ctx.Page;
        if (ctx.SelectedId is Guid sid && _vm.Entries.FirstOrDefault(x => x.Id == sid) is { } sel && !ReferenceEquals(_vm.Selected, sel)) _vm.Selected = sel;
        Dispatcher.BeginInvoke(() =>
        {
            PageScroll.ScrollToVerticalOffset(ctx.ScrollOffset);
            Dispatcher.BeginInvoke(() =>
            {
                bool focused = false;
                if (ctx.FocusedCoverId is Guid id && _vm.Entries.FirstOrDefault(x => x.Id == id) is { } cover && _vm.View.Contains(cover))
                {
                    focused = FocusCover(cover);
                    if (focused && Library.ItemContainerGenerator.ContainerFromItem(cover) is ListBoxItem li) EnsureVisibleInPage(li); // it may have moved
                }
                else if (ctx.FocusedName is { } name && FindName(name) is FrameworkElement { IsVisible: true } el)
                {
                    PadNavigator.SetFocus(el);
                    focused = true;
                }
                if (!focused) FocusCover(null);
                Log.Info($"Return: restored page {_vm.Page}, scroll {PageScroll.VerticalOffset:0}, selection '{_vm.Selected}', focus {PadNavigator.DescribeFocus(this)}");
            }, DispatcherPriority.Loaded);
        }, DispatcherPriority.Loaded);
    }
}
