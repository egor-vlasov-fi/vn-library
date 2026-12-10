param([string]$LauncherExe, [string]$Data, [string]$Wait = 'Want to read shared|this inbox doesn.t keep|not shared|couldn.t sync')
# NB: vndesk.psm1 exports a variable named Exe, so this script's parameter must not be called $Exe.
Import-Module "C:\Claude Projects\VN\tools\harness\vndesk.psm1" -Force -WarningAction SilentlyContinue
$p = Start-VND -Data $Data -Tv -DryRun -Exe $LauncherExe
"launched: " + (Get-Process -Id $p.Id).Path
for ($i = 0; $i -lt 120; $i++) { if ((Log-DTail $p 50 $Wait)) { break }; Start-Sleep -Milliseconds 500 }
Start-Sleep 2
Log-DTail $p 8 'Add from phone|Want to read: saved'
Stop-VND $p
"stopped"
