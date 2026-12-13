using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Input;
using VNLibrary.Core.Models;
using VNLibrary.Core.Vndb;
using VNLibrary.Services;
using VNLibrary.ViewModels;

namespace VNLibrary;

/// <summary>
/// v1.40 TV Mode › Want to read: two searches beside Sort.
/// <list type="bullet">
/// <item><b>Search saved</b> filters the saved titles as you type (offline; title, original title, release titles and linked
/// editions' names), keeping the chosen sort. B on a found title → the field; B on the field clears the query, B again → posters.</item>
/// <item><b>Search VNDB</b> finds any work by title (or a pasted VNDB link) with VNDB's own title search. Each result shows what
/// tells similar titles apart; A opens Details (over the results), the second button adds it to Want to read through the shared
/// save path (<see cref="Wishlist.SaveFound"/>) or opens the saved entry. Typing is debounced and only the newest query's answer
/// is shown (<see cref="LatestOnly"/>). B: keyboard → field → the page closes, focus back on Search VNDB.</item>
/// </list>
/// Both fields use the on-screen keyboard (A on the field) and a physical keyboard; B in that keyboard keeps what was typed.
/// </summary>
public partial class MainWindow
{
    // ---------- Search saved ----------

    private string _wantQuery = "";
    /// <summary>A Search saved query is active (TV Mode only; Desktop's page always shows every saved title).</summary>
    private bool WantFiltering => _tv && WantSearch.Words(_wantQuery).Length > 0;

    /// <summary>The names of library editions linked to a saved title (their titles and aliases), for Search saved.</summary>
    private IEnumerable<string> WantLinkedNames(WantToReadItem i)
    {
        var lib = _vm.Entries.Select(x => x.Model).ToList();
        foreach (var m in WantToRead.Match(i, lib))
        {
            yield return m.Title;
            if (lib.FirstOrDefault(e => e.Id == m.EntryId)?.Aliases is { } al) foreach (var a in al) yield return a;
        }
    }

    private bool OskKeepsOnBack => _oskTarget is { } t && (ReferenceEquals(t, TvWantSearchBox) || ReferenceEquals(t, TvVsBox));

    /// <summary>The saved-title count beside the toolbar's buttons only when it fits on the line (it never pushes a button out).</summary>
    private void FitWantToolbar()
    {
        if (!TvWantToolbar.IsLoaded) return;
        TvWantSortCount.Visibility = Visibility.Visible;
        TvWantToolbar.UpdateLayout();
        // v1.58 the toolbar's own room: the whole page in the Wallpaper view (it spans the hidden panel's column), else the poster column
        double avail = Grid.GetColumnSpan(TvWantToolbar) > 1 && TvWantPage.ActualWidth > 0 ? TvWantPage.ActualWidth - TvWantToolbar.Margin.Left
            : TvWantScroll.ActualWidth > 0 ? TvWantScroll.ActualWidth - TvWantToolbar.Margin.Left : TvWantToolbar.ActualWidth;
        double used = TvWantToolbar.Children.OfType<FrameworkElement>().Where(c => c.IsVisible).Sum(c => c.ActualWidth + c.Margin.Left + c.Margin.Right);
        if (used > avail) TvWantSortCount.Visibility = Visibility.Collapsed;
    }

    private void TvWantSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        string text = TvWantSearchBox.Text ?? "";
        TvWantSearchHint.Visibility = text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        TvWantSearchClear.Visibility = text.Trim().Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Dispatcher.BeginInvoke(FitWantToolbar, DispatcherPriority.Loaded);
        if (text == _wantQuery) return;
        bool was = WantFiltering;
        _wantQuery = text;
        if (!_tv) return;
        ReloadWant(_want?.VnId ?? _wantSelectedId, keepScroll: false);
        UpdateTvEmptyStates();
        if (WantFiltering || was)
            Log.Info($"TV Want to read: Search saved '{text}' → {_wantCards.Count} of {Wishlist.Items().Count}: {string.Join(" | ", _wantCards.Take(8).Select(c => c.Title))}");
    }

    private void TvWantSearchClear_Click(object sender, RoutedEventArgs e) { ClearWantSearch("Clear"); FocusWantSearch("Clear"); }

    private void ClearWantSearch(string how)
    {
        if (TvWantSearchBox.Text.Length == 0) return;
        TvWantSearchBox.Text = "";
        Log.Info($"TV Want to read: Search saved cleared ({how}); {_wantCards.Count} saved titles shown");
    }

    private void FocusWantSearch(string how)
    {
        PadNavigator.SetFocus(TvWantSearchBox);
        OnTvFocus(TvWantSearchBox);
        TvWantSearchBox.CaretIndex = TvWantSearchBox.Text.Length;
        QueueTvHints();
    }

    /// <summary>B on the Search saved field: clears the query first; with nothing typed, back to the shown poster.</summary>
    private void WantSearchBack()
    {
        if (TvWantSearchBox.Text.Length > 0) { ClearWantSearch("B"); FocusWantSearch("B"); Cue(UiCue.Back, "search cleared"); return; }
        FocusWantCard(null);
    }

    /// <summary>The toolbar above the posters (Sort, Search saved, Clear, Search VNDB): Left / Right along it, Down to the posters.</summary>
    private bool WantToolbarMove(FrameworkElement f, NavCommand cmd)
    {
        if (!TvWantToolbar.IsAncestorOf(f)) return false;
        var row = new FrameworkElement[] { TvWantSortButton, TvWantViewButton, TvWantSearchBox, TvWantSearchClear, TvWantVndbSearch, TvWantPhone }.Where(x => x.IsVisible).ToList();
        int at = row.IndexOf(f);
        switch (cmd)
        {
            case NavCommand.Down: if (_wantCards.Count > 0) FocusWantCard(null); return true;
            case NavCommand.Up: var tab = TvTabButton(CurrentTvTab); PadNavigator.SetFocus(tab); OnTvFocus(tab); return true;
            case NavCommand.Left: if (at > 0) { PadNavigator.SetFocus(row[at - 1]); OnTvFocus(row[at - 1]); } return true;
            case NavCommand.Right:
                if (at >= 0 && at < row.Count - 1) { PadNavigator.SetFocus(row[at + 1]); OnTvFocus(row[at + 1]); }
                else if (TvWantPrimary.IsVisible) { PadNavigator.SetFocus(TvWantPrimary); OnTvFocus(TvWantPrimary); TvReveal(TvWantPrimary); }
                return true;
        }
        return false;
    }

    /// <summary>A physical keyboard in the two search fields: typing filters / searches; Enter or Down → the results; Esc = B.</summary>
    private bool WantSearchKey(TextBox box, Key key)
    {
        if (ReferenceEquals(box, TvWantSearchBox))
        {
            switch (key)
            {
                case Key.Enter or Key.Down: if (_wantCards.Count > 0) FocusWantCard(null); return true;
                case Key.Escape: WantSearchBack(); return true;
                case Key.Up: HandleTvPad(NavCommand.Up); return true;
                default: return false;
            }
        }
        if (ReferenceEquals(box, TvVsBox))
        {
            switch (key)
            {
                case Key.Enter: RunVsSearchNow("Enter"); return true;
                case Key.Down: FocusVsRow(0, action: false); return true;
                case Key.Escape: CloseVs("Esc"); return true;
                default: return false;
            }
        }
        return false;
    }

    // ---------- Search VNDB ----------

    private bool TvVsOpen => TvVsPage.Visibility == Visibility.Visible;
    private readonly LatestOnly _vsLatest = new();
    private CancellationTokenSource? _vsCts;
    private DispatcherTimer? _vsDebounce;
    private string _vsShownQuery = "";
    private readonly List<(Views.DiscoverRow Row, Button Open, Button Action, TextBlock State, TextBlock Label, TextBlock Icon)> _vsRows = new();
    /// <summary>Details was opened from a Search VNDB result (B comes back to it).</summary>
    private bool _ddFromVs;
    private Storyboard? _vsSpin;

    private void TvWantVndbSearch_Click(object sender, RoutedEventArgs e) => OpenVs("Search VNDB button");

    private void OpenVs(string how)
    {
        if (!_tv || TvVsOpen) return;
        TvVsPage.Visibility = Visibility.Visible;
        if (Animate) PanelEntrance(TvVsPage, 160, 14);
        Cue(UiCue.Confirm, "Search VNDB opened");
        Log.Info($"TV Search VNDB opened ({how}); query '{TvVsBox.Text}', {_vsRows.Count} result(s) kept");
        Dispatcher.BeginInvoke(() =>
        {
            PadNavigator.SetFocus(TvVsBox); OnTvFocus(TvVsBox);
            if (TvVsBox.Text.Length == 0 && _tvPadPrompts) OpenOsk(TvVsBox, "Search VNDB opened");
            QueueTvHints();
        }, DispatcherPriority.Loaded);
    }

    private void CloseVs(string how)
    {
        if (!TvVsOpen) return;
        if (OskOpen) CloseOsk(keep: true, "Search VNDB closed");
        _vsDebounce?.Stop();
        TvVsPage.Visibility = Visibility.Collapsed;
        Cue(UiCue.Back, "Search VNDB closed");
        Log.Info($"TV Search VNDB closed ({how})");
        Dispatcher.BeginInvoke(() => { if (TvWantVndbSearch.IsVisible) { PadNavigator.SetFocus(TvWantVndbSearch); OnTvFocus(TvWantVndbSearch); } else EnsureTvFocus(); QueueTvHints(); }, DispatcherPriority.Loaded);
    }

    private void TvVsBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        TvVsHint.Visibility = TvVsBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (!TvVsOpen) return;
        _vsDebounce ??= MakeVsDebounce();
        _vsDebounce.Stop();
        if (!VndbTitleSearch.Searchable(TvVsBox.Text))
        {
            _vsLatest.Cancel(); _vsCts?.Cancel(); // nothing to search: an answer still on its way is dropped
            SetVsBusy(false);
            if (TvVsBox.Text.Trim().Length == 0) { ShowVsResults("", []); SetVsStatus("", error: false); }
            else SetVsStatus("Type at least two letters.", error: false);
            return;
        }
        _vsDebounce.Start();
    }

    private DispatcherTimer MakeVsDebounce()
    {
        var t = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(450) };
        t.Tick += (_, _) => { t.Stop(); _ = RunVsSearchAsync(TvVsBox.Text, "typing"); };
        return t;
    }

    private void RunVsSearchNow(string how) { _vsDebounce?.Stop(); if (VndbTitleSearch.Searchable(TvVsBox.Text)) _ = RunVsSearchAsync(TvVsBox.Text, how); }

    private void TvVsRetry_Click(object sender, RoutedEventArgs e) => RunVsSearchNow("Try again");

    /// <summary>One search; its answer is shown only if no newer query was started meanwhile (a slow old answer is dropped).</summary>
    private async Task RunVsSearchAsync(string query, string how)
    {
        query = query.Trim();
        int ticket = _vsLatest.Next();
        _vsCts?.Cancel();
        var cts = _vsCts = new CancellationTokenSource();
        SetVsBusy(true);
        SetVsStatus($"Searching VNDB for “{query}”…", error: false);
        TvVsRetry.Visibility = Visibility.Collapsed;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Log.Info($"TV Search VNDB: '{query}' ({how}, ticket {ticket})");
        try
        {
            await DebugVsNetwork(query, cts.Token);
            var (filter, sort) = VndbTitleSearch.Request(query);
            var found = await S.Vndb.DiscoverAsync(filter, VndbDiscovery.VnFields, VndbTitleSearch.PageSize, cts.Token, sort, reverse: false);
            if (!_vsLatest.IsCurrent(ticket)) { Log.Info($"TV Search VNDB: answer for '{query}' (ticket {ticket}, {found.Count} results, {sw.ElapsedMilliseconds} ms) dropped: a newer query is current"); return; }
            SetVsBusy(false);
            ShowVsResults(query, found);
            SetVsStatus(found.Count == 0 ? $"No VNDB titles match “{query}”. Try another spelling or the original title."
                : $"{found.Count}{(found.Count >= VndbTitleSearch.PageSize ? "+" : "")} result{(found.Count == 1 ? "" : "s")} for “{query}”", error: false);
            Log.Info($"TV Search VNDB: '{query}' → {found.Count} result(s) in {sw.ElapsedMilliseconds} ms: {string.Join(" | ", found.Take(6).Select(v => $"{v.Id} {v.Title}"))}");
        }
        catch (OperationCanceledException) when (!_vsLatest.IsCurrent(ticket)) { Log.Info($"TV Search VNDB: '{query}' (ticket {ticket}) cancelled by a newer query"); }
        catch (Exception ex) when (ex is VndbException or System.Net.Http.HttpRequestException or OperationCanceledException or System.IO.IOException)
        {
            if (!_vsLatest.IsCurrent(ticket)) return;
            SetVsBusy(false);
            SetVsStatus($"VNDB couldn't be searched: {ex.Message}", error: true);
            TvVsRetry.Visibility = Visibility.Visible;
            Log.Warn($"TV Search VNDB: '{query}' failed: {ex.Message}");
        }
    }

    /// <summary>Verification only (debug-window launches): VNLIBRARY_DEBUG_VS_SLOW="text:ms" delays queries starting with text;
    /// VNLIBRARY_DEBUG_VNDB_FAIL=1 fails like an unreachable server.</summary>
    private static async Task DebugVsNetwork(string query, CancellationToken ct)
    {
        if (Environment.GetEnvironmentVariable("VNLIBRARY_DEBUG_WINDOW") is not { Length: > 0 }) return;
        if (Environment.GetEnvironmentVariable("VNLIBRARY_DEBUG_VS_SLOW") is { Length: > 0 } slow && slow.Split(':') is [var pre, var msText]
            && int.TryParse(msText, out int ms) && query.StartsWith(pre, StringComparison.OrdinalIgnoreCase))
        {
            Log.Info($"Debug: Search VNDB '{query}' delayed {ms} ms");
            await Task.Delay(ms, CancellationToken.None); // not cancellable: an old answer really arrives late
        }
        ct.ThrowIfCancellationRequested();
        if (Environment.GetEnvironmentVariable("VNLIBRARY_DEBUG_VNDB_FAIL") == "1")
            throw new VndbException(VndbErrorKind.Offline, "VNDB couldn't be reached (simulated for testing)");
    }

    private void SetVsStatus(string text, bool error)
    {
        TvVsStatus.Text = text;
        TvVsStatus.Foreground = error ? (Brush)FindResource("DangerBrush") : (Brush)FindResource("T_FFEADFD9");
    }

    private void SetVsBusy(bool busy)
    {
        TvVsSpinner.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        if (busy && _vsSpin is null)
        {
            var a = new DoubleAnimation(0, 360, TimeSpan.FromSeconds(0.9)) { RepeatBehavior = RepeatBehavior.Forever };
            Storyboard.SetTarget(a, TvVsSpinner); Storyboard.SetTargetProperty(a, new PropertyPath("RenderTransform.Angle"));
            _vsSpin = new Storyboard { Children = { a } };
            _vsSpin.Begin();
        }
        else if (!busy && _vsSpin is not null) { _vsSpin.Stop(); _vsSpin = null; }
    }

    private void ShowVsResults(string query, List<DiscoverVn> found)
    {
        // focus on a result that is about to be replaced moves to the field (never left on a removed control)
        bool focusInList = PadNavigator.FocusOf(this) is FrameworkElement ff && TvVsList.IsAncestorOf(ff);
        _vsShownQuery = query;
        _vsRows.Clear();
        TvVsList.Children.Clear();
        TvVsScroll.ScrollToVerticalOffset(0);
        foreach (var vn in found) TvVsList.Children.Add(BuildVsRow(vn));
        if (focusInList) { PadNavigator.SetFocus(TvVsBox); OnTvFocus(TvVsBox); }
        QueueTvHints();
    }

    private FrameworkElement BuildVsRow(DiscoverVn vn)
    {
        var row = Views.DiscoverWindow.MakeRow(new DiscoverResult(vn, 0, "Found with Search VNDB", OwnsFullEdition(vn.Id)));
        row.IsSaved = Wishlist.Contains(vn.Id);
        var img = new Image { Stretch = Stretch.UniformToFill };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        img.SetBinding(Image.SourceProperty, new Binding("Cover") { Source = row });
        var poster = new Border
        {
            Width = 92, Height = 130, CornerRadius = new CornerRadius(8), ClipToBounds = true, Background = (Brush)FindResource("T_B3150F11"),
            Child = new Grid { Children = { new TextBlock { Text = row.CoverNote.Length > 0 ? row.CoverNote : "", FontSize = 12, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Margin = new Thickness(6), VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)FindResource("MutedBrush") }, img } },
        };
        var title = new TextBlock { Text = vn.Title, FontFamily = (FontFamily)FindResource("SerifSubheadingFont"), FontSize = 28, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = (Brush)FindResource("T_FFF8F1EC") };
        var alt = new TextBlock { Text = vn.AltTitle is { Length: > 0 } a && a != vn.Title ? a : "", FontSize = 20, Margin = new Thickness(0, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, Foreground = (Brush)FindResource("T_FFEADFD9") };
        if (alt.Text.Length == 0) alt.Visibility = Visibility.Collapsed;
        var facts = new TextBlock { Text = VndbTitleSearch.Describe(vn), FontSize = 19, Margin = new Thickness(0, 6, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, Foreground = (Brush)FindResource("T_FFEADFD9") };
        var state = new TextBlock { FontSize = 19, Margin = new Thickness(0, 6, 0, 0), Foreground = (Brush)FindResource("AccentHoverBrush"), TextTrimming = TextTrimming.CharacterEllipsis };
        var text = new StackPanel { Margin = new Thickness(22, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Children = { title, alt, facts, state } };
        var content = new Grid { ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition() } };
        Grid.SetColumn(text, 1);
        content.Children.Add(poster); content.Children.Add(text);
        var open = new Button { Style = (Style)FindResource("TvButton"), Tag = "vsrow", Height = 156, Padding = new Thickness(14, 12, 20, 12), HorizontalContentAlignment = HorizontalAlignment.Stretch, Content = content };
        // the template centres its content: the row's content fills the button's width instead (padding 34 + border 3)
        open.SizeChanged += (_, e) => content.Width = Math.Max(0, e.NewSize.Width - 37);
        AutomationProperties.SetName(open, $"{vn.Title}. {facts.Text}");
        open.Click += (_, _) => OpenVsDetails(row);
        var actionText = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
        var actionIcon = new TextBlock { Style = (Style)FindResource("Icon"), FontSize = 18, Margin = new Thickness(0, 1, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        var action = new Button { Style = (Style)FindResource("TvButton"), Tag = "vsaction", Height = 156, Width = 290, FontSize = 21, Padding = new Thickness(16, 0, 16, 0), Margin = new Thickness(22, 0, 0, 0),
            Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { actionIcon, actionText } } };
        action.Click += (_, _) => VsAction(row);
        var g = new Grid { Margin = new Thickness(0, 0, 0, 22), ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto } } };
        Grid.SetColumn(action, 1);
        g.Children.Add(open); g.Children.Add(action);
        _vsRows.Add((row, open, action, state, actionText, actionIcon));
        UpdateVsRow(_vsRows.Count - 1);
        return g;
    }

    private void UpdateVsRow(int i)
    {
        var (row, _, action, state, label, icon) = _vsRows[i];
        bool saved = Wishlist.Contains(row.Result.Vn.Id);
        row.IsSaved = saved;
        bool owned = OwnsFullEdition(row.Result.Vn.Id);
        state.Text = saved ? "✓  In Want to read" + (owned ? "  ·  in your library" : "") : owned ? "In your library" : LibraryEditionsOf(row.Result.Vn.Id).Count > 0 ? "Demo in library" : "";
        state.Visibility = state.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        label.Text = saved ? "Open saved" : "Add to Want to read";
        icon.Text = saved ? "" : "";
        AutomationProperties.SetName(action, saved ? $"Open saved: {row.Result.Vn.Title}" : $"Add to Want to read: {row.Result.Vn.Title}");
    }

    /// <summary>Add to Want to read (the shared save path), or open the saved entry on the Want to read page.</summary>
    private void VsAction(Views.DiscoverRow row)
    {
        var vn = row.Result.Vn;
        int i = _vsRows.FindIndex(r => ReferenceEquals(r.Row, row));
        if (Wishlist.Contains(vn.Id)) { OpenSavedFromVs(vn.Id, "Open saved"); return; }
        Wishlist.SaveFound(vn, "Found with Search VNDB");
        Cue(UiCue.Confirm, "saved from Search VNDB");
        _vm.SetStatus($"“{vn.Title}” saved to Want to read.");
        SetVsStatus($"“{vn.Title}” saved to Want to read.", error: false);
        if (i >= 0) UpdateVsRow(i);
        Log.Info($"TV Search VNDB: {vn.Id} '{vn.Title}' added to Want to read ({Wishlist.Items().Count} saved)");
        QueueTvHints();
    }

    /// <summary>Closes Search VNDB and shows the saved title on the Want to read page (a Search saved query that hides it is cleared).</summary>
    private void OpenSavedFromVs(string vnId, string how)
    {
        if (OskOpen) CloseOsk(keep: true, how);
        TvVsPage.Visibility = Visibility.Collapsed;
        ShowSavedOnWant(vnId, how);
    }

    /// <summary>v1.40 the Want to read page on one saved title (Search VNDB's Open saved, Added from phone).</summary>
    private void ShowSavedOnWant(string vnId, string how)
    {
        var id = WantToRead.NormalizeId(vnId);
        if (_tvPage != LibraryPage.WantToRead || DiscoverOpen) TvSwitch(LibraryPage.WantToRead, how);
        if (WantFiltering && !_wantCards.Any(c => c.VnId == id)) ClearWantSearch("the saved title isn't among the search results");
        ReloadWant(id, keepScroll: false);
        UpdateTvEmptyStates();
        var card = _wantCards.FirstOrDefault(c => c.VnId == id);
        Dispatcher.BeginInvoke(() => { FocusWantCard(card); QueueTvHints(); }, DispatcherPriority.Loaded);
        Cue(UiCue.Confirm, "open saved");
        Log.Info($"TV Search VNDB: {how} {id} → Want to read on '{card?.Title}'");
    }

    private void OpenVsDetails(Views.DiscoverRow row)
    {
        if (TvDdOpen) return;
        int at = _vsRows.FindIndex(r => ReferenceEquals(r.Row, row));
        if (at < 0) return;
        foreach (var r in _vsRows) r.Row.IsSaved = Wishlist.Contains(r.Row.Result.Vn.Id);
        _ddFromVs = true;
        _ddStandalone = false;
        _ddTrail.Clear();
        _ddList = _vsRows.Select(r => r.Row).ToList();
        _ddIndex = at;
        _ddOrder = Enumerable.Range(0, _ddList.Count).ToList();
        _ddWant = false;
        OpenDdPage();
        Log.Info($"TV Search VNDB: Details of {row.Result.Vn.Id} '{row.Result.Vn.Title}' ({at + 1} of {_ddList.Count})");
    }

    /// <summary>B in Details opened from a result: back on the result shown last (Details' Left / Right may have moved), states refreshed.</summary>
    private void CloseVsDetails(Views.DiscoverRow? shown, string how)
    {
        _ddFromVs = false;
        _ddArtVer++; TvDdSingleImg.Source = TvDdSingleSoft.Source = null;
        for (int i = 0; i < _vsRows.Count; i++) UpdateVsRow(i);
        int at = shown is null ? 0 : Math.Max(0, _vsRows.FindIndex(r => ReferenceEquals(r.Row, shown)));
        Dispatcher.BeginInvoke(() => { FocusVsRow(at, action: false); QueueTvHints(); }, DispatcherPriority.Loaded);
        Log.Info($"TV Search VNDB: Details closed ({how}) → result {at + 1} '{shown?.Result.Vn.Title}'");
    }

    private void FocusVsRow(int i, bool action)
    {
        if (_vsRows.Count == 0) { PadNavigator.SetFocus(TvVsBox); OnTvFocus(TvVsBox); return; }
        i = Math.Clamp(i, 0, _vsRows.Count - 1);
        var b = action ? _vsRows[i].Action : _vsRows[i].Open;
        PadNavigator.SetFocus(b);
        OnTvFocus(b);
        RevealVsRow(b);
        QueueTvHints();
    }

    private void RevealVsRow(FrameworkElement b)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (!b.IsVisible) return;
            var top = b.TransformToAncestor(TvVsList).Transform(new Point(0, 0)).Y;
            double pad = 30, view = TvVsScroll.ViewportHeight, off = TvVsScroll.VerticalOffset;
            if (top - pad < off) TvVsScroll.ScrollToVerticalOffset(Math.Max(0, top - pad));
            else if (top + b.ActualHeight + pad > off + view) TvVsScroll.ScrollToVerticalOffset(top + b.ActualHeight + pad - view);
        }, DispatcherPriority.Loaded);
    }

    private void HandleTvVsPad(NavCommand cmd)
    {
        var f = PadNavigator.FocusOf(this) as FrameworkElement;
        bool inPage = f is not null && TvVsPage.IsAncestorOf(f) && f.IsVisible;
        if (!inPage) { PadNavigator.SetFocus(TvVsBox); OnTvFocus(TvVsBox); QueueTvHints(); return; }
        int at = f!.Tag is "vsrow" or "vsaction" ? _vsRows.FindIndex(r => ReferenceEquals(r.Open, f) || ReferenceEquals(r.Action, f)) : -1;
        bool onAction = f.Tag is "vsaction";
        switch (cmd)
        {
            case NavCommand.Back:
                if (at >= 0 || ReferenceEquals(f, TvVsRetry)) { PadNavigator.SetFocus(TvVsBox); OnTvFocus(TvVsBox); TvVsScroll.ScrollToVerticalOffset(0); Cue(UiCue.Back, "results → field"); }
                else CloseVs("B");
                break;
            case NavCommand.Accept:
                if (f is TextBox box) OpenOsk(box, "A on Search VNDB");
                else PadNavigator.Activate(f);
                break;
            case NavCommand.Details when at >= 0: OpenVsDetails(_vsRows[at].Row); break;
            case NavCommand.Menu when at >= 0: VsAction(_vsRows[at].Row); break;
            case NavCommand.Down:
                if (ReferenceEquals(f, TvVsBox)) { if (TvVsRetry.IsVisible) { PadNavigator.SetFocus(TvVsRetry); OnTvFocus(TvVsRetry); } else FocusVsRow(0, false); }
                else if (ReferenceEquals(f, TvVsRetry)) FocusVsRow(0, false);
                else if (at >= 0 && at < _vsRows.Count - 1) FocusVsRow(at + 1, onAction);
                break;
            case NavCommand.Up:
                if (at > 0) FocusVsRow(at - 1, onAction);
                else if (at == 0 || ReferenceEquals(f, TvVsRetry)) { PadNavigator.SetFocus(TvVsBox); OnTvFocus(TvVsBox); TvVsScroll.ScrollToVerticalOffset(0); }
                break;
            case NavCommand.Right when at >= 0 && !onAction: FocusVsRow(at, true); break;
            case NavCommand.Left when at >= 0 && onAction: FocusVsRow(at, false); break;
        }
        QueueTvHints();
    }

    private IEnumerable<(string Pad, string Key, string Text, Action Run)> TvVsHints(FrameworkElement? f)
    {
        Action Cmd(NavCommand c) => () => HandleTvPad(c);
        int at = f?.Tag is "vsrow" or "vsaction" ? _vsRows.FindIndex(r => ReferenceEquals(r.Open, f) || ReferenceEquals(r.Action, f)) : -1;
        if (f is TextBox) yield return ("A", "", "Type (on-screen keyboard)", Cmd(NavCommand.Accept));
        else if (f?.Tag is "vsrow") yield return ("A", "Enter", "Details", Cmd(NavCommand.Accept));
        else if (f?.Tag is "vsaction" && at >= 0) yield return ("A", "Enter", Wishlist.Contains(_vsRows[at].Row.Result.Vn.Id) ? "Open saved" : "Add to Want to read", Cmd(NavCommand.Accept));
        else if (ReferenceEquals(f, TvVsRetry)) yield return ("A", "Enter", "Try again", Cmd(NavCommand.Accept));
        if (f?.Tag is "vsaction" && at >= 0) yield return ("Y", "I", "Details", Cmd(NavCommand.Details));
        if (f?.Tag is "vsrow" && at >= 0) yield return ("X", "", Wishlist.Contains(_vsRows[at].Row.Result.Vn.Id) ? "Open saved" : "Add to Want to read", Cmd(NavCommand.Menu));
        if (f is TextBox && !_tvPadPrompts) yield return ("", "Enter", "Search", () => RunVsSearchNow("footer"));
        yield return ("B", "Esc", at >= 0 || ReferenceEquals(f, TvVsRetry) ? "Back to search" : "Close search", Cmd(NavCommand.Back));
    }
}
