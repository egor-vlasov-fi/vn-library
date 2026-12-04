param([string]$Exe = "C:\Claude Projects\VN\publish\VNLibrary-win-x64-v1.36.0-preview\VNLibrary.exe", [string]$Tag = "a")
# exploratory: TV → Want to read → STEINS;GATE; what the saved title offers with a synthetic Steam root
. "C:\Claude Projects\VN\_work\v1.37\h.ps1"
python "$S\mksteam.py" | Out-Null
$D = Prof "p-st0-$Tag" "--steamroot steam-fake --wantposter v2002 --lastpage Want"
$p = Start-VND -Data $D -Tv -DryRun -Exe $Exe -Window "100,100,1440,880"; Start-Sleep 3
"start: " + (F $p)
Send-DNav $p NextTab 1800; "RB: " + (F $p)
Send-DNav $p Down 700; "Down: " + (F $p)
foreach ($n in "STEINS;GATE","*STEINS;GATE*","cover 'STEINS;GATE'") { Send-DText $p 4 "focus:$n" 700; "focus $n : " + (F $p) }
Shot $p "st0-$Tag-01"
Log-DTail $p 25 "Want|Steam|Debug"
Stop-VND $p
"errors: " + (Errs $p)
