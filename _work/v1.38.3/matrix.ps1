param([string[]]$Disps = @("G8"), [string[]]$Flows = @("cont", "want"), [string]$Motion = "keep", [string]$Suffix = "", [string[]]$Only = @())
# Published before/after: v1.38.2 vs v1.38.3, live-profile copies, visible fullscreen on each display. Summaries → results\matrix.txt
$W = "C:\Claude Projects\VN\_work\v1.38.3"
$vers = [ordered]@{ "v1.38.2" = "C:\Claude Projects\VN\publish\VNLibrary-win-x64-v1.38.2-preview\VNLibrary.exe"; "v1.38.3" = "C:\Claude Projects\VN\publish\VNLibrary-win-x64-v1.38.3-preview\VNLibrary.exe" }
foreach ($d in $Disps) { foreach ($f in $Flows) { foreach ($v in @($vers.Keys | Where-Object { $Only.Count -eq 0 -or $Only -contains $_ })) {
    $tag = "m-$v$Suffix"
    for ($try = 1; $try -le 2; $try++) {
        $r = & "$W\run.ps1" -Exe $vers[$v] -Tag $tag -Disp $d -Flow $f -Rounds 6 -Motion $Motion 2>&1 | ForEach-Object { "$_" }
        $bad = @($r | Select-String "left out of SUM").Count
        if ($bad -le 2) { break }
    }
    $sum = $r | Select-String "^SUM" | ForEach-Object { $_.Line }
    $block = @("== $d $f $v motion=$Motion (probe-invalid samples: $bad, try $try)") + @($sum | ForEach-Object { "  $_" })
    $block | Add-Content "$W\results\matrix.txt"; $block
} } }
