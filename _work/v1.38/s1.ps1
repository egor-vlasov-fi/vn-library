param([string]$Exe = "C:\Claude Projects\VN\src\VNLibrary\bin\Debug\net10.0-windows\win-x64\VNLibrary.exe", [string]$Tag = "dbg", [string]$Size = "Default", [string]$Vn = "v14267", [string]$Extra = "", [string]$Env = "", [int]$Oled = 0)
# v1.38 Series shelf (live VNDB): FLOWERS from an owned part (library Details), choices, Details of a part and back, save a
# missing part, then the same series from that saved part's Want to read Details.
$ExeArg = $Exe; . "C:\Claude Projects\VN\_work\v1.38\h.ps1"; $Exe = $ExeArg
$out = New-Object System.Collections.Generic.List[string]
function O($s) { $out.Add($s) }
function L2($what) { O ($what.PadRight(44) + " " + (F $p)) }
function Logs($pat, $n = 1) { (Log-DTail $p $n $pat) | ForEach-Object { O ("   " + ($_ -replace '^\S+ \[(INFO|WARN)\] ', '')) } }
$D = Prof "p-s1-$Tag" "--size $Size --lastpage Continue --addvn ${Vn}:FLOWERS_-Le_volume_sur_printemps- $Extra"
if ($Oled) { SetSettings $D '{"tvOledBlack": true, "tvCinematicLighting": true}' }
if ($Env) { foreach ($kv in $Env -split ';') { $k, $v = $kv -split '=', 2; Set-Item "Env:$k" $v } }
$p = Start-VND -Data $D -Tv -DryRun -Exe $Exe -Window "100,100,1440,880"; Start-Sleep 3
Send-DNav $p PrevTab 1500; L2 "PrevTab"
Send-DNav $p Accept 1500; L2 "A → All games"
for ($i = 0; $i -lt 10 -and -not ((F $p) -match "FLOWERS"); $i++) { Send-DNav $p Right 450 }
L2 "on FLOWERS"
Send-DNav $p Details 2500; L2 "Y → Details"
Start-Sleep 3
Send-DText $p 4 "focus:Series" 700; L2 "focus Series"
Shot $p "s1-$Tag-01-details"
Send-DNav $p Accept 1200; L2 "A → shelf"
Start-Sleep 6
L2 "shelf loaded"; Logs "Series: v\d+ →|Series: .* round" 3
Shot $p "s1-$Tag-02-shelf"
Send-DNav $p Right 500; L2 "Right"; Send-DNav $p Right 500; L2 "Right"; Send-DNav $p Right 500; L2 "Right"; Send-DNav $p Right 500; L2 "Right (end)"
Shot $p "s1-$Tag-03-winter"
Send-DNav $p Left 500; L2 "Left (Automne)"
Send-DNav $p Accept 900; L2 "A → choices"; Shot $p "s1-$Tag-04-sheet"
Send-DText $p 4 "focus:Series: Save*" 500; Send-DNav $p Accept 1200; L2 "Save to Want to read"; Logs "Series: v\d+ '.*' saved" 1
Send-DNav $p Left 500; L2 "Left (Ete)"
Send-DNav $p Details 2500; L2 "Y → part Details"; Shot $p "s1-$Tag-05-part-details"
Send-DNav $p Back 1200; L2 "B → shelf"
Send-DNav $p Back 1200; L2 "B → library Details"
Send-DNav $p Back 1000; L2 "B → Library"
Send-DNav $p Back 1000; L2 "B → collections"
# the saved part's own Details: the same series, Automne current
Send-DNav $p NextTab 900; Send-DNav $p NextTab 1500; L2 "Want to read tab"
Send-DText $p 4 "focus:FLOWERS*" 700; L2 "focus saved FLOWERS"
Send-DNav $p Details 3000; Start-Sleep 3; L2 "Y → Want Details"
Send-DText $p 4 "focus:Series" 700; L2 "focus Series"; Send-DNav $p Accept 2500; L2 "A → shelf from Automne"
Logs "Series: v\d+ →" 1
Shot $p "s1-$Tag-06-shelf-from-want"
Send-DNav $p Back 1000; L2 "B → Want Details"
O ("errors: " + (Errs $p))
Stop-VND $p
if ($Env) { foreach ($kv in $Env -split ';') { Remove-Item ("Env:" + ($kv -split '=')[0]) -ErrorAction SilentlyContinue } }
$out
