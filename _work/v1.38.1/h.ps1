# v1.38.1 helpers: dot-source the v1.38 ones, then work in _work\v1.38.1
$ExeKeep = $Exe; . "C:\Claude Projects\VN\_work\v1.38\h.ps1"; $Exe = $ExeKeep
$S = "C:\Claude Projects\VN\_work\v1.38.1"
function Prof([string]$name, [string]$args2 = "") { $d = "$S\$name"; $r = python "C:\Claude Projects\VN\_work\v1.37\mkprof.py" $d @($args2 -split ' ' | Where-Object { $_ }); if ($LASTEXITCODE -ne 0 -or "$r" -notlike 'ok*') { throw "profile: $r" }; $d }
function Shot($p, $n) { Save-DShot $p "$S\shots\$n.png" | Out-Null }
function Hint($p) { (Log-DTail $p 1 "Hints") -replace '^.*Hints: ', '' }
function Frames($p, [string]$name, [int]$count, [int]$every, [string]$cmd = "") { [void][VnDesk]::CopyData((Get-DMain $p), 3, "$S\shots\$name.png|$count|$every|$cmd") }
