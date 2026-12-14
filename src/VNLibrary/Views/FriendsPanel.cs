using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using VNLibrary.Core;
using VNLibrary.Core.Inbox;

namespace VNLibrary.Views;

/// <summary>
/// v1.60 Friends: a compact panel that slides up from the lower right. In the launcher it is owned by the main window (keyboard, mouse
/// and controller: pad commands go to the active window); as the in-game overlay it is a normal top-most window over a windowed or
/// borderless game (no code is injected into the game), shows the current game, and closes on Esc / B / the shortcut / a click back
/// into the game, returning focus to it. Same paired account and rules as the Mini App: friends, requests, Add friend by exact username
/// (the match is shown before sending), a friend's permitted stats and live titles, and the existing friend-link share.
/// </summary>
public sealed class FriendsPanel : Window
{
    private static readonly Brush Bg = new SolidColorBrush(Color.FromArgb(0xF2, 0x15, 0x15, 0x1F)), Line = new SolidColorBrush(Color.FromRgb(0x2E, 0x2E, 0x40)),
        Text = new SolidColorBrush(Color.FromRgb(0xF4, 0xEF, 0xE6)), Muted = new SolidColorBrush(Color.FromRgb(0xA8, 0xA3, 0xB6)),
        Faint = new SolidColorBrush(Color.FromRgb(0x6F, 0x6A, 0x80)), Accent = new SolidColorBrush(Color.FromRgb(0x7D, 0x5C, 0xFF)),
        Ok = new SolidColorBrush(Color.FromRgb(0x5F, 0xD3, 0xA6)), Bad = new SolidColorBrush(Color.FromRgb(0xFF, 0x8A, 0x7A)),
        Surface = new SolidColorBrush(Color.FromRgb(0x1B, 0x1B, 0x27)), Surface2 = new SolidColorBrush(Color.FromRgb(0x23, 0x23, 0x33));

    private readonly FriendsClient _client;
    private readonly Func<InboxHttpApi?> _api;
    private readonly StackPanel _body = new();
    private readonly TextBlock _status = new() { Foreground = Muted, FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    private readonly ScrollViewer _scroll;
    private readonly nint _game;
    private readonly string? _gameTitle;
    private readonly CancellationTokenSource _cts = new();
    private FriendsState? _state;
    private long? _openFriend;
    private bool _closing;
    private readonly Dictionary<string, ImageSource?> _photos;
    /// <summary>Photos decoded during this app session, by address (shared by every panel: reopening is instant, bounded).</summary>
    private static readonly Dictionary<string, ImageSource?> PhotoCache = new();

    public bool IsOverlay => _game != 0;
    public event Action<string>? Logged;

    /// <param name="game">the game window (overlay mode) or 0 (in the launcher).</param>
    public FriendsPanel(Func<InboxHttpApi?> api, nint game = 0, string? gameTitle = null)
    {
        _api = api;
        _client = new FriendsClient(api);
        _game = game;
        _gameTitle = gameTitle;
        _photos = PhotoCache;
        Title = IsOverlay ? "VN Library overlay" : "Friends";
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false; Width = 400; Height = 620; WindowStartupLocation = WindowStartupLocation.Manual; Topmost = IsOverlay;
        UseLayoutRounding = true; SnapsToDevicePixels = true;
        TextElement.SetForeground(this, Text);
        TextElement.SetFontFamily(this, new FontFamily("Segoe UI"));

        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var close = Btn("Close", (_, _) => Dismiss("Close"), quiet: true);
        close.IsCancel = true; close.Padding = new Thickness(12, 4, 12, 4);
        AutomationName(close, "FriendsClose");
        DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(close);
        var titles = new StackPanel();
        titles.Children.Add(new TextBlock { Text = "Friends", FontSize = 22, FontWeight = FontWeights.SemiBold, FontFamily = new FontFamily("Palatino Linotype") });
        if (IsOverlay) titles.Children.Add(new TextBlock { Text = gameTitle is { Length: > 0 } t ? $"Now playing · {t}" : "In game", Foreground = Ok, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis });
        head.Children.Add(titles);

        _scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = _body, Focusable = false };
        var root = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);
        var foot = new TextBlock { Text = IsOverlay ? $"Esc or B closes and returns to the game." : "Esc or B closes.", Foreground = Faint, FontSize = 12, Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(foot, Dock.Bottom);
        root.Children.Add(foot);
        root.Children.Add(_scroll);
        var card = new Border
        {
            Background = Bg, BorderBrush = Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16), Padding = new Thickness(18, 16, 18, 14), Margin = new Thickness(12),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 4, Opacity = 0.5 }, Child = root,
            RenderTransform = new TranslateTransform(0, 48), Opacity = 0,
        };
        Content = card;
        Loaded += (_, _) =>
        {
            // slides up from the lower right
            var d = new Duration(TimeSpan.FromMilliseconds(220));
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            ((TranslateTransform)card.RenderTransform).BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(48, 0, d) { EasingFunction = ease });
            card.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, d));
            _ = LoadAsync();
        };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Dismiss("Esc"); } };
        Deactivated += (_, _) => { if (IsOverlay && !_closing && IsLoaded) Dispatcher.BeginInvoke(() => { if (!IsActive) Dismiss("clicked back into the game"); }); };
        Closed += (_, _) => { _cts.Cancel(); _cts.Dispose(); };
    }

    private void Note(string s) { Log.Info($"Friends panel: {s}"); Logged?.Invoke(s); }

    /// <summary>Places the panel at the lower right of <paramref name="area"/> (device-independent units).</summary>
    public void PlaceIn(Rect area)
    {
        Height = Math.Min(620, area.Height - 24);
        Left = area.Right - Width - 12;
        Top = area.Bottom - Height - 12;
    }

    /// <summary>Overlay mode: the lower right of the game's display (its work area), in physical pixels.</summary>
    public void PlaceOverGame()
    {
        var mon = MonitorFromWindow(_game, 2);
        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(mon, ref mi)) return;
        var h = new WindowInteropHelper(this).EnsureHandle();
        double scale = GetDpiForWindow(h) / 96.0;
        if (scale <= 0) scale = 1;
        int w = (int)(Width * scale), ht = (int)(Math.Min(620, (mi.rcWork.Bottom - mi.rcWork.Top) / scale - 24) * scale);
        SetWindowPos(h, -1, mi.rcWork.Right - w - (int)(12 * scale), mi.rcWork.Bottom - ht - (int)(12 * scale), w, ht, 0x0010 /* NOACTIVATE */);
    }

    /// <summary>Closes the panel; the overlay gives the game its focus back.</summary>
    public void Dismiss(string why)
    {
        if (_closing) return;
        _closing = true;
        Note($"closed ({why})");
        Close();
        if (IsOverlay && _game != 0 && IsWindow(_game))
        {
            bool ok = Services.WindowActivation.BringForward(_game);
            Note($"focus back to the game: {(ok ? "yes" : "no")}");
        }
    }

    // ------------------------------------------------------------------ content

    private async Task LoadAsync(string? say = null)
    {
        Fill(Busy("Loading…"));
        try
        {
            _state = await _client.StateAsync(_cts.Token);
            Render();
            if (say is not null) Say(say);
            Note($"{_state.Friends.Count} friend(s), {_state.Requests.Count} request(s)");
        }
        catch (Exception ex) when (ex is FriendsException or HttpRequestException or TaskCanceledException)
        {
            if (_cts.IsCancellationRequested) return;
            Fill(Para(ex is FriendsException ? ex.Message : $"Friends couldn't be loaded: {ex.Message}"), Btn("Try again", (_, _) => _ = LoadAsync()));
            Note($"not loaded ({ex.Message})");
        }
    }

    private void Render()
    {
        var s = _state!;
        var kids = new List<UIElement>();
        kids.Add(Card(Row(new StackPanel { Children = { Small("Your username"), new TextBlock { Text = s.Handle is { Length: > 0 } h ? "@" + h : "Not set: choose one in the Mini App (Account › Friends)", FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap } } })));
        // add a friend
        kids.Add(Section("Add a friend"));
        var box = new TextBox { Height = 34, FontSize = 14, Padding = new Thickness(8, 6, 8, 4), Background = Surface2, Foreground = Text, BorderBrush = Line, CaretBrush = Text, VerticalContentAlignment = VerticalAlignment.Center };
        AutomationName(box, "FriendsHandle");
        var found = new StackPanel();
        async void Find()
        {
            var handle = box.Text.Trim().TrimStart('@');
            if (handle.Length == 0) return;
            found.Children.Clear(); found.Children.Add(Small("Looking…"));
            try
            {
                var (p, rel) = await _client.LookupAsync(handle, _cts.Token);
                found.Children.Clear();
                if (p is null) { found.Children.Add(Para($"No one has the username @{handle.ToLowerInvariant()}.")); return; }
                UIElement act = rel == "none" ? Btn("Send request", async (_, _) => await Act(() => _client.RequestAsync(p.Handle!), r => r == "accepted" ? $"You and {p.Name} are friends." : $"Request sent to {p.Name}."), small: true)
                    : Small(rel switch { "self" => "That's you", "friends" => "Already friends", "outgoing" => "Request sent", "incoming" => "They asked you: accept below", _ => "" });
                found.Children.Add(Card(PersonRow(p, act)));
                Note($"lookup: a match ({rel})");
            }
            catch (Exception ex) when (ex is FriendsException or HttpRequestException or TaskCanceledException) { found.Children.Clear(); found.Children.Add(Para(ex.Message, Bad)); }
        }
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Find(); } };
        var findBtn = Btn("Find", (_, _) => Find(), small: true);
        AutomationName(findBtn, "FriendsFind");
        var form = new DockPanel { Margin = new Thickness(0, 2, 0, 6) };
        DockPanel.SetDock(findBtn, Dock.Right); findBtn.Margin = new Thickness(8, 0, 0, 0);
        form.Children.Add(findBtn); form.Children.Add(box);
        kids.Add(form); kids.Add(found);
        var link = Btn("Send a friend link…", async (_, _) =>
        {
            try
            {
                var url = await _client.LinkAsync(_cts.Token);
                if (url is null) return;
                Services.ClipboardSink.SetText(App.Services.Paths.Root, url); // the test sink in verification runs
                Say("Friend link copied: paste it to the person in Telegram. It works once and expires in 14 days.");
                Note("friend link copied");
            }
            catch (Exception ex) when (ex is FriendsException or HttpRequestException or System.Runtime.InteropServices.COMException) { Say(ex.Message, Bad); }
        }, quiet: true, small: true);
        link.HorizontalAlignment = HorizontalAlignment.Left;
        kids.Add(link);
        kids.Add(_status);
        // requests
        if (s.Requests.Count > 0)
        {
            kids.Add(Section("Requests"));
            var list = new StackPanel();
            foreach (var r in s.Requests)
            {
                var acts = new StackPanel { Orientation = Orientation.Horizontal };
                if (r.Incoming)
                {
                    acts.Children.Add(Btn("Accept", async (_, _) => await Act(() => _client.AnswerAsync(r.Id, "accept"), _ => $"You and {r.Person.Name} are friends."), small: true));
                    acts.Children.Add(Btn("Decline", async (_, _) => await Act(() => _client.AnswerAsync(r.Id, "decline"), _ => "Declined."), small: true, quiet: true));
                }
                else acts.Children.Add(Btn("Cancel", async (_, _) => await Act(() => _client.AnswerAsync(r.Id, "cancel"), _ => "Request cancelled."), small: true, quiet: true));
                list.Children.Add(PersonRow(r.Person, acts, r.Incoming ? null : "Request sent · waiting"));
            }
            kids.Add(Card(list));
        }
        // friends
        kids.Add(Section(s.Friends.Count > 0 ? $"Friends · {s.Friends.Count}" : "Friends"));
        if (s.Friends.Count == 0) kids.Add(Para("No friends yet. Add someone by username, or send a friend link."));
        foreach (var f in s.Friends)
        {
            var holder = new StackPanel();
            var b = new Button { Content = PersonRow(f, new TextBlock { Text = _openFriend == f.Id ? "▾" : "›", Foreground = Faint, FontSize = 18 }), Background = Brushes.Transparent, BorderThickness = new Thickness(0), HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(0), Cursor = Cursors.Hand, Style = FlatStyle };
            AutomationName(b, $"Friend:{f.Name}");
            b.Click += (_, _) => { _openFriend = _openFriend == f.Id ? null : f.Id; Render(); };
            holder.Children.Add(b);
            if (_openFriend == f.Id) { var p = new StackPanel { Margin = new Thickness(52, 0, 0, 8) }; holder.Children.Add(p); _ = LoadProfile(f, p); }
            kids.Add(Card(holder));
        }
        Fill(kids.ToArray());
    }

    private async Task LoadProfile(FriendPerson f, StackPanel into)
    {
        into.Children.Add(Small("Loading…"));
        try
        {
            var p = await _client.ProfileAsync(f.Id, _cts.Token);
            into.Children.Clear();
            if (p.StatusShared)
            {
                if (p.Live.Count == 0) into.Children.Add(Small("Not playing anything right now."));
                foreach (var t in p.Live) into.Children.Add(new TextBlock { Text = $"{(t.Shelf == "games" ? "Playing" : "Reading")} now · {t.Title}", Foreground = Ok, FontSize = 13, TextWrapping = TextWrapping.Wrap });
            }
            if (!p.StatsShared) into.Children.Add(Small($"{p.Person.Name} keeps their statistics private."));
            else if (!p.Synced) into.Children.Add(Small("No statistics yet."));
            else
            {
                foreach (var (label, st) in new[] { ("VN Library", p.Vn), ("Game Shelf", p.Games) })
                    into.Children.Add(new TextBlock { FontSize = 13, Foreground = Muted, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap,
                        Text = st is { Titles: > 0 } x ? $"{label}: {x.Titles} titles · {x.Finished} finished · {x.PlayText} played" : $"{label}: nothing yet" });
            }
            Note($"profile shown ({(p.StatsShared ? "stats" : "private")}, {p.Live.Count} live)");
        }
        catch (Exception ex) when (ex is FriendsException or HttpRequestException or TaskCanceledException) { into.Children.Clear(); into.Children.Add(Small(ex.Message)); }
    }

    private async Task Act(Func<Task<string>> call, Func<string, string> done)
    {
        try { var r = await call(); await LoadAsync(done(r)); }
        catch (Exception ex) when (ex is FriendsException or HttpRequestException or TaskCanceledException) { Say(ex.Message, Bad); }
    }

    private void Say(string text, Brush? color = null) { _status.Text = text; _status.Foreground = color ?? Ok; }

    // ------------------------------------------------------------------ pieces

    private UIElement PersonRow(FriendPerson p, UIElement? right, string? sub = null)
    {
        var g = new Grid { Margin = new Thickness(0, 6, 0, 6) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var face = Face(p, 40);
        g.Children.Add(face);
        var who = new StackPanel { Margin = new Thickness(12, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        who.Children.Add(new TextBlock { Text = p.Name, FontWeight = FontWeights.SemiBold, FontSize = 14.5, TextTrimming = TextTrimming.CharacterEllipsis });
        if ((sub ?? p.HandleText) is { Length: > 0 } line) who.Children.Add(new TextBlock { Text = line, Foreground = Muted, FontSize = 12.5, TextTrimming = TextTrimming.CharacterEllipsis });
        Grid.SetColumn(who, 1); g.Children.Add(who);
        if (right is not null) { if (right is FrameworkElement fe) fe.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(right, 2); g.Children.Add(right); }
        return g;
    }

    /// <summary>The photo, or initials on a colour of the person's own (the Mini App's look).</summary>
    private Grid Face(FriendPerson p, double size)
    {
        int hue = 0; foreach (var ch in p.Name) hue = (hue * 31 + ch) % 360;
        var g = new Grid { Width = size, Height = size };
        g.Children.Add(new Ellipse { Fill = new LinearGradientBrush(Hsl(hue, .55, .52), Hsl((hue + 40) % 360, .6, .34), 45) });
        g.Children.Add(new TextBlock { Text = p.Initials, Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, FontSize = size * .38, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        if (p.Avatar is { Length: > 0 } url && (url.StartsWith("/app/avatar/", StringComparison.Ordinal) || url.StartsWith("https://t.me/i/userpic/", StringComparison.Ordinal)))
        {
            var ell = new Ellipse { Visibility = Visibility.Collapsed };
            g.Children.Add(ell);
            _ = LoadPhoto(url, ell);
        }
        return g;
    }

    private async Task LoadPhoto(string url, Ellipse into)
    {
        if (!_photos.TryGetValue(url, out var img))
        {
            byte[]? data = null;
            try
            {
                if (url.StartsWith('/')) { using var a = _api(); if (a is not null) data = await a.GetBytesAsync(url, 400_000, _cts.Token); }
                else { using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) }; data = await http.GetByteArrayAsync(url, _cts.Token); if (data.Length > 400_000) data = null; }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { data = null; }
            img = null;
            if (data is not null)
            {
                try
                {
                    var bi = new BitmapImage();
                    bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.DecodePixelWidth = 96; bi.StreamSource = new MemoryStream(data); bi.EndInit(); bi.Freeze();
                    img = bi;
                }
                catch (Exception ex) when (ex is NotSupportedException or System.IO.IOException or ArgumentException) { img = null; } // an SVG userpic: initials stay
            }
            lock (_photos) { if (_photos.Count > 200) _photos.Clear(); _photos[url] = img; }
        }
        if (img is null) return;
        into.Fill = new ImageBrush(img) { Stretch = Stretch.UniformToFill };
        into.Visibility = Visibility.Visible;
    }

    private static Color Hsl(double h, double s, double l)
    {
        double c = (1 - Math.Abs(2 * l - 1)) * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = l - c / 2;
        var (r, g, b) = h switch { < 60 => (c, x, 0.0), < 120 => (x, c, 0.0), < 180 => (0.0, c, x), < 240 => (0.0, x, c), < 300 => (x, 0.0, c), _ => (c, 0.0, x) };
        return Color.FromRgb((byte)((r + m) * 255), (byte)((g + m) * 255), (byte)((b + m) * 255));
    }

    private static Style? _flat;
    private static Style FlatStyle
    {
        get
        {
            if (_flat is not null) return _flat;
            // a plain clickable surface with a visible keyboard / controller focus ring
            var t = new ControlTemplate(typeof(Button));
            var bd = new FrameworkElementFactory(typeof(Border), "bd");
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
            bd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(PaddingProperty));
            bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));
            bd.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(BorderBrushProperty));
            bd.SetValue(Border.BorderThicknessProperty, new Thickness(2));
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, new TemplateBindingExtension(HorizontalContentAlignmentProperty));
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);
            t.VisualTree = bd;
            var focus = new Trigger { Property = IsKeyboardFocusedProperty, Value = true };
            focus.Setters.Add(new Setter(Border.BorderBrushProperty, Brushes.White, "bd"));
            var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF)), "bd"));
            t.Triggers.Add(hover); t.Triggers.Add(focus);
            _flat = new Style(typeof(Button));
            _flat.Setters.Add(new Setter(TemplateProperty, t));
            _flat.Setters.Add(new Setter(FocusVisualStyleProperty, null));
            _flat.Setters.Add(new Setter(BorderBrushProperty, Brushes.Transparent));
            return _flat;
        }
    }

    private static Button Btn(string text, RoutedEventHandler click, bool quiet = false, bool small = false)
    {
        var b = new Button
        {
            Content = text, Style = FlatStyle, Background = quiet ? Brushes.Transparent : Surface2, BorderBrush = Line, Foreground = quiet ? Muted : Text,
            Padding = new Thickness(small ? 10 : 14, small ? 4 : 7, small ? 10 : 14, small ? 5 : 8), FontSize = small ? 13.5 : 14.5, FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(4, 0, 0, 0), Cursor = Cursors.Hand, HorizontalContentAlignment = HorizontalAlignment.Center,
        };
        b.Click += click;
        AutomationName(b, text);
        return b;
    }

    private static void AutomationName(FrameworkElement e, string name) => System.Windows.Automation.AutomationProperties.SetName(e, name);
    private static Border Card(UIElement child) => new() { Background = Surface, BorderBrush = Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 4, 8, 4), Margin = new Thickness(0, 4, 0, 4), Child = child };
    private static UIElement Row(UIElement e) => e;
    private static TextBlock Section(string t) => new() { Text = t.ToUpperInvariant(), Foreground = Faint, FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 14, 0, 4) };
    private static TextBlock Small(string t) => new() { Text = t, Foreground = Muted, FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
    private static TextBlock Para(string t, Brush? c = null) => new() { Text = t, Foreground = c ?? Muted, FontSize = 13.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 4) };
    private static TextBlock Busy(string t) => Para(t);
    private void Fill(params UIElement[] kids)
    {
        var focusName = Keyboard.FocusedElement is FrameworkElement fe && IsAncestorOf(fe) ? System.Windows.Automation.AutomationProperties.GetName(fe) : null;
        _body.Children.Clear();
        foreach (var k in kids) _body.Children.Add(k);
        // keep focus on the same control after a redraw (controller users), else the first one
        Dispatcher.BeginInvoke(() =>
        {
            FrameworkElement? target = null;
            void Walk(DependencyObject d)
            {
                if (target is not null) return;
                if (d is Control c && c.Focusable && c.IsVisible && (focusName is null || System.Windows.Automation.AutomationProperties.GetName(c) == focusName) && c is not ScrollViewer) { target = c; return; }
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) Walk(VisualTreeHelper.GetChild(d, i));
            }
            Walk(_body);
            if (target is null && focusName is not null) { focusName = null; Walk(_body); }
            if (IsActive) target?.Focus();
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }
    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint hwnd, uint flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(nint hMonitor, ref MONITORINFO info);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint h, nint after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint h);
    [DllImport("user32.dll")] private static extern bool IsWindow(nint h);
}
