. "C:\Claude Projects\VN\_work\v1.29\h.ps1"
Remove-Item Env:VNLIBRARY_DEBUG_DISCOVER_FAKE -ErrorAction SilentlyContinue
$D = Prof "p-t12" "--queue 0 --motion Full --recent 5"
function Want { ((Get-Content "$D\preview-data.json" -Raw | ConvertFrom-Json).wantToRead.items | Measure-Object).Count }
function Queue { ((Get-Content "$D\preview-data.json" -Raw | ConvertFrom-Json).playNext.items | Measure-Object).Count }
$p = Start-VND -Data $D -Tv -DryRun -Window $W1080
Start-Sleep 3
Send-DNav $p NextTab 700; Send-DNav $p NextTab 1500; "Discover: " + (F $p); Shot $p "v-01-empty"
Send-DNav $p Accept 1000; "A Find: " + (F $p)
for ($i = 0; $i -lt 30 -and -not (Log-DTail $p 1 "TV Discover strip: [1-9]"); $i++) { Start-Sleep 1 }
Log-DTail $p 1 "TV Discover strip"; "focus: " + (F $p); Shot $p "v-02-results"
"want before: " + (Want)
Send-DNav $p Right 600; Send-DNav $p Accept 1000; "A poster 2: " + (F $p); Shot $p "v-03-sheet"
Send-DNav $p Accept 1500; "A on Save row: " + (F $p); "want after: " + (Want); Shot $p "v-03b-after-save"
Send-DNav $p Back 800; "B: " + (F $p); Send-DNav $p Down 800; "Down: " + (F $p)
Send-DText $p 4 "click:Include games I own" 500; Send-DText $p 4 "focus:Find suggestions" 400; Send-DNav $p Accept 1000
$n0 = @(Log-DTail $p 50 "TV Discover strip: [1-9].*arrived").Count
for ($i = 0; $i -lt 40 -and @(Log-DTail $p 50 "TV Discover strip: [1-9].*arrived").Count -le $n0; $i++) { Start-Sleep 1 }; Start-Sleep 1
Log-DTail $p 1 "TV Discover strip"
"after owned search: " + (F $p)
for ($k = 0; $k -lt 10; $k++) {
  $f = F $p
  if ($f -like "*In your library*") { Send-DNav $p Accept 1000; "A on owned: " + (F $p); Shot $p "v-04-owned-sheet"; break }
  Send-DNav $p Right 500
}
"queue before: " + (Queue)
Log-DTail $p 3 "sheet|Discover sheet"
Send-DText $p 4 "focus:Add to Play Next*" 500; "row: " + (F $p); Send-DNav $p Accept 1500; "queue after: " + (Queue)
"--- leave and return"
Send-DNav $p PrevTab 1200; Send-DNav $p NextTab 1500; "back on Discover: " + (F $p) + " | " + (Log-DTail $p 1 "Discover page shown")
Stop-VND $p
"errors: " + (Errs $p)
