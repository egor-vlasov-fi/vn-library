param([string]$Size = "Default", [string]$Win = "100,100,1440,880", [string]$Exe = "", [string]$Tag = "a", [string]$Extra = "", [string]$Vn = "v7809")
# v1.35 blur: "Like 999" (v3112) → find Virtue's Last Reward ($Vn) in the rail, capture browse + Details at this size, log decode sizes.
. "C:\Claude Projects\VN\_work\v1.35\h.ps1"
$D = Prof "p-b1-$Tag" "--size $Size --recent 5 --addvn v3112:Kyokugen_Dasshutsu_9-Jikan $Extra"
$a = @{ Data = $D; Tv = $true; DryRun = $true; Window = $Win }; if ($Exe) { $a.Exe = $Exe }
$p = Start-VND @a
Start-Sleep 3
$out = New-Object System.Collections.Generic.List[string]
function L2($what) { $out.Add($what.PadRight(30) + " " + (F $p)) }
function Logs($pat, $n = 1) { (Log-DTail $p $n $pat) | ForEach-Object { $out.Add("   " + ($_ -replace '^.*\[(INFO|WARN)\] ', '')) } }
Send-DHook $p 0x8056 9 300
for ($i = 0; $i -lt 40 -and -not (Log-DTail $p 1 "Discover #\d+: \d+ result"); $i++) { Start-Sleep -Milliseconds 400 }
Start-Sleep 2
for ($k = 0; $k -lt 30 -and -not ((F $p) -match "Kyokugen Dasshutsu ADV"); $k++) { if ($k -eq 0) { Send-DNav $p Down 300; continue }; Send-DNav $p Right 300 }
Start-Sleep 4; Shot $p "b1-$Tag-01-browse"; L2 "VLR in rail"; Logs "TV Discover preview: $Vn|Image downloaded.*(sf|sf\.t)/" 6
Send-DNav $p Details 4000; Shot $p "b1-$Tag-02-details"; L2 "Y Details"; Logs "TV Discover details: $Vn|picture" 4
Send-DNav $p Back 2500; Shot $p "b1-$Tag-03-back"; L2 "B back"; Logs "TV Discover preview: $Vn" 2
Stop-VND $p
$out; "errors: " + (Errs $p)
