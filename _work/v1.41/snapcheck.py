import sqlite3, json
r = json.loads(sqlite3.connect('data/vnl-inbox.sqlite3').execute('select items from want_snapshot').fetchone()[0])
print(len(r), sorted({k for i in r for k in i})); print(r[0])
s = json.dumps(r); print('backslash or file: present?', chr(92) in s or 'file:' in s)
