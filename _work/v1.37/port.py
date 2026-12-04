# port.py <probe.ps1>... — copy older probes into _work\v1.37, pointing them at the v1.37 helpers (h.ps1 / mkprof / shots).
import os, sys
W = r'C:\Claude Projects\VN\_work'
for src in sys.argv[1:]:
    s = open(src, encoding='utf-8-sig').read()
    for v in ('v1.34', 'v1.35', 'v1.36'):
        s = s.replace(W + '\\' + v + '\\h.ps1', W + '\\v1.37\\h.ps1')
    dst = os.path.join(W, 'v1.37', os.path.basename(src))
    open(dst, 'w', encoding='utf-8').write(s)
    print(dst, 'v1.37\\h.ps1' in s)
