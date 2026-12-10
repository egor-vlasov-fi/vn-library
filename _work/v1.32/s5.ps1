param([string]$Size = "Default", [string]$Motion = "Full", [string]$Win = "4080,1130,1440,880", [string]$Exe = "", [string]$Tag = "a", [string]$Layout = "Gallery")
# Sections 5 + 6: centred carousels (Continue, Library, a one-title collection), caption axis + Steam total; Gallery / Legacy Details.
# SubaHibi keeps its Steam AppID (Steam's own total, read-only); DryRun: Play is logged, never started.
. "C:\Claude Projects\VN\_work\v1.32\h.ps1"
$D = Prof "p-s5-$Tag" "--size $Size --motion $Motion --recent 5 --keepsteam 658620 --layout $Layout --libview Carousel"
$a = @{ Data = $D; Tv = $true; DryRun = $true; Window = $Win }; if ($Exe) { $a.Exe = $Exe }
$p = Start-VND @a
Start-Sleep 3
$out = New-Object System.Collections.Generic.List[string]
function L2($what) { $out.Add($what.PadRight(30) + " " + (F $p)) }
function Logs($pat, $n = 1) { (Log-DTail $p $n $pat) | ForEach-Object { $out.Add("   " + ($_ -replace '^.*\[(INFO|WARN)\] ', '')) } }
function Hn($what) { $out.Add(("  hints @ " + $what).PadRight(30) + " " + ((Log-DTail $p 1 "Hints") -replace '^.*Hints: ', '')) }
function Focus($name, $wait = 700) { Send-DText $p 4 "focus:$name" $wait; L2 "focus $name" }
L2 "start (Continue)"; Logs "Continue carousel: covers" 1
Shot $p "s5-$Tag-01-continue"
Send-DNav $p Right 900; Send-DNav $p Right 120; Send-DNav $p Left 120; Send-DNav $p Right 900; L2 "R, fast R L R"; Logs "Continue rail settled" 1
Focus "Subarashiki*"; Shot $p "s5-$Tag-02-continue-subahibi"
# Details from Continue (layout under test)
Send-DNav $p Details 2500; L2 "Y Details"; Logs "details filmstrip|details art" 2; Hn "Details"
Shot $p "s5-$Tag-03-details"
Send-DNav $p Right 600; L2 "Right"; Send-DNav $p Right 900; L2 "Right (gallery?)"; Hn "gallery"
Send-DNav $p Right 1200; L2 "Right (next shot)"; Send-DNav $p Right 1500; L2 "Right (shot 3)"
Shot $p "s5-$Tag-04-gallery-shot3"
Send-DNav $p Accept 1500; L2 "A fullscreen"; Send-DNav $p Right 1200; L2 "viewer Right"; Send-DNav $p Back 1500; L2 "B (same shot?)"; Hn "after viewer"
Send-DNav $p Up 600; L2 "Up (tabs)"; Send-DNav $p Down 600; L2 "Down (strip)"
Send-DNav $p Details 1500; L2 "Y (synopsis)"; Shot $p "s5-$Tag-05-synopsis"; Send-DNav $p Back 1400; L2 "B (back to shot)"; Hn "after synopsis"
Send-DNav $p Back 1500; L2 "B (Details closed)"
# Library carousel
Send-DNav $p PrevTab 1200; Send-DNav $p PrevTab 1800; L2 "Library"; Logs "TV Library carousel: covers|Library carousel: \d+ cover" 2
Focus "Subarashiki*"; Shot $p "s5-$Tag-06-library-subahibi"
Send-DText $p 1 "Tsui" 1500; L2 "search Tsui"; Focus "Tsui*"; Shot $p "s5-$Tag-07-library-tsui"
Send-DText $p 1 "" 1500
Focus "The Extraordinarily*"; Shot $p "s5-$Tag-08-library-long"
Send-DNav $p Right 120; Send-DNav $p Right 120; Send-DNav $p Left 120; Send-DNav $p Right 900; L2 "fast R R L R"; Logs "Library carousel settled" 1
# One-title collection
Send-DNav $p NextTab 1800; L2 "My Collections"; Focus "New collection*"; Send-DNav $p Accept 2500; L2 "A (open collection)"
Send-DNav $p Down 800; L2 "Down (cover)"
Shot $p "s5-$Tag-09-collection"
Send-DNav $p Details 2500; L2 "Y Details (collection)"; Send-DNav $p Back 1500; L2 "B (same cover?)"
Stop-VND $p
$out; "errors: " + (Errs $p)
