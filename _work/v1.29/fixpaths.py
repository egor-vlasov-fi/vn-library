import glob, os
os.chdir(r'C:\Claude Projects\VN\_work\v1.29')
seg = r'9df78a1d7477b659' + '\\' + r'de991840-ae62-4c6c-bdcb-c03208a1b461' + '\\' + 'scratchpad'
old_b = 'C:\\Users\\Amadeo\\AppData\\Local\\Temp\\claude\\' + seg
old_f = old_b.replace('\\', '/')
for f in glob.glob('*.py') + glob.glob('*.ps1'):
    if f == 'fixpaths.py': continue
    s = open(f, encoding='utf-8').read()
    s = s.replace(old_b, r'C:\Claude Projects\VN\_work\v1.29').replace(old_f, 'C:/Claude Projects/VN/_work/v1.29')
    open(f, 'w', encoding='utf-8').write(s)
print('ok')
