param([string]$Size = "Default", [string]$Win = "4080,1130,1440,880", [string]$Exe = "")
. "C:\Claude Projects\VN\_work\v1.30\h.ps1"
$D = Prof "p-t1-$Size" "--size $Size --recent 5 --queue 2"
$env:VNLIBRARY_DEBUG_DISCOVER_FAKE = "24"
$a = @{ Data = $D; Tv = $true; DryRun = $true; Window = $Win }; if ($Exe) { $a.Exe = $Exe }
$p = Start-VND @a
Start-Sleep 3
$out = New-Object System.Collections.Generic.List[string]
Send-DNav $p PrevTab 1500; Send-DNav $p PrevTab 1500
foreach ($tab in 0..4) {
  if ($tab -gt 0) { Send-DNav $p NextTab 1500 }
  $out.Add("== tab $tab start: " + (F $p))
  foreach ($i in 1..4) { Send-DNav $p Up 450; $out.Add("  Up$i : " + (F $p)) }
  Send-DNav $p Down 600; $out.Add("  Down : " + (F $p)); foreach ($i in 1..4) { Send-DNav $p Up 350 }
  foreach ($i in 1..8) { Send-DNav $p Right 300; $out.Add("  Right$i : " + (F $p)) }
  Shot $p "t1-$Size-tab$tab"
  Send-DNav $p Back 600; $out.Add("  B : " + (F $p))
}
Stop-VND $p
Remove-Item Env:VNLIBRARY_DEBUG_DISCOVER_FAKE -ErrorAction SilentlyContinue
$out
"errors: " + (Errs $p)
