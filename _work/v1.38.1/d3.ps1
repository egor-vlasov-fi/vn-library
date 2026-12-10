param([string]$Exe = "C:\Claude Projects\VN\src\VNLibrary\bin\Debug\net10.0-windows\win-x64\VNLibrary.exe", [string]$Tag = "dbg", [string]$Size = "Default", [string]$Layout = "", [string]$Game = "Tsui")
# Issue 3: Series in the library Details' info row: Tsui (normal) and the long-title/long-synopsis fixture linked to v28806.
$ExeArg = $Exe; . "C:\Claude Projects\VN\_work\v1.38.1\h.ps1"; $Exe = $ExeArg
$D = Prof "p-d3-$Tag-$Size$Layout" ("--lastpage Continue --size $Size" + $(if ($Layout) { " --layout $Layout" } else { "" }))
python -c "import json,sys;p=sys.argv[1];d=json.load(open(p,encoding='utf-8-sig'))
for e in d['entries']:
  if e['title'].startswith('The Extraordinarily'): e['vndbId']='v28806'
json.dump(d,open(p,'w',encoding='utf-8'),indent=2)" "$D\library.json"
$p = Start-VND -Data $D -Tv -DryRun -Exe $Exe -Window "100,100,1440,880"; Start-Sleep 3
Send-DNav $p PrevTab 1500; Send-DNav $p Accept 1500
foreach ($g in @($Game)) {
    for ($i = 0; $i -lt 12 -and -not ((F $p) -match $g); $i++) { Send-DNav $p Right 450 }
    "$g on: " + (F $p)
    Send-DNav $p Details 2500; Start-Sleep 3; "  details: " + (F $p) + " || " + (Hint $p)
    Send-DNav $p Up 600; "  up: " + (F $p) + " || " + (Hint $p)
    Shot $p "d3-$Tag-$Size$Layout-$g"
    Send-DNav $p Accept 2500; "  A: " + (F $p)
    Send-DNav $p Back 1500; "  B: " + (F $p) + " || " + (Hint $p)
    Send-DNav $p Down 600; "  down: " + (F $p)
    Send-DNav $p Back 1500; "  B → library: " + (F $p)
}
"errors: " + (Errs $p)
Stop-VND $p

