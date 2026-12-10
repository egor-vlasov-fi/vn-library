import sys
D = 'C:/Claude Projects/VN/src/VNLibrary/'
def patch(f, pairs):
    p = D + f
    bom = open(p, 'rb').read(3) == b'\xef\xbb\xbf'
    s = open(p, encoding='utf-8-sig').read()
    for old, new in pairs:
        assert s.count(old) == 1, (f, s.count(old), old[:100])
        s = s.replace(old, new, 1)
    open(p, 'w', encoding='utf-8-sig' if bom else 'utf-8').write(s)
exec(open(sys.argv[1], encoding='utf-8').read())
print('ok')
