using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Input;
using VNLibrary.Core.Models;
using VNLibrary.Core.Steam;
using VNLibrary.Services;
using VNLibrary.ViewModels;

namespace VNLibrary.Views;

public sealed record ActionOption(BindingAction Action, string Label);

public sealed class BindingRow : ObservableObject
{
    public static readonly IReadOnlyList<ActionOption> Options =
    [
        new(BindingAction.None, "Not bound"),
        new(BindingAction.KeyTap, "Key (tap)"),
        new(BindingAction.KeyHold, "Key (hold)"),
        new(BindingAction.MouseLeft, "Left click"),
        new(BindingAction.MouseRight, "Right click"),
        new(BindingAction.MouseMiddle, "Middle click"),
        new(BindingAction.WheelUp, "Wheel up"),
        new(BindingAction.WheelDown, "Wheel down"),
        new(BindingAction.TakeScreenshot, "Take screenshot (VN Library)"),
    ];

    public PadButton Button { get; }
    public IReadOnlyList<ActionOption> ActionOptions => Options;

    public BindingRow(PadButton button, BindingAction action, ushort vk, PadLayout layout = PadLayout.Generic)
    {
        Button = button; _action = action; _vk = vk; _layout = layout;
    }

    private PadLayout _layout;
    /// <summary>Printed label for the connected controller ("A", "Menu" on Xbox); the stored id stays <see cref="Button"/>.</summary>
    public string Label => PadNames.Label(Button, _layout);
    public string Position => PadNames.Position(Button, _layout);
    public bool ShowPosition => _layout != PadLayout.Generic && Position.Length > 0;

    public void SetLayout(PadLayout layout)
    {
        if (_layout == layout) return;
        _layout = layout;
        Raise(nameof(Label)); Raise(nameof(Position)); Raise(nameof(ShowPosition));
    }

    private BindingAction _action;
    public BindingAction Action
    {
        get => _action;
        set
        {
            if (!Set(ref _action, value)) return;
            Raise(nameof(IsKeyAction));
            if (IsKeyAction && _vk == 0) VirtualKey = 0x0D; // Enter is a sensible VN default
        }
    }

    private ushort _vk;
    public ushort VirtualKey { get => _vk; set { if (Set(ref _vk, value)) Raise(nameof(KeyText)); } }

    public bool IsKeyAction => _action is BindingAction.KeyTap or BindingAction.KeyHold;

    /// <summary>What this row's draft binding does, for the diagnostics line ("Esc (tap)", "Take screenshot", "not bound").</summary>
    public string ActionSummary => _action switch
    {
        BindingAction.None => "not bound",
        BindingAction.KeyTap => _vk == 0 ? "key not set" : $"{KeyNames.Name(_vk)} (tap)",
        BindingAction.KeyHold => _vk == 0 ? "key not set" : $"{KeyNames.Name(_vk)} (hold)",
        _ => Options.FirstOrDefault(o => o.Action == _action)?.Label ?? _action.ToString(),
    };
    public string KeyText => IsCapturing ? "Press a key…" : _vk == 0 ? "Set key…" : KeyNames.Name(_vk);

    private bool _pressed;
    public bool IsPressed { get => _pressed; set => Set(ref _pressed, value); }

    private bool _capturing;
    public bool IsCapturing { get => _capturing; set { if (Set(ref _capturing, value)) Raise(nameof(KeyText)); } }
}

public static class KeyNames
{
    public static string Name(ushort vk) => vk switch
    {
        0x0D => "Enter", 0x20 => "Space", 0x1B => "Esc", 0x08 => "Backspace", 0x09 => "Tab",
        0x10 => "Shift", 0x11 => "Ctrl", 0x12 => "Alt", 0xA0 => "Left Shift", 0xA1 => "Right Shift",
        0xA2 => "Left Ctrl", 0xA3 => "Right Ctrl", 0xA4 => "Left Alt", 0xA5 => "Right Alt",
        0x25 => "Left arrow", 0x26 => "Up arrow", 0x27 => "Right arrow", 0x28 => "Down arrow",
        0x21 => "Page Up", 0x22 => "Page Down", 0x23 => "End", 0x24 => "Home", 0x2D => "Insert", 0x2E => "Delete",
        >= 0x30 and <= 0x39 => ((char)vk).ToString(),
        >= 0x41 and <= 0x5A => ((char)vk).ToString(),
        >= 0x70 and <= 0x87 => $"F{vk - 0x6F}",
        _ => KeyInterop.KeyFromVirtualKey(vk) is var k && k != Key.None ? k.ToString() : $"VK 0x{vk:X2}",
    };
}

public partial class ControllerWindow : Window, IPadDialog, IPadScrollDialog
{
    private readonly LibraryEntry _entry;
    private readonly bool _isSteam;
    private readonly List<BindingRow> _rows = new();
    private IDisposable? _lease;
    private DispatcherTimer? _timer;
    private BindingRow? _capturing;
    private ControllerProfile _profile = ControllerProfile.CreateStarter();
    /// <summary>Trigger threshold of the draft (not editable here; a reset restores the default).</summary>
    private double _draftTriggerThreshold;
    private PadLayout _layout = PadLayout.Generic;
    private bool _ready;

    public bool EntryChanged { get; private set; }

    public ControllerWindow(LibraryEntry entry)
    {
        InitializeComponent();
        DarkWindow.Apply(this);
        _entry = entry;
        _isSteam = entry.Source == EntrySource.Steam;
        var name = string.IsNullOrWhiteSpace(entry.Edition) ? entry.Title : $"{entry.Title} · {entry.Edition}";
        Title = $"Controller · {name}";
        Heading.Text = "Controller";
        SubHeading.Text = _isSteam ? $"{name} · Steam edition (AppID {entry.SteamAppId})" : name;

        _profile = App.Services.Store.LoadProfile(entry.Id);
        _draftTriggerThreshold = _profile.TriggerThreshold;
        LoadProfileIntoUi(_profile);
        RemapperCheck.IsChecked = entry.RemapperEnabled;
        SteamDesktopWarning.Visibility = !_isSteam && SteamLauncher.IsClientRunning() ? Visibility.Visible : Visibility.Collapsed;

        if (_isSteam)
        {
            ModePanel.Visibility = Visibility.Visible;
            LocalRemapperOption.Visibility = Visibility.Collapsed;
            SteamSetupSteps.Text =
                $"1. In Steam, open your Library.\n" +
                $"2. Right-click {entry.Title} and choose Properties…\n" +
                $"3. Open Controller and set the override for this game to \"Disable Steam Input\".";
            SteamInputConfirmCheck.IsChecked = entry.SteamInputDisabledConfirmed;
            var s = App.Services.ActiveSession;
            RunningHint.Visibility = s is not null && s.Entry.Id == entry.Id && !s.HasEnded ? Visibility.Visible : Visibility.Collapsed;
            (entry.SteamControllerMode == SteamControllerMode.VnLibrary ? VnLibraryMode : SteamInputMode).IsChecked = true;
        }
        CaptureCheck.IsChecked = entry.EffectiveCapture;
        _ready = true;
        ApplyMode();
        UpdateCaptureHint();

        Closed += (_, _) => StopDiagnostics();
        PreviewKeyDown += OnPreviewKeyDown;
    }

    // ---------- v1.24: shown inside the main window (TV Mode game menu) instead of as its own window ----------

    /// <summary>True when the form lives in the main window (<see cref="Detach"/>); Save / Cancel then raise <see cref="Finished"/>.</summary>
    public bool Embedded { get; private set; }
    /// <summary>Embedded only: Save (true) or Cancel (false) was pressed.</summary>
    public event Action<bool>? Finished;
    private Window DialogOwner => Embedded ? Application.Current.MainWindow : this;

    /// <summary>
    /// Takes the form out of this (never shown) window so the main window can host it: same controls, data and saving. The
    /// screenshot option moves from the fixed footer to the top of the form, so the footer is only Reset, Cancel and Save.
    /// </summary>
    public FrameworkElement Detach()
    {
        Embedded = true;
        var root = (Grid)Content;
        Content = null;
        _root = root;
        root.Resources.MergedDictionaries.Add(Resources); // the form's own templates and styles come along
        if (CaptureRow.Parent is Panel footer)
        {
            // v1.60.1 into the one scroll area, above the mode cards (it used to be a fixed row of its own)
            footer.Children.Remove(CaptureRow);
            CaptureRow.Margin = new Thickness(28, 4, 28, 12);
            FormStack.Children.Insert(0, CaptureRow);
        }
        CancelButton.Click += (_, _) => Finish(false);
        return root;
    }

    private FrameworkElement? _root;
    private FrameworkElement FormRoot => _root ?? (FrameworkElement)Content;

    // ---------- v1.60.1 controller navigation: row by row through the whole form, the focused row scrolled into view ----------

    /// <summary>
    /// Up / Down go to the previous / next row of controls in the form's order (also rows scrolled out of view, which spatial
    /// search used to skip for the footer), to the control nearest the same column; Left / Right move within the row (a slider
    /// changes its value). The focused control is scrolled into view with some room around it. Returns the new focus.
    /// </summary>
    public FrameworkElement? PadMove(NavCommand dir)
    {
        var root = FormRoot;
        var focused = Keyboard.FocusedElement as FrameworkElement ?? PadNavigator.FocusOf(root) as FrameworkElement;
        if (focused is Slider sl && dir is NavCommand.Left or NavCommand.Right && root.IsAncestorOf(sl))
        {
            sl.Value = Math.Clamp(sl.Value + (dir == NavCommand.Right ? 1 : -1) * Math.Max(sl.SmallChange, (sl.Maximum - sl.Minimum) / 40), sl.Minimum, sl.Maximum);
            return sl;
        }
        var rows = PadRows(root);
        if (rows.Count == 0) return null;
        int r = -1, c = -1;
        for (int i = 0; i < rows.Count && r < 0; i++)
            for (int j = 0; j < rows[i].Count; j++)
                if (ReferenceEquals(rows[i][j].El, focused)) { r = i; c = j; break; }
        FrameworkElement? to;
        if (r < 0) to = rows[0][0].El;
        else
        {
            double x = rows[r][c].Cx;
            to = dir switch
            {
                NavCommand.Up => r > 0 ? Nearest(rows[r - 1], x) : null,
                NavCommand.Down => r < rows.Count - 1 ? Nearest(rows[r + 1], x) : null,
                NavCommand.Left => c > 0 ? rows[r][c - 1].El : null,
                NavCommand.Right => c < rows[r].Count - 1 ? rows[r][c + 1].El : null,
                _ => null,
            };
            if (to is null && dir is NavCommand.Up or NavCommand.Down && FormScroll.IsAncestorOf(focused!))
            {
                // at the first / last row: show the rest of the text there
                if (dir == NavCommand.Up) FormScroll.ScrollToVerticalOffset(0); else FormScroll.ScrollToEnd();
                return null;
            }
        }
        if (to is null) return null;
        PadNavigator.SetFocus(to);
        RevealInForm(to);
        return to;

        static FrameworkElement Nearest(List<(FrameworkElement El, double Cx)> row, double x) => row.OrderBy(e => Math.Abs(e.Cx - x)).First().El;
    }

    /// <summary>The form's controls grouped into visual rows (top to bottom, left to right), in form coordinates.</summary>
    private List<List<(FrameworkElement El, double Cx)>> PadRows(FrameworkElement root)
    {
        // the scroll area's rows in their own order first (also those scrolled out of view), then the fixed footer: by screen
        // position alone the footer sat between the visible rows and the ones below the fold
        double scrollTop = PadNavigator.RectIn(FormScroll, root).Y;
        var items = PadNavigator.Collect(root, null)
            .Select(e => (El: e, R: PadNavigator.RectIn(e, root)))
            .Where(t => t.R.W > 0 && t.R.H > 0)
            .OrderBy(t => FormScroll.IsAncestorOf(t.El) ? 1 : t.R.Y < scrollTop ? 0 : 2)
            .ThenBy(t => t.R.Y + t.R.H / 2).ThenBy(t => t.R.X).ToList();
        var rows = new List<List<(FrameworkElement, double)>>();
        double top = double.NegativeInfinity, bottom = double.NegativeInfinity;
        int curGroup = 0;
        var cur = new List<(FrameworkElement El, double Cx, double X)>();
        foreach (var (el, rc) in items)
        {
            double cy = rc.Y + rc.H / 2;
            int group = FormScroll.IsAncestorOf(el) ? 1 : 2;
            if (cur.Count > 0 && (cy > bottom || group != curGroup)) { rows.Add(cur.OrderBy(t => t.X).Select(t => (t.El, t.Cx)).ToList()); cur = new(); }
            if (cur.Count == 0) { top = rc.Y; bottom = rc.Y + rc.H; curGroup = group; }
            else bottom = Math.Max(bottom, rc.Y + rc.H);
            cur.Add((el, rc.X + rc.W / 2, rc.X));
        }
        if (cur.Count > 0) rows.Add(cur.OrderBy(t => t.X).Select(t => (t.El, t.Cx)).ToList());
        return rows;
    }

    /// <summary>Scrolls the form so the control is in view with a row of room above and below (nothing happens in the footer).</summary>
    public void RevealInForm(FrameworkElement e)
    {
        if (!FormScroll.IsAncestorOf(e)) return;
        e.BringIntoView(new Rect(-16, -48, e.ActualWidth + 32, e.ActualHeight + 96));
    }

    /// <summary>Where a control sits in the scroll area: "in view" or how far outside (verification and support logs).</summary>
    public string DescribeView(FrameworkElement? e)
    {
        if (e is null) return "no focus";
        string name = System.Windows.Automation.AutomationProperties.GetName(e) is { Length: > 0 } n ? n : e.Name;
        if (!FormScroll.IsAncestorOf(e)) return $"'{name}' (footer, always visible)";
        FormScroll.UpdateLayout();
        var r = e.TransformToAncestor(FormScroll).TransformBounds(new Rect(e.RenderSize));
        bool inView = r.Top >= -0.5 && r.Bottom <= FormScroll.ViewportHeight + 0.5;
        return $"'{name}' {(inView ? "in view" : "NOT in view")} ({r.Top:0}..{r.Bottom:0} of {FormScroll.ViewportHeight:0}; scroll {FormScroll.VerticalOffset:0} of {FormScroll.ScrollableHeight:0})";
    }

    /// <summary>The first control of the form (the top row), focused and in view.</summary>
    public void FocusFirst()
    {
        var rows = PadRows(FormRoot);
        if (rows.Count == 0) return;
        PadNavigator.SetFocus(rows[0][0].El);
        FormScroll.ScrollToVerticalOffset(0);
    }

    // The Desktop window: the same row navigation; A, B and the bumpers stay the generic dialog's.
    bool IPadDialog.HandlePad(NavCommand command)
    {
        if (command is not (NavCommand.Up or NavCommand.Down or NavCommand.Left or NavCommand.Right)) return false;
        PadMove(command);
        return true;
    }

    public ScrollViewer? PadScrollTarget() => FormScroll;

    /// <summary>Embedded: the main window forwards keys (Set key… waits for one).</summary>
    public void ForwardKey(KeyEventArgs e) => OnPreviewKeyDown(this, e);
    public bool IsCapturingKey => _capturing is not null;

    public void Cancel() => Finish(false);

    private void Finish(bool ok)
    {
        if (!Embedded) { DialogResult = ok; return; }
        StopDiagnostics();
        Finished?.Invoke(ok);
    }

    private bool ProfileVisible => !_isSteam || VnLibraryMode.IsChecked == true;

    private void Capture_Changed(object sender, RoutedEventArgs e) { if (_ready) UpdateCaptureHint(); }

    /// <summary>What VN Library capture means for this edition, including the Steam shortcut conflict.</summary>
    private void UpdateCaptureHint()
    {
        int vk = App.Services.Settings.ScreenshotKey;
        string key = vk == 0 ? "no keyboard shortcut (set one in Settings)" : $"{Services.CaptureHotkey.KeyName(vk)} (change it in Settings)";
        bool on = CaptureCheck.IsChecked == true;
        string? padButton = _rows.FirstOrDefault(r => r.Action == BindingAction.TakeScreenshot) is { } shotRow ? PadNames.Label(shotRow.Button, _layout) : null;
        string offNote = !on && padButton is not null && ProfileVisible
            ? $" {padButton} is set to Take screenshot below, but it does nothing while VN Library screenshots are off for this edition."
            : "";
        CaptureHint.Text = offNote.Length == 0 ? BaseCaptureHint(on, key) : BaseCaptureHint(on, key) + offNote;
    }

    private string BaseCaptureHint(bool on, string key)
    {
        return !_isSteam
            ? on ? $"Saves the game's picture (client area only, PNG) under My screenshots with {key}, or a controller button set to \"Take screenshot\" below. Only while the game is in front."
                 : "Off: no shortcut or controller capture for this edition."
            : on ? $"VN Library also captures this game with {key}" + (VnLibraryMode.IsChecked == true ? " or a button set to \"Take screenshot\"." : ".") +
                   " Steam's screenshot key (F12 by default) keeps working; if both use the same key you may get two screenshots, so change one of them (Steam → Settings → In Game → Screenshot shortcut keys). Your controller mode is unchanged."
                 : "Off (default for Steam editions): use Steam's screenshot key and controller layout. Steam's screenshots for this game still show under My screenshots, labelled Steam.";
    }

    private void Mode_Changed(object sender, RoutedEventArgs e) { if (_ready) { ApplyMode(); UpdateCaptureHint(); } }

    /// <summary>
    /// Steam Input mode never opens the controller (v1 behavior); the profile editor and live diagnostics
    /// appear only for standalone editions and Steam editions in VN Library mode.
    /// </summary>
    private void ApplyMode()
    {
        bool profile = ProfileVisible;
        LocalPanel.Visibility = profile ? Visibility.Visible : Visibility.Collapsed;
        SteamPanel.Visibility = profile ? Visibility.Collapsed : Visibility.Visible;
        SteamSetupBox.Visibility = _isSteam && profile ? Visibility.Visible : Visibility.Collapsed;
        ResetButton.Visibility = profile ? Visibility.Visible : Visibility.Collapsed;
        if (!profile) ResetNotice.Visibility = Visibility.Collapsed;
        if (profile) StartDiagnostics(); else StopDiagnostics();
    }

    private void StartDiagnostics()
    {
        if (_lease is not null) return;
        _lease = GamepadService.Shared.Acquire();
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Render, (_, _) => Poll(), Dispatcher);
        _timer.Start();
    }

    private void StopDiagnostics()
    {
        _timer?.Stop();
        _timer = null;
        Interlocked.Exchange(ref _lease, null)?.Dispose();
    }

    private void LoadProfileIntoUi(ControllerProfile p)
    {
        _rows.Clear();
        foreach (var b in PadNames.Bindable)
        {
            var bind = p.Bindings.LastOrDefault(x => x.Button == b);
            var row = new BindingRow(b, bind?.Action ?? BindingAction.None, bind?.VirtualKey ?? 0, _layout);
            row.PropertyChanged += (_, e) => { if (_ready && e.PropertyName == nameof(BindingRow.Action)) UpdateCaptureHint(); };
            _rows.Add(row);
        }
        Rows.ItemsSource = null;
        Rows.ItemsSource = _rows;
        LeftStickMouseCheck.IsChecked = p.LeftStickMouse;
        StickMouseCheck.IsChecked = p.RightStickMouse;
        DeadZoneSlider.Value = p.StickDeadZone;
        SpeedSlider.Value = p.StickSpeed;
        UpdateSliderLabels();
    }

    private ControllerProfile BuildProfile() => new ControllerProfile
    {
        Bindings = _rows.Where(r => r.Action != BindingAction.None && (!r.IsKeyAction || r.VirtualKey != 0))
                        .Select(r => new ButtonBinding(r.Button, r.Action, r.IsKeyAction ? r.VirtualKey : (ushort)0)).ToList(),
        LeftStickMouse = LeftStickMouseCheck.IsChecked == true,
        RightStickMouse = StickMouseCheck.IsChecked == true,
        StickDeadZone = Math.Round(DeadZoneSlider.Value, 2),
        StickSpeed = Math.Round(SpeedSlider.Value / 10) * 10,
        TriggerThreshold = _draftTriggerThreshold,
    }.Normalize();

    private static readonly PadButton? DebugHeld =
        !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("VNLIBRARY_DEBUG_WINDOW")) &&
        Enum.TryParse<PadButton>(Environment.GetEnvironmentVariable("VNLIBRARY_DEBUG_PAD_HELD"), out var h) ? h : null;

    private void Poll()
    {
        var st = GamepadService.Shared.Status;
        // v1.26 verification only (VNLIBRARY_DEBUG_WINDOW runs): VNLIBRARY_DEBUG_PAD_HELD=DpadDown pretends that physical button is
        // held, so the held-button indicator can be checked against the focus ring without hardware. Never set in normal use.
        if (DebugHeld is PadButton held)
            st = st with { LastButton = held, LastButtonTime = DateTime.Now, Snapshot = st.Snapshot with { Buttons = st.Snapshot.Buttons | GamepadSnapshot.Bit(held) } };
        if (st.Error is not null)
        {
            StatusDot.Fill = (System.Windows.Media.Brush)FindResource("DangerBrush");
            StatusText.Text = "Gamepad backend unavailable";
            BackendText.Text = st.Error;
        }
        else if (st.Connected)
        {
            StatusDot.Fill = (System.Windows.Media.Brush)FindResource("OkBrush");
            StatusText.Text = $"Connected: {st.DeviceName}";
            BackendText.Text = $"Backend: {st.Backend} · button labels: {(st.Layout == PadLayout.Generic ? "generic (controller type unknown)" : st.Layout.ToString())}";
        }
        else
        {
            StatusDot.Fill = (System.Windows.Media.Brush)FindResource("WarnBrush");
            StatusText.Text = st.Running ? "No controller detected. Connect an Xbox, PlayStation or other gamepad." : "Starting gamepad backend…";
            BackendText.Text = st.Running ? $"Backend: {st.Backend}" : "";
        }

        // Labels follow the connected controller; generic positional names when it's unknown or absent.
        if (st.Layout != _layout)
        {
            _layout = st.Layout;
            foreach (var r in _rows) r.SetLayout(_layout);
        }

        if (st.LastButton is PadButton lb && st.LastButtonTime is DateTime t)
        {
            var ago = DateTime.Now - t;
            var label = PadNames.Label(lb, _layout);
            var pos = _layout == PadLayout.Generic ? "" : PadNames.Position(lb, _layout);
            // The row's draft binding, so Menu, View and Share can be told apart and checked against what they will send.
            var row = _rows.FirstOrDefault(r => r.Button == lb);
            string does = row is null ? "not bindable" : row.ActionSummary;
            LastButtonText.Text = $"Last button detected: {label}{(pos.Length > 0 ? $" ({pos})" : "")} → {does} · SDL {SdlName(lb)} · {(ago.TotalSeconds < 1 ? "just now" : $"{ago.TotalSeconds:0}s ago")}";
        }

        var snap = st.Snapshot;
        ulong mask = snap.ButtonsWithTriggers(_profile.TriggerThreshold);
        foreach (var r in _rows) r.IsPressed = (mask & GamepadSnapshot.Bit(r.Button)) != 0;

        // Stick visualisers: 70px pad, 10px dot. v1.60.1: resting noise inside the configured dead zone is drawn at the exact centre
        // (the effective neutral position; a real pad reads a few hundredths off zero at rest, which drew both dots visibly off
        // centre at TV scale). Outside the dead zone the raw position is drawn. Gameplay sensitivity is unchanged.
        double dz = DeadZoneSlider.Value;
        var (lx, ly) = Effective(snap.LeftX, snap.LeftY, dz);
        var (rx, ry) = Effective(snap.RightX, snap.RightY, dz);
        Canvas.SetLeft(LeftStickDot, 30 + lx * 30);
        Canvas.SetTop(LeftStickDot, 30 + ly * 30);
        Canvas.SetLeft(StickDot, 30 + rx * 30);
        Canvas.SetTop(StickDot, 30 + ry * 30);
        if (st.Connected)
            StickRawText.Text = $"Sticks (raw): left {snap.LeftX:+0.000;-0.000} {snap.LeftY:+0.000;-0.000} · right {snap.RightX:+0.000;-0.000} {snap.RightY:+0.000;-0.000} · dead zone {dz * 100:0}%";
        else StickRawText.Text = "";
        if (st.Connected && !_restLogged && Math.Abs(snap.LeftX) + Math.Abs(snap.LeftY) + Math.Abs(snap.RightX) + Math.Abs(snap.RightY) < 0.2 && (DateTime.Now - _openedAt).TotalSeconds > 1.5)
        {
            _restLogged = true;
            Log.Info($"Controller page: sticks at rest (raw) left {snap.LeftX:0.000},{snap.LeftY:0.000} right {snap.RightX:0.000},{snap.RightY:0.000}; dead zone {dz:0.00}; drawn left {lx:0.000},{ly:0.000} right {rx:0.000},{ry:0.000}");
        }
    }

    private bool _restLogged;
    private readonly DateTime _openedAt = DateTime.Now;

    /// <summary>Where a stick is drawn: the centre inside the dead zone (radial), the raw position outside it.</summary>
    public static (double X, double Y) Effective(double x, double y, double deadZone) =>
        Math.Sqrt(x * x + y * y) <= deadZone ? (0, 0) : (Math.Clamp(x, -1, 1), Math.Clamp(y, -1, 1));

    /// <summary>SDL's own name for the button, so a report can be matched with SDL's documentation.</summary>
    private static string SdlName(PadButton b) => b switch
    {
        PadButton.Start => "Start", PadButton.Back => "Back", PadButton.Guide => "Guide", PadButton.Misc1 => "Misc1",
        PadButton.South => "South", PadButton.East => "East", PadButton.West => "West", PadButton.North => "North",
        _ => b.ToString(),
    };

    private void Slider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e) => UpdateSliderLabels();

    private void UpdateSliderLabels()
    {
        if (DeadZoneValue is null || SpeedValue is null) return;
        DeadZoneValue.Text = $"{DeadZoneSlider.Value * 100:0}%";
        SpeedValue.Text = $"{SpeedSlider.Value:0} px/s";
        // the ring is the dead zone at the dot's own scale (it travels 30 px from the centre at full tilt)
        DeadZoneRing.Width = DeadZoneRing.Height = LeftDeadZoneRing.Width = LeftDeadZoneRing.Height = Math.Max(4, 60 * DeadZoneSlider.Value + 10);
    }

    private void OpenInSteam_Click(object sender, RoutedEventArgs e)
    {
        // Read-only navigation: opens the game's page in the Steam Library; nothing is changed.
        try { Process.Start(new ProcessStartInfo($"steam://nav/games/details/{_entry.SteamAppId}") { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) { Log.Warn($"Couldn't open Steam Library: {ex.Message}"); }
    }

    // ---------- Key capture ----------

    private void SetKey_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: BindingRow row }) return;
        if (_capturing is not null) _capturing.IsCapturing = false;
        _capturing = row;
        row.IsCapturing = true;
        Keyboard.Focus(this);
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_capturing is null) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
        int vk = KeyInterop.VirtualKeyFromKey(key);
        if (vk > 0 && vk < 0xFF)
        {
            _capturing.VirtualKey = (ushort)vk;
            Log.Info($"Captured key {KeyNames.Name((ushort)vk)} (0x{vk:X2}) for {_capturing.Button}");
        }
        _capturing.IsCapturing = false;
        _capturing = null;
        e.Handled = true; // Esc/Enter/Alt are captured, not used to close the window
    }

    // ---------- Save ----------

    /// <summary>Reset is a draft change: nothing is written until Save, and Cancel discards it. Only this edition's profile.</summary>
    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        var name = string.IsNullOrWhiteSpace(_entry.Edition) ? _entry.Title : $"{_entry.Title} ({_entry.Edition})";
        var r = MessageBox.Show(DialogOwner,
            $"Reset the controller profile for \"{name}\" to defaults?\n\n" +
            "This replaces this edition's button bindings and stick settings (mouse cursor, dead zone, speed) with the defaults. " +
            "Other editions are not affected.\n\nNothing is saved until you press Save. Cancel keeps your current profile.",
            "Reset controller profile", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel);
        if (r != MessageBoxResult.OK) return;
        var starter = ControllerProfile.CreateStarter();
        _draftTriggerThreshold = starter.TriggerThreshold;
        LoadProfileIntoUi(starter);
        UpdateCaptureHint();
        ResetNotice.Visibility = Visibility.Visible;
        Log.Info($"Controller profile draft for '{_entry.Title}' ({_entry.Id}) reset to defaults (not saved yet)");
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        bool saveProfile = ProfileVisible;
        var profile = BuildProfile();
        if (saveProfile)
        {
            try
            {
                App.Services.Store.SaveProfile(_entry.Id, profile);
            }
            catch (Exception ex)
            {
                Log.Error("Saving controller profile failed", ex);
                MessageBox.Show(DialogOwner, $"Couldn't save the controller profile: {ex.Message}", "Controller", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }

        if (_isSteam)
        {
            var mode = VnLibraryMode.IsChecked == true ? SteamControllerMode.VnLibrary : SteamControllerMode.SteamInput;
            // Going back to Steam Input means the user re-enables it in Steam; ask again next time VN Library mode is chosen.
            bool confirmed = mode == SteamControllerMode.VnLibrary && SteamInputConfirmCheck.IsChecked == true;
            if (_entry.SteamControllerMode != mode || _entry.SteamInputDisabledConfirmed != confirmed)
            {
                Log.Info($"Controller mode for Steam edition '{_entry.Title}' (AppID {_entry.SteamAppId}): {_entry.SteamControllerMode} -> {mode}, Steam Input disabled confirmed: {confirmed}");
                _entry.SteamControllerMode = mode;
                _entry.SteamInputDisabledConfirmed = confirmed;
                EntryChanged = true;
            }
        }
        else
        {
            bool enabled = RemapperCheck.IsChecked == true;
            if (_entry.RemapperEnabled != enabled) { _entry.RemapperEnabled = enabled; EntryChanged = true; }
        }

        // Apply profile edits live to a running remapper session of this edition. Mode changes wait for the next launch.
        var session = App.Services.ActiveSession;
        if (saveProfile && session is not null && session.Entry.Id == _entry.Id && session.RemapperEnabled)
        {
            if (!_isSteam && RemapperCheck.IsChecked != true) session.StopRemapper();
            else session.UpdateProfile(profile);
        }
        if (saveProfile)
            Log.Info($"Saved controller profile for '{_entry.Title}' ({profile.Bindings.Count} bindings, left stick {profile.LeftStickMouse}, right stick {profile.RightStickMouse}, dz {profile.StickDeadZone}, speed {profile.StickSpeed})");
        bool capture = CaptureCheck.IsChecked == true;
        bool? stored = capture == (_entry.Source == EntrySource.Local) ? null : capture; // default stays implicit
        if (_entry.CaptureWithVnLibrary != stored)
        {
            _entry.CaptureWithVnLibrary = stored;
            EntryChanged = true;
            Log.Info($"VN Library screenshots for '{_entry.Title}' ({_entry.Id}): {(capture ? "on" : "off")}");
        }
        Finish(true);
    }
}
