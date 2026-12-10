param([string]$Exe = "C:\Claude Projects\VN\src\VNLibrary\bin\Debug\net10.0-windows\win-x64\VNLibrary.exe", [string]$Tag = "dbg", [string]$Size = "Default", [string]$Res = "4k", [int]$Wheel = 0, [string]$Search = "")
# v1.38 Discover → Refine → Tags: the last row at maximum scroll (D-pad, or -Wheel 1 for the mouse wheel; -Search narrows the cards? no: adds matches)
$ExeArg = $Exe; . "C:\Claude Projects\VN\_work\v1.38\h.ps1"; $Exe = $ExeArg
$D = Prof "p-t1-$Tag-$Size-$Res" "--size $Size --lastpage Continue"
if ($Res -eq "1080") { $env:VNLIBRARY_DEBUG_TV_RECT = "0,0,1920,1080" } else { Remove-Item Env:VNLIBRARY_DEBUG_TV_RECT -ErrorAction SilentlyContinue }
$p = Start-VND -Data $D -Tv -DryRun -Exe $Exe -Window "100,100,1440,880"; Start-Sleep 3
Send-DNav $p NextTab 900; Send-DNav $p NextTab 1800
if ((F $p) -notmatch "Refine|Find|Tag ") { Send-DText $p 4 "focus:Refine*" 600 }
Send-DNav $p Accept 1800; "tab: " + (F $p)
if ((F $p) -notmatch "^Button 'Tag ") { Send-DNav $p Down 500 }
"refine: " + (F $p)
if ($Search) {
    foreach ($q in $Search -split ',') {
        Send-DText $p 1 $q 3000
        Send-DText $p 4 "focus:Add tag *" 500; "match: " + (F $p); Send-DNav $p Accept 700
        Send-DText $p 4 "focus:Add tag *" 500; Send-DNav $p Accept 700
    }
    Send-DText $p 1 "" 600
    Send-DText $p 4 "focus:Tag Mystery*" 500
}
if ($Wheel) {
    # a real WM_MOUSEWHEEL posted to the window, pointer over the cards (WM_MOUSEMOVE first so WPF knows where the pointer is)
    $pt = if ($Res -eq "1080") { @(500, 500) } else { @(1000, 1000) }
    $lp = [IntPtr](($pt[1] -shl 16) -bor $pt[0])
    [void][VnDesk]::PostMessage((Get-DMain $p), 0x200, [IntPtr]::Zero, $lp); Start-Sleep -Milliseconds 300
    for ($i = 0; $i -lt 30; $i++) { [void][VnDesk]::PostMessage((Get-DMain $p), 0x20A, [IntPtr](-120 * 65536), $lp); Start-Sleep -Milliseconds 60 }
    Start-Sleep 1
}
else { $last = ""; for ($i = 0; $i -lt 30; $i++) { Send-DNav $p Down 260; $f = F $p; if ($f -eq $last -or $f -notmatch "^Button 'Tag ") { break }; $last = $f } ; if ((F $p) -notmatch "^Button 'Tag ") { Send-DNav $p Up 400 } }
"bottom: " + (F $p)
Send-DText $p 4 "refbounds:x" 500
(Log-DTail $p 3 "Refine bounds") | ForEach-Object { $_ -replace '^\S+ ', '' }
Shot $p "t1-$Tag-$Size-$Res-w$Wheel"
Stop-VND $p; Remove-Item Env:VNLIBRARY_DEBUG_TV_RECT -ErrorAction SilentlyContinue
