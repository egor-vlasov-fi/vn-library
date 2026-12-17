using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using VNLibrary.Core;
using VNLibrary.Core.Input;
using VNLibrary.Core.Steam;
using VNLibrary.Services;
using VNLibrary.ViewModels;

namespace VNLibrary;

/// <summary>
/// v1.59 Trailer &amp; news (Details › the Steam button): the trailer as a picture with its name (and "From the full game" for a demo),
/// then the Steam news as a compact list of titles and dates, then Open in Steam. The trailer plays in the launcher: a small page in
/// WebView2 plays Steam's own HLS stream (fMP4 segments) with Media Source Extensions, and the controls are the launcher's own buttons
/// under the picture (Play / Pause, −10 s / +10 s, a timeline that seeks, Fullscreen, Watch on Steam, Close), reachable with the
/// controller and the mouse. Nothing plays until Play is pressed; leaving stops it (the page is disposed). B / Esc closes the player
/// or the news reader and brings back Trailer &amp; news with the same row focused. When the stream can't play here, the player says so and
/// Watch on Steam opens the store page. News open in a reader (headings, text, pictures from Steam's image hosts, link lines), with Open
/// in Steam for the full post.
/// </summary>
public partial class MainWindow
{
    private Grid? _media;
    private Border? _mediaHost;
    private FrameworkElement? _mHeader, _mControls;
    private TextBlock? _mTitle, _mSub, _mTime, _mStatus;
    private StackPanel? _mBar;
    private Button? _mPlay, _mBack10, _mFwd10, _mFull, _mSteam, _mClose, _mTimeline;
    private Button? _mVolDown, _mVolUp, _mMute; // v1.60
    private DispatcherTimer? _mIdle;             // v1.60 hides the pointer over the launcher's part of the player while it plays
    private Border? _mActionArea;                // v1.60 the reader's / page's action surface
    private bool _mPointerHidden;
    private Border? _mTrack, _mFill;
    private WebView2? _mView;
    private ScrollViewer? _mNewsScroll;
    /// <summary>v1.62 Trailer &amp; news kept whole (its scroll position, decoded preview, rows) while the trailer or an article is in front of
    /// it, so B shows it again in the same frame the child goes (1.60–1.61.3 rebuilt it one dispatcher pass after hiding the overlay,
    /// and the Details page under it was presented for a frame or two: the white flash over Sakura no Uta's bright screenshot).</summary>
    private HubStash? _hubStash;
    private sealed record HubStash(ScrollViewer Scroll, List<List<Button>> Rows, string Title, string Sub, string Opener);
    /// <summary>v1.62 the overlay's two slots: the page / article / message (under) and the trailer's WebView2 (over, an HWND).</summary>
    private Border? _mContent, _mVideo;
    /// <summary>v1.62 the trailer went fullscreen straight from Trailer &amp; news (Play fullscreen): B returns there in one press.</summary>
    private bool _mFullFromHub;
    private string _mediaKind = "";
    private SteamStoreTrailer? _mTrailer;
    private SteamStoreNews? _mNews;
    private int _mStorePage;
    private double _mNow, _mDur;
    private bool _mPaused = true, _mFullscreen, _mFailed, _mLoggedPlaying, _mLoggedReady;
    private string? _mQuality;
    private static string? _playerHtml;

    private bool MediaOpen => _media is { Visibility: Visibility.Visible };

    // ---------- Trailer & news (the sheet) ----------

    private static string Short(string x, int n) => x.Length <= n ? x : x[..(n - 1)].TrimEnd() + "…";

    // ---------- the overlay ----------

    private Button MediaButton(string text, string tag, Action run, bool accent = false)
    {
        var b = new Button { Style = (Style)FindResource(accent ? "TvAccentButton" : "TvButton"), Tag = tag, Height = 56, FontSize = 21, Padding = new Thickness(22, 0, 22, 0), Margin = new Thickness(0, 0, 12, 0), Content = text };
        AutomationProperties.SetName(b, text);
        b.Click += (_, _) => run();
        return b;
    }

    private void EnsureMedia()
    {
        if (_media is not null) return;
        _media = new Grid { Visibility = Visibility.Collapsed };
        _media.SetResourceReference(Panel.BackgroundProperty, "T_FF120C0E"); // v1.63 the shared page colour (Muted: dusk slate), was a fixed near-black
        AutomationProperties.SetName(_media, "Trailer and news");
        _media.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _media.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _media.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _mTitle = new TextBlock { FontSize = 30, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        _mTitle.SetResourceReference(TextBlock.ForegroundProperty, "T_FFF8F1EC");
        _mSub = new TextBlock { FontSize = 19, Margin = new Thickness(0, 6, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        _mSub.SetResourceReference(TextBlock.ForegroundProperty, "T_FFEADFD9");
        var head = new StackPanel { Margin = new Thickness(48, 26, 48, 16), Children = { _mTitle, _mSub }, LayoutTransform = TvScale };
        _mHeader = head;
        _media.Children.Add(head);
        _mContent = new Border { Background = Brushes.Black };
        _mVideo = new Border();
        _mediaHost = new Border { Margin = new Thickness(0), Child = new Grid { Children = { _mContent, _mVideo } } };
        Grid.SetRow(_mediaHost, 1);
        _media.Children.Add(_mediaHost);
        // the timeline (a focusable button: Left / Right seek while it has focus; a click seeks to that point)
        _mTrack = new Border { Height = 10, CornerRadius = new CornerRadius(5), Background = new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF)), VerticalAlignment = VerticalAlignment.Center };
        _mFill = new Border { Height = 10, CornerRadius = new CornerRadius(5), HorizontalAlignment = HorizontalAlignment.Left, Width = 0, VerticalAlignment = VerticalAlignment.Center };
        _mFill.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
        var trackGrid = new Grid { Width = 1100, Height = 30, Children = { _mTrack, _mFill } };
        _mTimeline = new Button { Style = (Style)FindResource("TvQuietButton"), Tag = "mtimeline", Content = trackGrid, Height = 48, Padding = new Thickness(18, 0, 18, 0), Margin = new Thickness(0, 0, 18, 0) };
        AutomationProperties.SetName(_mTimeline, "Timeline");
        AutomationProperties.SetHelpText(_mTimeline, "Left / Right: 5 seconds back / ahead");
        _mTimeline.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (_mDur <= 0 || _mTrack.ActualWidth <= 0) return;
            double frac = Math.Clamp(e.GetPosition(_mTrack).X / _mTrack.ActualWidth, 0, 1);
            PlayerSeekTo(frac * _mDur, "timeline click");
            PadNavigator.SetFocus(_mTimeline);
            e.Handled = true;
        };
        _mTime = new TextBlock { FontSize = 21, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, MinWidth = 210 };
        var timeRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 12), Children = { _mTimeline, _mTime } };
        _mPlay = MediaButton("Pause", "mplay", () => PlayerToggle("button"), accent: true);
        _mBack10 = MediaButton("−10 s", "mback", () => PlayerSeek(-10, "button"));
        _mFwd10 = MediaButton("+10 s", "mfwd", () => PlayerSeek(10, "button"));
        _mFull = MediaButton("Fullscreen", "mfull", () => SetMediaFullscreen(!_mFullscreen, "button"));
        _mSteam = MediaButton("Watch on Steam", "msteam", MediaOpenOnSteam);
        _mClose = MediaButton("Close", "mclose", () => CloseMedia("Close button"));
        AutomationProperties.SetName(_mBack10, "Back 10 seconds"); AutomationProperties.SetName(_mFwd10, "Ahead 10 seconds");
        // v1.60 the player's own volume and mute (kept in VN Library's settings; Windows volume is never touched)
        _mVolDown = MediaButton("Vol −", "mvoldown", () => PlayerVolume(-0.1, "button"));
        _mVolUp = MediaButton("Vol +", "mvolup", () => PlayerVolume(0.1, "button"));
        _mMute = MediaButton("Mute", "mmute", () => PlayerMute(!S.Settings.TrailerMuted, "button"));
        AutomationProperties.SetName(_mVolDown, "Volume down"); AutomationProperties.SetName(_mVolUp, "Volume up");
        _mBar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Children = { _mPlay, _mBack10, _mFwd10, _mVolDown, _mVolUp, _mMute, _mFull, _mSteam, _mClose } };
        _mStatus = new TextBlock { FontSize = 18, Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 1300, TextAlignment = TextAlignment.Center };
        _mStatus.SetResourceReference(TextBlock.ForegroundProperty, "T_FFEADFD9");
        var controls = new StackPanel { Margin = new Thickness(48, 16, 48, 26), Children = { timeRow, _mBar, _mStatus }, LayoutTransform = TvScale };
        _mControls = controls;
        Grid.SetRow(controls, 2);
        _media.Children.Add(controls);
        Panel.SetZIndex(_media, 886);
        TvRoot.Children.Add(_media);
        // v1.60 idle pointer: hidden after 2.5 s without movement while the trailer plays; any movement brings it back
        _mIdle = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(2500) };
        _mIdle.Tick += (_, _) => { _mIdle!.Stop(); if (MediaOpen && _mediaKind == "trailer" && !_mPaused && !_mFailed) SetMediaPointer(true, "idle while playing"); };
        _media.PreviewMouseMove += (_, _) => MediaPointerMoved();
    }

    private Point _mLastMouse = new(double.NaN, double.NaN);
    private void MediaPointerMoved()
    {
        var p = Mouse.GetPosition(_media);
        if (p == _mLastMouse) return; // WPF repeats MouseMove on layout changes; only a real move counts
        _mLastMouse = p;
        if (_mPointerHidden) SetMediaPointer(false, "mouse moved");
        _mIdle?.Stop(); _mIdle?.Start();
    }

    private void SetMediaPointer(bool hidden, string why)
    {
        if (_media is null || _mPointerHidden == hidden) return;
        _mPointerHidden = hidden;
        _media.Cursor = hidden ? Cursors.None : null;
        Log.Info($"Trailer: pointer {(hidden ? "hidden" : "shown")} ({why})");
    }

    private void UpdateVolumeUi()
    {
        if (_mMute is null) return;
        int pct = (int)Math.Round(S.Settings.TrailerVolume * 100);
        _mMute.Content = S.Settings.TrailerMuted ? $"Unmute ({pct}%)" : $"Mute ({pct}%)";
        AutomationProperties.SetName(_mMute, S.Settings.TrailerMuted ? "Unmute" : "Mute");
        _mVolDown!.IsEnabled = _mVolUp!.IsEnabled = !_mFailed;
    }

    /// <summary>v1.60 the player's volume in steps of 10 %, remembered for the next trailer (independent of Windows volume).</summary>
    private void PlayerVolume(double delta, string how)
    {
        S.Settings.TrailerVolume = Math.Round(Math.Clamp(S.Settings.TrailerVolume + delta, 0, 1), 2);
        if (S.Settings.TrailerMuted && delta > 0) S.Settings.TrailerMuted = false;
        S.SaveSettings();
        PlayerScript($"vnl.volume({S.Settings.TrailerVolume.ToString(System.Globalization.CultureInfo.InvariantCulture)}); vnl.mute({(EffectiveMute ? "true" : "false")})");
        UpdateVolumeUi();
        Log.Info($"Trailer: volume {S.Settings.TrailerVolume:P0} ({how}){(S.Settings.TrailerMuted ? ", muted" : "")}");
    }

    private void PlayerMute(bool on, string how)
    {
        S.Settings.TrailerMuted = on;
        S.SaveSettings();
        PlayerScript($"vnl.mute({(EffectiveMute ? "true" : "false")})");
        UpdateVolumeUi();
        Log.Info($"Trailer: {(on ? "muted" : "unmuted")} ({how}), volume {S.Settings.TrailerVolume:P0}");
    }

    /// <summary>Muted by the user, or always in a test window (tests never make a sound).</summary>
    private bool EffectiveMute => S.Settings.TrailerMuted || PlayerMuted;

    private void ShowMedia(string kind)
    {
        EnsureMedia();
        _mediaKind = kind;
        _mFailed = false; _mLoggedPlaying = false; _mLoggedReady = false; _mNow = 0; _mDur = 0; _mPaused = true; _mQuality = null;
        bool trailer = kind == "trailer";
        foreach (var b in new[] { _mPlay!, _mBack10!, _mFwd10!, _mFull!, _mVolDown!, _mVolUp!, _mMute! }) { b.Visibility = trailer ? Visibility.Visible : Visibility.Collapsed; b.IsEnabled = trailer; }
        UpdateVolumeUi();
        SetMediaPointer(false, "opened");
        ((FrameworkElement)_mTimeline!.Parent).Visibility = trailer ? Visibility.Visible : Visibility.Collapsed;
        _mSteam!.Content = trailer ? "Watch on Steam ↗" : "Open in Steam ↗"; // v1.60 the mark: it opens outside VN Library
        AutomationProperties.SetName(_mSteam, trailer ? "Watch on Steam" : "Open in Steam");
        _mSteam.Style = (Style)FindResource(trailer ? "TvButton" : "TvAccentButton");
        _mStatus!.Text = "";
        _mTime!.Text = "";
        _mFill!.Width = 0;
        SetMediaFullscreen(false, null);
        // v1.60 the reader's and the page's action area is a surface of its own with a divider; the text scrolls above it
        if (_mControls is StackPanel cp && cp.Parent is Grid)
        {
            bool area = kind is "news" or "hub";
            var holder = _mControls.Parent as Grid;
            if (_mActionArea is null)
            {
                _mActionArea = new Border { BorderThickness = new Thickness(0, 1.5, 0, 0), IsHitTestVisible = false };
                _mActionArea.SetResourceReference(Border.BorderBrushProperty, "T_40F4ECE7"); // v1.63 shared theme colours (was a fixed near-black)
                _mActionArea.SetResourceReference(Border.BackgroundProperty, "T_FF181113");
                Grid.SetRow(_mActionArea, 2);
                holder!.Children.Insert(holder.Children.IndexOf(_mControls), _mActionArea);
            }
            _mActionArea.Visibility = area ? Visibility.Visible : Visibility.Collapsed;
            // v1.62 the reader's / page's footer: the buttons sit inside the footer with room for the whole focus ring (the template's
            // glow reaches 11 px plus a 12 px blur past the button; 1.61.3 cut its top flat along the footer's edge), the same space
            // above and below, and no empty status line under them
            cp.Margin = area ? new Thickness(48, 0, 48, 0) : new Thickness(48, 16, 48, 26);
            _mBar!.Margin = area ? new Thickness(0, 30, 0, 30) : new Thickness(0);
            _mStatus!.Visibility = area ? Visibility.Collapsed : Visibility.Visible;
        }
        // v1.63 the article's byline (date · author) is a readable second line; the page and the player keep the quieter subtitle
        _mSub!.FontSize = kind == "news" ? 23 : 19;
        _mSub.Margin = new Thickness(0, kind == "news" ? 10 : 6, 0, 0);
        _mSub.SetResourceReference(TextBlock.ForegroundProperty, kind == "news" ? "T_FFF4ECE7" : "T_FFEADFD9");
        _media!.Visibility = Visibility.Visible;
        QueueTvHints();
    }

    // ---------- the trailer ----------

    private void OpenTrailer(SteamMediaSubject subj, SteamStoreTrailer t, string opener)
    {
        if (TvSheetOpen) CloseTvSheet("trailer", null);
        StashHub(opener);
        _mTrailer = t; _mStorePage = TrailerApp(t, subj);
        ShowMedia("trailer");
        _mContent!.Child = null; _mContent.Background = Brushes.Black;
        _mTitle!.Text = t.Name;
        _mSub!.Text = $"{(t.FromFullGame ? "From the full game · " : "")}{subj.Title} · trailer from Steam";
        _mPlay!.Content = "Pause";
        Log.Info($"Trailer: '{t.Name}' for '{subj.Title}' opened ({(t.FromFullGame ? "from the full game, " : "")}stream {(SteamStoreTrailer.PlayableUrl(t.Hls) ? "playable" : "none")})");
        if (!SteamStoreTrailer.PlayableUrl(t.Hls)) { MediaFailed("Steam offers this trailer only on its store page."); return; }
        _mStatus!.Text = "Loading…";
        PadNavigator.SetFocus(_mPlay);
        _ = StartPlayerAsync(t);
    }

    private static string PlayerHtml()
    {
        if (_playerHtml is not null) return _playerHtml;
        using var s = typeof(MainWindow).Assembly.GetManifestResourceStream("VNLibrary.trailer-player.html") ?? throw new InvalidOperationException("the player page is missing");
        using var r = new StreamReader(s);
        return _playerHtml = r.ReadToEnd();
    }

    private async Task StartPlayerAsync(SteamStoreTrailer t)
    {
        try
        {
            var opts = new CoreWebView2EnvironmentOptions { AdditionalBrowserArguments = "--autoplay-policy=no-user-gesture-required" };
            var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(S.Paths.Root, "cache", "webview2-player"), opts);
            if (!MediaOpen || _mediaKind != "trailer" || !ReferenceEquals(_mTrailer, t)) return;
            var view = new WebView2 { DefaultBackgroundColor = System.Drawing.Color.Black, Tag = "mvideo", Focusable = false };
            AutomationProperties.SetName(view, "Trailer video");
            _mView = view;
            _mVideo!.Child = view;
            await view.EnsureCoreWebView2Async(env);
            if (!ReferenceEquals(_mView, view)) { view.Dispose(); return; }
            var core = view.CoreWebView2;
            var st = core.Settings;
            st.AreDevToolsEnabled = false; st.AreDefaultContextMenusEnabled = false; st.AreBrowserAcceleratorKeysEnabled = false; st.IsStatusBarEnabled = false;
            st.IsZoomControlEnabled = false; st.AreDefaultScriptDialogsEnabled = false; st.IsGeneralAutofillEnabled = false; st.IsPasswordAutosaveEnabled = false;
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.NavigationStarting += (_, e) => { if (!(e.Uri.StartsWith("data:", StringComparison.Ordinal) || e.Uri == "about:blank")) { e.Cancel = true; Log.Warn($"Trailer: navigation refused ({e.Uri[..Math.Min(80, e.Uri.Length)]})"); } };
            core.WebMessageReceived += (_, e) => OnPlayerMessage(e.TryGetWebMessageAsString());
            view.GotKeyboardFocus += (_, _) => Dispatcher.BeginInvoke(() => { if (MediaOpen && _mPlay!.IsVisible) PadNavigator.SetFocus(_mPlay); }, DispatcherPriority.Background);
            core.NavigateToString(_tvPointerHidden ? PlayerHtml().Replace("<body>", "<body class=\"pad\">") : PlayerHtml()); // v1.63 hidden from its first frame
            ReassertHiddenPointerSoon("trailer window shown");
            StartTrailerCursorWatch(); // v1.66
            Log.Info($"Trailer: player ready (WebView2 {core.Environment.BrowserVersionString})");
        }
        catch (Exception ex) when (ex is WebView2RuntimeNotFoundException or InvalidOperationException or System.Runtime.InteropServices.COMException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            Log.Warn($"Trailer: the player is unavailable ({ex.GetType().Name}: {ex.Message})");
            MediaFailed("The video player (Microsoft Edge WebView2) isn't available on this PC.");
        }
    }

    private bool PlayerMuted => DebugHooks && Environment.GetEnvironmentVariable("VNLIBRARY_DEBUG_SOUND") != "1"; // test windows never make a sound

    private void OnPlayerMessage(string json)
    {
        if (!MediaOpen || _mediaKind != "trailer") return;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var m = doc.RootElement;
            switch (m.GetProperty("t").GetString())
            {
                case "page":
                    if (_mTrailer is { } t)
                    {
                        int maxH = ActualHeight * VisualTreeHelper.GetDpi(this).DpiScaleY >= 1000 ? 1080 : 720;
                        var poster = t.Thumb is { } th && ImageHosts.Allowed(th) ? JsonSerializer.Serialize(th) : "''";
                        var vol = S.Settings.TrailerVolume.ToString(System.Globalization.CultureInfo.InvariantCulture);
                        _ = _mView?.CoreWebView2?.ExecuteScriptAsync($"vnl.poster({poster}); vnl.load({JsonSerializer.Serialize(t.Hls)}, {{maxHeight: {maxH}, muted: {(EffectiveMute ? "true" : "false")}, volume: {vol}, autoplay: true}})");
                    }
                    break;
                case "realmove": PlayerRealMove(m.TryGetProperty("from", out var rf) && m.TryGetProperty("to", out var rt) ? $"{rf} → {rt}" : ""); break; // v1.63 (v1.66 with the page's screen positions)
                case "ready":
                    _mDur = m.GetProperty("dur").GetDouble();
                    _mQuality = m.GetProperty("quality").GetString();
                    _mStatus!.Text = "";
                    if (!_mLoggedReady) { _mLoggedReady = true; Log.Info($"Trailer: stream ready, {_mDur:0.0} s, {_mQuality}, audio {(m.GetProperty("audio").GetBoolean() ? "yes" : "no")}, {m.GetProperty("segs").GetInt32()} segments{(PlayerMuted ? " (muted: test window)" : "")}"); }
                    break;
                case "state":
                    _mNow = m.GetProperty("time").GetDouble();
                    if (m.GetProperty("dur").GetDouble() is var d && d > 0) _mDur = d;
                    _mPaused = m.GetProperty("paused").GetBoolean();
                    if (_mPaused || m.GetProperty("ended").GetBoolean()) { _mIdle?.Stop(); SetMediaPointer(false, "paused"); }
                    else if (!_mPointerHidden && _mIdle is { IsEnabled: false }) _mIdle.Start(); // playing: hide after 2.5 s without movement
                    bool waiting = m.GetProperty("waiting").GetBoolean(), ended = m.GetProperty("ended").GetBoolean();
                    _mPlay!.Content = ended ? "Play again" : _mPaused ? "Play" : "Pause";
                    AutomationProperties.SetName(_mPlay, (string)_mPlay.Content);
                    _mTime!.Text = $"{Clock(_mNow)} / {Clock(_mDur)}{(_mQuality is { } q ? $"  ·  {q}" : "")}";
                    _mFill!.Width = _mDur > 0 && _mTrack!.ActualWidth > 0 ? Math.Clamp(_mNow / _mDur, 0, 1) * _mTrack.ActualWidth : 0;
                    _mStatus!.Text = waiting ? "Loading…" : "";
                    if (!_mLoggedPlaying && !_mPaused && _mNow > 2)
                    {
                        _mLoggedPlaying = true;
                        Log.Info($"Trailer: playing ({Clock(_mNow)} of {Clock(_mDur)}, {m.GetProperty("w").GetInt32()}×{m.GetProperty("h").GetInt32()}, buffered to {m.GetProperty("buffered").GetDouble():0} s{(m.GetProperty("muted").GetBoolean() ? ", muted" : "")})");
                    }
                    break;
                case "error":
                    MediaFailed($"The trailer couldn't play here ({m.GetProperty("msg").GetString()}).");
                    break;
                case "note":
                    Log.Info($"Trailer: {m.GetProperty("msg").GetString()}");
                    break;
                case "pointer": // v1.60 the picture's own idle pointer (fullscreen: the whole screen)
                    Log.Info($"Trailer: pointer over the picture {(m.GetProperty("hidden").GetBoolean() ? "hidden (idle while playing)" : "shown (mouse moved)")}");
                    break;
                case "key": // the picture had keyboard focus (a click on it): Esc / Space / F as in the launcher
                    var k = m.GetProperty("key").GetString();
                    Dispatcher.BeginInvoke(() => { HandleMediaKey(k switch { "Escape" => Key.Escape, " " => Key.Space, "f" or "F" => Key.F, _ => Key.None }); if (MediaOpen && _mPlay!.IsVisible) PadNavigator.SetFocus(_mPlay); });
                    break;
            }
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException) { Log.Warn($"Trailer: unreadable message from the player ({ex.GetType().Name})"); }
    }

    private static string Clock(double s) => s <= 0 || double.IsNaN(s) ? "0:00" : $"{(int)(s / 60)}:{(int)(s % 60):00}";

    private void PlayerScript(string js) { if (!_mFailed) _ = _mView?.CoreWebView2?.ExecuteScriptAsync(js); }

    private void PlayerToggle(string how) { PlayerScript("vnl.toggle()"); Log.Info($"Trailer: {(_mPaused ? "play" : "pause")} ({how}) at {Clock(_mNow)}"); }
    private void PlayerSeek(double delta, string how) { PlayerScript($"vnl.seek({delta.ToString(System.Globalization.CultureInfo.InvariantCulture)})"); Log.Info($"Trailer: seek {delta:+0;-0} s ({how}) from {Clock(_mNow)}"); }
    private void PlayerSeekTo(double t, string how) { PlayerScript($"vnl.seekTo({t.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)})"); Log.Info($"Trailer: seek to {Clock(t)} ({how})"); }

    private void MediaFailed(string why)
    {
        if (!MediaOpen) return;
        _mFailed = true;
        Log.Info($"Trailer: can't play here: {why}; Watch on Steam offered");
        DisposePlayer();
        _mContent!.Child = new TextBlock
        {
            Text = $"{why}\nWatch on Steam opens the trailer on the store page.", Foreground = Brushes.White, FontSize = 26, TextWrapping = TextWrapping.Wrap, MaxWidth = 1000,
            TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, LayoutTransform = TvScale,
        };
        foreach (var b in new[] { _mPlay!, _mBack10!, _mFwd10!, _mFull!, _mVolDown!, _mVolUp!, _mMute! }) b.IsEnabled = false;
        SetMediaPointer(false, "can't play");
        _mTimeline!.IsEnabled = false;
        _mStatus!.Text = "";
        _mSteam!.Style = (Style)FindResource("TvAccentButton");
        SetMediaFullscreen(false, null);
        PadNavigator.SetFocus(_mSteam);
        QueueTvHints();
    }

    private void SetMediaFullscreen(bool on, string? how)
    {
        if (_media is null) return;
        _mFullscreen = on && !_mFailed && _mediaKind == "trailer";
        if (!_mFullscreen) _mFullFromHub = false;
        _mHeader!.Visibility = _mControls!.Visibility = _mFullscreen ? Visibility.Collapsed : Visibility.Visible;
        _mFull!.Content = "Fullscreen";
        if (how is not null) Log.Info($"Trailer: fullscreen {(_mFullscreen ? "on" : "off")} ({how})");
        if (how is not null) ReassertHiddenPointerSoon($"fullscreen {(_mFullscreen ? "on" : "off")}"); // v1.63 the video window resized under the pointer
        if (!_mFullscreen && how is not null && MediaOpen) PadNavigator.SetFocus(_mFull.IsEnabled ? _mFull : _mClose!);
        QueueTvHints();
    }

    private void MediaOpenOnSteam()
    {
        if (_mediaKind == "hub" && _hubFrom is { } hf) { OpenSteamUrl($"https://store.steampowered.com/app/{hf.Subj.AppId}/", "store page"); return; } // v1.62 the edition's own page
        if (_mediaKind == "news" && _mNews is { } n)
        {
            var url = SteamNewsUrl(n.Url, _mStorePage);
            if (n.External && Uri.TryCreate(n.Url, UriKind.Absolute, out var ext) && ext.Scheme == "https" && !SteamPageHost(ext.Host)) { OpenExternal(ext.AbsoluteUri, "original news post"); return; }
            OpenSteamUrl(url, "news post");
            return;
        }
        if (_mTrailer is { } t)
        {
            if (!_mFailed) PlayerScript("vnl.pause()");
            OpenSteamUrl(t.StoreUrl, "trailer on the store page");
        }
    }

    private void DisposePlayer(bool afterFrames = false)
    {
        if (_mView is not { } v) return;
        _mView = null;
        try { _ = v.CoreWebView2?.ExecuteScriptAsync("vnl.stop()"); } catch (InvalidOperationException) { }
        if (!afterFrames) { if (_mVideo is not null && ReferenceEquals(_mVideo.Child, v)) _mVideo.Child = null; v.Dispose(); ReassertHiddenPointerSoon("trailer window removed"); return; }
        // v1.62 the video (an HWND above the launcher's own picture) stays until the launcher has drawn what replaces it twice (the
        // page under it is laid out and rendered first), so taking it away never shows an empty or old frame
        try { v.CoreWebView2?.Stop(); } catch (InvalidOperationException) { }
        int frames = 0;
        void OnFrame(object? s, EventArgs e)
        {
            if (++frames < 3) return;
            CompositionTarget.Rendering -= OnFrame;
            Dispatcher.BeginInvoke(() =>
            {
                if (_mVideo is not null && ReferenceEquals(_mVideo.Child, v)) _mVideo.Child = null;
                v.Dispose();
                Log.Info("Trailer: video surface removed after the page under it was drawn");
                ReassertHiddenPointerSoon("trailer window removed"); // v1.63
            }, DispatcherPriority.Background);
        }
        CompositionTarget.Rendering += OnFrame;
    }

    private void CloseMedia(string how)
    {
        if (!MediaOpen) return;
        string what = _mediaKind == "trailer" ? $"trailer closed at {Clock(_mNow)}; playback stopped" : _mediaKind == "hub" ? "page closed" : "news reader closed";
        _mIdle?.Stop(); SetMediaPointer(false, "closed"); // v1.60
        // v1.62 the trailer or an article: Trailer & news comes back in this same pass, whole, before anything is hidden (one layer per press)
        if (_mediaKind is "trailer" or "news" && _hubStash is { } hs && _hubFrom is { } hf)
        {
            DisposePlayer(afterFrames: true);
            _mNewsScroll = null;
            RestoreHub(hs, hf, how, what);
            return;
        }
        DisposePlayer();
        _hubRows.Clear(); _hubStash = null; // v1.60 the page's buttons (and its decoded preview) are not kept after it closes
        _mContent!.Child = null; _mNewsScroll = null;
        var hub = _hubFrom; _hubFrom = null; _mediaKind = "";
        // v1.62 focus first, then the overlay goes: the page under it was never hidden, so the next frame is Details as it was, focused
        if (hub is { } h && h.Anchor.IsVisible) PadNavigator.SetFocus(h.Anchor);
        _media!.Visibility = Visibility.Collapsed;
        SetMediaFullscreen(false, null);
        Log.Info($"Trailer & news: {what} ({how})");
        if (hub is not { Anchor.IsVisible: true }) Dispatcher.BeginInvoke(EnsureTvFocus, DispatcherPriority.Loaded);
        QueueTvHints();
    }

    // ---------- the news reader ----------

    private void OpenNewsReader(SteamMediaSubject subj, SteamStoreNews n, int index, int page)
    {
        if (TvSheetOpen) CloseTvSheet("news", null);
        StashHub($"hubnews{index}");
        _mNews = n; _mStorePage = page; _mTrailer = null;
        ShowMedia("news");
        _mTitle!.Text = n.Title;
        _mSub!.Text = NewsByline(n); // v1.63 publication date beside the author, directly under the headline
        var col = new StackPanel { MaxWidth = 1180, Margin = new Thickness(48, 8, 48, 40), HorizontalAlignment = HorizontalAlignment.Center };
        var blocks = SteamNewsText.Blocks(n.Contents);
        TextBlock Text(string t, double size, FontWeight w, Thickness m) { var tb = new TextBlock { Text = t, FontSize = size, FontWeight = w, TextWrapping = TextWrapping.Wrap, Margin = m, LineHeight = size * 1.45 }; tb.SetResourceReference(TextBlock.ForegroundProperty, "T_FFF8F1EC"); return tb; }
        int images = 0, cards = 0;
        foreach (var b in blocks)
        {
            switch (b.Kind)
            {
                case NewsBlockKind.Heading: col.Children.Add(Text(b.Text, b.Level <= 1 ? 34 : b.Level == 2 ? 29 : 25, FontWeights.SemiBold, new Thickness(0, 22, 0, 10))); break;
                case NewsBlockKind.Paragraph: col.Children.Add(Text(b.Text, 23, FontWeights.Normal, new Thickness(0, 0, 0, 16))); break;
                case NewsBlockKind.Bullet: col.Children.Add(Text("•  " + b.Text, 23, FontWeights.Normal, new Thickness(18, 0, 0, 8))); break;
                case NewsBlockKind.Link when b.Url is { } su && SteamLinkCard(b.Text, su) is { } card: // v1.60
                    col.Children.Add(card); cards++;
                    break;
                case NewsBlockKind.Link:
                    var link = Text(b.Text, 22, FontWeights.SemiBold, new Thickness(0, 0, 0, 8));
                    link.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
                    link.ToolTip = b.Url;
                    col.Children.Add(link);
                    break;
                case NewsBlockKind.Video: col.Children.Add(Text($"▶  {b.Text} (watch it with Open in Steam)", 21, FontWeights.SemiBold, new Thickness(0, 8, 0, 16))); break;
                case NewsBlockKind.Rule: { var rule = new Border { Height = 1, Margin = new Thickness(0, 14, 0, 18) }; rule.SetResourceReference(Border.BackgroundProperty, "T_40F4ECE7"); col.Children.Add(rule); break; }
                case NewsBlockKind.Image when b.Url is { } url && images < 12:
                    images++;
                    var img = new Image { Stretch = Stretch.Uniform, MaxHeight = 640, Margin = new Thickness(0, 6, 0, 18), HorizontalAlignment = HorizontalAlignment.Center };
                    col.Children.Add(img);
                    _ = LoadNewsImage(img, url);
                    break;
            }
        }
        if (blocks.Count == 0)
            col.Children.Add(Text(n.External ? "This post is on another site. Open in Steam shows it in your browser." : "The text of this post isn't available here. Open in Steam shows it in your browser.", 23, FontWeights.Normal, new Thickness(0, 30, 0, 0)));
        var source = Text($"Source: Steam news{(n.Feed is { Length: > 0 } f ? $" · {f}" : "")}", 19, FontWeights.Normal, new Thickness(0, 24, 0, 0));
        source.SetResourceReference(TextBlock.ForegroundProperty, "T_FFC8B9B2");
        col.Children.Add(source);
        _mNewsScroll = new ScrollViewer { Content = new Border { Child = col, LayoutTransform = TvScale }, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, PanningMode = PanningMode.VerticalOnly };
        _mContent!.Child = _mNewsScroll;
        _mContent.Background = Brushes.Transparent;
        PadNavigator.SetFocus(_mSteam!);
        Log.Info($"News: '{n.Title}' opened for '{subj.Title}' ({blocks.Count} block(s), {images} picture(s), {cards} Steam card(s){(n.Contents is null ? ", no text cached" : "")})");
    }

    private async Task LoadNewsImage(Image img, string url)
    {
        var path = await S.Screenshots.GetAsync(url);
        if (path is null || !MediaOpen) return;
        try
        {
            var bmp = await Task.Run(() =>
            {
                var b = new BitmapImage();
                b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.UriSource = new Uri(path); b.DecodePixelWidth = 1400; b.EndInit(); b.Freeze();
                return b;
            });
            img.Source = bmp;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or InvalidOperationException) { Log.Warn($"News: picture not shown ({ex.GetType().Name})"); }
    }

    /// <summary>Verification: the video's current picture as a PNG (the app's own screenshot can't see into WebView2).</summary>
    private async Task DebugMediaShotAsync(string path)
    {
        if (_mView?.CoreWebView2 is not { } core) { Log.Info("Debug mediashot: no video shown"); return; }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await using (var fs = File.Create(path)) await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, fs);
            Log.Info($"Debug mediashot: {path} ({new FileInfo(path).Length} bytes) at {Clock(_mNow)}");
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.Runtime.InteropServices.COMException) { Log.Warn($"Debug mediashot failed: {ex.Message}"); }
    }

    // ---------- controller and keyboard ----------

    private bool HandleMediaPad(NavCommand cmd)
    {
        if (!MediaOpen) return false;
        if (_mFullscreen)
        {
            switch (cmd)
            {
                case NavCommand.Back when _mFullFromHub && _hubStash is not null: CloseMedia("B (fullscreen)"); return true; // v1.62 straight back to Trailer & news
                case NavCommand.Back: SetMediaFullscreen(false, "B"); return true;
                case NavCommand.Accept: PlayerToggle("A (fullscreen)"); return true;
                case NavCommand.Left or NavCommand.PrevTab: PlayerSeek(-10, "pad (fullscreen)"); return true;
                case NavCommand.Right or NavCommand.NextTab: PlayerSeek(10, "pad (fullscreen)"); return true;
                default: SetMediaFullscreen(false, cmd.ToString()); return true;
            }
        }
        var f = PadNavigator.FocusOf(this) as FrameworkElement;
        if (_mediaKind == "hub" && cmd is NavCommand.Up or NavCommand.Down or NavCommand.Left or NavCommand.Right) return HandleHubPad(cmd); // v1.60
        if (_mediaKind == "news" && cmd is NavCommand.Left or NavCommand.Right && f is Button card && _mNewsScroll is { } ns && ns.IsAncestorOf(card)) { PadNavigator.SetFocus(_mSteam!); return true; }
        switch (cmd)
        {
            case NavCommand.Back: CloseMedia("B"); return true;
            case NavCommand.Accept: if (f is Button b && _media!.IsAncestorOf(b)) b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, b)); else PadNavigator.SetFocus(_mSteam!); return true;
            case NavCommand.PrevTab when _mediaKind == "trailer": PlayerSeek(-10, "LB"); return true;
            case NavCommand.NextTab when _mediaKind == "trailer": PlayerSeek(10, "RB"); return true;
            case NavCommand.Left or NavCommand.Right when ReferenceEquals(f, _mTimeline): PlayerSeek(cmd == NavCommand.Left ? -5 : 5, "timeline"); return true;
            case NavCommand.Left or NavCommand.Right:
                if (f is null || !_mBar!.IsAncestorOf(f)) PadNavigator.SetFocus(_mSteam!);
                else
                {
                    var bs = _mBar.Children.OfType<Button>().Where(x => x.IsVisible && x.IsEnabled).ToList();
                    int i = bs.IndexOf((Button)f);
                    if (i >= 0) PadNavigator.SetFocus(bs[Math.Clamp(i + (cmd == NavCommand.Left ? -1 : 1), 0, bs.Count - 1)]);
                }
                return true;
            case NavCommand.Up or NavCommand.Down when _mediaKind == "news":
                // v1.60 Steam title cards in the text are focusable: Up from the actions enters the cards on screen, Down leaves them
                var cards = NewsCardsOnScreen();
                // v1.63 a focused card that is partly scrolled out still counts (Down from it reaches the next card or the footer)
                if (f is Button pf && !cards.Contains(pf) && _mNewsScroll?.Content is Border { Child: StackPanel ncol } && ncol.Children.Contains(pf))
                    cards = ncol.Children.OfType<Button>().Where(x => x.IsVisible).ToList();
                int ci = f is Button fb ? cards.IndexOf(fb) : -1;
                if (ci >= 0 && cmd == NavCommand.Down) { if (ci + 1 < cards.Count) PadNavigator.SetFocus(cards[ci + 1]); else PadNavigator.SetFocus(_mSteam!); return true; }
                if (ci > 0 && cmd == NavCommand.Up) { PadNavigator.SetFocus(cards[ci - 1]); return true; }
                if (ci < 0 && cmd == NavCommand.Up && cards.Count > 0) { PadNavigator.SetFocus(cards[^1]); return true; }
                _mNewsScroll?.ScrollToVerticalOffset(Math.Max(0, _mNewsScroll.VerticalOffset + (cmd == NavCommand.Down ? 1 : -1) * _mNewsScroll.ViewportHeight * 0.6));
                return true;
            case NavCommand.Up when _mediaKind == "trailer" && _mTimeline!.IsEnabled: PadNavigator.SetFocus(_mTimeline); return true;
            case NavCommand.Down when _mediaKind == "trailer": if (ReferenceEquals(f, _mTimeline)) PadNavigator.SetFocus(_mPlay!.IsEnabled ? _mPlay : _mSteam!); return true;
            default: return true; // nothing underneath reacts while the player or the reader is open
        }
    }

    /// <summary>v1.60 the reader's Steam cards that are on screen now, top to bottom.</summary>
    private List<Button> NewsCardsOnScreen()
    {
        var list = new List<Button>();
        if (_mNewsScroll?.Content is not Border { Child: StackPanel col }) return list;
        foreach (var b in col.Children.OfType<Button>())
        {
            if (!b.IsVisible) continue;
            var top = b.TranslatePoint(new Point(0, 0), _mNewsScroll).Y;
            if (top >= 0 && top + b.ActualHeight * TvScale.ScaleY <= _mNewsScroll.ViewportHeight + 1) list.Add(b);
        }
        return list;
    }

    /// <summary>Keyboard in the player / reader: Esc closes, Space plays or pauses, arrows as the controller.</summary>
    private bool HandleMediaKey(Key key)
    {
        if (!MediaOpen) return false;
        switch (key)
        {
            case Key.Escape: return HandleMediaPad(NavCommand.Back);
            case Key.Space when _mediaKind == "trailer" && !_mFailed: PlayerToggle("Space"); return true;
            case Key.F when _mediaKind == "trailer" && !_mFailed: SetMediaFullscreen(!_mFullscreen, "F"); return true;
            default: return false;
        }
    }
}
