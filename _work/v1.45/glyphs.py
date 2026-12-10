import re, glob, os, sys
want = sys.argv[1:] or ['"Play"', 'Play demo', 'Save to Want to read', 'Remove from Want to read', 'Link a local', '"Details"', '"Series"', 'Locate']
for f in glob.glob('src/VNLibrary/*.cs'):
    s = open(f, encoding='utf-8').read()
    for i, l in enumerate(s.splitlines(), 1):
        if ('Glyph' in l or 'Icon' in l) and any(w in l for w in want):
            g = re.findall(r'"([^"]{1,6})"', l)
            cps = [[hex(ord(c)) if ord(c) > 0x7f else c for c in x] for x in g if any(ord(c) > 0xe000 for c in x) or x.startswith('\\u')]
            print(os.path.basename(f), i, cps, l.strip()[:90])
