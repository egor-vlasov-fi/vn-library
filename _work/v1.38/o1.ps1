param([string]$Exe = "C:\Claude Projects\VN\src\VNLibrary\bin\Debug\net10.0-windows\win-x64\VNLibrary.exe", [string]$Tag = "dbg", [string]$Size = "Default", [string]$Res = "4k", [int]$Oled = 1, [int]$Light = 1)
# v1.38 OLED Black + Cinematic Lighting: carousel, library Details (gallery), Want to read, its Details, Series, Refine, Discover.
$ExeArg = $Exe; . "C:\Claude Projects\VN\_work\v1.38\h.ps1"; $Exe = $ExeArg
$D = Prof "p-o1-$Tag" "--size $Size --lastpage Continue --addvn v14267:FLOWERS --wantlayout Single"
SetSettings $D ('{"tvOledBlack": ' + $(if ($Oled) { 'true' } else { 'false' }) + ', "tvCinematicLighting": ' + $(if ($Light) { 'true' } else { 'false' }) + ', "tvLibraryView": "Carousel", "tvDetailsLayout": "Gallery"}')
if ($Res -eq "1080") { $env:VNLIBRARY_DEBUG_TV_RECT = "0,0,1920,1080" } else { Remove-Item Env:VNLIBRARY_DEBUG_TV_RECT -ErrorAction SilentlyContinue }
$p = Start-VND -Data $D -Tv -DryRun -Exe $Exe -Window "100,100,1440,880"; Start-Sleep 4
$n = "o1-$Tag-o$Oled-l$Light-$Size-$Res"
Shot $p "$n-01-continue"
Send-DNav $p PrevTab 1500; Send-DNav $p Accept 2000; Send-DNav $p Right 900; Send-DNav $p Right 1200; "carousel: " + (F $p); Shot $p "$n-02-carousel"
Send-DNav $p Details 3500; "details: " + (F $p); Shot $p "$n-03-details"
Send-DNav $p Right 600; Send-DNav $p Right 600; Send-DNav $p Right 1500; "shot: " + (F $p); Shot $p "$n-04-details-shot3"
Send-DNav $p Back 900; Send-DNav $p Back 900; Send-DNav $p Back 900
Send-DNav $p NextTab 900; Send-DNav $p NextTab 1800; "want: " + (F $p); Shot $p "$n-05-want"
Send-DNav $p Details 3500; "want details: " + (F $p); Shot $p "$n-06-want-details"
Send-DNav $p Back 1200
(Log-DTail $p 3 "OLED|TV accent") | ForEach-Object { $_ -replace '^\S+ ', '' }
"errors: " + (Errs $p)
Stop-VND $p; Remove-Item Env:VNLIBRARY_DEBUG_TV_RECT -ErrorAction SilentlyContinue
