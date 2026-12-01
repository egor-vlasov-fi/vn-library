namespace VNLibrary.Core.Input;

/// <summary>
/// v1.24 predictable focus order for a panel made of a fixed header and a scrolling body (TV Details, Want to read details).
/// Controls are grouped into reading lines (top to bottom, left to right). Up / Down move one line at a time, keeping the
/// column inside a grid; Left / Right stay inside the line. The header and the body meet at one clear boundary: Down from the
/// header always lands on the body's first line (or the first line still in view after the right stick scrolled), and Up from
/// the body's first line always lands on the header button that was last used (else the first one) — never on a header
/// button merely because it is geometrically close.
/// </summary>
public static class OrderedNav
{
    /// <summary>Groups rectangles into lines: a control starts a new line when its top is below the middle of the line's first control.</summary>
    public static List<List<int>> Lines(IReadOnlyList<NavRect> rects)
    {
        var order = Enumerable.Range(0, rects.Count).Where(i => rects[i].W > 0 && rects[i].H > 0)
            .OrderBy(i => rects[i].Y).ThenBy(i => rects[i].X).ToList();
        var lines = new List<List<int>>();
        double lineMid = double.NegativeInfinity;
        foreach (int i in order)
        {
            if (lines.Count == 0 || rects[i].Y >= lineMid)
            {
                lines.Add(new List<int>());
                lineMid = rects[i].Y + rects[i].H / 2;
            }
            lines[^1].Add(i);
        }
        foreach (var l in lines) l.Sort((a, b) => rects[a].X.CompareTo(rects[b].X));
        return lines;
    }

    /// <summary>One step in a header + body panel.</summary>
    /// <param name="header">Header controls (fixed; header coordinates).</param>
    /// <param name="body">Body controls (body content coordinates, unaffected by scrolling).</param>
    /// <param name="fromHeader">True when focus is in the header; <paramref name="from"/> indexes that list, else the body list.</param>
    /// <param name="from">Index of the focused control (-1: none).</param>
    /// <param name="lastHeader">Header index Up from the body returns to (-1: the first header control).</param>
    /// <param name="viewTop">Body scroll offset (top of the visible part, body coordinates).</param>
    /// <param name="viewBottom">Bottom of the visible part of the body.</param>
    /// <returns>(inHeader, index) of the new focus, or null when nothing lies that way.</returns>
    public static (bool Header, int Index)? Step(IReadOnlyList<NavRect> header, IReadOnlyList<NavRect> body, bool fromHeader, int from,
        NavCommand dir, int lastHeader, double viewTop, double viewBottom)
    {
        var hl = Lines(header);
        var bl = Lines(body);
        if (from < 0)
            return hl.Count > 0 ? (true, hl[0][0]) : bl.Count > 0 ? (false, bl[0][0]) : null;
        var lines = fromHeader ? hl : bl;
        var rects = fromHeader ? header : body;
        int li = lines.FindIndex(l => l.Contains(from));
        if (li < 0) return hl.Count > 0 ? (true, hl[0][0]) : null;
        int ci = lines[li].IndexOf(from);
        switch (dir)
        {
            case NavCommand.Left:
                return ci > 0 ? (fromHeader, lines[li][ci - 1]) : null;
            case NavCommand.Right:
                return ci < lines[li].Count - 1 ? (fromHeader, lines[li][ci + 1]) : null;
            case NavCommand.Down when fromHeader:
                if (li < hl.Count - 1) return (true, Nearest(hl[li + 1], header, header[from].CX));
                if (bl.Count == 0) return null;
                // The first body line still (mostly) in view: About when the body is at the top, else where the stick left it.
                int first = bl.FindIndex(l => body[l[0]].CY >= viewTop);
                return (false, bl[first < 0 ? 0 : first][0]);
            case NavCommand.Up when fromHeader:
                return li > 0 ? (true, Nearest(hl[li - 1], header, header[from].CX)) : null;
            case NavCommand.Down:
            case NavCommand.Up:
                bool down = dir == NavCommand.Down;
                var me = body[from];
                // The focused control was scrolled out of view with the right stick: resume from what is on screen.
                if (me.Bottom <= viewTop || me.Y >= viewBottom)
                {
                    int vis = down ? bl.FindIndex(l => body[l[0]].Y >= viewTop - 1) : bl.FindLastIndex(l => body[l[0]].Bottom <= viewBottom + 1);
                    if (vis >= 0 && body[bl[vis][0]].Y < viewBottom && body[bl[vis][0]].Bottom > viewTop) return (false, Nearest(bl[vis], body, me.CX));
                }
                int ni = li + (down ? 1 : -1);
                if (ni >= bl.Count) return null;
                if (ni < 0)
                {
                    if (hl.Count == 0) return null;
                    bool remembered = lastHeader >= 0 && lastHeader < header.Count && header[lastHeader].W > 0;
                    return (true, remembered ? lastHeader : hl[^1][0]);
                }
                return (false, Nearest(bl[ni], body, me.CX));
        }
        return null;
    }

    private static int Nearest(List<int> line, IReadOnlyList<NavRect> rects, double cx)
    {
        int best = line[0];
        foreach (int i in line) if (Math.Abs(rects[i].CX - cx) < Math.Abs(rects[best].CX - cx) - 0.5) best = i;
        return best;
    }
}
