namespace VNLibrary.Core.Input;

/// <summary>
/// v1.27 a horizontal poster strip (TV Discover suggestions, TV Play Next): which posters are in view. Pure rules so the
/// window arithmetic is unit-tested. <c>start</c> is the index of the first poster in view; at most <c>visible</c> posters are
/// in view; the window never runs past the end of the list (the last page is full when there are enough posters).
/// </summary>
public static class PosterStrip
{
    /// <summary>How many whole posters fit: <paramref name="viewport"/> wide, posters <paramref name="item"/> wide, every <paramref name="pitch"/> px.</summary>
    public static int Visible(double viewport, double pitch, double item)
    {
        if (pitch <= 0 || item <= 0 || viewport < item) return 1;
        return Math.Max(1, (int)Math.Floor((viewport - item) / pitch + 1e-6) + 1);
    }

    /// <summary>The window start kept inside the list.</summary>
    public static int Clamp(int start, int visible, int count) => Math.Clamp(start, 0, Math.Max(0, count - Math.Max(1, visible)));

    /// <summary>
    /// Focus moved to <paramref name="focus"/>: the window moves only as far as needed to keep it in view (one poster per step
    /// at the edges), so the next posters slide in from the side the focus is heading to.
    /// </summary>
    public static int Follow(int start, int focus, int visible, int count)
    {
        visible = Math.Max(1, visible);
        if (count <= 0) return 0;
        focus = Math.Clamp(focus, 0, count - 1);
        if (focus < start) start = focus;
        else if (focus > start + visible - 1) start = focus - visible + 1;
        return Clamp(start, visible, count);
    }

    /// <summary>A whole page further (<paramref name="dir"/> +1) or back (−1); at the end, +1 wraps to the first page.</summary>
    public static int Page(int start, int dir, int visible, int count)
    {
        visible = Math.Max(1, visible);
        if (count <= visible) return 0;
        int last = count - visible;
        if (dir > 0) return start >= last ? 0 : Math.Min(last, start + visible);
        return start <= 0 ? last : Math.Max(0, start - visible);
    }

    /// <summary>The focused index after the window moved: the same place in the window (first poster for a new page).</summary>
    public static int FocusAfterPage(int oldStart, int oldFocus, int newStart, int visible, int count)
    {
        if (count <= 0) return 0;
        int offset = Math.Clamp(oldFocus - oldStart, 0, Math.Max(0, visible - 1));
        return Math.Clamp(newStart + offset, 0, count - 1);
    }
}
