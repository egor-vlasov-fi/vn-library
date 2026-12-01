using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Input;
using VNLibrary.Core.Models;
using VNLibrary.Services;
using VNLibrary.ViewModels;

namespace VNLibrary;

/// <summary>
/// v1.24 "Pick something": beside Play Next (which stays the manual, ordered queue), a short poster shuffle settles on one title
/// from My library, VNDB or both. It only suggests: a library pick offers Play or Add to Play Next, a VNDB pick offers View
/// details or Save to Want to read; nothing starts by itself. The shuffle is skipped when Windows animations are off. Library
/// picks work offline; the VNDB pool is what is already on this PC (Want to read) plus the last Discover results. VNDB has no
/// time-windowed popularity (its "popularity" was deprecated in 2023 and equals the all-time vote count), so there is no
/// "popular this week" source.
/// </summary>
public partial class MainWindow
{
    private enum PickSource { Library, Vndb, Mix }

    private sealed record PickCandidate(string Kind, string Title, ImageSource? Cover, EntryViewModel? Entry, WantToReadItem? Want, Views.DiscoverRow? Row)
    {
        public string Id => Entry?.Id.ToString() ?? Want?.VnId ?? Row?.Result.Vn.Id ?? Title;
    }

    private PickSource _pickSource = PickSource.Library;
    private PickCandidate? _picked;
    private FrameworkElement? _shuffleOrigin;
    private DispatcherTimer? _shuffleTimer;
    private readonly Random _shuffleRandom = new();
    private bool ShuffleOpen => ShuffleOverlay.Visibility == Visibility.Visible;

    private void Shuffle_Click(object sender, RoutedEventArgs e) => OpenShuffle(sender as FrameworkElement);

    private void OpenShuffle(FrameworkElement? origin)
    {
        _shuffleOrigin = origin;
        double k = _tv ? Math.Max(1, TvScale.ScaleX * 1.35) : 1;
        ShuffleCard.LayoutTransform = k == 1 ? Transform.Identity : new ScaleTransform(k, k);
        ShuffleOverlay.Visibility = Visibility.Visible;
        Log.Info($"Pick something opened ({(_tv ? "TV" : "Desktop")}); source {_pickSource}");
        Roll();
    }

    private void CloseShuffle(string how)
    {
        if (!ShuffleOpen) return;
        _shuffleTimer?.Stop();
        ShuffleOverlay.Visibility = Visibility.Collapsed;
        Log.Info($"Pick something closed ({how})");
        if (_shuffleOrigin is { IsVisible: true } o) PadNavigator.SetFocus(o);
        else if (_tv) EnsureTvFocus();
        else FocusCover(null);
        if (_tv) QueueTvHints();
    }

    private List<PickCandidate> PickPool(PickSource source)
    {
        var pool = new List<PickCandidate>();
        if (source is PickSource.Library or PickSource.Mix)
            pool.AddRange(_vm.Entries.Where(x => x.Status != ReadingStatus.Finished).Select(x => new PickCandidate("library", x.Title, x.Cover, x, null, null)));
        if (source is PickSource.Vndb or PickSource.Mix)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var w in Wishlist.Items().Where(w => w.LinkedEntries.Count == 0))
                if (seen.Add(w.VnId)) pool.Add(new PickCandidate("want", w.Title, Wishlist.Cover(w), null, w, null));
            foreach (var r in _discover?.CurrentRows ?? [])
                if (!r.Owned && seen.Add(WantToRead.NormalizeId(r.Result.Vn.Id) ?? r.Result.Vn.Id)) pool.Add(new PickCandidate("discover", r.Title, r.Cover, null, null, r));
        }
        return pool;
    }

    private void BuildShuffleSources()
    {
        ShuffleSources.Children.Clear();
        foreach (var (src, label) in new[] { (PickSource.Library, "My library"), (PickSource.Vndb, "VNDB"), (PickSource.Mix, "Mix") })
        {
            int n = PickPool(src).Count;
            bool on = src == _pickSource;
            var b = new Button { Style = (Style)FindResource(on ? "AccentButton" : "SecondaryButton"), Tag = "shsrc", Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(14, 6, 14, 6),
                Content = $"{label} ({n})", IsEnabled = n > 0 || on };
            System.Windows.Automation.AutomationProperties.SetName(b, $"Pick from {label}, {n} to choose from{(on ? ", chosen" : "")}");
            var s = src;
            b.Click += (_, _) => { if (_pickSource == s) return; _pickSource = s; Log.Info($"Pick something: source {s}"); Roll(focusSource: true); };
            ShuffleSources.Children.Add(b);
        }
    }

    /// <summary>Shuffle and settle on one candidate of the chosen source (instantly when animations are off).</summary>
    private void Roll(bool focusSource = false)
    {
        _shuffleTimer?.Stop();
        BuildShuffleSources();
        ShuffleActions.Children.Clear();
        var pool = PickPool(_pickSource);
        if (pool.Count == 0)
        {
            _picked = null;
            ShufflePoster.Source = null;
            ShufflePosterFallback.Text = "";
            ShuffleTitle.Text = _pickSource == PickSource.Library ? "Nothing to pick from your library" : "Nothing from VNDB on this PC yet";
            ShuffleSourceText.Text = _pickSource == PickSource.Library ? "Every game is marked Finished." : "Save works to Want to read, or run a Discover search first.";
            AddShuffleAction("Close", null, () => CloseShuffle("Close"), accent: false);
            FocusShuffle(focusSource);
            return;
        }
        // Avoid repeating the last pick when there is a choice.
        var choices = pool.Count > 1 && _picked is { } last ? pool.Where(p => p.Id != last.Id).ToList() : pool;
        var final = choices[_shuffleRandom.Next(choices.Count)];
        ShuffleNote.Text = "";
        if (!Animate || pool.Count == 1) { Settle(final); FocusShuffle(focusSource); return; }
        int frames = Math.Min(14, 6 + pool.Count * 2), i = 0;
        var seq = Enumerable.Range(0, frames - 1).Select(_ => pool[_shuffleRandom.Next(pool.Count)]).Append(final).ToList();
        ShuffleSourceText.Text = "Shuffling…";
        _shuffleTimer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher);
        _shuffleTimer.Tick += (_, _) =>
        {
            var c = seq[i];
            ShowPoster(c);
            ShuffleTitle.Text = c.Title;
            i++;
            if (i >= seq.Count) { _shuffleTimer!.Stop(); Settle(final); FocusShuffle(focusSource); return; }
            double t = (double)i / seq.Count;
            _shuffleTimer!.Interval = TimeSpan.FromMilliseconds(55 + 230 * t * t); // slows down as it settles
        };
        _shuffleTimer.Interval = TimeSpan.FromMilliseconds(55);
        _shuffleTimer.Start();
        FocusShuffle(focusSource);
    }

    private void ShowPoster(PickCandidate c)
    {
        ShufflePoster.Source = c.Cover;
        ShufflePosterFallback.Text = c.Cover is null ? c.Title : "";
    }

    private void Settle(PickCandidate c)
    {
        _picked = c;
        ShowPoster(c);
        ShuffleTitle.Text = c.Title;
        if (Animate)
        {
            var a = new DoubleAnimation(0.93, 1, TimeSpan.FromMilliseconds(220)) { EasingFunction = new BackEase { Amplitude = 0.4, EasingMode = EasingMode.EaseOut } };
            ShufflePosterScale.BeginAnimation(ScaleTransform.ScaleXProperty, a);
            ShufflePosterScale.BeginAnimation(ScaleTransform.ScaleYProperty, a);
        }
        ShuffleActions.Children.Clear();
        switch (c.Kind)
        {
            case "library" when c.Entry is { } vm:
                ShuffleSourceText.Text = $"From your library{(vm.Edition is { Length: > 0 } ed ? $" · {ed}" : "")}{(vm.HasStatus ? $" · {vm.StatusText}" : "")}";
                AddShuffleAction("Play", "", () => { CloseShuffle("Play"); Launch(vm, "Pick something"); }, accent: true);
                bool queued = _queue.IndexOf(vm.Id) >= 0;
                AddShuffleAction(queued ? "In Play Next" : "Add to Play Next", "", () =>
                {
                    TogglePlayNext(vm, "Pick something");
                    ShuffleNote.Text = $"Added “{vm.Title}” to Play Next.";
                    Settle(c); FocusShuffle(false);
                }, accent: false, enabled: !queued);
                break;
            case "want" when c.Want is { } w:
                ShuffleSourceText.Text = "From VNDB · saved in your Want to read";
                AddShuffleAction("View details", "", () => { CloseShuffle("View details"); OpenWishlist(null, "Pick something", w.VnId); }, accent: true);
                AddShuffleAction("Saved to Want to read", "", () => { }, accent: false, enabled: false);
                break;
            case "discover" when c.Row is { } r:
                ShuffleSourceText.Text = $"From VNDB · your last Discover search · {r.Reason}";
                bool saved = Wishlist.Contains(r.Result.Vn.Id);
                AddShuffleAction("View details", "", () => OpenVndbPage(r.Result.Vn.Url), accent: true);
                AddShuffleAction(saved ? "Saved to Want to read" : "Save to Want to read", saved ? "" : "", () =>
                {
                    Wishlist.Save(WantToRead.FromDiscover(r.Result.Vn, r.Reason));
                    r.IsSaved = true;
                    _ = Wishlist.RefreshDetailsAsync(r.Result.Vn.Id);
                    ShuffleNote.Text = $"Saved “{r.Title}” to Want to read.";
                    Settle(c); FocusShuffle(false);
                }, accent: false, enabled: !saved);
                break;
        }
        AddShuffleAction("Pick again", "", () => Roll(), accent: false);
        Log.Info($"Pick something settled on {c.Kind} '{c.Title}' (source {_pickSource})");
    }

    private void AddShuffleAction(string text, string? glyph, Action run, bool accent, bool enabled = true)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        if (glyph is not null) content.Children.Add(new TextBlock { Text = glyph, FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 13, Margin = new Thickness(0, 1, 8, 0), VerticalAlignment = VerticalAlignment.Center });
        content.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        var b = new Button { Style = (Style)FindResource(accent ? "AccentButton" : "SecondaryButton"), Tag = "shact", Margin = new Thickness(4, 0, 4, 8), Padding = new Thickness(14, 7, 14, 7), Content = content, IsEnabled = enabled };
        System.Windows.Automation.AutomationProperties.SetName(b, text);
        b.Click += (_, _) => run();
        ShuffleActions.Children.Add(b);
    }

    /// <summary>Focus the first action once the pick settles (or the chosen source button when the source just changed).</summary>
    private void FocusShuffle(bool source) => Dispatcher.BeginInvoke(() =>
    {
        if (!ShuffleOpen) return;
        FrameworkElement? target = source
            ? ShuffleSources.Children.OfType<Button>().FirstOrDefault(b => b.Style == FindResource("AccentButton"))
            : ShuffleActions.Children.OfType<Button>().FirstOrDefault(b => b.IsEnabled) ?? ShuffleSources.Children.OfType<Button>().FirstOrDefault();
        if (target is not null) PadNavigator.SetFocus(target);
        if (_tv) QueueTvHints();
    }, DispatcherPriority.Loaded);

    private void HandleShufflePad(NavCommand cmd)
    {
        switch (cmd)
        {
            case NavCommand.Back or NavCommand.Menu: CloseShuffle("B"); break;
            case NavCommand.Accept:
                if (PadNavigator.FocusOf(this) is FrameworkElement f && ShuffleCard.IsAncestorOf(f)) PadNavigator.Activate(f);
                else FocusShuffle(false);
                break;
            case NavCommand.Up or NavCommand.Down or NavCommand.Left or NavCommand.Right:
                if (PadNavigator.FocusOf(this) is not FrameworkElement g || !ShuffleCard.IsAncestorOf(g)) { FocusShuffle(false); break; }
                PadNavigator.Move(ShuffleCard, cmd, null, rowFirst: true);
                break;
        }
    }

    private void ShuffleScrim_MouseDown(object sender, MouseButtonEventArgs e) { e.Handled = true; CloseShuffle("click outside"); }
}
