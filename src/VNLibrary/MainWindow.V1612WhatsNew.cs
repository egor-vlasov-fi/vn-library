using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Input;
using VNLibrary.Services;

namespace VNLibrary;

/// <summary>
/// v1.61.2 What's New: the first launch of a newly installed version shows a compact modal over the mildly dimmed app (the slate-blue
/// mockup): "What's new", the real version, the release summary rendered from Markdown (headings, bold, lists, links, paragraphs),
/// an optional Full release notes link (the GitHub release of this version, when an update source is set) and one Continue button.
/// <list type="bullet">
/// <item>The summary ships inside the build (Assets/WhatsNew.md, embedded): it works offline and Settings › About & updates › What's new
/// in this version reopens the same text.</item>
/// <item>Shown once the app takes input (after TV Mode's entrance, the welcome screen and any startup dialog); Continue has focus;
/// A / Enter / a click on Continue, B / Esc and the × close it; Up / Down (or the wheel / right stick) scroll long notes. Focus goes back
/// to where it was.</item>
/// <item>Acknowledged per installed version in this profile (whatsNewSeen): an ordinary launch of the same version shows nothing; a brand
/// new profile (nothing in the library yet) is marked seen without a modal.</item>
/// </list>
/// </summary>
public partial class MainWindow
{
    private Grid? _wnRoot;
    private Border? _wnCard;
    private ScrollViewer? _wnScroll;
    private Controls.MarkdownView? _wnBody;
    private TextBlock? _wnVersion;
    private Button? _wnContinue, _wnFull, _wnClose;
    private FrameworkElement? _wnReturn;
    private DispatcherTimer? _wnWait;
    private string _wnHow = "";

    private bool WhatsNewOpen => _wnRoot is { Visibility: Visibility.Visible };

    private static string WhatsNewVersion => UpdateService.InstalledText;

    /// <summary>The bundled notes (a debug file can stand in for a long text).</summary>
    private static string WhatsNewText()
    {
        if (Environment.GetEnvironmentVariable("VNLIBRARY_DEBUG_WHATSNEW_FILE") is { Length: > 0 } f && File.Exists(f)) return File.ReadAllText(f);
        using var s = typeof(MainWindow).Assembly.GetManifestResourceStream("VNLibrary.WhatsNew.md");
        return s is null ? "" : new StreamReader(s).ReadToEnd();
    }

    /// <summary>The update source's Releases page (a Preview may never get a public release of its own, so not a tag that could be missing).</summary>
    private static string? WhatsNewUrl => UpdateService.Feed is { Repo: { Length: > 0 } r } ? $"https://github.com/{r}/releases" : null;

    /// <summary>At startup: decides whether this launch is the first of a newly installed version, and waits until the app takes input.</summary>
    private void QueueWhatsNew()
    {
        string seen = S.Settings.WhatsNewSeen ?? "";
        bool force = Environment.GetEnvironmentVariable("VNLIBRARY_DEBUG_WHATSNEW_FORCE") == "1";
        if (!force && seen == WhatsNewVersion) { Log.Info($"What's new: {WhatsNewVersion} already seen in this profile"); return; }
        bool freshProfile = seen.Length == 0 && _vm.Entries.Count == 0 && _shelfGames.Count == 0 && _shelfVn.Count == 0;
        if (!force && freshProfile) { S.Settings.WhatsNewSeen = WhatsNewVersion; S.SaveSettings(); Log.Info($"What's new: new profile, {WhatsNewVersion} marked seen without the modal"); return; }
        var started = DateTime.UtcNow;
        _wnWait = new DispatcherTimer(TimeSpan.FromMilliseconds(400), DispatcherPriority.ApplicationIdle, (_, _) =>
        {
            bool busy = !IsLoaded || _tvTransition || TvWelcomeOpen || TvSheetOpen || OskOpen || IdleShowing || _wallOnly || _arbiter is not null || OwnedWindows.OfType<Window>().Any(w => w.IsVisible);
            if (busy && DateTime.UtcNow - started < TimeSpan.FromMinutes(10)) return;
            _wnWait!.Stop();
            if (!busy) ShowWhatsNew($"first launch of {WhatsNewVersion} (seen before: {(seen.Length == 0 ? "none" : seen)})");
        }, Dispatcher);
        _wnWait.Start();
    }

    private void EnsureWhatsNew()
    {
        if (_wnRoot is not null) return;
        _wnRoot = new Grid { Visibility = Visibility.Collapsed, Background = new SolidColorBrush(Color.FromArgb(0x7A, 0x06, 0x0A, 0x14)) };
        Grid.SetRowSpan(_wnRoot, 9); Grid.SetColumnSpan(_wnRoot, 9);
        Panel.SetZIndex(_wnRoot, 8500); // over the app and its sheets, under the idle screen
        AutomationProperties.SetName(_wnRoot, "What's new");
        _wnRoot.MouseLeftButtonDown += (_, e) => e.Handled = true; // the dimmed app is not clickable through it
        var text = Brush(0xFF, 0xE8, 0xEC, 0xF4);
        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var title = new TextBlock { Text = "What's new", FontFamily = (FontFamily)FindResource("SerifDisplayFont"), FontWeight = FontWeights.SemiBold, FontSize = 52, Foreground = Brush(0xFF, 0xF6, 0xF7, 0xFA) };
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level1);
        head.Children.Add(title);
        _wnClose = new Button { Style = (Style)FindResource("TvQuietButton"), Width = 54, Height = 54, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Top, Tag = "wnclose",
            Content = new TextBlock { Style = (Style)FindResource("Icon"), Text = "", FontSize = 22, Foreground = text } };
        AutomationProperties.SetName(_wnClose, "Close What's new");
        _wnClose.Click += (_, _) => CloseWhatsNew("×");
        Grid.SetColumn(_wnClose, 1); head.Children.Add(_wnClose);
        _wnVersion = new TextBlock { FontSize = 26, Margin = new Thickness(2, 0, 0, 18), Foreground = Brush(0xFF, 0x9C, 0xB8, 0xE0) };
        _wnBody = new Controls.MarkdownView { BaseSize = 23, TextBrush = text, HeadingBrush = Brush(0xFF, 0xF6, 0xF7, 0xFA), LinkBrush = Brush(0xFF, 0x9C, 0xC8, 0xF0) };
        _wnBody.LinkClicked += u => OpenExternal(u, "release notes link");
        _wnScroll = new ScrollViewer { Content = _wnBody, MaxHeight = 560, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Padding = new Thickness(2, 0, 14, 0) };
        AutomationProperties.SetName(_wnScroll, "Release notes");
        var foot = new Grid { Margin = new Thickness(0, 26, 0, 0) };
        foot.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        foot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _wnFull = new Button { Style = (Style)FindResource("TvQuietButton"), Height = 56, Padding = new Thickness(14, 0, 14, 0), HorizontalAlignment = HorizontalAlignment.Left, Tag = "wnfull",
            Content = new TextBlock { Text = "Full release notes", FontSize = 22, TextDecorations = TextDecorations.Underline, Foreground = text } };
        AutomationProperties.SetName(_wnFull, "Full release notes (opens the browser)");
        _wnFull.Click += (_, _) => { if (WhatsNewUrl is { } u) { OpenExternal(u, "full release notes"); Log.Info($"What's new: Full release notes ({u})"); } };
        foot.Children.Add(_wnFull);
        _wnContinue = new Button { Style = (Style)FindResource("TvButton"), Height = 60, MinWidth = 196, Padding = new Thickness(34, 0, 34, 0), Tag = "wncontinue", FontSize = 24, FontWeight = FontWeights.SemiBold,
            Content = "Continue", BorderBrush = Brush(0xFF, 0x8F, 0xD4, 0xE8), BorderThickness = new Thickness(2) };
        AutomationProperties.SetName(_wnContinue, "Continue");
        _wnContinue.Click += (_, _) => CloseWhatsNew("Continue");
        Grid.SetColumn(_wnContinue, 1); foot.Children.Add(_wnContinue);
        var stack = new StackPanel();
        stack.Children.Add(head); stack.Children.Add(_wnVersion); stack.Children.Add(_wnScroll); stack.Children.Add(foot);
        _wnCard = new Border
        {
            Child = stack, Width = 820, Padding = new Thickness(46, 34, 40, 34), CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(1.5),
            Background = Brush(0xF2, 0x1C, 0x26, 0x38), BorderBrush = Brush(0x66, 0x9C, 0xB4, 0xD8), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 40, ShadowDepth = 8, Opacity = 0.5, Color = Colors.Black },
        };
        AutomationProperties.SetName(_wnCard, "What's new dialog");
        _wnRoot.Children.Add(_wnCard);
        RootGrid.Children.Add(_wnRoot);
    }

    private static SolidColorBrush Brush(byte a, byte r, byte g, byte b) { var s = new SolidColorBrush(Color.FromArgb(a, r, g, b)); s.Freeze(); return s; }

    /// <summary>Shows the notes of the installed version (startup, or Settings › About & updates).</summary>
    private void ShowWhatsNew(string how)
    {
        EnsureWhatsNew();
        if (WhatsNewOpen) return;
        _wnHow = how;
        _wnReturn = PadNavigator.FocusOf(this) as FrameworkElement;
        _wnVersion!.Text = $"VN Library {WhatsNewVersion}{(UpdateService.Preview ? " Preview" : "")}";
        _wnBody!.Render(WhatsNewText());
        _wnFull!.Visibility = WhatsNewUrl is null ? Visibility.Collapsed : Visibility.Visible;
        double k = _tv && TvScale.ScaleX > 0 ? TvScale.ScaleX : 1;
        _wnCard!.LayoutTransform = new ScaleTransform(k, k);
        _wnScroll!.MaxHeight = Math.Max(240, (ActualHeight / k) - 420);
        _wnScroll.ScrollToTop();
        _wnRoot!.Visibility = Visibility.Visible;
        _wnRoot.UpdateLayout();
        PadNavigator.SetFocus(_wnContinue!);
        Log.Info($"What's new: shown ({how}); {WhatsNewVersion}, {_wnBody.Children.Count} block(s), notes {(_wnScroll.ScrollableHeight > 0 ? $"scroll ({_wnScroll.ScrollableHeight:0} more)" : "fit")}; focus {PadNavigator.DescribeFocus(this)}");
        if (_tv) QueueTvHints();
    }

    private void CloseWhatsNew(string how)
    {
        if (!WhatsNewOpen) return;
        _wnRoot!.Visibility = Visibility.Collapsed;
        if (S.Settings.WhatsNewSeen != WhatsNewVersion) { S.Settings.WhatsNewSeen = WhatsNewVersion; S.SaveSettings(); }
        if (_wnReturn is { IsVisible: true } r) PadNavigator.SetFocus(r);
        else if (_tv) EnsureTvFocus();
        Log.Info($"What's new: closed ({how}); {WhatsNewVersion} acknowledged in this profile; focus {PadNavigator.DescribeFocus(this)}");
        if (_tv) QueueTvHints();
    }

    private Button[] WhatsNewButtons => new[] { _wnFull!, _wnContinue! }.Where(b => b.Visibility == Visibility.Visible).ToArray();

    private bool WhatsNewPad(NavCommand cmd)
    {
        if (!WhatsNewOpen) return false;
        var f = PadNavigator.FocusOf(this) as FrameworkElement;
        var btns = WhatsNewButtons.Append(_wnClose!).ToList();
        int at = f is null ? -1 : btns.FindIndex(b => ReferenceEquals(b, f));
        switch (cmd)
        {
            case NavCommand.Left: if (at > 0) PadNavigator.SetFocus(btns[at - 1]); else if (at < 0) PadNavigator.SetFocus(_wnContinue!); break;
            case NavCommand.Right: if (at >= 0 && at < btns.Count - 1) PadNavigator.SetFocus(btns[at + 1]); else if (at < 0) PadNavigator.SetFocus(_wnContinue!); break;
            case NavCommand.Up or NavCommand.Down:
                _wnScroll!.ScrollToVerticalOffset(_wnScroll.VerticalOffset + (cmd == NavCommand.Down ? 90 : -90));
                if (DebugHooks) Dispatcher.BeginInvoke(() => Log.Info($"What's new: notes at {_wnScroll.VerticalOffset:0} of {_wnScroll.ScrollableHeight:0}"), DispatcherPriority.Loaded);
                break;
            case NavCommand.Accept: if (f is Button b && btns.Contains(b)) b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, b)); else CloseWhatsNew("A"); break;
            case NavCommand.Back: CloseWhatsNew("B"); break;
        }
        return true; // nothing reaches the app behind it
    }

    private bool WhatsNewKey(KeyEventArgs e)
    {
        if (!WhatsNewOpen) return false;
        NavCommand? c = e.Key switch
        {
            Key.Escape => NavCommand.Back, Key.Enter or Key.Space => NavCommand.Accept, Key.Left => NavCommand.Left, Key.Right => NavCommand.Right,
            Key.Up => NavCommand.Up, Key.Down => NavCommand.Down, Key.Tab => (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? NavCommand.Left : NavCommand.Right, _ => null,
        };
        if (e.Key is Key.PageDown or Key.PageUp) { _wnScroll!.ScrollToVerticalOffset(_wnScroll.VerticalOffset + (e.Key == Key.PageDown ? 400 : -400)); e.Handled = true; return true; }
        if (c is { } cmd) { WhatsNewPad(cmd); e.Handled = true; return true; }
        return false;
    }
}
