# edge energy of the page heading per frame, normalised by its contrast (opacity-independent): blur lowers it, a fade alone doesn't
Add-Type -AssemblyName System.Drawing
$s = "C:\Claude Projects\VN\_work\v1.44.2\shots"
function Sharp($f) {
    $b = [System.Drawing.Bitmap]::FromFile($f); $g = 0.0; $min = 255; $max = 0
    for ($y = 240; $y -lt 360; $y += 2) { for ($x = 160; $x -lt 820; $x++) { $v = $b.GetPixel($x, $y).G; $w = $b.GetPixel($x + 1, $y).G; $g += [Math]::Abs($w - $v) * [Math]::Abs($w - $v); if ($v -lt $min) { $min = $v }; if ($v -gt $max) { $max = $v } } }
    $b.Dispose(); $r = [Math]::Max(1, $max - $min); "{0:0.000}" -f ($g / ($r * $r) / 1000)
}
foreach ($tag in "v1441", "pub") { $fs = @(Get-ChildItem "$s\t9-$tag-tab-*.png" | Sort-Object Name); "${tag}: " + ((@($fs[2..7]) + @($fs[-1]) | ForEach-Object { Sharp $_.FullName }) -join '  ') }
