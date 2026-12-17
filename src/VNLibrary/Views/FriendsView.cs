using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Inbox;
using VNLibrary.Core.Input;
using VNLibrary.Services;

namespace VNLibrary.Views;

/// <summary>
/// v1.60.1 Friends content, shared by the My Profile › Friends tab (inside the launcher window) and the in-game overlay (its own
/// window). It has no window of its own: the host places it, forwards controller commands and keys, and listens for
/// <see cref="CloseRequested"/>. Two levels: the list (your username, Add a friend by exact username, requests, friends) and one
/// friend's profile; Back from a profile returns to the same row and scroll position.
/// v1.60 bug fixed here: rows used a code-built button style without a Foreground, so WPF's default button theme painted names in
/// the system's near-black control text on the dark card. Every text and control now takes the VN Library theme's light text
/// resources explicitly, in each state (rest, hover, focus, pressed, disabled).
/// </summary>
public sealed class FriendsView : Grid
{
    // theme resources (Themes/Theme.xaml): light text on the dark VN Library surfaces
    private const string TextKey = "T_FFF8F1EC", MutedKey = "T_FFEADFD9", FaintKey = "T_8CF4ECE7", CardKey = "T_B3150F11",
        ButtonKey = "T_66150F11", LineKey = "T_40F4ECE7", HoverLineKey = "T_8CF4ECE7", AccentKey = "AccentBrush", OkKey = "OkBrush", WarnKey = "WarnBrush";

    private readonly FriendsClient _client;
    private readonly Func<InboxHttpApi?> _api;
    private readonly double _k;
    private readonly ScrollViewer _scroll;
    private readonly StackPanel _body = new();
    private readonly TextBlock _title, _crumb;
    private readonly Button _headButton;
    private readonly Button? _closeX;
    private readonly bool _compact;
    private readonly FrameworkElement _head;
    private readonly string _closeLabel;
    private readonly CancellationTokenSource _cts = new();
    private TextBlock _status;
    private FriendsState? _state;
    private FriendPerson? _profileOf;
    private (long Id, double Offset)? _listMark;
    private string _query = "";
    private Button? _addButton;
    /// <summary>v1.61 the Add friend panel (lookup + link) is open at the top of the list.</summary>
    private bool _adding;
    private readonly string _crumbText;
    /// <summary>v1.61 a friend's running title was chosen: the host opens its Details; the callback brings this profile back.</summary>
    public event Action<LiveTitle, Action>? OpenTitle;
    private int _renderVer;
    private static readonly Dictionary<string, ImageSource?> PhotoCache = new();

    /// <summary>Back was pressed on the list (or Close): the host closes the tab / overlay.</summary>
    public event Action<string>? CloseRequested;
    public event Action<string>? Logged;
    /// <summary>TV: asks for text with the on-screen keyboard (title, current text, done). Null: the text box is typed into.</summary>
    public Action<string, string, Action<string>>? AskText { get; set; }
    public bool ShowingProfile => _profileOf is not null;

    /// <param name="large">TV layout units (the launcher's TV Mode); false: the compact overlay panel.</param>
    /// <param name="compact">v1.60.2 the in-game overlay panel: a short header (Friends, the game, an X), a search row, the username on
    /// one line and the list; focus rings are drawn inside each control so a scroll viewport never cuts them.</param>
    public FriendsView(Func<InboxHttpApi?> api, bool large, string crumb, string closeLabel, string? subtitle = null, bool compact = false)
    {
        _api = api;
        _client = new FriendsClient(api);
        _k = large ? 1.6 : 1;
        _compact = compact;
        // v1.61.1 every layout draws its rings inset (the overlay since v1.60.2; the embedded My Profile › Friends page too): an outer ring
        // or the window's focus halo reached 4 px past a row, and the list's scroll viewport cut the left edge (and the top / bottom edge of
        // a row at the viewport's edge)
        PadNavigator.SetDrawsOwnFocusRing(this, true);
        _closeLabel = closeLabel;
        UseLayoutRounding = true;
        SetResourceReference(TextElement.ForegroundProperty, TextKey);
        TextElement.SetFontFamily(this, new FontFamily("Segoe UI"));
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var head = new DockPanel { Margin = new Thickness(0, 0, 0, (compact ? 10 : 12) * _k), LastChildFill = true, Background = Brushes.Transparent };
        _head = head;
        if (compact)
        {
            // [‹ Friends (a profile only)] Friends / the game ............ [X]
            _closeX = IconBtn("", "Close", (_, _) => { Note("closed (Close)"); CloseRequested?.Invoke("Close"); });
            _closeX.Tag = "friends-close";
            DockPanel.SetDock(_closeX, Dock.Right);
            head.Children.Add(_closeX);
            _headButton = Btn("‹", (_, _) => Back("button"), quiet: true);
            _headButton.Tag = "friends-head"; _headButton.Margin = new Thickness(0, 0, 6, 0); _headButton.Padding = new Thickness(10, 4, 12, 6);
            _headButton.Visibility = Visibility.Collapsed; _headButton.VerticalAlignment = VerticalAlignment.Center;
            AutomationProperties.SetName(_headButton, "Back to Friends");
            DockPanel.SetDock(_headButton, Dock.Left);
            head.Children.Add(_headButton);
        }
        else
        {
            _headButton = Btn(closeLabel, (_, _) => Back("button"), quiet: true);
            _headButton.Tag = "friends-head";
            DockPanel.SetDock(_headButton, Dock.Right);
            head.Children.Add(_headButton);
        }
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = !compact };
        _crumbText = crumb;
        _crumb = Line(crumb, 13, MutedKey); _crumb.Visibility = crumb.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        titles.Children.Add(_crumb);
        _title = Line("Friends", compact ? 20 : 24, TextKey, FontWeights.SemiBold);
        _title.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont");
        if (compact) titles.Children.Add(_title);
        else
        {
            // v1.61 Add friend beside the heading (the mockup); it opens the username lookup and the friend link
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(_title);
            var icon = new TextBlock { Text = "\uE8FA", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 15 * _k, Margin = new Thickness(0, 1, 10 * _k, 0), VerticalAlignment = VerticalAlignment.Center };
            icon.SetResourceReference(TextBlock.ForegroundProperty, AccentKey);
            var text = Line("Add friend", 14.5, TextKey, FontWeights.SemiBold);
            _addButton = new Button { Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { icon, text } }, Style = QuietStyle, Tag = "friends-add",
                Padding = new Thickness(14 * _k, 6 * _k, 16 * _k, 7 * _k), Margin = new Thickness(28 * _k, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
            AutomationProperties.SetName(_addButton, "Add friend");
            AutomationProperties.SetHelpText(_addButton, "Find someone by their exact username, or send a friend link");
            _addButton.Click += (_, _) =>
            {
                _adding = !_adding;
                Note(_adding ? "add friend opened" : "add friend closed");
                RenderList(_adding ? "friends-handle" : "friends-add");
            };
            row.Children.Add(_addButton);
            titles.Children.Add(row);
        }
        if (subtitle is { Length: > 0 }) { var sub = Line(subtitle, compact ? 12.5 : 13, compact ? MutedKey : OkKey); sub.Tag = "friends-subtitle"; titles.Children.Add(sub); }
        head.Children.Add(titles);
        Children.Add(head);

        _scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = _body, Focusable = false, PanningMode = PanningMode.VerticalOnly };
        AutomationProperties.SetName(_scroll, "Friends list");
        SetRow(_scroll, 1);
        Children.Add(_scroll);
        _status = Line("", 13, OkKey, wrap: true);
        _body.Margin = new Thickness(0, 0, 16 * _k, 0); // a gutter for the scroll bar: it never covers the cards or Find
        if (compact)
        {
            // the gutter only while the scroll bar shows (a short list uses the full width)
            _body.Margin = new Thickness(0);
            _scroll.ScrollChanged += (_, _) =>
            {
                var m = new Thickness(0, 0, _scroll.ComputedVerticalScrollBarVisibility == Visibility.Visible ? 10 : 0, 0);
                if (_body.Margin != m) _body.Margin = m;
            };
        }
        Unloaded += (_, _) => { if (!_cts.IsCancellationRequested) _cts.Cancel(); };
    }

    public ScrollViewer Scroll => _scroll;
    /// <summary>v1.60.2 the header row (the overlay drags its panel by it; the buttons in it keep their clicks).</summary>
    public FrameworkElement Header => _head;
    /// <summary>v1.60.2 the overlay's Close hint (its shortcuts), shown on hover only.</summary>
    public string? CloseTip { set { if (_closeX is not null) _closeX.ToolTip = value; } }

    private void Note(string s) { Log.Info($"Friends: {s}"); Logged?.Invoke(s); }

    public void Start() => _ = LoadAsync();
    public void Stop() { if (!_cts.IsCancellationRequested) _cts.Cancel(); }

    // ------------------------------------------------------------------ navigation

    /// <summary>B / Esc / the header button: a profile goes back to the list (same row and scroll), the list asks the host to close.</summary>
    public void Back(string how)
    {
        if (_profileOf is not null) { CloseProfile(how); return; }
        Note($"closed ({how})");
        CloseRequested?.Invoke(how);
    }

    /// <summary>A controller command (already resolved: Up/Down/Left/Right/Accept/Back). Returns false for commands it doesn't use.</summary>
    public bool HandlePad(NavCommand cmd)
    {
        var f = PadNavigator.FocusOf(this) as FrameworkElement; // keyboard focus, or logical focus while the window isn't active
        bool inside = f is not null && IsAncestorOf(f) && f.IsVisible;
        switch (cmd)
        {
            case NavCommand.Back: Back("B"); return true;
            case NavCommand.Accept when inside && f is TextBox tb:
                if (AskText is { } ask) ask("Find a friend by username", tb.Text, text => { tb.Text = text; _query = text; FindNow(); });
                else { tb.Focus(); tb.SelectAll(); }
                return true;
            case NavCommand.Accept when inside: PadNavigator.Activate(f!); return true;
            case NavCommand.Up or NavCommand.Down or NavCommand.Left or NavCommand.Right when inside:
                var to = PadNavigator.Move(this, cmd, null, (sv, d) => { if (d == NavCommand.Up) sv.LineUp(); else sv.LineDown(); });
                Reveal(to);
                return true;
            case NavCommand.Accept or NavCommand.Up or NavCommand.Down or NavCommand.Left or NavCommand.Right:
                FocusInitial(); return true;
        }
        return false;
    }

    /// <summary>Keys (the TV tab forwards them; the overlay has its own Esc). Text boxes keep their typing keys.</summary>
    public bool HandleKey(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape) { e.Handled = true; Back("Esc"); return true; }
        if (Keyboard.FocusedElement is TextBox)
        {
            if (key is Key.Up or Key.Down) { e.Handled = true; HandlePad(key == Key.Up ? NavCommand.Up : NavCommand.Down); return true; }
            return false; // typing, Enter (Find), Backspace, Left/Right inside the text
        }
        NavCommand? c = key switch
        {
            Key.Left => NavCommand.Left, Key.Right => NavCommand.Right, Key.Up => NavCommand.Up, Key.Down => NavCommand.Down,
            Key.Enter or Key.Space => NavCommand.Accept, Key.Back => NavCommand.Back, _ => null,
        };
        if (c is null) return false;
        e.Handled = true;
        HandlePad(c.Value);
        return true;
    }

    private void Reveal(FrameworkElement? to)
    {
        if (to is null) return;
        to.BringIntoView(new Rect(-8, -24 * _k, to.ActualWidth + 16, to.ActualHeight + 48 * _k));
    }

    public void FocusInitial(string? tag = null)
    {
        var all = PadNavigator.Collect(this, null);
        var target = (tag is null ? null : all.FirstOrDefault(c => Equals(c.Tag, tag)))
            ?? all.FirstOrDefault(c => c.Tag is string s && s.StartsWith("friend:", StringComparison.Ordinal))
            ?? all.FirstOrDefault(c => !ReferenceEquals(c, _headButton) && !ReferenceEquals(c, _closeX)) ?? all.FirstOrDefault();
        if (target is null) return;
        PadNavigator.SetFocus(target);
        Reveal(target);
    }

    /// <summary>v1.61 verification: the header, every focusable control's tag in order, the focus and the scroll, and the visible text.</summary>
    public string DescribeAll()
    {
        var tags = string.Join(",", PadNavigator.Collect(this, null).Select(c => c.Tag as string ?? c.GetType().Name));
        static IEnumerable<string> Texts(DependencyObject d)
        {
            if (d is TextBlock t && t.IsVisible && t.Text.Length > 0) yield return t.Text;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) foreach (var s in Texts(VisualTreeHelper.GetChild(d, i))) yield return s;
        }
        return $"crumb '{_crumb.Text}' title '{_title.Text}'; controls [{tags}]; focus {DescribeFocus()} tag {(PadNavigator.FocusOf(this) as FrameworkElement)?.Tag}; scroll {_scroll.VerticalOffset:0}/{_scroll.ScrollableHeight:0}; text |{string.Join(" | ", Texts(_body).Take(60))}|";
    }

    public string DescribeFocus() => PadNavigator.FocusOf(this) is FrameworkElement f && IsAncestorOf(f) ? $"{f.GetType().Name} '{AutomationProperties.GetName(f)}'" : "outside";

    // ------------------------------------------------------------------ content

    private async Task LoadAsync(string? say = null, string? focusTag = null)
    {
        if (_state is null) Fill(null, Para("Loading…"));
        try
        {
            _state = await _client.StateAsync(_cts.Token);
            if (_profileOf is null) RenderList(focusTag);
            if (say is not null) Say(say);
            Note($"{_state.Friends.Count} friend(s), {_state.Requests.Count} request(s)");
        }
        catch (Exception ex) when (ex is FriendsException or HttpRequestException or TaskCanceledException or OperationCanceledException)
        {
            if (_cts.IsCancellationRequested) return;
            var retry = Btn("Try again", (_, _) => _ = LoadAsync());
            retry.Tag = "friends-retry";
            Fill("friends-retry", Para(ex is FriendsException ? ex.Message : $"Friends couldn't be loaded: {ex.Message}"), retry);
            Note($"not loaded ({ex.Message})");
        }
    }

    private void RenderList(string? focusTag)
    {
        var s = _state!;
        _title.Text = "Friends";
        _crumb.Text = _crumbText;
        if (_compact) { RenderCompactList(s, focusTag); return; }
        _headButton.Content = Label(_closeLabel);
        AutomationProperties.SetName(_headButton, _closeLabel);
        if (_addButton is not null) _addButton.Visibility = Visibility.Visible;
        var kids = new List<UIElement>();
        // v1.61 Add friend sits by the heading; the lookup and the friend link open from it (no empty search form on the page)
        if (_adding)
        {
            var add = new StackPanel();
            var top = new DockPanel { LastChildFill = true };
            var done = Btn("Done", (_, _) => { _adding = false; Note("add friend closed"); RenderList("friends-add"); }, quiet: true, small: true);
            done.Tag = "friends-add-done"; DockPanel.SetDock(done, Dock.Right); top.Children.Add(done);
            var lead = Line("Add a friend by their exact username", 14, MutedKey); lead.VerticalAlignment = VerticalAlignment.Center;
            top.Children.Add(lead);
            add.Children.Add(top);
            add.Children.Add(SearchForm());
            _found = new StackPanel();
            add.Children.Add(_found);
            var link = LinkButton();
            link.HorizontalAlignment = HorizontalAlignment.Left;
            add.Children.Add(link);
            kids.Add(Card(add));
        }
        _status = Line(_status.Text, 13, OkKey, wrap: true); _status.Margin = new Thickness(0, 4 * _k, 0, 0);
        _status.Visibility = _status.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        kids.Add(_status);
        // requests first: the ones to answer (Accept / Decline on the row), then the ones I sent and my links (each with Cancel)
        var incoming = s.Requests.Where(r => r.Incoming).ToList();
        var outgoing = s.Requests.Where(r => !r.Incoming).ToList();
        if (incoming.Count + outgoing.Count + s.Links.Count > 0)
        {
            kids.Add(Section("Requests"));
            foreach (var r in incoming) kids.Add(Card(PersonRow(r.Person, RequestActions(r), "Wants to be friends")));
            foreach (var r in outgoing) kids.Add(Card(PersonRow(r.Person, RequestActions(r), "Request sent · waiting")));
            foreach (var l in s.Links) kids.Add(Card(LinkRow(l)));
        }
        kids.Add(Section(s.Friends.Count > 0 ? $"Friends · {s.Friends.Count}" : "Friends"));
        if (s.Friends.Count == 0) kids.Add(Para("No friends yet. Use Add friend to find someone by username or send a link."));
        foreach (var f in s.Friends) kids.Add(FriendRow(f));
        var me = Line(s.Handle is { Length: > 0 } h ? $"You · @{h}" : "You have no username yet: choose one in the Mini App (Account › Friends)", 13, FaintKey, wrap: true);
        me.Margin = new Thickness(2, 14 * _k, 0, 0);
        kids.Add(me);
        Fill(focusTag, kids.ToArray());
    }

    /// <summary>v1.61 a pending friend link: what it is, when it expires, and Cancel.</summary>
    private UIElement LinkRow(FriendLinkInfo l)
    {
        var g = new Grid { Margin = new Thickness(0, 6 * _k, 0, 6 * _k) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var icon = new Border { Width = 42 * _k, Height = 42 * _k, CornerRadius = new CornerRadius(21 * _k), VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = "\uE71B", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 16 * _k, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
        icon.SetResourceReference(Border.BackgroundProperty, ButtonKey);
        g.Children.Add(icon);
        var who = new StackPanel { Margin = new Thickness(12 * _k, 0, 8 * _k, 0), VerticalAlignment = VerticalAlignment.Center };
        who.Children.Add(Line("Friend link", 15, TextKey, FontWeights.SemiBold));
        who.Children.Add(Line(l.ExpiresUtc is { } e ? $"Waiting · expires {e.ToLocalTime():d MMM}" : "Waiting", 12.5, MutedKey));
        SetColumn(who, 1); g.Children.Add(who);
        var c = Btn("Cancel", async (_, _) => await Act(async () => { await _client.CancelLinkAsync(l.Id, _cts.Token); return "cancelled"; }, _ => "Friend link cancelled."), small: true, quiet: true);
        c.Tag = $"link-cancel:{l.Id}"; AutomationProperties.SetName(c, "Cancel the friend link");
        c.VerticalAlignment = VerticalAlignment.Center;
        SetColumn(c, 2); g.Children.Add(c);
        return g;
    }

    private StackPanel _found = new();

    private Button FriendRow(FriendPerson f)
    {
        var chevron = Line("›", _compact ? 18 : 20, MutedKey);
        UIElement right = chevron;
        if (!_compact && f.Live is { } live)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (CoverBox(live, 34 * _k, 48 * _k) is { } cover) { cover.Margin = new Thickness(0, 0, 14 * _k, 0); sp.Children.Add(cover); }
            sp.Children.Add(chevron);
            right = sp;
        }
        var b = new Button { Content = PersonRow(f, right, sub: _compact ? null : FriendLine(f)), Style = RowStyle, Tag = $"friend:{f.Id}", Margin = _compact ? new Thickness(0, 3, 0, 3) : new Thickness(0, 4 * _k, 0, 4 * _k), Padding = _compact ? new Thickness(10, 2, 10, 2) : new Thickness(12 * _k, 4 * _k, 12 * _k, 4 * _k) };
        AutomationProperties.SetName(b, $"Friend: {f.Name}");
        AutomationProperties.SetHelpText(b, f.Live is { } l2 ? $"{(l2.Shelf == "games" ? "Playing" : "Reading")} {l2.Title}. Open {f.Name}'s profile" : $"Open {f.Name}'s profile");
        b.Click += (_, _) => OpenProfile(f);
        return b;
    }

    /// <summary>v1.61 the line under a friend's name: their username; with a shared, running title: "Playing …" (the service's live
    /// session only, never a saved status).</summary>
    private string? FriendLine(FriendPerson f) => f.Live is { } t ? $"{f.HandleText}{(f.HandleText.Length > 0 ? "  ·  " : "")}{(t.Shelf == "games" ? "Playing" : "Reading")} {t.Title}" : null;

    /// <summary>v1.61 a small cover (public https catalog covers only); null when there is none.</summary>
    private FrameworkElement? CoverBox(LiveTitle t, double w, double h)
    {
        if (t.Cover is not { Length: > 0 } url || !url.StartsWith("https://", StringComparison.Ordinal)) return null;
        var img = new Border { Width = w, Height = h, CornerRadius = new CornerRadius(4 * _k), VerticalAlignment = VerticalAlignment.Center, ClipToBounds = true };
        img.SetResourceReference(Border.BackgroundProperty, ButtonKey);
        _ = LoadCover(url, img);
        return img;
    }

    private async Task LoadCover(string url, Border into)
    {
        ImageSource? img;
        bool cached;
        lock (PhotoCache) cached = PhotoCache.TryGetValue(url, out img);
        if (!cached)
        {
            img = null;
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
                var data = await http.GetByteArrayAsync(url, _cts.Token);
                if (data.Length <= 2_000_000)
                {
                    var bi = new BitmapImage();
                    bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.DecodePixelWidth = 160; bi.StreamSource = new MemoryStream(data); bi.EndInit(); bi.Freeze();
                    img = bi;
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or NotSupportedException or IOException or ArgumentException) { img = null; }
            lock (PhotoCache) { if (PhotoCache.Count > 200) PhotoCache.Clear(); PhotoCache[url] = img; }
        }
        if (img is not null) into.Background = new ImageBrush(img) { Stretch = Stretch.UniformToFill };
    }


    private StackPanel RequestActions(FriendRequest r)
    {
        var acts = new StackPanel { Orientation = Orientation.Horizontal };
        if (r.Incoming)
        {
            var ok = Btn("Accept", async (_, _) => await Act(() => _client.AnswerAsync(r.Id, "accept"), _ => $"You and {r.Person.Name} are friends."), small: true);
            ok.Tag = $"req-accept:{r.Id}"; AutomationProperties.SetName(ok, $"Accept {r.Person.Name}");
            var no = Btn("Decline", async (_, _) => await Act(() => _client.AnswerAsync(r.Id, "decline"), _ => "Declined."), small: true, quiet: true);
            no.Tag = $"req-decline:{r.Id}"; AutomationProperties.SetName(no, $"Decline {r.Person.Name}");
            acts.Children.Add(ok); acts.Children.Add(no);
        }
        else
        {
            var c = Btn("Cancel", async (_, _) => await Act(() => _client.AnswerAsync(r.Id, "cancel"), _ => "Request cancelled."), small: true, quiet: true);
            c.Tag = $"req-cancel:{r.Id}"; AutomationProperties.SetName(c, $"Cancel request to {r.Person.Name}");
            acts.Children.Add(c);
        }
        return acts;
    }


    private Button LinkButton()
    {
        var link = Btn("Send a friend link…", async (_, _) =>
        {
            try
            {
                var url = await _client.LinkAsync(_cts.Token);
                if (url is null) return;
                ClipboardSink.SetText(App.Services.Paths.Root, url); // the test sink in verification runs
                Say("Friend link copied: paste it to the person in Telegram. It works once and expires in 14 days.");
                Note("friend link copied");
            }
            catch (Exception ex) when (ex is FriendsException or HttpRequestException or System.Runtime.InteropServices.COMException) { Say(ex.Message, bad: true); }
        }, quiet: true, small: true);
        link.Tag = "friends-link";
        return link;
    }


    /// <summary>The username box (with its hint) and Find, side by side; Find never leaves the row.</summary>
    private DockPanel SearchForm()
    {
        var box = new TextBox
        {
            Text = _query, FontSize = (_compact ? 13.5 : 14.5) * _k, MinHeight = (_compact ? 32 : 36) * _k, Padding = new Thickness(10 * _k, 6 * _k, 10 * _k, 5 * _k), BorderThickness = new Thickness(1.5),
            VerticalContentAlignment = VerticalAlignment.Center, Tag = "friends-handle", FocusVisualStyle = null,
        };
        box.SetResourceReference(Control.BackgroundProperty, CardKey);
        box.SetResourceReference(Control.ForegroundProperty, TextKey);
        box.SetResourceReference(TextBoxBase.CaretBrushProperty, TextKey);
        box.SetResourceReference(TextBoxBase.SelectionBrushProperty, AccentKey);
        box.SetResourceReference(Control.BorderBrushProperty, LineKey);
        box.GotKeyboardFocus += (_, _) => box.SetResourceReference(Control.BorderBrushProperty, AccentKey);
        box.LostKeyboardFocus += (_, _) => box.SetResourceReference(Control.BorderBrushProperty, LineKey);
        box.TextChanged += (_, _) => _query = box.Text;
        AutomationProperties.SetName(box, "Username to find");
        var hint = Line("username", _compact ? 13.5 : 14.5, MutedKey);
        hint.IsHitTestVisible = false; hint.Margin = new Thickness(12 * _k, 0, 0, 0); hint.VerticalAlignment = VerticalAlignment.Center;
        hint.Opacity = 0.85;
        void Hint() => hint.Visibility = box.Text.Length == 0 && !box.IsKeyboardFocused ? Visibility.Visible : Visibility.Collapsed;
        box.TextChanged += (_, _) => Hint(); box.GotKeyboardFocus += (_, _) => Hint(); box.LostKeyboardFocus += (_, _) => Hint(); Hint();
        var boxHost = new Grid(); boxHost.Children.Add(box); boxHost.Children.Add(hint);
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; FindNow(); } };
        var findBtn = Btn("Find", (_, _) => FindNow(), small: true);
        findBtn.Tag = "friends-find";
        var form = new DockPanel { Margin = _compact ? new Thickness(0, 0, 0, 4) : new Thickness(0, 2, 0, 6 * _k) };
        DockPanel.SetDock(findBtn, Dock.Right); findBtn.Margin = new Thickness(8 * _k, 0, 0, 0);
        form.Children.Add(findBtn); form.Children.Add(boxHost);
        return form;
    }

    /// <summary>
    /// v1.60.2 the overlay's list: search (box + Find), your username and "Send a friend link" on one quiet line, then requests and
    /// friends. Nothing stretches: the panel is as tall as this content (the overlay caps it and the list scrolls).
    /// </summary>
    private void RenderCompactList(FriendsState s, string? focusTag)
    {
        _headButton.Visibility = Visibility.Collapsed;
        var kids = new List<UIElement> { SearchForm() };
        _found = new StackPanel();
        kids.Add(_found);
        var meLine = new DockPanel { Margin = new Thickness(0, 2, 0, 2), LastChildFill = true };
        var link = LinkButton();
        link.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(link, Dock.Right);
        meLine.Children.Add(link);
        var me = Line(s.Handle is { Length: > 0 } h ? "You · @" + h : "No username yet (Mini App › Account)", 12.5, MutedKey);
        me.VerticalAlignment = VerticalAlignment.Center; me.ToolTip = me.Text;
        meLine.Children.Add(me);
        kids.Add(meLine);
        _status = Line(_status.Text, 12.5, OkKey, wrap: true); _status.Margin = new Thickness(0, 2, 0, 0);
        _status.Visibility = _status.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        kids.Add(_status);
        if (s.Requests.Count > 0)
        {
            kids.Add(Section("Requests"));
            foreach (var r in s.Requests) kids.Add(Card(PersonRow(r.Person, RequestActions(r), r.Incoming ? "Wants to be friends" : "Request sent · waiting")));
        }
        kids.Add(Section(s.Friends.Count > 0 ? $"Friends · {s.Friends.Count}" : "Friends"));
        if (s.Friends.Count == 0) kids.Add(Para("No friends yet. Find someone by username, or send a friend link."));
        foreach (var f in s.Friends) kids.Add(FriendRow(f));
        Fill(focusTag, kids.ToArray());
    }


    private async void FindNow()
    {
        var handle = _query.Trim().TrimStart('@');
        if (handle.Length == 0) { Say("Type a username first.", bad: true); return; }
        _found.Children.Clear(); _found.Children.Add(Line("Looking…", 13, MutedKey));
        try
        {
            var (p, rel) = await _client.LookupAsync(handle, _cts.Token);
            _found.Children.Clear();
            if (p is null) { _found.Children.Add(Para($"No one has the username @{handle.ToLowerInvariant()}.")); Note("lookup: no match"); return; }
            UIElement act = rel == "none"
                ? Btn("Send request", async (_, _) => await Act(() => _client.RequestAsync(p.Handle!), r => r == "accepted" ? $"You and {p.Name} are friends." : $"Request sent to {p.Name}."), small: true)
                : Line(rel switch { "self" => "That's you", "friends" => "Already friends", "outgoing" => "Request sent", "incoming" => "They asked you: accept below", _ => "" }, 13, MutedKey);
            if (act is Button sb) sb.Tag = "friends-send";
            _found.Children.Add(Card(PersonRow(p, act)));
            Note($"lookup: a match ({rel})");
            if (act is Button send) Dispatcher.BeginInvoke(() => { PadNavigator.SetFocus(send); Reveal(send); }, DispatcherPriority.Loaded);
        }
        catch (Exception ex) when (ex is FriendsException or HttpRequestException or TaskCanceledException) { _found.Children.Clear(); _found.Children.Add(Para(ex.Message, bad: true)); }
    }

    // ------------------------------------------------------------------ a friend's profile

    private void OpenProfile(FriendPerson f)
    {
        _listMark = (f.Id, _scroll.VerticalOffset);
        _profileOf = f;
        _headButton.Content = Label(_compact ? "‹" : "Back to Friends");
        AutomationProperties.SetName(_headButton, "Back to Friends");
        if (_compact) _headButton.Visibility = Visibility.Visible;
        if (_addButton is not null) _addButton.Visibility = Visibility.Collapsed;
        _title.Text = _compact ? "Friends" : f.Name; // compact: the name is right below, once
        if (!_compact && _crumbText.Length > 0) _crumb.Text = $"{_crumbText} › Friends";
        var head = new Grid { Margin = new Thickness(0, 4 * _k, 0, 12 * _k) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.Children.Add(Face(f, (_compact ? 56 : 64) * _k));
        var who = new StackPanel { Margin = new Thickness(16 * _k, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        if (_compact) who.Children.Add(Line(f.Name, 20, TextKey, FontWeights.SemiBold));
        who.Children.Add(Line(f.HandleText is { Length: > 0 } ht ? ht : "No username", 14.5, MutedKey));
        SetColumn(who, 1); head.Children.Add(who);
        var info = new StackPanel();
        Fill("friends-head", head, info);
        _scroll.ScrollToVerticalOffset(0);
        _ = LoadProfile(f, info);
        Note($"profile opened for friend {f.Id}");
    }

    private void CloseProfile(string how)
    {
        var mark = _listMark;
        _profileOf = null;
        RenderList(mark is { } m ? $"friend:{m.Id}" : null);
        if (mark is { } mm)
            Dispatcher.BeginInvoke(() =>
            {
                _scroll.ScrollToVerticalOffset(mm.Offset);
                var b = PadNavigator.Collect(this, null).FirstOrDefault(c => Equals(c.Tag, $"friend:{mm.Id}"));
                if (b is not null) PadNavigator.SetFocus(b);
                Note($"back to the list ({how}): friend {mm.Id} focused, scroll {_scroll.VerticalOffset:0} (was {mm.Offset:0})");
            }, DispatcherPriority.Loaded);
    }

    private async Task LoadProfile(FriendPerson f, StackPanel into)
    {
        into.Children.Add(Line("Loading…", 13, MutedKey));
        try
        {
            var p = await _client.ProfileAsync(f.Id, _cts.Token);
            if (!ReferenceEquals(_profileOf, f)) return;
            into.Children.Clear();
            // what is running now: only when they share it and a game actually runs (no line otherwise)
            if (p.StatusShared)
                foreach (var t in p.Live.Take(2))
                {
                    var row = new Grid();
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    var cover = CoverBox(t, 54 * _k, 76 * _k) ?? new Border { Width = 0 };
                    row.Children.Add(cover);
                    var txt = new StackPanel { Margin = new Thickness(16 * _k, 0, 8 * _k, 0), VerticalAlignment = VerticalAlignment.Center };
                    txt.Children.Add(Line(t.Shelf == "games" ? "Playing now" : "Reading now", 12.5, OkKey, FontWeights.SemiBold));
                    txt.Children.Add(Line(t.Title, 17, TextKey, FontWeights.SemiBold));
                    txt.Children.Add(Line(t.VnId is not null || t.GameId is not null ? "Details" : "No catalog page", 12.5, MutedKey));
                    SetColumn(txt, 1); row.Children.Add(txt);
                    var chev = Line("›", 20, MutedKey); chev.VerticalAlignment = VerticalAlignment.Center;
                    SetColumn(chev, 2); row.Children.Add(chev);
                    var card = new Button { Content = row, Style = RowStyle, Tag = $"friend-live:{t.VnId ?? t.GameId ?? t.Title}", Padding = new Thickness(12 * _k, 10 * _k, 14 * _k, 10 * _k), Margin = new Thickness(0, 0, 0, 12 * _k) };
                    AutomationProperties.SetName(card, $"{(t.Shelf == "games" ? "Playing" : "Reading")} now: {t.Title}. Details");
                    var title = t; var tag = (string)card.Tag;
                    card.IsEnabled = t.VnId is not null || t.GameId is not null;
                    card.Click += (_, _) =>
                    {
                        Note($"profile: Details of '{title.Title}' ({title.VnId ?? title.GameId})");
                        OpenTitle?.Invoke(title, () => Dispatcher.BeginInvoke(() => { if (ReferenceEquals(_profileOf, f)) { FocusInitial(tag); Note($"back on {f.Id}'s profile from Details"); } }, DispatcherPriority.Loaded));
                    };
                    into.Children.Add(card);
                }
            // statistics: two compact groups, or one short private line
            UIElement stats;
            if (!p.StatsShared) stats = Line($"{p.Person.Name} keeps their statistics private.", 14, MutedKey, wrap: true);
            else if (!p.Synced) stats = Line("No statistics yet.", 14, MutedKey);
            else
            {
                var groups = new UniformGrid { Columns = _compact ? 1 : 2 };
                foreach (var (label, st) in new[] { ("VN Library", p.Vn), ("Game Shelf", p.Games) }) groups.Children.Add(StatGroup(label, st));
                stats = groups;
            }
            var statsTarget = new Button { Content = stats, Style = RowStyle, Tag = "profile-info", HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(14 * _k, 10 * _k, 14 * _k, 10 * _k), Cursor = Cursors.Arrow };
            AutomationProperties.SetName(statsTarget, p.StatsShared ? $"{p.Person.Name}'s statistics" : $"{p.Person.Name} keeps their statistics private");
            into.Children.Add(statsTarget);
            Note($"profile shown ({(p.StatsShared ? "stats" : "private")}, {p.Live.Count} live)");
            if (PadNavigator.FocusOf(this) is FrameworkElement ff && IsAncestorOf(ff) && ff.Tag is "friends-head" && into.Children.OfType<Button>().FirstOrDefault(b => b.IsEnabled) is { } first)
                Dispatcher.BeginInvoke(() => PadNavigator.SetFocus(first), DispatcherPriority.Loaded);
        }
        catch (Exception ex) when (ex is FriendsException or HttpRequestException or TaskCanceledException)
        {
            if (!ReferenceEquals(_profileOf, f)) return;
            into.Children.Clear(); into.Children.Add(Line(ex.Message, 14, MutedKey, wrap: true));
        }
    }

    /// <summary>v1.61 one shelf's numbers: titles, finished, played (or "Nothing yet").</summary>
    private UIElement StatGroup(string label, ShelfStats? st)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 2 * _k, 18 * _k, 2 * _k) };
        sp.Children.Add(Line(label.ToUpperInvariant(), 11.5, FaintKey, FontWeights.SemiBold));
        if (st is not { Titles: > 0 } x) { sp.Children.Add(Line("Nothing yet", 14, MutedKey)); return sp; }
        var nums = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4 * _k, 0, 0) };
        foreach (var (n, k) in new[] { (x.Titles.ToString("N0"), "titles"), (x.Finished.ToString("N0"), "finished"), (x.PlayText, "played") })
        {
            var cell = new StackPanel { Margin = new Thickness(0, 0, 22 * _k, 0) };
            cell.Children.Add(Line(n, 19, TextKey, FontWeights.SemiBold));
            cell.Children.Add(Line(k, 12, MutedKey));
            nums.Children.Add(cell);
        }
        sp.Children.Add(nums);
        return sp;
    }

    private async Task Act(Func<Task<string>> call, Func<string, string> done)
    {
        string? keep = PadNavigator.FocusOf(this) is FrameworkElement fe && IsAncestorOf(fe) ? fe.Tag as string : null;
        // v1.61 the row being answered goes away: the next request (or the one before), else the first friend, else Add friend
        if (keep is { } k && (k.StartsWith("req-", StringComparison.Ordinal) || k.StartsWith("link-cancel:", StringComparison.Ordinal)))
        {
            var rows = PadNavigator.Collect(this, null).Select(c => c.Tag as string).Where(t => t is not null && (t.StartsWith("req-accept:", StringComparison.Ordinal) || t.StartsWith("req-cancel:", StringComparison.Ordinal) || t.StartsWith("link-cancel:", StringComparison.Ordinal))).ToList();
            string mine = k.StartsWith("req-decline:", StringComparison.Ordinal) ? "req-accept:" + k["req-decline:".Length..] : k;
            int at = rows.IndexOf(mine);
            keep = at >= 0 && at + 1 < rows.Count ? rows[at + 1] : at > 0 ? rows[at - 1] : null;
            _fallbackFocus = true;
        }
        try { var r = await call(); _found.Children.Clear(); await LoadAsync(done(r), keep); }
        catch (Exception ex) when (ex is FriendsException or HttpRequestException or TaskCanceledException) { Say(ex.Message, bad: true); }
        finally { _fallbackFocus = false; }
    }
    private bool _fallbackFocus;

    private void Say(string text, bool bad = false) { _status.Text = text; _status.Visibility = Visibility.Visible; _status.SetResourceReference(TextBlock.ForegroundProperty, bad ? WarnKey : OkKey); }

    // ------------------------------------------------------------------ pieces

    private TextBlock Line(string text, double size, string brush, FontWeight? weight = null, bool wrap = false)
    {
        var t = new TextBlock { Text = text, FontSize = size * _k, FontWeight = weight ?? FontWeights.Normal, TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis };
        t.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return t;
    }

    private TextBlock Para(string text, bool bad = false) { var t = Line(text, 14, bad ? WarnKey : MutedKey, wrap: true); t.Margin = new Thickness(0, 4 * _k, 0, 4 * _k); return t; }
    private TextBlock Section(string text) { var t = Line(text.ToUpperInvariant(), _compact ? 11.5 : 12, FaintKey, FontWeights.SemiBold); t.Margin = _compact ? new Thickness(2, 12, 0, 3) : new Thickness(2, 16 * _k, 0, 6 * _k); return t; }
    private TextBlock Label(string text) => Line(text, 14, TextKey, FontWeights.SemiBold);

    private Border Card(UIElement child)
    {
        var b = new Border { CornerRadius = new CornerRadius(12 * _k), BorderThickness = new Thickness(1), Padding = new Thickness(14 * _k, 8 * _k, 10 * _k, 8 * _k), Margin = new Thickness(0, 4 * _k, 0, 4 * _k), Child = child };
        b.SetResourceReference(Border.BackgroundProperty, CardKey);
        b.SetResourceReference(Border.BorderBrushProperty, LineKey);
        return b;
    }

    private UIElement PersonRow(FriendPerson p, UIElement? right, string? sub = null)
    {
        var g = new Grid { Margin = _compact ? new Thickness(0, 5, 0, 5) : new Thickness(0, 6 * _k, 0, 6 * _k) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(Face(p, (_compact ? 36 : 42) * _k));
        var who = new StackPanel { Margin = new Thickness((_compact ? 10 : 12) * _k, 0, 8 * _k, 0), VerticalAlignment = VerticalAlignment.Center };
        var name = Line(p.Name, _compact ? 14.5 : 15, TextKey, FontWeights.SemiBold);
        name.ToolTip = p.Name; // a long name is cut with "…"; the whole name is one hover away
        who.Children.Add(name);
        if ((sub ?? p.HandleText) is { Length: > 0 } line) who.Children.Add(Line(line, 12.5, MutedKey));
        SetColumn(who, 1); g.Children.Add(who);
        if (right is not null) { if (right is FrameworkElement fe) fe.VerticalAlignment = VerticalAlignment.Center; SetColumn(right, 2); g.Children.Add(right); }
        return g;
    }

    /// <summary>The photo, or initials on a colour of the person's own (the Mini App's look).</summary>
    private Grid Face(FriendPerson p, double size)
    {
        int hue = 0; foreach (var ch in p.Name) hue = (hue * 31 + ch) % 360;
        var g = new Grid { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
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
        ImageSource? img;
        bool cached;
        lock (PhotoCache) cached = PhotoCache.TryGetValue(url, out img);
        if (!cached)
        {
            byte[]? data = null;
            try
            {
                if (url.StartsWith('/')) { using var a = _api(); if (a is not null) data = await a.GetBytesAsync(url, 400_000, _cts.Token); }
                else { using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) }; data = await http.GetByteArrayAsync(url, _cts.Token); if (data.Length > 400_000) data = null; }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException) { data = null; }
            img = null;
            if (data is not null)
            {
                try
                {
                    var bi = new BitmapImage();
                    bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.DecodePixelWidth = 128; bi.StreamSource = new MemoryStream(data); bi.EndInit(); bi.Freeze();
                    img = bi;
                }
                catch (Exception ex) when (ex is NotSupportedException or IOException or ArgumentException) { img = null; } // an SVG userpic: initials stay
            }
            lock (PhotoCache) { if (PhotoCache.Count > 200) PhotoCache.Clear(); PhotoCache[url] = img; }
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

    private Style? _rowStyle, _btnStyle, _quietStyle, _iconStyle;

    /// <summary>A whole-row button (a friend, the profile block): card surface, light text, the white focus ring of the launcher.</summary>
    private Style RowStyle => _rowStyle ??= MakeStyle(CardKey, TextKey, stretch: true);
    private Style BtnStyle => _btnStyle ??= MakeStyle(ButtonKey, TextKey, stretch: false);
    private Style QuietStyle => _quietStyle ??= MakeStyle(null, MutedKey, stretch: false);
    private Style IconStyle => _iconStyle ??= MakeStyle(ButtonKey, TextKey, stretch: false, radius: 17);

    /// <summary>
    /// v1.60.2 compact (the overlay): the focus ring is drawn inside the control's own bounds (2.5 px over its edge), so no scroll
    /// viewport or panel edge can cut it; the launcher's large layout keeps its outer ring.
    /// </summary>
    private Style MakeStyle(string? backgroundKey, string foregroundKey, bool stretch, double? radius = null)
    {
        double r = radius ?? (_compact ? 10 : 12 * _k);
        var t = new ControlTemplate(typeof(Button));
        var root = new FrameworkElementFactory(typeof(Grid));
        var bd = new FrameworkElementFactory(typeof(Border), "bd");
        bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(r));
        bd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        bd.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
        bd.SetValue(Border.BorderThicknessProperty, new Thickness(1.2));
        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, new TemplateBindingExtension(Control.HorizontalContentAlignmentProperty));
        cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        bd.AppendChild(cp);
        root.AppendChild(bd);
        var ring = new FrameworkElementFactory(typeof(Border), "ring");
        ring.SetValue(Border.CornerRadiusProperty, new CornerRadius(r)); // v1.61.1 inset in both layouts
        ring.SetValue(Border.BorderThicknessProperty, new Thickness(_compact ? 2.5 : 3));
        ring.SetValue(Border.BorderBrushProperty, Brushes.White);
        ring.SetValue(MarginProperty, new Thickness(0));
        ring.SetValue(OpacityProperty, 0.0);
        ring.SetValue(IsHitTestVisibleProperty, false);
        root.AppendChild(ring);
        t.VisualTree = root;
        var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension(HoverLineKey), "bd"));
        var pressed = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
        pressed.Setters.Add(new Setter(OpacityProperty, 0.85, "bd"));
        var focus = new Trigger { Property = IsKeyboardFocusedProperty, Value = true };
        focus.Setters.Add(new Setter(OpacityProperty, 1.0, "ring"));
        var disabled = new Trigger { Property = IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(OpacityProperty, 0.45));
        t.Triggers.Add(hover); t.Triggers.Add(pressed); t.Triggers.Add(focus); t.Triggers.Add(disabled);
        var st = new Style(typeof(Button));
        st.Setters.Add(new Setter(Control.TemplateProperty, t));
        st.Setters.Add(new Setter(FocusVisualStyleProperty, null));
        // the fix for the v1.60 dark names: every state keeps the theme's light text (never the system control text colour)
        st.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension(foregroundKey)));
        st.Setters.Add(backgroundKey is null ? new Setter(Control.BackgroundProperty, Brushes.Transparent) : new Setter(Control.BackgroundProperty, new DynamicResourceExtension(backgroundKey)));
        st.Setters.Add(new Setter(Control.BorderBrushProperty, backgroundKey is null ? Brushes.Transparent : new DynamicResourceExtension(LineKey)));
        st.Setters.Add(new Setter(CursorProperty, Cursors.Hand));
        st.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, stretch ? HorizontalAlignment.Stretch : HorizontalAlignment.Center));
        return st;
    }

    /// <summary>v1.60.2 a round icon button (the overlay's Close: Segoe Fluent / MDL2 glyph), named for screen readers and tests.</summary>
    private Button IconBtn(string glyph, string name, RoutedEventHandler click)
    {
        var label = new TextBlock { Text = glyph, FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets") };
        label.SetResourceReference(TextBlock.ForegroundProperty, TextKey);
        var b = new Button { Content = label, Style = IconStyle, Width = 34, Height = 34, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        b.Click += click;
        AutomationProperties.SetName(b, name);
        return b;
    }

    private Button Btn(string text, RoutedEventHandler click, bool quiet = false, bool small = false)
    {
        var label = Line(text, small ? 13.5 : 14.5, quiet ? MutedKey : TextKey, FontWeights.SemiBold);
        var b = new Button
        {
            Content = label, Style = quiet ? QuietStyle : BtnStyle,
            Padding = new Thickness((small ? 12 : 16) * _k, (small ? 5 : 8) * _k, (small ? 12 : 16) * _k, (small ? 6 : 9) * _k),
            Margin = new Thickness(6 * _k, 0, 0, 0),
        };
        b.Click += click;
        AutomationProperties.SetName(b, text);
        return b;
    }

    private void Fill(string? focusTag, params UIElement[] kids)
    {
        int ver = ++_renderVer;
        var focus = PadNavigator.FocusOf(this) as FrameworkElement; // keyboard focus, or the window's logical focus when it isn't active
        bool focusInside = focus is not null && IsAncestorOf(focus);
        var keep = focusTag ?? (focusInside && !ReferenceEquals(focus, _headButton) && !ReferenceEquals(focus, _closeX) ? focus!.Tag as string : null); // v1.60.2 Close isn't a place to keep (it only had focus while loading)
        bool hadFocus = focusInside || focusTag is not null;
        _body.Children.Clear();
        foreach (var k in kids) _body.Children.Add(k);
        // keep focus on the same control after a redraw (controller users), else the first useful one
        Dispatcher.BeginInvoke(() =>
        {
            if (ver != _renderVer || !(hadFocus || WantsInitialFocus)) return; // the user is elsewhere: don't pull focus
            FocusInitial(keep);
            // the first real content (not "Loading…") ends the initial-focus wish
            if (_state is not null || _body.Children.OfType<Button>().Any()) WantsInitialFocus = false;
        }, DispatcherPriority.Loaded);
    }

    /// <summary>Set by the host before <see cref="Start"/>: the first content takes focus even though focus is elsewhere.</summary>
    public bool WantsInitialFocus { get; set; } = true;
}
