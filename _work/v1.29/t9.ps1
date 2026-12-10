param([string]$Win = "4080,1130,1440,880", [string]$Tag = "m", [string]$Size = "Default", [string]$Motion = "Full")
. "C:\Claude Projects\VN\_work\v1.29\h.ps1"
$D = Prof "p-t9-$Tag" "--queue 2 --motion $Motion --size $Size --recent 5 --sounds 0"
$p = Start-VND -Data $D -Tv -DryRun -Window $Win
Start-Sleep 3
Send-DText $p 4 "focus:TV Settings" 400; "focus: " + (F $p)
Send-DNav $p Accept 1500; "A: " + (F $p); Shot $p "$Tag-01-settings"
"windows: " + (([VnDesk]::Windows($p.Id) | Where-Object { [VnDesk]::IsWindowVisible($_) } | ForEach-Object { [VnDesk]::Title($_) }) -join ' | ')
Send-DNav $p Right 600; "Right: " + (F $p)
for ($i = 1; $i -le 4; $i++) { Send-DNav $p Down 350 }; "Down x4: " + (F $p); Shot $p "$Tag-02-down4"
Send-DText $p 4 "focus:Interface sounds" 500; Send-DNav $p Accept 600; "A sounds: " + (F $p)
Send-DNav $p Down 500; "Down: " + (F $p)
$h = Get-DMain $p
for ($i = 0; $i -lt 8; $i++) { [void][VnDesk]::PostMessage($h, 0x8054, [IntPtr]2, [IntPtr]::Zero); Start-Sleep -Milliseconds 40 }
Start-Sleep -Milliseconds 800; "Left x8 fast: " + (F $p) + " | " + (Log-DTail $p 1 "volume")
for ($i = 1; $i -le 12; $i++) { Send-DNav $p Down 250 }; Start-Sleep -Milliseconds 500; "Down x12: " + (F $p); Shot $p "$Tag-03-down12"
Stick $p -1400 900; Shot $p "$Tag-04-stick-up"
Send-DNav $p Back 600; "B: " + (F $p); Shot $p "$Tag-05-b-sidebar"
Send-DNav $p Back 1200; "B: " + (F $p); Shot $p "$Tag-06-closed"
$s = Get-Content "$D\settings.json" -Raw | ConvertFrom-Json; "saved: tvSounds=" + $s.tvSounds + " volume=" + $s.tvSoundVolume
Log-DTail $p 3 "Settings"
Stop-VND $p
"errors: " + (Errs $p)
