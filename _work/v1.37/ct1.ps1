param([string]$Exe = "C:\Claude Projects\VN\publish\VNLibrary-win-x64-v1.36.0-preview\VNLibrary.exe", [string]$Tag = "a")
# v1.37 local game with VN Library's own mapping, launched from TV Mode (Continue → A). Every entry is FakeGame; the dummy game
# opens on the isolated desktop and the user's foreground is never the game's, so the mapping can't inject anything (logged instead).
. "C:\Claude Projects\VN\_work\v1.37\h.ps1"
$out = New-Object System.Collections.Generic.List[string]
function O($s) { $out.Add($s) }
function Logs($pat, $n = 1) { (Log-DTail $p $n $pat) | ForEach-Object { O ("   " + ($_ -replace '^.*\[(INFO|WARN|ERROR)\] ', '')) } }
function Remap([string]$D, [string]$exe = "") {
    python -c "import json,sys;p=sys.argv[1];d=json.load(open(p,encoding='utf-8-sig'))
for e in d['entries']:
  if e['title'].startswith('Tsui'):
    e['remapperEnabled']=True; e['arguments']='--seconds 5'
    if len(sys.argv)>2 and sys.argv[2]: e['exePath']=sys.argv[2]
json.dump(d,open(p,'w',encoding='utf-8'),indent=2)" "$D\library.json" $exe
}
# --- launch, mapping attached, exit, return ---
$D = Prof "p-ct1-$Tag" "--lastpage Continue"
Remap $D
$p = Start-VND -Data $D -Tv -Exe $Exe -Window "100,100,1440,880"; Start-Sleep 3
for ($i = 0; $i -lt 6 -and -not ((F $p) -match "Tsui"); $i++) { Send-DNav $p Right 500 }; O ("focus: " + (F $p))
Send-DNav $p Accept 1500; O ("menu: " + (F $p)); Send-DNav $p Accept 2500; O ("after A: " + (F $p)); Shot $p "ct1-$Tag-01-launched"
Logs "Launch|Started|Remapper attached|Return: waiting|Pad:" 4
$fg = Get-Process FakeGame -ErrorAction SilentlyContinue; O ("FakeGame processes: " + @($fg).Count)
Start-Sleep 7
Logs "ended|exited|Exit|Return:|Remapper|released" 8
O ("after exit focus: " + (F $p)); Shot $p "ct1-$Tag-02-returned"
O ("FakeGame left running: " + @(Get-Process FakeGame -ErrorAction SilentlyContinue).Count)
Stop-VND $p
# --- failed launch (missing executable) ---
$D2 = Prof "p-ct1-$Tag-fail" "--lastpage Continue"
Remap $D2 "C:\nowhere\missing-game.exe"
$p = Start-VND -Data $D2 -Tv -Exe $Exe -Window "100,100,1440,880"; Start-Sleep 3
for ($i = 0; $i -lt 6 -and -not ((F $p) -match "Tsui"); $i++) { Send-DNav $p Right 500 }
Send-DNav $p Accept 1500; Send-DNav $p Accept 2500; Shot $p "ct1-$Tag-03-failed"
Logs "Launch|failed|Return:|Remapper|wasn't found" 4
Stop-VND $p
$out; "errors: " + (Errs $p)
