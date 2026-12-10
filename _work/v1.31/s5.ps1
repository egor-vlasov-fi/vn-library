param([string]$Size = "Default", [string]$Motion = "Full", [string]$Win = "4080,1130,1440,880", [string]$Exe = "", [string]$Tag = "a")
# Section 5: Library Carousel view (switch, browse, fast reversal, A/X/Y, search 1 / 0, back to Grid keeping the title),
# Continue rail unchanged, Discover rail emphasis (fixture rail).
. "C:\Claude Projects\VN\_work\v1.31\h.ps1"
$D = Prof "p-s5-$Tag" "--size $Size --motion $Motion --recent 5"
$env:VNLIBRARY_DEBUG_DISCOVER_FAKE = "24"
$a = @{ Data = $D; Tv = $true; DryRun = $true; Window = $Win }; if ($Exe) { $a.Exe = $Exe }
$p = Start-VND @a
Start-Sleep 3
$out = New-Object System.Collections.Generic.List[string]
function L2($what) { $out.Add($what.PadRight(30) + " " + (F $p)) }
function Logs($pat, $n = 1) { (Log-DTail $p $n $pat) | ForEach-Object { $out.Add("   " + ($_ -replace '^.*\[(INFO|WARN)\] ', '')) } }
function Focus($name, $wait = 600) { Send-DText $p 4 "focus:$name" $wait; L2 "focus $name" }
# Continue rail (unchanged): step right then left, settled positions
Send-DNav $p Right 900; Send-DNav $p Left 900; Logs "Continue rail settled" 1
Send-DNav $p PrevTab 1200; Send-DNav $p PrevTab 1500; L2 "Library (grid)"
Send-DNav $p Right 400; Send-DNav $p Right 500; L2 "grid: 3rd cover"
Focus "Library view*"; Send-DNav $p Accept 1200; L2 "A → Carousel"; Logs "Library view|Library carousel:" 2
Send-DNav $p Down 800; L2 "Down (selected cover)"
Shot $p "s5-$Tag-01-carousel"
Send-DText $p 3 "$S\shots\s5-$Tag-02-glide.png|8|45|Right" 2500; L2 "Right (frames)"
Send-DNav $p Right 120; Send-DNav $p Left 120; Send-DNav $p Right 120; Send-DNav $p Left 700; L2 "fast R L R L"
Logs "Library carousel: cover|Library carousel settled" 3
Shot $p "s5-$Tag-03-after-fast"
Send-DNav $p Details 2500; L2 "Y Details"; Shot $p "s5-$Tag-03b-details"; Send-DNav $p Back 1500; L2 "B (back on cover)"
Send-DNav $p Menu 1200; L2 "X game menu"; Shot $p "s5-$Tag-04-menu"; Send-DNav $p Back 900; L2 "B"
Send-DText $p 1 "Tsui" 1500; L2 "search Tsui"; Logs "Library carousel: \d+ cover" 1; Shot $p "s5-$Tag-05-one"
Send-DText $p 1 "zzzzqq" 1500; L2 "search none"; Shot $p "s5-$Tag-06-none"
Send-DText $p 1 "" 1500; L2 "search cleared"; Logs "Library carousel: \d+ cover" 1
Focus "Library view*"; Send-DNav $p Accept 1200; L2 "A → Grid"; Logs "Library view" 1
Send-DNav $p Down 800; L2 "Down (grid: selected kept?)"
Shot $p "s5-$Tag-07-grid"
# Discover rail emphasis (fixture posters)
Send-DNav $p NextTab 1200; Send-DNav $p NextTab 1200; Send-DNav $p NextTab 1200; Send-DNav $p NextTab 2000; L2 "Discover"
Send-DNav $p Right 600; Send-DNav $p Right 900; L2 "Right x2"
Send-DText $p 3 "$S\shots\s5-$Tag-08-dglide.png|8|45|Right" 2500; L2 "Right (frames)"
Shot $p "s5-$Tag-09-discover"
Send-DNav $p Details 2500; Send-DNav $p Back 1500; L2 "Y, B (same poster?)"
Stop-VND $p
Remove-Item Env:VNLIBRARY_DEBUG_DISCOVER_FAKE -ErrorAction SilentlyContinue
$out; "errors: " + (Errs $p)

