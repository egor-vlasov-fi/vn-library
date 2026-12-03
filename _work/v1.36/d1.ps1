param([string]$Size = "Default", [string]$Res = "4K", [string]$Exe = "", [string]$Tag = "a", [string]$Vn = "v68", [string]$Seed = "v67:Higurashi_no_Naku_Koro_ni", [string]$Find = "Higurashi no Naku Koro ni Kai")
# v1.36 Discover browse: a low-resolution preview (Higurashi Kai 640x480) sits below the top controls, inset from the right, clear of the
# text and above the selector; a full-size one still fills the screen. Discover started from the seed game (hook 9).
. "C:\Claude Projects\VN\_work\v1.36\h.ps1"
$D = Prof "p-d1-$Tag" "--size $Size --recent 5 --addvn $Seed"
if ($Res -eq "1080") { $env:VNLIBRARY_DEBUG_TV_RECT = "100,100,1920,1080" } else { Remove-Item Env:VNLIBRARY_DEBUG_TV_RECT -ErrorAction SilentlyContinue }
$a = @{ Data = $D; Tv = $true; DryRun = $true; Window = "100,100,1440,880" }; if ($Exe) { $a.Exe = $Exe }
$p = Start-VND @a
Start-Sleep 3
$out = New-Object System.Collections.Generic.List[string]
function L2($what) { $out.Add($what.PadRight(30) + " " + (F $p)) }
function Logs($pat, $n = 1) { (Log-DTail $p $n $pat) | ForEach-Object { $out.Add("   " + ($_ -replace '^.*\[(INFO|WARN)\] ', '')) } }
function LStick($x, $ms = 250) { [void][VnDesk]::PostMessage((Get-DMain $p), 0x805C, [IntPtr]$x, [IntPtr]$ms); Start-Sleep -Milliseconds ($ms + 500) }
Send-DHook $p 0x8056 9 300
for ($i = 0; $i -lt 40 -and -not (Log-DTail $p 1 "Discover #\d+: \d+ result"); $i++) { Start-Sleep -Milliseconds 400 }
Start-Sleep 3; Logs "TV Discover preview: .* shown" 1; Shot $p "d1-$Tag-00-first"
for ($k = 0; $k -lt 30 -and -not ((F $p) -match [regex]::Escape($Find) + "'?$|" + [regex]::Escape($Find) + "[,.]"); $k++) { if ($k -eq 0) { Send-DNav $p Down 300; continue }; Send-DNav $p Right 400 }
Start-Sleep 5; Shot $p "d1-$Tag-01-browse"; L2 "low-res title in rail"; Logs "TV Discover preview: $Vn frame" 2
LStick 900; Start-Sleep 3; Shot $p "d1-$Tag-02-next"; L2 "LS → next frame"; Logs "TV Discover preview: $Vn frame" 1
Send-DNav $p Right 400; Start-Sleep 4; Shot $p "d1-$Tag-03-other"; L2 "next title"; Logs "TV Discover preview: v\d+ frame" 1
Send-DNav $p Left 400; Start-Sleep 4; L2 "back"; Logs "TV Discover preview: $Vn frame" 1
Send-DNav $p Details 4000; Shot $p "d1-$Tag-04-details"; L2 "Y Details"; Logs "gallery geometry" 1
Send-DNav $p Back 2500; L2 "B back"; Logs "TV Discover preview: $Vn frame" 1
Stop-VND $p
Remove-Item Env:VNLIBRARY_DEBUG_TV_RECT -ErrorAction SilentlyContinue
$out; "errors: " + (Errs $p)
