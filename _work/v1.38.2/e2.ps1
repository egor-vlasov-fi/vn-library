param([string]$Exe = "C:\Claude Projects\VN\publish\VNLibrary-win-x64-v1.38.2-preview\VNLibrary.exe", [string]$Tag = "after")
# Issue 2: Series back in the main action row (Play · Read more · Series) and its controller moves, for Tsui no Sora Remake and
# FLOWERS. Isolated test desktop, published build, copied FakeGame profile (DryRun).
$ExeArg = $Exe; . "C:\Claude Projects\VN\_work\v1.38.2\h.ps1"; $Exe = $ExeArg
$out = New-Object System.Collections.Generic.List[string]
function O($s) { $out.Add($s); Write-Host $s }
function L2($what) { Start-Sleep -Milliseconds 200; O ($what.PadRight(36) + " | " + (F $p)) }
foreach ($game in 'Tsui no Sora Remake', 'FLOWERS') {
    $D = Prof "p-e2-$Tag-$($game.Split(' ')[0])" "--lastpage Continue --motion Full"
    $p = Start-VND -Data $D -Tv -DryRun -Exe $Exe -Window "100,100,1440,880"; Start-Sleep 3
    O "== $game"
    Send-DNav $p PrevTab 1500; Send-DNav $p Accept 1500
    for ($i = 0; $i -lt 16 -and -not ((F $p) -match [regex]::Escape($game)); $i++) { Send-DNav $p Right 450 }
    L2 "library: on $game"
    Send-DNav $p Details 2500; Start-Sleep 3; L2 "Y → Details"
    if (-not ((Log-DTail $p 40 "Series") -match 'Series')) { Start-Sleep 4 }
    O ("   actions: " + (Log-DTail $p 1 "details actions|actions row|Debug"))
    Save-DShot $p "$S\shots\e2-$Tag-$($game.Split(' ')[0])-details.png" | Out-Null
    Send-DNav $p Up 500; L2 "Up from Play (row 0: stays)"
    Send-DNav $p Right 500; L2 "Right"
    Send-DNav $p Right 500; L2 "Right"
    Send-DNav $p Right 500; L2 "Right (end of row)"
    Send-DNav $p Down 500; L2 "Down → next row"
    Send-DNav $p Up 500; L2 "Up → back to the remembered action"
    Send-DNav $p Left 500; L2 "Left"
    Send-DNav $p Right 500; L2 "Right"
    Send-DText $p 4 "focus:Series" 600; L2 "focus Series"
    Send-DNav $p Accept 1500; Start-Sleep 3; L2 "A → Series shelf"
    Send-DNav $p Back 1500; L2 "B → back from the shelf"
    Send-DNav $p Back 1200; L2 "B → library"
    O ("   errors: " + (Errs $p))
    Stop-VND $p
}
$out | Set-Content "$S\results\e2-$Tag.txt"
