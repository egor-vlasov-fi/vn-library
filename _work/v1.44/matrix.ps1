param([string[]]$Builds = @("v1.43", "step1"), [string[]]$Flows = @("cont", "want", "refine", "profile", "phone"), [int]$Reps = 1, [string]$Out = "matrix.txt")
# v1.44 before / after: the same scenarios on each build (visible TV window on DISPLAY3, live-profile copy, Motion Full, Lighting on).
$S = "C:\Claude Projects\VN\_work\v1.44"
$exe = @{ "v1.43" = "C:\Claude Projects\VN\publish\VNLibrary-win-x64-v1.43.0-preview\VNLibrary.exe"; "step1" = "$S\pub-step1\VNLibrary.exe"; "final" = "$S\pub-final\VNLibrary.exe" }
foreach ($f in $Flows) { foreach ($rep in 1..$Reps) { foreach ($b in $Builds) {
    $tag = "m-$b-r$rep"; $sp = $null
    if ($f -eq 'phone') { $sp = python "$S\phone.py" start 8811 }
    try { $r = & "$S\run.ps1" -Exe $exe[$b] -Tag $tag -Flow $f -PhonePort $(if ($f -eq 'phone') { 8811 } else { 0 }) 2>&1 | ForEach-Object { "$_" } }
    finally { if ($sp) { python "$S\phone.py" stop $sp | Out-Null } }
    $keep = $r | Where-Object { $_ -match '^(SUM|UI stalls|  at )' }
    $block = @("== $f $b rep $rep") + @($keep | ForEach-Object { "  $_" })
    $block | Add-Content "$S\results\$Out"; $block
} } }
