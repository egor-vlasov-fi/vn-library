using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Inbox;
using VNLibrary.Core.Input;
using VNLibrary.Services;

namespace VNLibrary.Views;

/// <summary>
/// The in-game Friends overlay (v1.60.1; v1.60.2 redesign). Two independent windows over the running game, never owned by and never
/// touching the launcher window:
/// <list type="bullet">
/// <item><see cref="OverlayDim"/>: an even ~40 % black layer over exactly the game's client area on its display (a borderless game:
/// its display area; a windowed game: only its client area, never its title bar, the desktop or another monitor). It is a
/// constant-alpha layered window, so the live game always shows through (v1.60.1's per-pixel DWM window came out opaque).</item>
/// <item>This window: a compact floating Friends panel (a layered WPF window owned by the dim, so it stays above it), sized to its
/// content and capped to the game area (the list scrolls; the header with Close stays put). The header drags it; the last place is
/// remembered relative to the game area (settings: FriendsOverlayPos) and clamped to safe margins when the game
/// window shrinks, moves to another display or changes DPI. Moving it never moves the dim.</item>
/// </list>
/// Focus: opening may give this panel the keyboard; the main launcher is never restored, activated or raised. A normal close (shortcut,
/// Esc, B, Close, a click on the dimmed game) waits for the closing key / button to be released, gives the foreground back to the same
/// game window, then fades. Switching to another app closes it without taking the foreground back. Always-on-top only for these two
/// windows, removed with them on every path. No code is injected into the game.
/// </summary>
public sealed class FriendsOverlay : Window, IPadDialog, IPadScrollDialog
{
    /// <summary>The dim's black alpha (0.40: the scene, its text and motion stay recognisable on bright and dark scenes).</summary>
    public const double DimOpacity = 0.40;
    /// <summary>Panel width, the shadow room around the card and the safe margin from the game's edges (DIPs).</summary>
    public const double CardWidth = 380, ShadowRoom = 18, Safe = 24;
    /// <summary>Default place: the right side (x = 1 of the free width), the card's top at 12 % of the game's height.</summary>
    public const double DefaultX = 1, DefaultY = 0.12;
    private const int OpenMs = 150, CloseMs = 120;

    private readonly nint _game;
    private readonly FriendsView _view;
    private readonly Border _card;
    private readonly Grid _root;
    private readonly TranslateTransform _slide = new(0, 0);
    private OverlayDim? _dim;
    private Win32Rect _area;
    private double _fx = DefaultX, _fy = DefaultY;
    /// <summary>v1.60.2 the panel's size factor: designed for a 1080p game (like TV Mode), ×2 on a 4K game at 100 % Windows scaling,
    /// never below ×1 (a small window keeps readable text; the width is capped to the window instead).</summary>
    private double _ui = 1;
    private bool _closing, _wasActive, _opened, _sourced;
    private DispatcherTimer? _releaseWait, _track;
    private string? _closeReason;
    // header drag (screen pixels)
    private UIElement? _dragFrom;
    private Point _dragStart;
    private Win32Rect _dragWin;
    private bool _dragging;

    /// <summary>Raised once when the overlay is gone (reason). The host clears its reference and its routing here.</summary>
    public event Action<string>? Finished;
    /// <summary>True when every controller button is released (the host reads the controller; null: not known).</summary>
    public static Func<bool>? PadReleased { get; set; }

    public nint GameWindow => _game;
    public nint Handle => new WindowInteropHelper(this).Handle;
    public nint DimHandle => _dim?.Handle ?? 0;
    public bool IsClosing => _closing;

    public FriendsOverlay(Func<InboxHttpApi?> api, nint game, string? title, string shortcutText)
    {
        _game = game;
        Title = "VN Library overlay";
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true; ShowActivated = false;
        AllowsTransparency = true; Background = Brushes.Transparent; WindowStartupLocation = WindowStartupLocation.Manual;
        SizeToContent = SizeToContent.Height;
        UseLayoutRounding = true; SnapsToDevicePixels = true;
        Left = -32000; Top = -32000; Width = CardWidth + 2 * ShadowRoom;

        _view = new FriendsView(api, large: false, crumb: "", closeLabel: "Close", subtitle: title is { Length: > 0 } t ? t : null, compact: true)
        {
            CloseTip = $"Close · B or Esc · {shortcutText}",
        };
        _view.CloseRequested += how => Dismiss(how, returnFocus: true);

        // a small grab bar above the header: the whole top strip and the header drag the panel
        var grab = new Grid { Height = 14, Background = Brushes.Transparent, Cursor = Cursors.SizeAll };
        var pill = new Border { Width = 36, Height = 4, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        pill.SetResourceReference(Border.BackgroundProperty, "T_40F4ECE7");
        grab.Children.Add(pill);
        AttachDrag(grab);
        AttachDrag(_view.Header);
        _view.Header.Cursor = Cursors.SizeAll;

        var inner = new Grid();
        inner.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        inner.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        inner.Children.Add(grab);
        Grid.SetRow(_view, 1);
        inner.Children.Add(_view);
        _card = new Border
        {
            CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(1), Padding = new Thickness(16, 2, 14, 14), Child = inner,
            Margin = new Thickness(ShadowRoom),
        };
        _card.SetResourceReference(Border.BackgroundProperty, "PanelBrush");
        _card.SetResourceReference(Border.BorderBrushProperty, "T_40F4ECE7");
        _card.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 22, ShadowDepth = 3, Direction = 270, Opacity = 0.5 };
        _root = new Grid { Opacity = 0, RenderTransform = _slide };
        _root.Children.Add(_card);
        Content = _root;

        PreviewKeyDown += OnKey;
        Activated += (_, _) =>
        {
            _wasActive = true;
            if (!_opened) return;
            if (!IsKeyboardFocusWithin) _view.FocusInitial();
        };
        Deactivated += (_, _) =>
        {
            // The user chose another window (Alt+Tab, a click elsewhere, the Start menu): close without taking anything back.
            if (_wasActive && !_closing) Dispatcher.BeginInvoke(() => { if (!IsActive && !_closing) Dismiss($"switched to {WindowActivation.Describe(Core.Native.Win32.GetForegroundWindowRaw())}", returnFocus: false); }, DispatcherPriority.Background);
        };
        SourceInitialized += (_, _) =>
        {
            var h = Handle;
            // a tool window: not in Alt+Tab or the taskbar
            SetWindowLongPtr(h, -20, (nint)((long)GetWindowLongPtr(h, -20) | 0x80 /* WS_EX_TOOLWINDOW */));
            _sourced = true;
        };
        // content loads or a friend's profile opens: the panel grows downwards from its header (clamped inside the game area)
        SizeChanged += (_, _) => { if (_sourced && !_dragging) PlacePanel(); };
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(() => { if (_closing) return; UpdateLimits(); PlacePanel(); }, DispatcherPriority.Loaded);
        Closed += (_, _) =>
        {
            _releaseWait?.Stop();
            _track?.Stop();
            _view.Stop();
            if (WindowActivation.OverlayWindow == Handle) WindowActivation.OverlayWindow = 0;
            _dim?.Dispose();
            _dim = null;
            Finished?.Invoke(_closeReason ?? "closed");
        };
    }

    /// <summary>
    /// Checks the game window (present, visible, not minimized, on a display), shows the dim and the panel over it and gives the panel
    /// focus. False (with why) leaves the game and the launcher exactly as they were; nothing stays on screen then.
    /// </summary>
    public bool Open(out string why)
    {
        if (!GameArea(_game, out _area, out why)) { CloseQuietly($"not opened: {why}"); return false; }
        try
        {
            (_fx, _fy) = ParsePos(App.Services.Settings.FriendsOverlayPos);
            _dim = new OverlayDim(_area);
            _dim.Clicked += () => Dismiss("a click on the game", returnFocus: true);
            new WindowInteropHelper(this).Owner = _dim.Handle; // the panel always stays above its dim; never the launcher's
            _dim.Show(_area);
            UpdateLimits();
            Show(); // not activated; transparent until it fades in
            var h = Handle;
            WindowActivation.OverlayWindow = h;
            UpdateLayout();
            PlacePanel();
            bool focused = WindowActivation.ActivateOverlay(h);
            if (!focused)
            {
                // never leave an always-on-top window the user can't type into over the game
                why = "Windows didn't give the overlay the keyboard";
                CloseQuietly(why);
                return false;
            }
            _opened = true;
            Animate(true);
            _view.Start();
            if (IsActive) _view.FocusInitial();
            _track = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (_, _) => Track(), Dispatcher);
            _track.Start();
            why = $"over {WindowActivation.DescribeWindow(_game)}; area {_area.Right - _area.Left}x{_area.Bottom - _area.Top} at {_area.Left},{_area.Top} (client area); {(focused ? "has the keyboard" : "not given the foreground by Windows")}; {DescribeLayout()}";
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or COMException)
        {
            why = $"failed: {ex.Message}";
            CloseQuietly(why);
            return false;
        }
    }

    private void CloseQuietly(string why)
    {
        _closing = true;
        _closeReason = why;
        try { Close(); } catch (InvalidOperationException) { }
        _dim?.Dispose(); // also when the panel never showed (Closed doesn't run then)
        _dim = null;
    }

    /// <summary>
    /// Closes the overlay. <paramref name="returnFocus"/>: give the foreground back to the game (normal dismissal); false when the
    /// user switched elsewhere or the game is gone. <paramref name="immediate"/>: no fade (the game exited).
    /// </summary>
    public void Dismiss(string why, bool returnFocus, bool immediate = false)
    {
        if (_closing) return;
        _closing = true;
        _closeReason = why;
        _track?.Stop();
        EndDrag(save: _dragging);
        Log.Info($"Overlay: closing ({why}{(returnFocus ? "; focus back to the game" : "")})");
        if (immediate || !_opened) { HandBack(returnFocus); _dim?.SetAlpha(0); try { Close(); } catch (InvalidOperationException) { } return; }
        // the panel and dim go now; focus goes back once the key / button that closed it is up (a held B must not reach the game)
        Animate(false);
        var started = Environment.TickCount64;
        _releaseWait = new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Input, (_, _) =>
        {
            bool released = KeysReleased() && (PadReleased?.Invoke() ?? true);
            if (!released && Environment.TickCount64 - started < 1500) return;
            _releaseWait!.Stop();
            HandBack(returnFocus);
            // finish the fade (it started with the release wait), then go
            long left = CloseMs + 20 - (Environment.TickCount64 - started);
            if (left <= 0) { try { Close(); } catch (InvalidOperationException) { } return; }
            var t = new DispatcherTimer(TimeSpan.FromMilliseconds(left), DispatcherPriority.Normal, (s, _) => { ((DispatcherTimer)s!).Stop(); try { Close(); } catch (InvalidOperationException) { } }, Dispatcher);
            t.Start();
        }, Dispatcher);
        _releaseWait.Start();
    }

    private void HandBack(bool returnFocus)
    {
        if (!returnFocus || _game == 0 || !Core.Native.Win32.IsWindow(_game)) return;
        // only if the overlay still holds the foreground: never take it from an app the user chose meanwhile
        var fg = Core.Native.Win32.GetForegroundWindow();
        if (fg != Handle && fg != 0 && fg != _game && fg != DimHandle) { Log.Info($"Overlay: focus not returned ({WindowActivation.Describe(fg)} is in front)"); return; }
        bool ok = WindowActivation.BringForward(_game);
        Log.Info($"Overlay: focus back to the game: {(ok ? "yes" : "no")}");
    }

    private static bool KeysReleased()
    {
        foreach (int vk in new[] { 0x1B /* Esc */, 0x0D, 0x20, 0x10, 0x11, 0x12, 0x5B, 0x5C, 0x01 /* left button */ })
            if ((GetAsyncKeyState(vk) & 0x8000) != 0) return false;
        for (int vk = 0x41; vk <= 0x5A; vk++) if ((GetAsyncKeyState(vk) & 0x8000) != 0) return false; // the shortcut's letter
        for (int vk = 0x70; vk <= 0x7B; vk++) if ((GetAsyncKeyState(vk) & 0x8000) != 0) return false;
        return true;
    }

    /// <summary>The dim fades on its own (it never moves); the panel fades with a small rise where it stands.</summary>
    private void Animate(bool open)
    {
        int ms = open ? OpenMs : CloseMs;
        var d = TimeSpan.FromMilliseconds(ms);
        _dim?.FadeTo(open ? (byte)Math.Round(DimOpacity * 255) : (byte)0, ms);
        var ease = new CubicEase { EasingMode = open ? EasingMode.EaseOut : EasingMode.EaseIn };
        _slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(open ? 10 : _slide.Y, open ? 0 : 6, d) { EasingFunction = ease });
        _root.BeginAnimation(OpacityProperty, new DoubleAnimation(open ? 0 : _root.Opacity, open ? 1 : 0, d));
    }

    // ------------------------------------------------------------------ the game area

    /// <summary>
    /// The game's visible area: its client area in screen pixels ∩ its display. A borderless game's client area is its display area;
    /// a windowed game's excludes its frame and title bar. False with why when there is nothing to cover.
    /// </summary>
    public static bool GameArea(nint game, out Win32Rect area, out string why)
    {
        area = default;
        if (game == 0 || !Core.Native.Win32.IsWindow(game)) { why = "the game window is gone"; return false; }
        if (Core.Native.Win32.IsIconic(game)) { why = "the game window is minimized"; return false; }
        if (!IsWindowVisible(game)) { why = "the game window is hidden"; return false; }
        var origin = new POINT();
        if (!GetClientRect(game, out Win32Rect c) || !ClientToScreen(game, ref origin)) { why = "the game window's place is unknown"; return false; }
        var r = new Win32Rect { Left = origin.X, Top = origin.Y, Right = origin.X + c.Right, Bottom = origin.Y + c.Bottom };
        var mon = MonitorFromWindow(game, 0 /* MONITOR_DEFAULTTONULL */);
        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (mon == 0 || !GetMonitorInfo(mon, ref mi)) { why = "the game window isn't on a display"; return false; }
        area = new Win32Rect { Left = Math.Max(r.Left, mi.rcMonitor.Left), Top = Math.Max(r.Top, mi.rcMonitor.Top), Right = Math.Min(r.Right, mi.rcMonitor.Right), Bottom = Math.Min(r.Bottom, mi.rcMonitor.Bottom) };
        if (area.Right - area.Left < 200 || area.Bottom - area.Top < 200) { why = "too little of the game window is on screen"; return false; }
        why = "";
        return true;
    }

    /// <summary>The game moved, resized, changed display or was minimized while the overlay is open.</summary>
    private void Track()
    {
        if (_closing) return;
        if (!GameArea(_game, out var a, out var why)) { Dismiss(why, returnFocus: false, immediate: !Core.Native.Win32.IsWindow(_game)); return; } // gone: at once, like a game exit
        if (a.Equals(_area)) return;
        _area = a;
        _dim?.Place(a);
        UpdateLimits();
        if (!_dragging) PlacePanel();
        Log.Info($"Overlay: the game area changed; {DescribeLayout()}");
    }

    /// <summary>Effective DPI scale of the game's display (the panel's own DPI follows once it is there).</summary>
    private double AreaScale()
    {
        var r = new RECT { Left = _area.Left, Top = _area.Top, Right = _area.Right, Bottom = _area.Bottom };
        var mon = MonitorFromRect(ref r, 2 /* MONITOR_DEFAULTTONEAREST */);
        return mon != 0 && GetDpiForMonitor(mon, 0, out uint dx, out _) == 0 && dx > 0 ? dx / 96.0 : 1;
    }

    /// <summary>Panel width and height cap from the game area (in the game display's DIPs).</summary>
    private void UpdateLimits()
    {
        double s = AreaScale();
        double aw = (_area.Right - _area.Left) / s, ah = (_area.Bottom - _area.Top) / s;
        _ui = Math.Clamp(ah / 1080.0, 1, 2.5);
        if (_root.LayoutTransform is not ScaleTransform st || Math.Abs(st.ScaleX - _ui) > 0.001) _root.LayoutTransform = new ScaleTransform(_ui, _ui);
        // in panel units (× _ui on screen)
        double card = Math.Min(CardWidth, Math.Max(200, aw / _ui - 2 * Safe));
        Width = (card + 2 * ShadowRoom) * _ui;
        MaxHeight = (Math.Max(160, ah / _ui - 2 * Safe) + 2 * ShadowRoom) * _ui;
    }

    /// <summary>The card's rect in screen pixels (the window minus its shadow room).</summary>
    private Win32Rect CardRect()
    {
        GetWindowRect(Handle, out var w);
        double s = GetDpiForWindow(Handle) / 96.0; if (s <= 0) s = 1;
        int sh = (int)Math.Round(ShadowRoom * _ui * s);
        return new Win32Rect { Left = w.Left + sh, Top = w.Top + sh, Right = w.Right - sh, Bottom = w.Bottom - sh };
    }

    /// <summary>Where the card may go: inside the game area with the safe margin; a card taller than the room keeps its header on screen.</summary>
    private (int MinL, int MaxL, int MinT, int MaxT) Bounds(Win32Rect card)
    {
        int safe = (int)Math.Round(Safe * _ui * AreaScale());
        int cw = card.Right - card.Left, ch = card.Bottom - card.Top;
        int minL = _area.Left + safe, maxL = _area.Right - safe - cw;
        if (maxL < minL) minL = maxL = _area.Left + Math.Max(0, (_area.Right - _area.Left - cw) / 2);
        int minT = _area.Top + safe, maxT = _area.Bottom - safe - ch;
        if (maxT < minT) maxT = minT;
        return (minL, maxL, minT, maxT);
    }

    /// <summary>Places the card from the remembered fractions: x across the free width, the top at a fraction of the game's height.</summary>
    private void PlacePanel()
    {
        if (Handle == 0 || _area.Right <= _area.Left) return;
        var card = CardRect();
        var (minL, maxL, minT, maxT) = Bounds(card);
        int left = minL + (int)Math.Round(_fx * (maxL - minL));
        int top = _area.Top + (int)Math.Round(_fy * (_area.Bottom - _area.Top));
        MoveCard(card, left, top);
    }

    private void MoveCard(Win32Rect card, int left, int top)
    {
        var (minL, maxL, minT, maxT) = Bounds(card);
        left = Math.Clamp(left, minL, maxL);
        top = Math.Clamp(top, minT, maxT);
        GetWindowRect(Handle, out var w);
        int dx = left - card.Left, dy = top - card.Top;
        if (dx == 0 && dy == 0) return;
        SetWindowPos(Handle, 0, w.Left + dx, w.Top + dy, 0, 0, 0x0001 /* NOSIZE */ | 0x0004 /* NOZORDER */ | 0x0010 /* NOACTIVATE */);
    }

    /// <summary>The card's place as fractions of the game area (what is remembered).</summary>
    private (double X, double Y) Fractions()
    {
        var card = CardRect();
        var (minL, maxL, _, _) = Bounds(card);
        double x = maxL > minL ? (card.Left - minL) / (double)(maxL - minL) : _fx;
        double y = (card.Top - _area.Top) / (double)Math.Max(1, _area.Bottom - _area.Top);
        return (Math.Clamp(x, 0, 1), Math.Clamp(y, 0, 1));
    }

    public static (double X, double Y) ParsePos(string? s)
    {
        var p = (s ?? "").Split(';');
        return p.Length == 2 && double.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var x) && double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var y)
            && double.IsFinite(x) && double.IsFinite(y) ? (Math.Clamp(x, 0, 1), Math.Clamp(y, 0, 1)) : (DefaultX, DefaultY);
    }

    public static string FormatPos(double x, double y) => string.Create(CultureInfo.InvariantCulture, $"{x:0.####};{y:0.####}");

    /// <summary>Verification: the game area, the dim, the card (screen pixels), the remembered place and the scale.</summary>
    public string DescribeLayout()
    {
        string R(Win32Rect r) => $"{r.Right - r.Left}x{r.Bottom - r.Top} at {r.Left},{r.Top}";
        GetWindowRect(DimHandle, out var d);
        var card = Handle == 0 ? default : CardRect();
        string P(FrameworkElement? e)
        {
            if (e is null || !e.IsVisible || Handle == 0) return "-";
            var p = e.PointToScreen(new Point(e.ActualWidth / 2, e.ActualHeight / 2));
            GetWindowRect(Handle, out var w);
            return $"{(int)p.X - w.Left},{(int)p.Y - w.Top}"; // client pixels of the panel window (for posted test clicks)
        }
        var all = PadNavigator.Collect(_view, null);
        var close = all.FirstOrDefault(c => Equals(c.Tag, "friends-close"));
        var row = all.FirstOrDefault(c => c.Tag is string t && t.StartsWith("friend:", StringComparison.Ordinal));
        var title = _view.Header is Panel hp ? hp.Children.OfType<StackPanel>().FirstOrDefault() : null;
        return $"layout: area {R(_area)}; dim {R(d)} alpha {_dim?.Alpha ?? 0}; card {R(card)}; place {FormatPos(_fx, _fy)}; dpi scale {AreaScale():0.##}; panel ×{_ui:0.##}; points header {P(title)} close {P(close)} row {P(row)}";
    }

    // ------------------------------------------------------------------ dragging by the header

    private readonly List<UIElement> _dragZones = new();

    private void AttachDrag(UIElement from)
    {
        _dragZones.Add(from);
        from.PreviewMouseLeftButtonDown += (s, e) =>
        {
            if (!DragBegin(from, e.OriginalSource as DependencyObject, PointToScreen(e.GetPosition(this)))) return;
            e.Handled = true; // no focus change, no text selection, nothing under it activates
            from.CaptureMouse();
        };
        from.PreviewMouseMove += (s, e) =>
        {
            if (!ReferenceEquals(_dragFrom, from) || !from.IsMouseCaptured) return;
            e.Handled = true;
            DragTo(PointToScreen(e.GetPosition(this)));
        };
        from.PreviewMouseLeftButtonUp += (s, e) =>
        {
            if (!ReferenceEquals(_dragFrom, from)) return;
            e.Handled = true;
            EndDrag(save: _dragging);
        };
        from.LostMouseCapture += (_, _) => { if (ReferenceEquals(_dragFrom, from)) EndDrag(save: _dragging); };
    }

    /// <summary>A press in a drag zone (not on its buttons): remembers where the panel and the pointer were (screen pixels).</summary>
    private bool DragBegin(UIElement zone, DependencyObject? hit, Point screen)
    {
        if (_closing || InButton(hit, zone)) return false; // Close / Back keep their own clicks
        _dragFrom = zone;
        _dragStart = screen;
        GetWindowRect(Handle, out _dragWin);
        _dragging = false;
        return true;
    }

    /// <summary>The pointer moved: past a small threshold the card follows it, clamped inside the game area. The dim never moves.</summary>
    private void DragTo(Point screen)
    {
        double dx = screen.X - _dragStart.X, dy = screen.Y - _dragStart.Y;
        double threshold = 4 * AreaScale();
        if (!_dragging && Math.Abs(dx) < threshold && Math.Abs(dy) < threshold) return;
        _dragging = true;
        double s2 = GetDpiForWindow(Handle) / 96.0; if (s2 <= 0) s2 = 1;
        int sh = (int)Math.Round(ShadowRoom * _ui * s2);
        MoveCard(CardRect(), _dragWin.Left + sh + (int)Math.Round(dx), _dragWin.Top + sh + (int)Math.Round(dy));
    }

    /// <summary>
    /// Verification (the mouse can't be driven in tests): a press at client pixel (x, y) of this window, hit-tested exactly like a
    /// real press, then moves by (dx, dy) screen pixels in steps and a release, through the same drag code as the mouse handlers.
    /// </summary>
    public string DebugDrag(int x, int y, int dx, int dy, int steps = 10)
    {
        GetWindowRect(Handle, out var w);
        var start = new Point(w.Left + x, w.Top + y);
        var hit = InputHitTest(PointFromScreen(start)) as DependencyObject;
        var zone = _dragZones.FirstOrDefault(z => hit is not null && (ReferenceEquals(z, hit) || (z as Visual)?.IsAncestorOf(hit) == true));
        string what = hit is null ? "nothing" : ButtonName(hit) is { } bn ? $"button '{bn}'" : hit.GetType().Name;
        if (zone is null) return $"press on {what}: not a drag zone; nothing moved";
        if (!DragBegin(zone, hit, start)) return $"press on {what}: a button keeps its click; nothing moved";
        for (int i = 1; i <= steps; i++) DragTo(new Point(start.X + dx * i / (double)steps, start.Y + dy * i / (double)steps));
        bool moved = _dragging;
        EndDrag(save: _dragging);
        return $"press on {what}: {(moved ? "dragged" : "below the threshold")}";
    }

    /// <summary>Verification: a click at client pixel (x, y): hit-tested like a real click; a button there is pressed (UIA Invoke).</summary>
    public string DebugClick(int x, int y)
    {
        GetWindowRect(Handle, out var w);
        var hit = InputHitTest(PointFromScreen(new Point(w.Left + x, w.Top + y))) as DependencyObject;
        for (var d = hit; d is not null; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is Button b)
            {
                (new System.Windows.Automation.Peers.ButtonAutomationPeer(b).GetPattern(System.Windows.Automation.Peers.PatternInterface.Invoke) as System.Windows.Automation.Provider.IInvokeProvider)?.Invoke();
                return $"clicked '{System.Windows.Automation.AutomationProperties.GetName(b)}'";
            }
        return $"no button at {x},{y} ({hit?.GetType().Name ?? "nothing"})";
    }

    private static string? ButtonName(DependencyObject d)
    {
        for (var x = d; x is not null; x = x is Visual ? VisualTreeHelper.GetParent(x) : LogicalTreeHelper.GetParent(x))
            if (x is ButtonBase b) return System.Windows.Automation.AutomationProperties.GetName(b);
        return null;
    }

    private void EndDrag(bool save)
    {
        var from = _dragFrom;
        _dragFrom = null;
        bool was = _dragging;
        _dragging = false;
        if (from?.IsMouseCaptured == true) from.ReleaseMouseCapture();
        if (!save || !was || Handle == 0) return;
        (_fx, _fy) = Fractions();
        App.Services.Settings.FriendsOverlayPos = FormatPos(_fx, _fy);
        App.Services.SaveSettings();
        Log.Info($"Overlay: panel moved; {DescribeLayout()}");
    }

    private static bool InButton(DependencyObject? d, UIElement stop)
    {
        for (; d is not null && !ReferenceEquals(d, stop); d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is ButtonBase or TextBoxBase) return true;
        return false;
    }

    // ------------------------------------------------------------------ keys and the controller

    private void OnKey(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape) { e.Handled = true; Dismiss("Esc", returnFocus: true); return; } // also from inside the text box
        if (_closing) { e.Handled = true; return; }
        if (Keyboard.FocusedElement is not TextBox && key is Key.Up or Key.Down or Key.Left or Key.Right)
        {
            e.Handled = true;
            _view.HandlePad(key switch { Key.Up => NavCommand.Up, Key.Down => NavCommand.Down, Key.Left => NavCommand.Left, _ => NavCommand.Right });
        }
    }

    // IPadDialog: D-pad / left stick move, A presses, B goes back (a friend's profile) or closes (the list); the rest is ignored.
    public bool HandlePad(NavCommand command)
    {
        if (_closing) return true;
        if (command == NavCommand.Back && !_view.ShowingProfile) { Dismiss("B", returnFocus: true); return true; }
        if (command is NavCommand.Up or NavCommand.Down or NavCommand.Left or NavCommand.Right or NavCommand.Accept or NavCommand.Back) _view.HandlePad(command);
        return true;
    }

    public ScrollViewer? PadScrollTarget() => _view.Scroll;

    public string DescribeFocus() => _view.DescribeFocus();

    /// <summary>Verification: the focused control's rect and the list viewport's rect in the card (DIPs), to check the whole ring shows.</summary>
    public string DescribeFocusBounds()
    {
        if (PadNavigator.FocusOf(_view) is not FrameworkElement f || !_view.IsAncestorOf(f)) return "no focus";
        var sv = _view.Scroll;
        var fr = f.TransformToAncestor(_card).TransformBounds(new Rect(0, 0, f.ActualWidth, f.ActualHeight));
        var vp = sv.TransformToAncestor(_card).TransformBounds(new Rect(0, 0, sv.ViewportWidth, sv.ViewportHeight));
        bool inScroll = sv.IsAncestorOf(f);
        bool inside = !inScroll || (fr.Left >= vp.Left - 0.5 && fr.Top >= vp.Top - 0.5 && fr.Right <= vp.Right + 0.5 && fr.Bottom <= vp.Bottom + 0.5);
        var cardBox = new Rect(0, 0, _card.ActualWidth, _card.ActualHeight);
        bool inCard = cardBox.Contains(fr);
        string Rs(Rect r) => $"{r.Left:0.#},{r.Top:0.#} {r.Width:0.#}x{r.Height:0.#}";
        return $"focus {f.GetType().Name} '{System.Windows.Automation.AutomationProperties.GetName(f)}' {Rs(fr)}; viewport {Rs(vp)}; offset {sv.VerticalOffset:0}/{sv.ScrollableHeight:0}; ring {(inside && inCard ? "whole" : "CUT")}";
    }

    [StructLayout(LayoutKind.Sequential)] public struct Win32Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct MONITORINFO { public int cbSize; public Win32Rect rcMonitor, rcWork; public uint dwFlags; }
    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint hwnd, uint flags);
    [DllImport("user32.dll")] private static extern nint MonitorFromRect(ref RECT r, uint flags);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(nint mon, int type, out uint dpiX, out uint dpiY);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(nint hMonitor, ref MONITORINFO info);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint h, nint after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint h);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint h);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint h, out Win32Rect r);
    [DllImport("user32.dll")] private static extern bool GetClientRect(nint h, out Win32Rect r);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(nint h, ref POINT p);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint h, int i);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint h, int i, nint v);
}
