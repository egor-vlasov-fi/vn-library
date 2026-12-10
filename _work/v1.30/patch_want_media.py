import os
R = r'C:\Claude Projects\VN\src\VNLibrary'
def patch(name, pairs):
    p = os.path.join(R, name)
    s = open(p, encoding='utf-8').read()
    for old, new in pairs:
        assert old in s, (name, old[:90])
        s = s.replace(old, new, 1)
    open(p, 'w', encoding='utf-8').write(s)

patch(r'Services\Wishlist.cs', [
    ('''    /// <summary>Verification only (debug-window launches)''',
     '''    private static readonly HashSet<string> Prefetching = new();

    /// <summary>
    /// v1.30 after an explicit Save: the media the Want to read page shows, fetched once in the background so it appears without
    /// Update from VNDB. One wide backdrop candidate (full size, the library's backdrop filter) and the first few permitted
    /// screenshot thumbnails; full-size screenshots wait until opened. Already cached files are not fetched again; one prefetch
    /// per work at a time. Failures are quiet (the saved title stays usable offline; Update from VNDB retries).
    /// </summary>
    public static async Task PrefetchMediaAsync(WantToReadItem item, CancellationToken ct = default)
    {
        lock (Prefetching) if (!Prefetching.Add(item.VnId)) return;
        int got = 0;
        try
        {
            var cache = App.Services.Screenshots;
            if (WantPage.ArtCandidates(item).FirstOrDefault() is { } art && cache.TryGet(art.Url) is null && await cache.GetAsync(art.Url) is not null) got++;
            foreach (var s in ScreenshotPicker.Gallery(item.Screenshots).Take(3))
            {
                ct.ThrowIfCancellationRequested();
                if (s.Thumbnail is { } t && cache.TryGet(t) is null && await cache.GetAsync(t) is not null) got++;
            }
            Log.Info($"Want to read: media for {item.VnId} prefetched after Save ({got} new file(s))");
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.Warn($"Want to read: media for {item.VnId} not prefetched: {ex.Message}"); }
        finally { lock (Prefetching) Prefetching.Remove(item.VnId); }
        if (got > 0) System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => Changed?.Invoke());
    }

    /// <summary>Verification only (debug-window launches)'''),
])
patch(r'Views\DiscoverWindow.xaml.cs', [
    ('''        var item = await Wishlist.RefreshDetailsAsync(id);
        if (_finished && !Embedded) return;''',
     '''        var item = await Wishlist.RefreshDetailsAsync(id); // also returned when already up to date
        if (item is not null) _ = Wishlist.PrefetchMediaAsync(item); // v1.30: cover, backdrop and thumbnails without Update from VNDB
        if (_finished && !Embedded) return;'''),
])
print('ok')
