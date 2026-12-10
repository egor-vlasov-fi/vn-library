. "C:\Claude Projects\VN\_work\v1.44\h.ps1"
$Pub = "C:\Claude Projects\VN\publish\VNLibrary-win-x64-v1.43.0-preview\VNLibrary.exe"
$D = New-Prof "x1" "--keepapps --set tvIdleScreen=false;tvLastPage=Continue"
Start-V $D -Tv -Exe $Pub
try {
C "click:TV Discover tab" 3000
C "focus:Refine: start from, tags and filters" 500; N Accept 2000
C "focus:Start from: Like*" 500; N Accept 2000
Shot "x1-picker"
N Down 300; N Down 300; N Down 1200
Shot "x1-picker-3"
L "." 25
} finally { Stop-V }
