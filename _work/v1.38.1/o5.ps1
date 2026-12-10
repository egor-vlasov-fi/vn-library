param([string]$Exe = "C:\Claude Projects\VN\src\VNLibrary\bin\Debug\net10.0-windows\win-x64\VNLibrary.exe", [string]$Tag = "dbg")
# Issue 5: Theme (Default / OLED Black) + Cinematic Lighting in TV Settings › Appearance.
# A: a v1.38.0-style profile with OLED Black + lighting already on (set in TV Settings › TV Mode) keeps both, shown in Appearance.
# B: a default profile: choose OLED Black and turn lighting on in Appearance, close, restart: both kept and applied.
$ExeArg = $Exe; . "C:\Claude Projects\VN\_work\v1.38.1\h.ps1"; $Exe = $ExeArg
function Vals($D) { python -c "import json,sys;s=json.load(open(sys.argv[1]+'/settings.json',encoding='utf-8-sig'));p=json.load(open(sys.argv[1]+'/preview-data.json',encoding='utf-8-sig'))['settings']['app'];v=p.get('values',p);print('settings.json oled=%s lighting=%s | sidecar oled=%s lighting=%s'%(s.get('tvOledBlack'),s.get('tvCinematicLighting'),v.get('tvOledBlack',p.get('tvOledBlack')),v.get('tvCinematicLighting',p.get('tvCinematicLighting'))))" $D }
function OpenAppearance($p, $shot) {
    Send-DText $p 4 "click:TvSettingsButton" 2000
    Send-DText $p 4 "click:Settings section: Appearance" 1200; Send-DText $p 4 "focus:Theme" 700
    "  " + (F $p) + " || " + (Hint $p)
    Shot $p $shot
}
# ---- A: migrated values
$D = Prof "p-o5-$Tag-A" "--lastpage Continue"
SetSettings $D '{"tvOledBlack": true, "tvCinematicLighting": true}'
"A before: " + (Vals $D)
$p = Start-VND -Data $D -Tv -DryRun -Exe $Exe -Window "100,100,1440,880"; Start-Sleep 4
"A log: " + ((LogSince $p 0 "OLED Black on") | Select-Object -First 1)
OpenAppearance $p "o5-$Tag-A-appearance"
Send-DText $p 4 "click:Settings section: TV Mode" 1000; Shot $p "o5-$Tag-A-tvmode"
"  TV Mode section rows mention OLED: " + [bool]((LogSince $p 0 "Debug focus: 'OLED") )
Send-DNav $p Back 1500; Send-DNav $p Back 1500
"errors A: " + (Errs $p)
Stop-VND $p
"A after: " + (Vals $D)
# ---- B: choose in Appearance, restart
$D = Prof "p-o5-$Tag-B" "--lastpage Continue"
"B before: " + (Vals $D)
$p = Start-VND -Data $D -Tv -DryRun -Exe $Exe -Window "100,100,1440,880"; Start-Sleep 4
OpenAppearance $p "o5-$Tag-B-before"
Send-DNav $p Right 900; "  Right on Theme: " + ((LogSince $p 0 "TV Settings: Theme") | Select-Object -Last 1)
Send-DText $p 4 "focus:Cinematic Lighting" 600; Send-DNav $p Accept 900; "  A on Lighting: " + ((LogSince $p 0 "Cinematic Lighting →") | Select-Object -Last 1)
Shot $p "o5-$Tag-B-chosen"
Send-DNav $p Back 1500; Send-DNav $p Back 1500
Stop-VND $p
"B saved: " + (Vals $D)
$p = Start-VND -Data $D -Tv -DryRun -Exe $Exe -Window "100,100,1440,880"; Start-Sleep 4
"B restart log: " + ((LogSince $p 0 "OLED Black on") | Select-Object -First 1)
OpenAppearance $p "o5-$Tag-B-restart"
Send-DNav $p Back 1500; Send-DNav $p Back 1500
Shot $p "o5-$Tag-B-restart-continue"
"errors B: " + (Errs $p)
Stop-VND $p
