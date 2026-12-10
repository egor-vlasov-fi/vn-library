param([string]$Exe = "", [string]$Name = "t6", [string]$Size = "Compact", [string]$Win = "-1800,1200,1440,880")
# v1.44.2 framing: avatar ("Use this avatar?") and background preview. Zoom (RB / LB), move (analog left stick hook, D-pad), Fit / Fill (Y),
# Reset (X), A use, B cancel; settings saved; Adjust framing reopens with the saved framing; a restart keeps it.
. "C:\Claude Projects\VN\_work\v1.44.2\h.ps1"
$D = New-Prof "$Name" "--keepapps --set 'tvIdleScreen=false;tvLastPage=Continue;tvUiSize=$Size'"
python "$W\played.py" $D | Out-Null
$pick = "$W\pick.jpg"
$a2 = @{ Tv = $true; Win = $Win; Env = @{ VNLIBRARY_DEBUG_PICK_IMAGE = $pick; VNLIBRARY_DEBUG_SLOWOPS = "1" } }; if ($Exe) { $a2.Exe = $Exe }
function GetSet([string]$k) { $j = Get-Content "$D\preview-data.json" -Raw | ConvertFrom-Json; "$k = " + $j.settings.app.values.$k }
function Last([string]$pat) { (L $pat 1) -join '' }
Start-V $D @a2
try {
    C "focus:My Profile*" 400; N Accept 2000
    "=== avatar: browse → framing"
    C "focus:Edit profile" 400; N Accept 900; C "focus:Choose avatar" 400; N Accept 1400
    C "focus:Browse for a picture" 400; N Accept 2000
    "  " + (Last "avatar preview")
    [void](Shot "$Name-av-0-start")
    N NextTab 300; N NextTab 300; N NextTab 300; N NextTab 600
    C "lstick:0.9,0,700" 1200
    N Right 300; N Right 600
    "  " + (Last "avatar framing")
    "  focus while framing: " + (Last "settled → focus")
    [void](Shot "$Name-av-1-zoomed")
    N Details 900; "  Y: " + (Last "avatar framing"); [void](Shot "$Name-av-2-fit")
    N Details 900; "  Y: " + (Last "avatar framing")
    N Menu 700; "  X: " + (Last "avatar framing")
    N NextTab 300; N NextTab 300; N NextTab 300; C "lstick:0.9,-0.2,600" 1100
    "  B (cancel)"; N Back 1200; "  " + (Last "framing closed|sheet 'profile avatar' opened"); GetSet "profileAvatar"
    C "focus:Browse for a picture" 400; N Accept 2000
    N NextTab 300; N NextTab 300; N NextTab 300; N NextTab 600; C "lstick:0.9,0,700" 1200
    [void](Shot "$Name-av-3-before-use")
    N Accept 1600; "  A: " + (Last "avatar (set|re-framed)")
    GetSet "profileAvatar"; GetSet "profileAvatarSource"; GetSet "profileAvatarFraming"
    [void](Shot "$Name-av-4-used")
    "=== avatar: adjust framing (reopen)"
    C "focus:Edit profile" 400; N Accept 900; C "focus:Choose avatar" 400; N Accept 1400
    C "focus:Adjust the framing of your avatar" 400; N Accept 1800
    "  " + (Last "avatar preview"); [void](Shot "$Name-av-5-adjust")
    N PrevTab 600; C "key:Escape" 1200; "  Esc: " + (Last "framing closed|sheet 'profile avatar' opened"); GetSet "profileAvatarFraming"
    C "key:Escape" 800; C "key:Escape" 800
    "  profile still open: " + (Last "My Profile (opened|closed)")
    "=== background: a picture on this PC → framing"
    C "focus:Edit profile" 400; N Accept 900; C "focus:Choose background" 400; N Accept 1400
    C "focus:A picture on this PC" 400; N Accept 2600
    "  " + (Last "background preview of"); [void](Shot "$Name-bg-0-start")
    N NextTab 300; N NextTab 300; N NextTab 300; N NextTab 300; N NextTab 700
    C "lstick:-0.9,0.3,900" 1600
    "  " + (Last "background framing"); [void](Shot "$Name-bg-1-zoomed")
    "  look: " + (Last "My Profile \(Sky\)")
    N Details 1200; "  Y: " + (Last "background framing"); [void](Shot "$Name-bg-2-fit")
    "  B (cancel)"; N Back 1500; "  " + (Last "preview closed|background in use"); GetSet "profileBackground"; [void](Shot "$Name-bg-3-cancelled")
    C "focus:A picture on this PC" 400; N Accept 2600
    N NextTab 300; N NextTab 300; N NextTab 700; C "lstick:0.9,-0.4,800" 1600
    N Accept 2000; "  A: " + (Last "background →")
    GetSet "profileBackground"; GetSet "profileBackgroundFraming"
    [void](Shot "$Name-bg-4-used")
} finally { Stop-V }
"=== restart"
Start-V $D @a2
try {
    C "focus:My Profile*" 400; N Accept 2500
    "  " + (Last "My Profile: background ")
    [void](Shot "$Name-bg-5-restart")
    C "focus:Edit profile" 400; N Accept 900; C "focus:Choose background" 400; N Accept 1400
    C "focus:Adjust the framing of your background" 400; N Accept 2000
    "  " + (Last "background preview of"); [void](Shot "$Name-bg-6-adjust")
    N Details 1000; C "key:Escape" 1500; "  Esc: " + (Last "preview closed"); GetSet "profileBackgroundFraming"
    [void](Shot "$Name-bg-7-adjust-cancelled")
} finally { Stop-V }
"errors: " + ((Get-Content "$D\logs\vnlibrary.log" | Select-String "\[ERROR\]|Exception" | Select-Object -First 3) -join ' / ')
