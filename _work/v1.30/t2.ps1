param([string]$Size = "Default", [string]$Motion = "Full", [string]$Win = "4080,1130,1440,880", [switch]$Cold, [string]$Exe = "", [string]$Tag = "a", [switch]$Quick)
# Continue hitch: repeated entries into Continue from every tab; prints the app's frame-watch lines.
. "C:\Claude Projects\VN\_work\v1.30\h.ps1"
$D = Prof "p-t2-$Tag" "--size $Size --motion $Motion --recent 10 --queue 3"
if ($Cold) { Remove-Item "$D\cache" -Recurse -Force -ErrorAction SilentlyContinue }
$env:VNLIBRARY_DEBUG_DISCOVER_FAKE = "24"
$a = @{ Data = $D; Tv = $true; DryRun = $true; Window = $Win }; if ($Exe) { $a.Exe = $Exe }
$p = Start-VND @a
Start-Sleep 4
Send-DText $p 4 "frames:Continue" 1200
Send-DNav $p PrevTab 1500; Send-DText $p 4 "frames:Collections" 1200; Send-DNav $p PrevTab 1500; Send-DText $p 4 "frames:Library" 1200; Send-DNav $p NextTab 1100; Send-DNav $p NextTab 1500
foreach ($i in 1..3) { Send-DNav $p PrevTab 1100; Send-DNav $p NextTab 1100 }           # Collections <-> Continue
if (-not $Quick) {
Send-DNav $p PrevTab 1100; Send-DNav $p PrevTab 1100; Send-DNav $p NextTab 1100; Send-DNav $p NextTab 1100   # Library -> Continue
foreach ($i in 1..2) { Send-DNav $p NextTab 1100; Send-DNav $p PrevTab 1100 }           # Want <-> Continue
Send-DNav $p NextTab 1100; Send-DNav $p NextTab 1100; Send-DNav $p PrevTab 1100; Send-DNav $p PrevTab 1100   # Discover -> Continue
}
# rapid: LB RB at 60 ms, then check selection + hints
foreach ($i in 1..4) { Send-DNav $p PrevTab 60; Send-DNav $p NextTab 60 }
Start-Sleep 1.5
Shot $p "t2-$Tag-after-rapid"
Stop-VND $p
Remove-Item Env:VNLIBRARY_DEBUG_DISCOVER_FAKE -ErrorAction SilentlyContinue
Get-Content "$D\logs\vnlibrary.log" | Select-String "Frames:" | ForEach-Object { ($_.Line -replace '^\S+ (\S+) \[INFO\] Frames: ', '$1 ') }
"focus: " + (F $p)
"errors: " + (Errs $p)
