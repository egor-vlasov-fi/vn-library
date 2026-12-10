param([string]$Win = "4080,1130,1440,880", [string]$Tag = "i", [int]$Fake = 24, [string]$Exe = "")
. "C:\Claude Projects\VN\_work\v1.29\h.ps1"
$D = Prof "p-t8-$Tag" "--queue 2 --motion Full --recent 5"
if ($Fake -gt 0) { $env:VNLIBRARY_DEBUG_DISCOVER_FAKE = "$Fake" } else { Remove-Item Env:VNLIBRARY_DEBUG_DISCOVER_FAKE -ErrorAction SilentlyContinue }
$a = @{ Data = $D; Tv = $true; DryRun = $true; Window = $Win }; if ($Exe) { $a.Exe = $Exe }
$p = Start-VND @a
Start-Sleep 3
Send-DNav $p NextTab 700; Send-DNav $p NextTab 1500; "RB x2: " + (F $p); Shot $p "$Tag-01-discover"
for ($i = 1; $i -le 6; $i++) { Send-DNav $p Down 600; "Down $i : " + (F $p); Shot $p "$Tag-02-down$i" }
for ($i = 1; $i -le 6; $i++) { Send-DNav $p Up 600; "Up $i : " + (F $p); Shot $p "$Tag-03-up$i" }
Stop-VND $p
Remove-Item Env:VNLIBRARY_DEBUG_DISCOVER_FAKE -ErrorAction SilentlyContinue
"errors: " + (Errs $p)
