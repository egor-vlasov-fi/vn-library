. "C:\Claude Projects\VN\_work\v1.29\h.ps1"
foreach ($acc in "Rose", "Theme") {
  $D = Prof "p-t11-$acc" "--queue 2 --motion Off --recent 5 --accent $acc"
  $p = Start-VND -Data $D -Tv -DryRun -Window $W1080
  Start-Sleep 3
  Send-DNav $p Details 1800; Shot $p "acc-$acc-g1"; "$acc g1: " + (F $p)
  Send-DNav $p Back 900; Send-DNav $p Right 900; Send-DNav $p Details 1800; Shot $p "acc-$acc-g2"; "$acc g2: " + (F $p)
  Log-DTail $p 2 "TV accent"
  Stop-VND $p
}
Add-Type -AssemblyName System.Drawing
$files = "acc-Rose-g1", "acc-Rose-g2", "acc-Theme-g1", "acc-Theme-g2" | ForEach-Object { "$S\shots\$_.png" }
$bmp = New-Object System.Drawing.Bitmap 1920, 1080; $g = [System.Drawing.Graphics]::FromImage($bmp)
for ($i = 0; $i -lt 4; $i++) { $im = [System.Drawing.Image]::FromFile($files[$i]); $g.DrawImage($im, ($i % 2) * 960, [math]::Floor($i / 2) * 540, 960, 540); $im.Dispose() }
$g.Dispose(); $bmp.Save("$S\shots\acc-sheet.png"); $bmp.Dispose()
