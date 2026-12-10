param([string]$Size = "Default", [string]$Win = "4080,1130,1440,880", [string]$Exe = "", [string]$Tag = "a", [string]$Extra = "", [int]$Rounds = 3, [int]$Gap = 150)
# v1.35 overlap after re-entering TV Mode: Esc → Desktop, F11 → TV, RB RB (Discover) at once; captures after each round.
. "C:\Claude Projects\VN\_work\v1.35\h.ps1"
$D = Prof "p-o1-$Tag" "--size $Size --recent 5 --addvn v24:Umineko_no_Naku_Koro_ni $Extra"
$a = @{ Data = $D; Tv = $true; DryRun = $true; Window = $Win }; if ($Exe) { $a.Exe = $Exe }
$p = Start-VND @a
Start-Sleep 3
$out = New-Object System.Collections.Generic.List[string]
function L2($what) { $out.Add($what.PadRight(34) + " " + (F $p)) }
function Logs($pat, $n = 1) { (Log-DTail $p $n $pat) | ForEach-Object { $out.Add("   " + ($_ -replace '^.*\[(INFO|WARN)\] ', '')) } }
# first Discover visit: results get cached
Send-DHook $p 0x8056 9 300
for ($i = 0; $i -lt 40 -and -not (Log-DTail $p 1 "Discover #\d+: \d+ result"); $i++) { Start-Sleep -Milliseconds 400 }
Start-Sleep 3; Shot $p "o1-$Tag-00-discover"; L2 "Discover first"
for ($r = 1; $r -le $Rounds; $r++) {
  Send-DKey $p 0x1B 1200; L2 "round $r Esc"
  Send-DText $p 4 "click:TV Mode" $Gap; Send-DNav $p NextTab $Gap; Send-DNav $p NextTab 2500
  Shot $p ("o1-$Tag-{0:00}-round" -f $r); L2 "round $r F11 RB RB"; Logs "TV Mode:|Discover" 3
}
Stop-VND $p
$out; "errors: " + (Errs $p)
