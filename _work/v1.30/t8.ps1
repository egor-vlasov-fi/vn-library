# My Collections: Y on the built-in All games tile, then on user collections (menu rows from the log + shots).
. "C:\Claude Projects\VN\_work\v1.30\h.ps1"
$D = Prof "p-t8" "--size Default --recent 5"
$p = Start-VND -Data $D -Tv -DryRun -Window $W1080
Start-Sleep 3
Send-DNav $p PrevTab 1800; "tab: " + (F $p)
foreach ($k in 0..3) {
  Send-DNav $p Details 1000; "Y on tile $k -> " + (F $p)
  (Log-DTail $p 1 "sheet|Collection menu|collection menu") 
  Shot $p "t8-menu-$k"
  Send-DNav $p Back 700; "B -> " + (F $p)
  Send-DNav $p Right 500
}
Stop-VND $p
"errors: " + (Errs $p)
