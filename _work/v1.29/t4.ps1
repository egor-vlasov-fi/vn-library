param([string]$Win = "4080,1130,1440,880", [string]$Tag = "d", [string]$Motion = "Full", [int[]]$Qs = @(0,1,6))
. "C:\Claude Projects\VN\_work\v1.29\h.ps1"
function QCount($d) { (Get-Content "$d\preview-data.json" -Raw | ConvertFrom-Json).playNext.items.Count }

foreach ($q in $Qs) {
  "=== queue $q"
  $D = Prof "p-t4-$Tag-$q" "--queue $q --motion $Motion --recent 5"
  $p = Start-VND -Data $D -Tv -DryRun -Window $Win
  Start-Sleep 3
  Send-DNav $p Down 600; "Down: " + (F $p); Shot $p "$Tag-q$q-1-entry"
  Send-DNav $p Accept 1100; "A: " + (F $p); Shot $p "$Tag-q$q-2-open"
  if ($q -gt 0) {
    if ($q -eq 6) { Send-DNav $p Right 400; Send-DNav $p Right 700; "Right x2: " + (F $p) }
    Send-DNav $p Menu 1000; "X: " + (F $p); Shot $p "$Tag-q$q-3-menu"
    $t = if ($q -eq 1) { "CLANNAD" } else { "Tsui no Sora Remake" }; Send-DText $p 4 "focus:Remove $t from Play Next" 500; "row: " + (F $p)
    $before = QCount $D
    Send-DNav $p Accept 900; "A (remove): " + (F $p)
    Send-DNav $p Accept 900; "A again: " + (F $p); Send-DNav $p Back 700; "B: " + (F $p)
    "queue in sidecar: $before -> " + (QCount $D)
    Shot $p "$Tag-q$q-4-after-remove"
  }
  Send-DNav $p Back 900; "B: " + (F $p)
  Send-DNav $p Up 700; "Up: " + (F $p)
  if ($q -eq 6) {
    $h = Get-DMain $p
    for ($i = 0; $i -lt 12; $i++) { [void][VnDesk]::PostMessage($h, 0x8054, [IntPtr]3, [IntPtr]::Zero); Start-Sleep -Milliseconds 40 }
    Start-Sleep -Milliseconds 900; "Right x12 @40ms: " + (F $p); Shot $p "$Tag-rapid-right"
    for ($i = 0; $i -lt 12; $i++) { [void][VnDesk]::PostMessage($h, 0x8054, [IntPtr]2, [IntPtr]::Zero); Start-Sleep -Milliseconds 40 }
    Start-Sleep -Milliseconds 900; "Left x12 @40ms: " + (F $p); Shot $p "$Tag-rapid-left"
    for ($i = 0; $i -lt 6; $i++) { [void][VnDesk]::PostMessage($h, 0x8054, [IntPtr]9, [IntPtr]::Zero); Start-Sleep -Milliseconds 60; [void][VnDesk]::PostMessage($h, 0x8054, [IntPtr]5, [IntPtr]::Zero); Start-Sleep -Milliseconds 60 }
    Start-Sleep -Milliseconds 1200; "Y/B x6 fast: " + (F $p); Shot $p "$Tag-yb-spam"
    (Log-DTail $p 8 "details (opened|closed)|rail settled") -join "`n"
  }
  Stop-VND $p
  "errors: " + (Errs $p)
}
