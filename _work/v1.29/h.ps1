# shared helpers: dot-source after setting $Tag
$ErrorActionPreference = 'Stop'
Import-Module "C:\Claude Projects\VN\tools\harness\vndesk.psm1" -Force -WarningAction SilentlyContinue
$S = "C:\Claude Projects\VN\_work\v1.29"
$W1080 = "4080,1130,1440,880"; $W4K = "100,100,1440,880"
function Prof([string]$name, [string]$args2 = "") { $d = "$S\$name"; $r = python "$S\mkprof.py" $d @($args2 -split ' ' | Where-Object { $_ }); if ($LASTEXITCODE -ne 0 -or "$r" -notlike 'ok*') { throw "profile: $r" }; $d }
function Shot($p, $n) { Save-DShot $p "$S\shots\$n.png" | Out-Null }
function F($p) { (Log-DTail $p 1 "settled|Debug focus|Debug click") -replace '^.*focus ', '' }
function Errs($p) { (Get-Content "$($p.Data)\logs\vnlibrary.log" | Select-String "\[ERROR\]|Exception" | Select-Object -First 4) -join ' / ' }
function Stick($p, [int]$v, [int]$ms) { [void][VnDesk]::PostMessage((Get-DMain $p), 0x8057, [IntPtr]$v, [IntPtr]$ms); Start-Sleep -Milliseconds ($ms + 300) }
function Sheet([string]$prefix, [int]$cols = 4, [int]$max = 8) {
    Add-Type -AssemblyName System.Drawing
    $fs = Get-ChildItem "$S\shots\$prefix-[0-9][0-9].png" | Sort-Object Name | Select-Object -First $max
    $ims = $fs | ForEach-Object { [System.Drawing.Image]::FromFile($_.FullName) }
    $w = [int]($ims[0].Width / 2); $h = [int]($ims[0].Height / 2); $rows = [math]::Ceiling($ims.Count / $cols)
    $bmp = New-Object System.Drawing.Bitmap ($w * $cols), ($h * $rows)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    for ($i = 0; $i -lt $ims.Count; $i++) { $g.DrawImage($ims[$i], ($i % $cols) * $w, [math]::Floor($i / $cols) * $h, $w, $h) }
    $g.Dispose(); $bmp.Save("$S\shots\$prefix-sheet.png"); $bmp.Dispose(); $ims | ForEach-Object { $_.Dispose() }
}
