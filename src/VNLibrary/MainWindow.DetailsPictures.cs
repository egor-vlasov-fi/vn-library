using System.Windows.Media.Imaging;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Models;
using VNLibrary.Services;
using VNLibrary.ViewModels;

namespace VNLibrary;

/// <summary>
/// v1.38.1 decoded pictures of TV Details (filmstrip thumbnails and the large Gallery View screenshot), kept for the last few
/// games. Before: every open decoded them again from disk, so even a reopen showed empty thumbnail slots and an empty large
/// frame for a moment, and the large picture arrived (and was uploaded) in the middle of the slide. Now a reopen has them on the
/// first frame, and the focused game in TV Mode is decoded ahead off the UI thread (after a short pause on it), so a first open
/// usually has them too.
/// </summary>
public partial class MainWindow
{
    private const int DetailsPicGames = 4, DetailsPicLargePerGame = 2;
    private readonly Dictionary<string, BitmapSource> _detailsThumbs = new(), _detailsLarge = new();
    private readonly List<Guid> _detailsPicOrder = new(); // most recent last
    private DispatcherTimer? _detailsPrefetchTimer;
    private EntryViewModel? _detailsPrefetchFor;

    private static string DetailsPicKey(Guid game, bool mine, int index) => $"{game:N}|{(mine ? 'm' : 'v')}|{index}";

    private void TouchDetailsPics(Guid game)
    {
        _detailsPicOrder.Remove(game);
        _detailsPicOrder.Add(game);
        while (_detailsPicOrder.Count > DetailsPicGames)
        {
            string gone = _detailsPicOrder[0].ToString("N") + "|";
            _detailsPicOrder.RemoveAt(0);
            foreach (var k in _detailsThumbs.Keys.Where(k => k.StartsWith(gone)).ToList()) _detailsThumbs.Remove(k);
            foreach (var k in _detailsLarge.Keys.Where(k => k.StartsWith(gone)).ToList()) _detailsLarge.Remove(k);
        }
    }

    private BitmapSource? CachedDetailsThumb(Guid game, bool mine, int index) => _detailsThumbs.GetValueOrDefault(DetailsPicKey(game, mine, index));
    private BitmapSource? CachedDetailsLarge(Guid game, bool mine, int index) => _detailsLarge.GetValueOrDefault(DetailsPicKey(game, mine, index));

    private void KeepDetailsThumb(Guid game, bool mine, int index, BitmapSource? b)
    {
        if (b is null) return;
        if (!b.IsFrozen && b.CanFreeze) b.Freeze();
        TouchDetailsPics(game);
        _detailsThumbs[DetailsPicKey(game, mine, index)] = b;
    }

    private void KeepDetailsLarge(Guid game, bool mine, int index, BitmapSource? b)
    {
        if (b is null) return;
        if (!b.IsFrozen && b.CanFreeze) b.Freeze();
        TouchDetailsPics(game);
        string prefix = $"{game:N}|";
        var mineKeys = _detailsLarge.Keys.Where(k => k.StartsWith(prefix)).ToList();
        if (mineKeys.Count >= DetailsPicLargePerGame) _detailsLarge.Remove(mineKeys[0]);
        _detailsLarge[DetailsPicKey(game, mine, index)] = b;
    }

    /// <summary>A game got focus in TV Mode: after a short pause on it, decode what its Details shows first (off the UI thread).</summary>
    private void QueueDetailsPrefetch(EntryViewModel vm)
    {
        if (!_tv || TvDetailsOpen) return;
        _detailsPrefetchFor = vm;
        _detailsPrefetchTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(450), DispatcherPriority.Background, (_, _) =>
        {
            _detailsPrefetchTimer!.Stop();
            if (_detailsPrefetchFor is { } g && _tv && !TvDetailsOpen) PrefetchDetailsPictures(g);
        }, Dispatcher);
        _detailsPrefetchTimer.Stop();
        _detailsPrefetchTimer.Start();
    }

    private void PrefetchDetailsPictures(EntryViewModel vm)
    {
        bool mine = ShotSourcePick.Default(vm.Gallery.Count, vm.Personal.Count, _tvShotChoice) == ShotSource.Mine; // what the open will show
        var gallery = vm.Gallery.ToList();
        var personal = vm.Personal.ToList();
        int total = mine ? personal.Count : gallery.Count;
        if (total == 0) return;
        int first = Math.Min(total, 6);
        var thumbs = Enumerable.Range(0, first).Where(i => CachedDetailsThumb(vm.Id, mine, i) is null).ToList();
        bool large = GalleryPreferred && CachedDetailsLarge(vm.Id, mine, 0) is null;
        if (thumbs.Count == 0 && !large) return;
        var shots = S.Screenshots;
        Guid id = vm.Id;
        _ = Task.Run(async () =>
        {
            var got = new List<(int Index, BitmapSource? Bmp)>();
            foreach (int i in thumbs)
            {
                // v1.49 only a picture worth keeping: the user's file or VNDB's full screenshot. A 136-pixel VNDB thumbnail is a
                // stand-in the open shows itself; kept here, it was reused for the next opens even after the full picture was on this PC.
                string? p = mine ? (System.IO.File.Exists(personal[i].Path) ? personal[i].Path : null) : shots.TryGet(gallery[i].Url);
                got.Add((i, p is not null && System.IO.File.Exists(p) ? Art.LoadUpTo(p, 640) : null));
            }
            BitmapSource? big = null;
            if (large)
            {
                string? p = mine ? (System.IO.File.Exists(personal[0].Path) ? personal[0].Path : null) : shots.TryGet(gallery[0].Url) ?? await shots.GetAsync(gallery[0].Url);
                if (p is not null) big = Art.LoadUpTo(p, 3840); // v1.49 the file's own pixels (up to 4K): never enlarged by the decoder
            }
            return (got, big);
        }).ContinueWith(t =>
        {
            if (!t.IsCompletedSuccessfully) return;
            foreach (var (i, b) in t.Result.got) KeepDetailsThumb(id, mine, i, b);
            KeepDetailsLarge(id, mine, 0, t.Result.big);
            Log.Info($"TV Details pictures for '{vm}' ready ahead: {t.Result.got.Count(g => g.Bmp is not null)} thumbnail(s){(t.Result.big is not null ? " + the large screenshot" : "")}");
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }
}
