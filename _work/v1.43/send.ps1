# send.ps1 -Id <pid> -Kind c|n -Text <text>: CopyData 4 (focus:/click: by name) or a controller command, to the test launcher on the isolated desktop
param([int]$Id, [string]$Kind, [string]$Text)
Import-Module "C:\Claude Projects\VN\tools\harness\vndesk.psm1" -Force -WarningAction SilentlyContinue
$h = [VnDesk]::Main($Id)
if ($h -eq [IntPtr]::Zero) { "no window"; exit 1 }
$nav = @{ Up = 0; Down = 1; Left = 2; Right = 3; Accept = 4; Back = 5; Menu = 6 }
if ($Kind -eq 'c') { [void][VnDesk]::CopyData($h, 4, $Text) } else { [void][VnDesk]::PostMessage($h, 0x8054, [IntPtr]$nav[$Text], [IntPtr]::Zero) }
"sent"
