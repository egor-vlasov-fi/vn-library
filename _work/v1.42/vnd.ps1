# start: prints the launcher's process id (isolated desktop, TV Mode, no game launches). stop: closes it.
param([string]$Action, [string]$Data, [string]$LauncherExe, [int]$Id = 0)
Import-Module "C:\Claude Projects\VN\tools\harness\vndesk.psm1" -Force -WarningAction SilentlyContinue
if ($Action -eq 'start') { $p = Start-VND -Data $Data -Tv -DryRun -Exe $LauncherExe; "$($p.Id)|$((Get-Process -Id $p.Id).Path)" }
else { Stop-VND ([pscustomobject]@{ Id = $Id; Data = $Data }); "stopped" }
