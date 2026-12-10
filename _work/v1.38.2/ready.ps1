# Input readiness (the app's Perf lines) per matrix run.
$t = Get-Content "C:\Claude Projects\VN\_work\v1.38.2\results\matrix.txt"
$cur = ""; $rows = @()
foreach ($l in $t) {
    if ($l -match '^== (.*)') { $cur = $Matches[1]; continue }
    if ($l -match 'Perf: Library Details (open|back).*ready at (\d+) ms; UI wait (\d+) ms') {
        $w = $Matches[1]; if ($l -match '\(first\)') { $w += ' (first)' }
        $rows += [pscustomobject]@{ Run = $cur; What = $w; Ready = [int]$Matches[2]; Wait = [int]$Matches[3] }
    }
}
$rows | Group-Object Run, What | ForEach-Object { "{0,-22} {1,-13} ready {2,-20} UI wait {3}" -f $_.Group[0].Run, $_.Group[0].What, ($_.Group.Ready -join ','), ($_.Group.Wait -join ',') }
