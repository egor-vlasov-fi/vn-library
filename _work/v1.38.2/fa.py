# Frame analysis for fprobe CSVs: per Y (9) / B (5) event, the frames the display showed in the following window.
import sys, statistics
path, hz = sys.argv[1], float(sys.argv[2])
min_area = float(sys.argv[3]) if len(sys.argv) > 3 else 0.0  # v1.38.2: ignore small updates (another window on that screen)
period = 1000.0 / hz
ev, fr = [], []
for line in open(path):
    p = line.strip().split(',')
    k, t, v = p[0], p[1], p[2]
    if k == 'F' and len(p) > 3 and float(p[3]) >= 0 and float(p[3]) < min_area: continue
    (ev if k == 'E' else fr if k == 'F' else []).append((float(t), v))
fr.sort()
names = {'9': 'open', '5': 'back'}
win = {'9': 700, '5': 500}
rows = []
for i, (t, c) in enumerate(ev):
    if c not in names: continue
    end = t + win[c]
    fs = [f for f, _ in fr if t <= f <= end]
    acc = sum(int(a) for f, a in fr if t <= f <= end)
    if len(fs) < 2:
        print(f"{names[c]:5} #{i//2+1}: {len(fs)} frames"); continue
    first = fs[0] - t
    # the moving part: from the first frame to the last frame that came within 2 periods of a previous one... simply all
    gaps = [b - a for a, b in zip(fs, fs[1:])]
    span = fs[-1] - fs[0]
    fps = (len(fs) - 1) / span * 1000 if span > 0 else 0
    long_ = [g for g in gaps if g > period * 1.5]
    p95 = sorted(gaps)[int(len(gaps) * 0.95) - 1] if len(gaps) >= 2 else gaps[0]
    hist = {}
    for g in gaps:
        n = max(1, round(g / period)); hist[n] = hist.get(n, 0) + 1
    hs = ' '.join(f"{k}v:{hist[k]}" for k in sorted(hist))
    rows.append((c, first, len(fs), span, fps, max(gaps), statistics.median(gaps), p95, len(long_), acc))
    print(f"{names[c]:5} #{i//2+1}: first frame {first:5.1f} ms | {len(fs):3} frames over {span:5.0f} ms = {fps:5.1f} fps | gap median {statistics.median(gaps):5.1f} p95 {p95:5.1f} max {max(gaps):5.1f} | >1.5 periods: {len(long_):2} | vblanks/frame {hs} | accumulated {acc}")
for c in names:
    r = [x for x in rows if x[0] == c]
    if not r: continue
    rest = r[1:] if c == '9' else r
    if rest:
        print(f"{names[c]} {'repeat ' if c=='9' else ''}avg: first {statistics.mean(x[1] for x in rest):.1f} ms, fps {statistics.mean(x[4] for x in rest):.1f}, median gap {statistics.mean(x[6] for x in rest):.1f}, max gap {max(x[5] for x in rest):.1f}, long gaps/run {statistics.mean(x[8] for x in rest):.1f}")

