param([string]$Size = "Compact", [string]$Win = "4080,1130,1440,880", [string]$Exe = "", [string]$Tag = "a", [string]$Extra = "", [int]$Rounds = 4, [int]$Gap = 120)
# v1.35 overlap after re-entering TV Mode, owner's path: welcome on (opens Library, Carousel), last page Discover.
# Each round: Esc → Desktop; TV Mode button; A on welcome; then to Discover at once (odd rounds RB×4, even rounds the Discover tab).
. "C:\Claude Projects\VN\_work\v1.35\h.ps1"
$D = Prof "p-o2-$Tag" "--size $Size --recent 5 --welcome 1 --lastpage Discover --libview Carousel --addvn v24:Umineko_no_Naku_Koro_ni $Extra"
$a = @{ Data = $D; Tv = $true; DryRun = $true; Window = $Win }; if ($Exe) { $a.Exe = $Exe }
$p = Start-VND @a
Start-Sleep 3
$out = New-Object System.Collections.Generic.List[string]
function L2($what) { $out.Add($what.PadRight(30) + " " + (F $p)) }
function Logs($pat, $n = 1) { (Log-DTail $p $n $pat) | ForEach-Object { $out.Add("   " + ($_ -replace '^.*\[(INFO|WARN)\] ', '')) } }
Send-DNav $p Accept 1500
Send-DHook $p 0x8056 9 300
for ($i = 0; $i -lt 40 -and -not (Log-DTail $p 1 "Discover #\d+: \d+ result"); $i++) { Start-Sleep -Milliseconds 400 }
Start-Sleep 3; Shot $p "o2-$Tag-00-discover"; L2 "Discover first"
for ($r = 1; $r -le $Rounds; $r++) {
  Send-DKey $p 0x1B 1300
  Send-DText $p 4 "click:TV Mode" 700; Send-DNav $p Accept $Gap
  if ($r % 2 -eq 1) { for ($k = 0; $k -lt 4; $k++) { Send-DNav $p NextTab $Gap } } else { Send-DText $p 4 "click:TV Discover tab" $Gap }
  Start-Sleep -Milliseconds 400; Shot $p ("o2-$Tag-{0:00}-early" -f $r)
  Start-Sleep -Milliseconds 2000; Shot $p ("o2-$Tag-{0:00}-late" -f $r); L2 "round $r"; Logs "TV Mode: |TV welcome|Continue carousel|Debug click" 6
}
Stop-VND $p
$out; "errors: " + (Errs $p)
