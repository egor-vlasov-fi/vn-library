# v1.44 test phone inbox for the perf runs: a LOCAL fake service (v1.42 dev.py, its own data folder) and a connection key written
# into a copied test profile only (never the live one). Usage:
#   phone.py start <port>            -> starts the service (fresh data), prints its pid
#   phone.py key <profile> <port>    -> writes phone-inbox.key into <profile> (must be under _work)
#   phone.py add <port> <vnId> <title>   -> the phone adds a title (imported by the next check / sync)
#   phone.py stop <pid>
import os, sys, subprocess, json
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '..', 'v1.42')); sys.path.insert(0, os.path.join(HERE, '..', 'v1.43'))
import e2e_lib as E
cmd = sys.argv[1]
if cmd == 'start':
    srv = E.Server(int(sys.argv[2]), 'data-phone', HERE); srv.start(fresh=True); print(srv.p.pid)
elif cmd == 'key':
    d, port = os.path.abspath(sys.argv[2]), int(sys.argv[3])
    if not d.lower().startswith(r'c:\claude projects\vn\_work'): raise SystemExit('UNSAFE ' + d)
    srv = E.Server(port, 'data-phone', HERE)
    cf = os.path.join(HERE, 'phone.code'); open(cf, 'w').write(srv.code())
    out = subprocess.run(['pwsh', '-NoProfile', '-File', os.path.join(HERE, '..', 'v1.42', 'setkey.ps1'), '-Profile', d, '-CodeFile', cf], capture_output=True, text=True).stdout.strip()
    os.remove(cf); print(out)
elif cmd == 'add':
    srv = E.Server(int(sys.argv[2]), 'data-phone', HERE)
    print(json.dumps(srv.phone('POST', 'add', {'vnId': sys.argv[3], 'title': sys.argv[4], 'opId': 'perf-' + sys.argv[3] + '-' + str(int(__import__('time').time()))})))
elif cmd == 'stop':
    subprocess.run(['taskkill', '/F', '/T', '/PID', sys.argv[2]], capture_output=True); print('stopped')
