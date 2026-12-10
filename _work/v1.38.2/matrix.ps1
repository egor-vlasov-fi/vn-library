param([string[]]$Disps = @("LG", "M1080", "G8"), [string[]]$Motions = @("Full", "Off"), [int]$Rounds = 5)
# Published before/after: v1.38.1 vs v1.38.2 on each display, Motion Full and Off. Summary to results\matrix.txt.
$W = "C:\Claude Projects\VN\_work\v1.38.2"
$vers = [ordered]@{ "v1.38.1" = "C:\Claude Projects\VN\publish\VNLibrary-win-x64-v1.38.1-preview\VNLibrary.exe"; "v1.38.2" = "C:\Claude Projects\VN\publish\VNLibrary-win-x64-v1.38.2-preview\VNLibrary.exe" }
$out = "$W\results\matrix.txt"
foreach ($d in $Disps) { foreach ($m in $Motions) { foreach ($v in $vers.Keys) {
    $tag = "m-$v"
    $r = & "$W\fm.ps1" -Exe $vers[$v] -Tag $tag -Disp $d -Motion $m -Rounds $Rounds
    $first = ($r | Select-String "^open  #1:") -replace 'vblanks/frame', '|' -replace '\| accumulated.*', ''
    $avg = $r | Select-String "avg:"
    $ui = Get-Content "$W\p-fm-$tag-$d-$m\logs\vnlibrary.log" | Select-String "Timing: details|Perf: Library Details" | ForEach-Object { ($_.Line -replace '^\S+ \S+ \[INFO\] ', '') -replace ', GCs.*', '' -replace 'synchronous work.*ready for input at', 'ready at' -replace 'longest wait for the UI thread', 'UI wait' }
    $block = @("== $d $m $v") + @($first | ForEach-Object { "  $_" }) + @($avg | ForEach-Object { "  $_" }) + @($ui | ForEach-Object { "    $_" }) + @($r | Select-String "errors:" | ForEach-Object { "  $_" })
    $block | Add-Content $out; $block | Select-Object -First 4
} } }
