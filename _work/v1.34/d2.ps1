param([string]$Size = "Default", [string]$Win = "4080,1130,1440,880", [string]$Exe = "", [string]$Tag = "a", [string]$Bg = "Artwork", [string]$Extra = "")
# v1.34 Discover browse + Details (live VNDB): "Like Umineko" via the debug hook, preview, screenshot selector, Info, Details rail, B back.
. "C:\Claude Projects\VN\_work\v1.34\h.ps1"
$D = Prof "p-d2-$Tag" "--size $Size --recent 5 --addvn v24:Umineko_no_Naku_Koro_ni --bg $Bg $Extra"
$a = @{ Data = $D; Tv = $true; DryRun = $true; Window = $Win }; if ($Exe) { $a.Exe = $Exe }
$p = Start-VND @a
Start-Sleep 3
$out = New-Object System.Collections.Generic.List[string]
function L2($what) { $out.Add($what.PadRight(34) + " " + (F $p)) }
function Logs($pat, $n = 1) { (Log-DTail $p $n $pat) | ForEach-Object { $out.Add("   " + ($_ -replace '^.*\[(INFO|WARN)\] ', '')) } }
Send-DHook $p 0x8056 9 300
for ($i = 0; $i -lt 40 -and -not (Log-DTail $p 1 "Discover #\d+: \d+ result"); $i++) { Start-Sleep -Milliseconds 400 }
Start-Sleep 4
Shot $p "d2-$Tag-01-browse"; L2 "results"; Logs "TV Discover: details of|TV Discover preview" 3
Send-DNav $p Right 2500; Shot $p "d2-$Tag-02-right"; L2 "Right in rail"; Logs "TV Discover preview" 2
Send-DNav $p Up 600; L2 "Up (selector)"; Send-DNav $p Right 1800; Shot $p "d2-$Tag-03-shot2"; L2 "Right in selector"; Logs "TV Discover preview" 1
Send-DNav $p Up 600; L2 "Up (actions)"; Send-DNav $p Right 500; L2 "Right (Info)"; Shot $p "d2-$Tag-04-info"
Send-DNav $p Accept 3500; Shot $p "d2-$Tag-05-details"; L2 "A on Info → Details"; Logs "TV Discover details: (synopsis|v\d+ screenshots|actions)" 3
Send-DNav $p Right 3000; Shot $p "d2-$Tag-06-dd-right"; L2 "Right in Details rail"
Send-DNav $p Up 800; L2 "Up (gallery)"; Send-DNav $p Right 1500; Shot $p "d2-$Tag-07-dd-shot"; L2 "Right in gallery"
Send-DNav $p Back 2500; Shot $p "d2-$Tag-08-back"; L2 "B → browse"; Logs "Details closed|TV Discover preview" 2
Stop-VND $p
$out; "errors: " + (Errs $p)
