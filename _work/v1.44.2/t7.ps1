param([string]$Exe = "", [string]$Name = "t7", [string]$Pick = "")
# v1.44.2 background Fit with a portrait picture: the side room is a soft dark field from the picture; then Fill + move.
. "C:\Claude Projects\VN\_work\v1.44.2\h.ps1"
$D = New-Prof "$Name" "--keepapps --set 'tvIdleScreen=false;tvLastPage=Continue;tvUiSize=Compact'"
$a2 = @{ Tv = $true; Env = @{ VNLIBRARY_DEBUG_PICK_IMAGE = $Pick } }; if ($Exe) { $a2.Exe = $Exe }
Start-V $D @a2
try {
    C "focus:My Profile*" 400; N Accept 2000
    C "focus:Edit profile" 400; N Accept 900; C "focus:Choose background" 400; N Accept 1400
    C "focus:A picture on this PC" 400; N Accept 2600
    N Details 1500; [void](Shot "$Name-fit")
    (L "background framing" 1)
    N Accept 2000; (L "background →" 1)
    C "focus:Edit profile" 400; N Accept 900; C "focus:Choose avatar" 400; N Accept 1400
    C "focus:Browse for a picture" 400; N Accept 2000
    N Details 900; [void](Shot "$Name-avfit")
    C "key:Escape" 800; C "key:Escape" 800; C "key:Escape" 800
    [void](Shot "$Name-page")
} finally { Stop-V }
