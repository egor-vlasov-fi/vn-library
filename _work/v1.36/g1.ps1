param([string]$Size = "Default", [string]$Layout = "Single", [string]$Res = "4K", [string]$Exe = "", [string]$Tag = "a", [string]$Extra = "")
# v1.36 Want to read Details gallery (and Single title poster): first title, Letters to Venus (4, 4:3), Muv-Luv TE (9) to 8 / 9 and
# 9 / 9 with the left stick, Kusarihime (1 screenshot), BLACK SHEEP TOWN (own poster), Little Busters (cover hidden). Geometry logged.
. "C:\Claude Projects\VN\_work\v1.36\h.ps1"
$D = Prof "p-g1-$Tag" "--size $Size --recent 5 --wantlayout $Layout --oneshot v37 --hidecover v5 $Extra"
if ($Res -eq "1080") { $env:VNLIBRARY_DEBUG_TV_RECT = "100,100,1920,1080" } else { Remove-Item Env:VNLIBRARY_DEBUG_TV_RECT -ErrorAction SilentlyContinue }
$a = @{ Data = $D; Tv = $true; DryRun = $true; Window = "100,100,1440,880" }; if ($Exe) { $a.Exe = $Exe }
$p = Start-VND @a
Start-Sleep 3
$out = New-Object System.Collections.Generic.List[string]
function L2($what) { $out.Add($what.PadRight(30) + " " + (F $p)) }
function Logs($pat, $n = 1) { (Log-DTail $p $n $pat) | ForEach-Object { $out.Add("   " + ($_ -replace '^.*\[(INFO|WARN)\] ', '')) } }
function LStick($x, $ms = 250) { [void][VnDesk]::PostMessage((Get-DMain $p), 0x805C, [IntPtr]$x, [IntPtr]$ms); Start-Sleep -Milliseconds ($ms + 500) }
$single = $Layout -eq "Single"
# one title forward / back: Single: A on Next / Previous (focus parked on the bar); Rail: Right / Left on the rail
function Step([int]$dir) {
    if ($single) { if ($dir -gt 0) { Send-DNav $p Right 200 } else { Send-DNav $p Left 200 }; Send-DNav $p Accept 900 }
    else { if ($dir -gt 0) { Send-DNav $p Right 900 } else { Send-DNav $p Left 900 } }
}
function GoTo([string]$vn) {
    for ($i = 0; $i -lt 22; $i++) {
        if (Log-DTail $p 1 "Want to read details: $vn from the saved data") { Start-Sleep 2; return }
        Step 1
    }
    $out.Add("   !! $vn not reached")
}
function Home() { if ($single) { Send-DNav $p Down 300; Send-DNav $p Down 300 } } # Single: to the Previous / Next bar
Send-DNav $p NextTab 1500; Send-DNav $p Down 600; L2 "Want to read, a card"
Send-DNav $p Details 3500; L2 "Y → Details"; Logs "TV Want to read: Details for|gallery viewport|single title poster" 3
Start-Sleep 1; Shot $p "g1-$Tag-01-first"; Logs "gallery geometry" 1
Home; L2 "home"
GoTo "v7052"; Shot $p "g1-$Tag-02-te"; L2 "Muv-Luv TE"; Logs "gallery geometry|single title poster" 2
# into the strip, to 8 / 9
Send-DNav $p Up 600; L2 "Up → strip"
for ($i = 0; $i -lt 5; $i++) { Send-DNav $p Right 450 }
Start-Sleep 2; Shot $p "g1-$Tag-03-8of9"; L2 "Right x7 (8 / 9)"; Logs "gallery geometry" 1; Logs "thumb \d+ (decoded|stand-in)" 4
LStick 900; Start-Sleep 1; Shot $p "g1-$Tag-04-9of9"; L2 "LS → 9 / 9"; Logs "gallery geometry|left stick" 2
LStick -900; LStick -900; LStick -900; L2 "LS ← x3"; Logs "gallery geometry" 1
Send-DNav $p PrevTab 600; Send-DNav $p NextTab 600; L2 "LB / RB (one source)"; Logs "ignored \(one screenshot source" 1
Send-DNav $p Down 500; Home; L2 "back down"
GoTo "v47036"; Start-Sleep 1; Shot $p "g1-$Tag-05-ltv"; L2 "Letters to Venus"; Logs "gallery geometry|picture 1 / 4" 2; Logs "thumb \d+ (decoded|stand-in)" 4
GoTo "v37"; Start-Sleep 1; Shot $p "g1-$Tag-06-one"; L2 "Kusarihime (1 shot)"; Logs "gallery geometry|single title poster" 2
GoTo "v21069"; Start-Sleep 1; Shot $p "g1-$Tag-07-bst"; L2 "BLACK SHEEP TOWN"; Logs "gallery geometry|single title poster" 2
GoTo "v5"; Start-Sleep 1; Shot $p "g1-$Tag-08-lb"; L2 "Little Busters (hidden)"; Logs "gallery geometry|single title poster" 2
Send-DNav $p Details 1500; Shot $p "g1-$Tag-09-readmore"; L2 "Y read more"; Logs "synopsis opened" 1
Send-DNav $p Details 900; L2 "Y back"
Send-DNav $p Back 2000; L2 "B → shelf"; Logs "Details closed" 1
Stop-VND $p
Remove-Item Env:VNLIBRARY_DEBUG_TV_RECT -ErrorAction SilentlyContinue
$out; "errors: " + (Errs $p)
