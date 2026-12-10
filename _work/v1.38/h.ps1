# shared helpers: dot-source after setting $Tag
$ErrorActionPreference = 'Stop'
Import-Module "C:\Claude Projects\VN\tools\harness\vndesk.psm1" -Force -WarningAction SilentlyContinue
$S = "C:\Claude Projects\VN\_work\v1.38"
$W1080 = "4080,1130,1440,880"; $W4K = "100,100,1440,880"
function Prof([string]$name, [string]$args2 = "") { $d = "$S\$name"; $r = python "$S\mkprof.py" $d @($args2 -split ' ' | Where-Object { $_ }); if ($LASTEXITCODE -ne 0 -or "$r" -notlike 'ok*') { throw "profile: $r" }; $d }
function Shot($p, $n) { Save-DShot $p "$S\shots\$n.png" | Out-Null }
function F($p) { (Log-DTail $p 1 "settled|Debug focus|Debug click") -replace '^.*focus ', '' }
function Errs($p) { (Get-Content "$($p.Data)\logs\vnlibrary.log" | Select-String "\[ERROR\]|Exception" | Select-Object -First 4) -join ' / ' }
function Stick($p, [int]$v, [int]$ms) { [void][VnDesk]::PostMessage((Get-DMain $p), 0x8057, [IntPtr]$v, [IntPtr]$ms); Start-Sleep -Milliseconds ($ms + 300) }
function Sheet([string]$prefix, [int]$cols = 4, [int]$max = 8) {
    Add-Type -AssemblyName System.Drawing
    $fs = Get-ChildItem "$S\shots\$prefix-[0-9][0-9].png" | Sort-Object Name | Select-Object -First $max
    $ims = $fs | ForEach-Object { [System.Drawing.Image]::FromFile($_.FullName) }
    $w = [int]($ims[0].Width / 2); $h = [int]($ims[0].Height / 2); $rows = [math]::Ceiling($ims.Count / $cols)
    $bmp = New-Object System.Drawing.Bitmap ($w * $cols), ($h * $rows)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    for ($i = 0; $i -lt $ims.Count; $i++) { $g.DrawImage($ims[$i], ($i % $cols) * $w, [math]::Floor($i / $cols) * $h, $w, $h) }
    $g.Dispose(); $bmp.Save("$S\shots\$prefix-sheet.png"); $bmp.Dispose(); $ims | ForEach-Object { $_.Dispose() }
}
# v1.38: profiles are generated from the v1.37 base copy (every entry FakeGame) into _work\v1.38
function Prof([string]$name, [string]$args2 = "") { $d = "$S\$name"; $r = python "C:\Claude Projects\VN\_work\v1.37\mkprof.py" $d @($args2 -split ' ' | Where-Object { $_ }); if ($LASTEXITCODE -ne 0 -or "$r" -notlike 'ok*') { throw "profile: $r" }; $d }
function GameArgs([string]$D, [string]$a, [string]$match = 'Tsui') {
    python -c "import json,sys;p=sys.argv[1];d=json.load(open(p,encoding='utf-8-sig'))
for e in d['entries']:
  if e['title'].startswith(sys.argv[3]): e['arguments']=sys.argv[2]; e['remapperEnabled']=False
json.dump(d,open(p,'w',encoding='utf-8'),indent=2)" "$D\library.json" $a $match
}
function Fg($p, [int]$mode, [IntPtr]$h = [IntPtr]::Zero, [int]$wait = 150) { [void][VnDesk]::PostMessage((Get-DMain $p), 0x805D, [IntPtr]$mode, $h); Start-Sleep -Milliseconds $wait }
function PadSim($p, [string]$cmd, [int]$wait = 400) { [void][VnDesk]::PostMessage((Get-DMain $p), 0x805E, [IntPtr]$Nav[$cmd], [IntPtr]::Zero); Start-Sleep -Milliseconds $wait }
function DisplayChange($p) { [void][VnDesk]::PostMessage((Get-DMain $p), 0x7E, [IntPtr]32, [IntPtr]0); Start-Sleep -Milliseconds 100 }
function LogSince($p, [int]$from, [string]$pat) { $l = Get-Content "$($p.Data)\logs\vnlibrary.log"; $l[$from..($l.Count - 1)] | Select-String $pat | ForEach-Object { $_.Line -replace '^\S+ (\S+) \[(INFO|WARN|ERROR)\] ', '$1 ' } }
function LogCount($p) { (Get-Content "$($p.Data)\logs\vnlibrary.log").Count }
# v1.38: set app settings in a test profile (settings.json and the preview sidecar's copy)
function SetSettings([string]$D, [string]$json) {
    python -c "import json,sys,os
D=sys.argv[1]; new=json.loads(sys.argv[2])
p=os.path.join(D,'settings.json'); s=json.load(open(p,encoding='utf-8-sig')); s.update(new); json.dump(s,open(p,'w',encoding='utf-8'),indent=2)
p=os.path.join(D,'preview-data.json')
if os.path.exists(p):
    d=json.load(open(p,encoding='utf-8-sig')); d.setdefault('settings',{}).setdefault('app',{}).update(new); json.dump(d,open(p,'w',encoding='utf-8'))
print('ok')" $D $json | Out-Null
}
