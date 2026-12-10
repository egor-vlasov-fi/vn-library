p = D + 'MainWindow.V129.cs'
s = open(p, encoding='utf-8-sig').read()
i = s.index('/// <summary>\n/// v1.29 geometry of the TV Continue rail')
rail = s[i:]
s = s[:i].rstrip() + '\n'
open(p, 'w', encoding='utf-8').write(s)
core = 'namespace VNLibrary.Core.Input;\n\n' + rail
open(D + '../VNLibrary.Core/Input/RailLayout.cs', 'w', encoding='utf-8').write(core)
print('moved')
