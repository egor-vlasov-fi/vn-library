param([string]$Win = "4080,1130,1440,880", [string]$Tag = "1080-Default-Full", [string]$Size = "Default", [string]$Motion = "Full", [string]$Exe = "", [switch]$Few)
. "C:\Claude Projects\VN\_work\v1.29\h.ps1"
$D = Prof "p-smoke-$Tag" "--queue 6 --motion $Motion --size $Size --recent 5"
$env:VNLIBRARY_DEBUG_DISCOVER_FAKE = "24"
$a = @{ Data = $D; Tv = $true; DryRun = $true; Window = $Win }; if ($Exe) { $a.Exe = $Exe }
$p = Start-VND @a
Start-Sleep 3
$out = New-Object System.Collections.Generic.List[string]
function Rec($k, $v) { $out.Add("$k : $v") }
function Cl { (Log-DTail $p 1 "details closed|Read more closed|Play Next (opened|closed)|TV Settings closed|focus back") -replace '^\S+ \[INFO\] ', '' }
Shot $p "s-$Tag-01-continue"; Rec "start" (F $p)
Send-DNav $p Right 700; Send-DNav $p Right 900; Rec "rail Right x2" (F $p)
Send-DNav $p Details 1500; Rec "Y" (F $p); Shot $p "s-$Tag-02-details"
Send-DNav $p Right 500; Send-DNav $p Accept 1300; Rec "Read more" (F $p); Shot $p "s-$Tag-03-readmore"
Send-DNav $p Down 400; Send-DNav $p Down 600
Send-DNav $p Back 1000; Rec "B (synopsis)" (Cl)
Send-DNav $p Down 400; Send-DNav $p Down 400; Send-DNav $p Down 700; Rec "Down x3" (F $p); Shot $p "s-$Tag-04-strip"
Send-DNav $p Back 1400; Rec "B (details)" (Cl)
Send-DNav $p Down 600; Send-DNav $p Accept 1200; Rec "Play Next" (F $p); Shot $p "s-$Tag-05-queue"
Send-DNav $p Back 900; Rec "B (queue)" (Cl)
if (-not $Few) {
  Send-DNav $p PrevTab 1500; Shot $p "s-$Tag-06-collections"; Rec "collections" (F $p)
  Send-DNav $p NextTab 800; Send-DNav $p NextTab 800; Send-DNav $p NextTab 1500; Rec "discover" (F $p); Shot $p "s-$Tag-07-discover"
  Send-DNav $p Down 700; Rec "discover Down" (F $p); Shot $p "s-$Tag-08-discover-down"
  Send-DText $p 4 "focus:TV Settings" 400; Send-DNav $p Accept 1500; Rec "settings" (F $p); Shot $p "s-$Tag-09-settings"
  Send-DNav $p Back 1200; Rec "B (settings)" (Cl)
}
Stop-VND $p
Remove-Item Env:VNLIBRARY_DEBUG_DISCOVER_FAKE -ErrorAction SilentlyContinue
$out
"errors: " + (Errs $p)
