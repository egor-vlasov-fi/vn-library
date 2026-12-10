p = r'C:\Claude Projects\VN\_work\v1.44\e2e144.py'
L = open(p, encoding='utf-8').read().split('\n')
assert L[5].startswith('HERE = ')
L[5] = "HERE = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'v1.43'))  # v1.44 copy: the v1.43 helpers"
L.insert(6, "sys.path.insert(0, HERE)")
open(p, 'w', encoding='utf-8').write('\n'.join(L))
print('ok')
