. "C:\Claude Projects\VN\_work\v1.29\h.ps1"
$env:VNLIBRARY_DEBUG_DISCOVER_FAKE = "24"
$D = Prof "p-t13" "--queue 0 --motion Full --recent 5"
function Queue { ((Get-Content "$D\preview-data.json" -Raw | ConvertFrom-Json).playNext.items | Measure-Object).Count }
$p = Start-VND -Data $D -Tv -DryRun -Window $W1080
Start-Sleep 3
Send-DNav $p NextTab 700; Send-DNav $p NextTab 1500; "poster: " + (F $p)
Send-DNav $p Accept 1000; Log-DTail $p 1 "sheet 'discover suggestion' opened"; Shot $p "w-owned-sheet"
"queue before: " + (Queue)
Send-DText $p 4 "focus:Add to Play Next*" 500; "row: " + (F $p); Send-DNav $p Accept 1500; "queue after: " + (Queue)
Send-DNav $p Right 600; Send-DNav $p Right 600; Send-DNav $p Right 600; Send-DNav $p Right 600; Send-DNav $p Right 600; Send-DNav $p Accept 1000; "6th poster sheet: " + (Log-DTail $p 1 "sheet 'discover suggestion' opened"); Shot $p "w-notowned-sheet"
Stop-VND $p
Remove-Item Env:VNLIBRARY_DEBUG_DISCOVER_FAKE
