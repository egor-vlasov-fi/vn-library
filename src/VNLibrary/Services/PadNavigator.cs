using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Input;
using VNLibrary.Core.Native;

namespace VNLibrary.Services;

/// <summary>A window that handles controller commands itself before the generic behaviour (the main window).</summary>
public interface IPadHost
{
    /// <summary>Return true when the command was handled.</summary>
    bool HandlePad(NavCommand command);
}

/// <summary>
/// v1.14 controller navigation for VN Library's own windows. The controller is opened only while a VN Library window (the main
/// window, a dialog, a menu or a message box) is in front, so a game, Steam Input and other apps never see VN Library holding
/// it. D-pad / left stick move focus between visible controls, A activates, B goes back or closes, X opens the focused game's
/// menu, LB/RB switch Library and Continue. Mouse and keyboard keep working as before; the focus halo shows only after a
/// controller press and hides again on mouse or keyboard input.
/// </summary>
public sealed class PadNavigator
{
    [DllImport("user32.dll")] private static extern nint GetFocus();
    [DllImport("user32.dll")] private static extern nint GetActiveWindow();
    [DllImport("user32.dll")] private static extern bool PostMessageW(nint h, uint msg, nint w, nint l);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Win32.POINT p);
    private const uint WM_KEYDOWN = 0x0100, WM_KEYUP = 0x0101, WM_COMMAND = 0x0111, BM_CLICK = 0x00F5;

    private readonly Window _main;
    private readonly IPadHost _host;
    private readonly DispatcherTimer _timer;
    private readonly PadNavInput _input = new();
    private readonly List<NavCommand> _buffer = new();
    private IDisposable? _lease;
    private volatile bool _disarm = true;
    private volatile bool _active;
    private bool _enabled;
    private FocusHalo? _halo;
    private Win32.POINT _cursorAtPad;

    /// <summary>Last input came from the controller (the focus halo is shown).</summary>
    public bool PadMode { get; private set; }
    public event Action? PadModeChanged;
    /// <summary>v1.17: every controller command (source "pad" or "debug"), before it is handled.</summary>
    public event Action<NavCommand, string>? CommandReceived;

    /// <summary>v1.16: controls that draw their own focus outline (TV Mode); the halo is not added on top of them.</summary>
    public static Func<FrameworkElement, bool>? OwnsFocusVisual { get; set; }

    public PadNavigator(Window main, IPadHost host)
    {
        _main = main;
        _host = host;
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(200), DispatcherPriority.Background, (_, _) => UpdateLease(), main.Dispatcher);
        InputManager.Current.PreProcessInput += OnPreProcessInput;
        EventManager.RegisterClassHandler(typeof(UIElement), Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, _) => { if (PadMode) QueueHalo(); }), true);
        main.Closed += (_, _) => { _timer.Stop(); ReleaseLease("window closed"); };
    }

    public bool Enabled
    {
        get => _enabled;
        set
        {
            _enabled = value;
            if (value) { _timer.Start(); UpdateLease(); }
            else { _timer.Stop(); ReleaseLease("controller navigation turned off"); SetPadMode(false); }
        }
    }

    /// <summary>Require every button to be released before the next command (launch hand-off, return from a game).</summary>
    public void Disarm() => _disarm = true;

    // ---------- Controller lease (input thread ↔ UI thread) ----------

    private void UpdateLease()
    {
        bool want = _enabled && WindowActivation.OwnsForeground();
        if (want && _lease is null)
        {
            _disarm = true;
            _active = true;
            _lease = GamepadService.Shared.Acquire(OnTick);
            Log.Info("Controller navigation: listening (VN Library is in front)");
        }
        else if (!want && _lease is not null) ReleaseLease("VN Library is no longer in front");
    }

    private void ReleaseLease(string why)
    {
        _active = false;
        var l = Interlocked.Exchange(ref _lease, null);
        if (l is null) return;
        // Stopping the input thread waits for SDL to shut down; never make the UI wait for it.
        Task.Run(l.Dispose);
        Log.Info($"Controller navigation: released the controller ({why})");
    }

    private void OnTick(in GamepadSnapshot snap, double dt)
    {
        if (!_active) return;
        if (!WindowActivation.OwnsForeground()) { _disarm = true; return; } // a game or another app took over between UI checks
        if (_disarm) { _input.Disarm(); _disarm = false; }
        _buffer.Clear();
        _input.Update(snap, dt, _buffer);
        foreach (var c in _buffer)
        {
            var cmd = c;
            _main.Dispatcher.BeginInvoke(() => Handle(cmd, "pad"), DispatcherPriority.Input);
        }
    }

    // ---------- Dispatch ----------

    /// <summary>Handle one command on the UI thread. <paramref name="source"/> is "pad" or "debug" (verification hook).</summary>
    public void Handle(NavCommand cmd, string source)
    {
        if (!_enabled && source == "pad") return;
        CommandReceived?.Invoke(cmd, source); // v1.17: a deliberate controller input (drift never produces a command)
        SetPadMode(true);
        string where;
        Window scope = _main;
        try
        {
            if (TryWin32Dialog(cmd)) where = "message box";
            else if (TryPopup(cmd)) where = "menu";
            else
            {
                var windows = Application.Current.Windows.OfType<Window>().ToList();
                var active = windows.FirstOrDefault(w => w.IsActive);
                // A modal dialog (Edit, Settings, Controller…) takes the commands even if Windows still reports its owner active.
                var dialog = windows.LastOrDefault(w => w.IsVisible && w.Owner is not null && !ReferenceEquals(w, _main));
                if (dialog is not null && (active is null || ReferenceEquals(active, _main)) && (ComponentDispatcher.IsThreadModal || source == "debug")) active = dialog;
                if (active is null && source == "debug") active = _main;
                if (active is null) return;
                if (ReferenceEquals(active, _main)) { if (!_host.HandlePad(cmd)) Generic(_main, cmd, null); where = "main"; }
                else { DialogCommand(active, cmd); where = active.GetType().Name; scope = active; }
            }
        }
        catch (Exception ex) { Log.Error($"Controller command {cmd} failed", ex); return; }
        Log.Info($"Pad {cmd} ({source}, {where}) → focus {DescribeFocus(scope)}");
        QueueHalo();
    }

    /// <summary>
    /// The element a controller command starts from: keyboard focus while the window is active, otherwise the window's
    /// logical focus (verification runs, or a command racing a focus change).
    /// </summary>
    public static IInputElement? FocusOf(DependencyObject? inWindow)
    {
        var w = inWindow as Window ?? (inWindow is null ? null : Window.GetWindow(inWindow));
        if (w is null || w.IsActive || Keyboard.FocusedElement is MenuItem or ComboBoxItem) return Keyboard.FocusedElement;
        return FocusManager.GetFocusedElement(w);
    }

    /// <summary>Focus a control (logical focus when its window isn't active, so it gets keyboard focus on activation).</summary>
    public static void SetFocus(FrameworkElement e)
    {
        var w = Window.GetWindow(e);
        if (w is null || w.IsActive) e.Focus();
        else FocusManager.SetFocusedElement(FocusManager.GetFocusScope(e) ?? w, e);
    }

    public static string DescribeFocus(DependencyObject? inWindow = null)
    {
        var f = FocusOf(inWindow ?? Application.Current?.MainWindow);
        return f switch
        {
            null => "(none)",
            ListBoxItem { DataContext: { } dc } => $"cover '{dc}'",
            MenuItem mi => $"menu item '{(System.Windows.Automation.AutomationProperties.GetName(mi) is { Length: > 0 } an ? an : mi.Header)}'",
            FrameworkElement fe when System.Windows.Automation.AutomationProperties.GetName(fe) is { Length: > 0 } n => $"{fe.GetType().Name} '{n}'",
            FrameworkElement { Name.Length: > 0 } fe => $"{fe.GetType().Name} '{fe.Name}'",
            ContentControl { Content: string s } cc => $"{cc.GetType().Name} '{s}'",
            _ => f.GetType().Name,
        };
    }

    /// <summary>A Win32 message box of ours is in front: arrows move between its buttons, A presses, B cancels.</summary>
    private static bool TryWin32Dialog(NavCommand cmd)
    {
        // The UI thread's active window: a message box shown by VN Library (it runs its own modal loop on this thread).
        var fg = GetActiveWindow();
        if (fg == 0 || WindowActivation.ClassName(fg) != "#32770") return false;
        var focus = GetFocus();
        var target = focus != 0 ? focus : fg;
        switch (cmd)
        {
            case NavCommand.Left or NavCommand.Up: Key(target, 0x25); break;   // VK_LEFT
            case NavCommand.Right or NavCommand.Down: Key(target, 0x27); break; // VK_RIGHT
            case NavCommand.Accept:
                if (focus != 0 && WindowActivation.ClassName(focus) == "Button") PostMessageW(focus, BM_CLICK, 0, 0);
                else Key(target, 0x0D);
                break;
            case NavCommand.Back: PostMessageW(fg, WM_COMMAND, 2 /* IDCANCEL */, 0); break;
        }
        return true;

        static void Key(nint h, int vk) { PostMessageW(h, WM_KEYDOWN, vk, 1); PostMessageW(h, WM_KEYUP, vk, unchecked((nint)0xC0000001)); }
    }

    /// <summary>A context menu or a combo box list is open: move through its items, A chooses, B / X close.</summary>
    private static bool TryPopup(NavCommand cmd)
    {
        var focused = Keyboard.FocusedElement as DependencyObject;
        if (focused is MenuItem or ContextMenu)
        {
            var menu = focused as ContextMenu ?? ItemsControl.ItemsControlFromItemContainer(focused) as ItemsControl;
            var item = focused as MenuItem;
            if (menu is null) return false;
            var items = menu.Items.OfType<object>().Select(o => menu.ItemContainerGenerator.ContainerFromItem(o) as MenuItem ?? o as MenuItem)
                .Where(m => m is { IsVisible: true, IsEnabled: true }).Cast<MenuItem>().ToList();
            switch (cmd)
            {
                case NavCommand.Up or NavCommand.Down:
                    if (items.Count == 0) break;
                    int i = item is null ? -1 : items.IndexOf(item);
                    int next = i < 0 ? (cmd == NavCommand.Down ? 0 : items.Count - 1) : (i + (cmd == NavCommand.Down ? 1 : -1) + items.Count) % items.Count;
                    items[next].Focus();
                    break;
                case NavCommand.Right:
                    if (item is { HasItems: true }) { item.IsSubmenuOpen = true; item.Dispatcher.BeginInvoke(() => FirstItem(item)?.Focus(), DispatcherPriority.Loaded); }
                    break;
                case NavCommand.Accept:
                    if (item is null) break;
                    if (item.HasItems) { item.IsSubmenuOpen = true; item.Dispatcher.BeginInvoke(() => FirstItem(item)?.Focus(), DispatcherPriority.Loaded); }
                    else if (UIElementAutomationPeer.CreatePeerForElement(item)?.GetPattern(PatternInterface.Invoke) is IInvokeProvider inv) inv.Invoke();
                    break;
                case NavCommand.Left or NavCommand.Back or NavCommand.Menu:
                    if (menu is MenuItem parent) { parent.IsSubmenuOpen = false; parent.Focus(); }
                    else if (menu is ContextMenu cm) cm.IsOpen = false;
                    break;
            }
            return true;
        }
        if (focused is ComboBoxItem cbi && ItemsControl.ItemsControlFromItemContainer(cbi) is ComboBox combo)
        {
            switch (cmd)
            {
                case NavCommand.Up or NavCommand.Down:
                    int idx = combo.ItemContainerGenerator.IndexFromContainer(cbi) + (cmd == NavCommand.Down ? 1 : -1);
                    if (idx >= 0 && idx < combo.Items.Count && combo.ItemContainerGenerator.ContainerFromIndex(idx) is ComboBoxItem n) n.Focus();
                    break;
                case NavCommand.Accept:
                    combo.SelectedItem = combo.ItemContainerGenerator.ItemFromContainer(cbi);
                    combo.IsDropDownOpen = false;
                    combo.Focus();
                    break;
                case NavCommand.Back or NavCommand.Menu:
                    combo.IsDropDownOpen = false;
                    combo.Focus();
                    break;
            }
            return true;
        }
        return false;
    }

    private static MenuItem? FirstItem(MenuItem parent) =>
        parent.Items.OfType<object>().Select(o => parent.ItemContainerGenerator.ContainerFromItem(o) as MenuItem ?? o as MenuItem)
            .FirstOrDefault(m => m is { IsVisible: true, IsEnabled: true });

    /// <summary>A WPF dialog (Edit, Controller, Settings, VNDB, Steam import): spatial focus, A activates, B cancels, LB/RB change tabs.</summary>
    private static void DialogCommand(Window dialog, NavCommand cmd)
    {
        switch (cmd)
        {
            case NavCommand.Back:
                var cancel = Collect(dialog, null).OfType<Button>().FirstOrDefault(b => b.IsCancel);
                if (cancel is not null) Activate(cancel);
                else dialog.Close();
                return;
            case NavCommand.PrevTab or NavCommand.NextTab:
                var tabs = FindAncestor<TabControl>(Keyboard.FocusedElement as DependencyObject) ?? FindDescendant<TabControl>(dialog);
                if (tabs is not null && tabs.Items.Count > 0)
                    tabs.SelectedIndex = Math.Clamp(tabs.SelectedIndex + (cmd == NavCommand.NextTab ? 1 : -1), 0, tabs.Items.Count - 1);
                return;
            default:
                Generic(dialog, cmd, null);
                return;
        }
    }

    /// <summary>Moves focus or activates within <paramref name="root"/>. Returns false when nothing happened.</summary>
    public static bool Generic(FrameworkElement root, NavCommand cmd, Func<FrameworkElement, bool>? exclude)
    {
        switch (cmd)
        {
            case NavCommand.Accept:
                return FocusOf(root) is FrameworkElement f && IsWithin(root, f) && Activate(f);
            case NavCommand.Up or NavCommand.Down or NavCommand.Left or NavCommand.Right:
                return Move(root, cmd, exclude) is not null;
            default:
                return false;
        }
    }

    /// <summary>Spatial move from the focused control to the nearest one in <paramref name="dir"/>; returns the new focus.</summary>
    /// <param name="edgeScroll">Called instead of a line scroll when nothing lies further up or down (v1.15: the main page glides).</param>
    public static FrameworkElement? Move(FrameworkElement root, NavCommand dir, Func<FrameworkElement, bool>? exclude, Action<ScrollViewer, NavCommand>? edgeScroll = null)
    {
        var focused = FocusOf(root) as FrameworkElement;
        if (focused is Slider s && dir is NavCommand.Left or NavCommand.Right && IsWithin(root, s))
        {
            s.Value = Math.Clamp(s.Value + (dir == NavCommand.Right ? 1 : -1) * Math.Max(s.SmallChange, (s.Maximum - s.Minimum) / 40), s.Minimum, s.Maximum);
            return s;
        }
        var cands = Collect(root, exclude);
        if (cands.Count == 0) return null;
        var rects = cands.Select(c => RectIn(c, root)).ToList();
        FrameworkElement? target;
        if (focused is null || !IsTarget(focused) || !IsWithin(root, focused) || RectIn(focused, root) is not { W: > 0 } from)
        {
            // Nothing focused yet: start at the top-left control.
            int first = Enumerable.Range(0, cands.Count).Where(i => rects[i].W > 0).OrderBy(i => rects[i].Y).ThenBy(i => rects[i].X).FirstOrDefault(-1);
            target = first < 0 ? null : cands[first];
        }
        else
        {
            int i = SpatialNav.Pick(from, dir, rects);
            target = i < 0 ? null : cands[i];
            if (target is null)
            {
                // Nothing further that way: scroll the surrounding list or page instead, so long text stays readable.
                if (FindAncestor<ScrollViewer>(focused) is { } sv && dir is NavCommand.Up or NavCommand.Down)
                {
                    if (edgeScroll is not null) edgeScroll(sv, dir);
                    else if (dir == NavCommand.Up) sv.LineUp(); else sv.LineDown();
                }
                return null;
            }
        }
        if (target is null) return null;
        SetFocus(target);
        if (edgeScroll is null) target.BringIntoView(); // the main window reveals it itself (smoothly)
        return target;
    }

    /// <summary>Focusable controls a controller can land on, in window order.</summary>
    public static List<FrameworkElement> Collect(DependencyObject root, Func<FrameworkElement, bool>? exclude)
    {
        var list = new List<FrameworkElement>();
        Walk(root);
        return list;

        void Walk(DependencyObject d)
        {
            int n = VisualTreeHelper.GetChildrenCount(d);
            for (int i = 0; i < n; i++)
            {
                var c = VisualTreeHelper.GetChild(d, i);
                if (c is UIElement { IsVisible: false }) continue;
                if (c is FrameworkElement fe && IsTarget(fe))
                {
                    if (fe.IsEnabled && fe.Focusable && fe.Opacity > 0.05 && (exclude is null || !exclude(fe))) list.Add(fe);
                    continue; // never descend into a control
                }
                Walk(c);
            }
        }
    }

    private static bool IsTarget(FrameworkElement fe) => fe is ButtonBase or ListBoxItem or TextBoxBase or Slider or ComboBox or PasswordBox or TabItem;

    public static NavRect RectIn(FrameworkElement e, Visual root)
    {
        try
        {
            if (!root.IsAncestorOf(e)) return default;
            var r = e.TransformToAncestor(root).TransformBounds(new Rect(e.RenderSize));
            return new NavRect(r.X, r.Y, r.Width, r.Height);
        }
        catch (InvalidOperationException) { return default; }
    }

    private static bool IsWithin(DependencyObject root, DependencyObject e) => root is Visual v && e is Visual ev && (ReferenceEquals(v, ev) || v.IsAncestorOf(ev));

    /// <summary>Press a control the way a click would: buttons are invoked, check boxes toggled, radio buttons and tabs selected.</summary>
    public static bool Activate(FrameworkElement e)
    {
        switch (e)
        {
            case ComboBox cb:
                cb.IsDropDownOpen = true;
                cb.Dispatcher.BeginInvoke(() =>
                {
                    var c = cb.SelectedIndex >= 0 ? cb.ItemContainerGenerator.ContainerFromIndex(cb.SelectedIndex) : cb.ItemContainerGenerator.ContainerFromIndex(0);
                    (c as UIElement)?.Focus();
                }, DispatcherPriority.Loaded);
                return true;
            case TextBoxBase tb:
                tb.Focus();
                if (tb is TextBox t) t.SelectAll();
                return true;
            case ListBoxItem li:
                li.IsSelected = true;
                return true;
            case TabItem ti:
                ti.IsSelected = true;
                return true;
        }
        var peer = UIElementAutomationPeer.CreatePeerForElement(e);
        if (peer?.GetPattern(PatternInterface.Invoke) is IInvokeProvider inv) { inv.Invoke(); return true; }
        if (peer?.GetPattern(PatternInterface.SelectionItem) is ISelectionItemProvider sel) { sel.Select(); return true; }
        if (peer?.GetPattern(PatternInterface.Toggle) is IToggleProvider tog) { tog.Toggle(); return true; }
        return false;
    }

    public static T? FindAncestor<T>(DependencyObject? d) where T : DependencyObject
    {
        while (d is not null)
        {
            if (d is T t) return t;
            d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return null;
    }

    private static T? FindDescendant<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is T t) return t;
            if (FindDescendant<T>(c) is { } deeper) return deeper;
        }
        return null;
    }

    // ---------- Pad mode and the focus halo ----------

    private void SetPadMode(bool on)
    {
        if (on) GetCursorPos(out _cursorAtPad);
        if (PadMode == on) return;
        PadMode = on;
        QueueHalo();
        PadModeChanged?.Invoke();
    }

    private void OnPreProcessInput(object sender, PreProcessInputEventArgs e)
    {
        if (!PadMode) return;
        var ev = e.StagingItem.Input.RoutedEvent;
        if (ev == Keyboard.PreviewKeyDownEvent || ev == Mouse.PreviewMouseDownEvent || ev == Mouse.PreviewMouseWheelEvent)
            SetPadMode(false);
        else if (ev == Mouse.PreviewMouseMoveEvent && GetCursorPos(out var p) && (Math.Abs(p.X - _cursorAtPad.X) > 3 || Math.Abs(p.Y - _cursorAtPad.Y) > 3))
            SetPadMode(false); // a real move (layout changes under a still cursor also raise mouse moves)
    }

    private bool _haloQueued;

    private void QueueHalo()
    {
        if (_haloQueued) return;
        _haloQueued = true;
        _main.Dispatcher.BeginInvoke(() => { _haloQueued = false; UpdateHalo(); }, DispatcherPriority.Loaded);
    }

    /// <summary>v1.15: the cover whose own outline shows the controller focus (covers get no separate halo).</summary>
    private Controls.TiltPoster? _ringPoster;

    /// <summary>The cover that currently shows the controller focus ring (diagnostics).</summary>
    public Controls.TiltPoster? FocusRingPoster => _ringPoster;

    private void UpdateHalo()
    {
        var focused = PadMode ? FocusOf(_main) as FrameworkElement : null;
        var poster = focused is ListBoxItem li && PresentationSource.FromVisual(li)?.RootVisual is Window ? FindDescendantPoster(li) as Controls.TiltPoster : null;
        if (!ReferenceEquals(_ringPoster, poster))
        {
            if (_ringPoster is not null) _ringPoster.FocusRing = false; // back to the normal selected / unselected look
            _ringPoster = poster;
            if (poster is not null) poster.FocusRing = true;
        }
        UIElement? target = poster is null ? HaloTarget(focused) : null;
        if (_halo is not null && ReferenceEquals(_halo.AdornedElement, target)) { _halo.InvalidateVisual(); return; }
        if (_halo is not null)
        {
            AdornerLayer.GetAdornerLayer(_halo.AdornedElement)?.Remove(_halo);
            _halo = null;
        }
        if (target is null) return;
        var layer = AdornerLayer.GetAdornerLayer(target);
        if (layer is null) return;
        var accent = (_main.TryFindResource("AccentBrush") as SolidColorBrush)?.Color ?? Color.FromRgb(0xF2, 0xA4, 0x88);
        _halo = new FocusHalo(target, accent);
        layer.Add(_halo);
    }

    private static UIElement? HaloTarget(FrameworkElement? f)
    {
        if (f is null || f is MenuItem or ContextMenu or ComboBoxItem or Window || f is ListBox) return null;
        if (PresentationSource.FromVisual(f)?.RootVisual is not Window) return null; // popups draw their own highlight
        if (OwnsFocusVisual?.Invoke(f) == true) return null;
        if (f is ListBoxItem li && FindDescendantPoster(li) is { } poster) return poster;
        return f;
    }

    private static UIElement? FindDescendantPoster(DependencyObject root) => FindDescendant<Controls.TiltPoster>(root);

    /// <summary>A clear ring around the control the controller is on: white core with a soft accent glow.</summary>
    private sealed class FocusHalo : Adorner
    {
        private readonly Pen _core, _glow;
        private readonly double _radius;

        public FocusHalo(UIElement adorned, Color accent) : base(adorned)
        {
            IsHitTestVisible = false;
            _core = new Pen(new SolidColorBrush(Color.FromArgb(0xF2, 0xFF, 0xFF, 0xFF)), 3); _core.Freeze();
            _glow = new Pen(new SolidColorBrush(Color.FromArgb(0x8C, accent.R, accent.G, accent.B)), 7); _glow.Freeze();
            _radius = adorned is Controls.TiltPoster p ? p.CornerRadius + 5 : adorned is FrameworkElement { ActualHeight: < 44 } ? 9 : 12;
        }

        protected override void OnRender(DrawingContext dc)
        {
            var r = new Rect(AdornedElement.RenderSize);
            r.Inflate(5, 5);
            dc.DrawRoundedRectangle(null, _glow, r, _radius, _radius);
            dc.DrawRoundedRectangle(null, _core, r, _radius, _radius);
        }
    }
}
