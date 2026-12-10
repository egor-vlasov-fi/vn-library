param([string]$Size = "Compact", [string]$Set = "", [string]$Tag = "p1")
. "C:\Claude Projects\VN\_work\v1.44\h.ps1"
$Rel = "C:\Claude Projects\VN\src\VNLibrary\bin\Release\net10.0-windows\win-x64\VNLibrary.exe"
$D = New-Prof $Tag "--keepapps --set 'tvIdleScreen=false;tvLastPage=Continue;tvUiSize=$Size$Set'"
Start-V $D -Tv -Exe $Rel
try {
C "click:My Profile*" 2500
Shot "$Tag-$Size-open"
L "My Profile|background" 6
} finally { Stop-V }
