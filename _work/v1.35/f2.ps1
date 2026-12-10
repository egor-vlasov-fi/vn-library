param([string]$Size = "Default", [string]$Win = "100,100,1440,880", [string]$Tag = "a")
# v1.35 cold cache + 1.5 s per picture: fast title and frame changes, Details in and out before pictures arrive.
. "C:\Claude Projects\VN\_work\v1.35\h.ps1"
$D = Prof "p-f2-$Tag" "--size $Size --recent 5 --nocache 1 --addvn v3112:Kyokugen_Dasshutsu_9-Jikan"
$env:VNLIBRARY_DEBUG_SHOT_DELAY = "1500"
$p = Start-VND -Data $D -Tv -DryRun -Window $Win
Start-Sleep 3
$out = New-Object System.Collections.Generic.List[string]
function L2($what) { $out.Add($what.PadRight(30) + " " + ((F $p) -replace '\. (Sequel|Shares|Available).*$', '')) }
function LStick($x, $ms = 200) { [void][VnDesk]::PostMessage((Get-DMain $p), 0x805C, [IntPtr]$x, [IntPtr]$ms); Start-Sleep -Milliseconds ($ms + 250) }
Send-DHook $p 0x8056 9 300
for ($i = 0; $i -lt 40 -and -not (Log-DTail $p 1 "Discover #\d+: \d+ result"); $i++) { Start-Sleep -Milliseconds 400 }
Start-Sleep 1; Send-DNav $p Down 300
Shot $p "f2-$Tag-01-loading"
for ($k = 0; $k -lt 5; $k++) { Send-DNav $p Right 150 }
for ($k = 0; $k -lt 3; $k++) { Send-DNav $p Left 150 }
LStick 900; LStick 900; LStick -900
Send-DNav $p Details 400; LStick 900; Send-DNav $p Back 300
Start-Sleep 6; Shot $p "f2-$Tag-02-settled"; L2 "settled"
(Log-DTail $p 400 "arrived late|frame \d+ / \d+ shown|picture \d+ / \d+ .*shown|left stick|Details (for|closed)") | ForEach-Object { $out.Add("   " + (($_ -replace '^.*\[(INFO|WARN)\] ', '') -replace '; full picture.*$', '' -replace ': decoded.*$', '')) }
Stop-VND $p
Remove-Item Env:VNLIBRARY_DEBUG_SHOT_DELAY
$out; "errors: " + (Errs $p)
