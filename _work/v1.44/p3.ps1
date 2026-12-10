param([string]$Size = "Large", [string]$Fav = "v4", [string]$Tag = "p3")
. "C:\Claude Projects\VN\_work\v1.44\h.ps1"
$Rel = "C:\Claude Projects\VN\src\VNLibrary\bin\Release\net10.0-windows\win-x64\VNLibrary.exe"
$D = New-Prof $Tag "--keepapps --set 'tvIdleScreen=false;tvLastPage=Continue;tvUiSize=$Size;profileFavorite=$Fav'"
Start-V $D -Tv -Exe $Rel
try {
C "focus:My Profile*" 600; N Accept 2200
Shot "$Tag-1-open"
N Right 500; Shot "$Tag-2-focus-fav"
"--- favorite Details, then B back to the profile"
N Accept 2500; Shot "$Tag-3-details"
N Back 2500; Shot "$Tag-4-back"
L "details closed|My Profile opened|Details" 4
"--- Edit profile sheet → Background"
C "focus:Edit profile" 500; N Accept 1500; Shot "$Tag-5-edit"
C "click:Choose background" 1500; Shot "$Tag-6-bg"
C "click:Background: a screenshot from my library" 1500; Shot "$Tag-7-shots"
N Accept 3000; Shot "$Tag-8-bgchosen"
L "background" 4
"--- Recently removed"
C "focus:Recently removed*" 500; N Accept 1500; Shot "$Tag-9-removed"
C "key:Escape" 800; C "key:Escape" 1500
L "My Profile closed|Pad Back" 2
} finally { Stop-V }
