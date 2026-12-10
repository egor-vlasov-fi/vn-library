param([string]$Exe = "C:\Claude Projects\VN\publish\VNLibrary-win-x64-v1.38.2-preview\VNLibrary.exe", [string]$Tag = "after", [int]$Slow = 12)
# Overlap / sharpness: the Details slide at $Slow× on the LG, real composed frames (PrintWindow, PW_RENDERFULLCONTENT) at
# fractions of the open (510 ms × slow) and the Back (408 ms × slow). Published build.
. "C:\Claude Projects\VN\_work\v1.38.2\h.ps1"
Add-Type -AssemblyName System.Drawing
Add-Type -Namespace Pw -Name W -MemberDefinition '[DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint f);'
$D = Prof "p-cap-$Tag" "--lastpage Continue --motion Full"
$env:VNLIBRARY_DEBUG_DETAILS_SLOWMO = "$Slow"
$pr = Start-Visible $Exe $D $Displays.LG.Win
Remove-Item Env:VNLIBRARY_DEBUG_DETAILS_SLOWMO
$h = $pr.MainWindowHandle; Start-Sleep 8
[void][VnDesk]::CopyData($h, 4, "focus:Subarashiki*"); Start-Sleep 3
function Grab([string]$name) {
    $bmp = New-Object System.Drawing.Bitmap 3840, 2160; $g = [System.Drawing.Graphics]::FromImage($bmp); $dc = $g.GetHdc()
    [void][Pw.W]::PrintWindow($h, $dc, 2); $g.ReleaseHdc($dc); $g.Dispose()
    $small = New-Object System.Drawing.Bitmap $bmp, 1280, 720; $small.Save("$S\shots\cap-$Tag-$name.png"); $small.Dispose()
    if ($name -match 'open-0(30|45)|back-020') { $bmp.Clone([System.Drawing.Rectangle]::new(0, 0, 1920, 1080), $bmp.PixelFormat).Save("$S\shots\cap-$Tag-$name-crop.png") }
    $bmp.Dispose()
}
$sw = [Diagnostics.Stopwatch]::StartNew()
[void][VnDesk]::PostMessage($h, 0x8054, [IntPtr]9, [IntPtr]::Zero); $sw.Restart()
foreach ($f in 0.05, 0.15, 0.25, 0.30, 0.45, 0.70, 1.2) { $at = 510 * $Slow * $f; while ($sw.ElapsedMilliseconds -lt $at) { Start-Sleep -Milliseconds 5 }; Grab ("open-{0:000}" -f ($f * 100)) }
Start-Sleep 2
[void][VnDesk]::PostMessage($h, 0x8054, [IntPtr]5, [IntPtr]::Zero); $sw.Restart()
foreach ($f in 0.10, 0.20, 0.30, 0.40, 0.60, 1.2) { $at = 408 * $Slow * $f; while ($sw.ElapsedMilliseconds -lt $at) { Start-Sleep -Milliseconds 5 }; Grab ("back-{0:000}" -f ($f * 100)) }
Stop-Visible $pr
Get-ChildItem "$S\shots\cap-$Tag-*" | ForEach-Object Name
