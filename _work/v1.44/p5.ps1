param([string]$Size = "Compact")
. "C:\Claude Projects\VN\_work\v1.44\h.ps1"
$Rel = "C:\Claude Projects\VN\src\VNLibrary\bin\Release\net10.0-windows\win-x64\VNLibrary.exe"
$D = New-Prof "p5$Size" "--keepapps --set 'tvIdleScreen=false;tvLastPage=Continue;tvUiSize=$Size;profileFavorite=v21905'"
python "$W\empty.py" $D
Start-V $D -Tv -Exe $Rel
try {
C "focus:My Profile*" 600; N Accept 2200
Shot "p5-$Size-empty"
N Down 400; N Down 400; N Right 400; Shot "p5-$Size-nav"
L "My Profile|Debug|Pad" 6
} finally { Stop-V }
