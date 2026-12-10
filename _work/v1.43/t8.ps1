# smoke test of the published exe: poster A + Esc under both settings, Refine preview fast moves, profile persistence + Restore
. "C:\Claude Projects\VN\_work\v1.43\h.ps1"
$Pub = "C:\Claude Projects\VN\publish\VNLibrary-win-x64-v1.43.0-preview\VNLibrary.exe"
$D = New-Prof "t8" "--keepapps --set tvIdleScreen=false"
Start-V $D -Tv -Exe $Pub
try {
C "click:TV Want to read" 1500
C "focus:of the Devil*" 700; N Accept 1800
C "key:Escape" 1200
C "click:of the Devil*" 1800
C "key:Escape" 1200
C "click:TV Settings" 2200; C "focus:Want to read poster action*" 700; N Right 900; C "key:Escape" 900; C "key:Escape" 1500
C "click:TV Want to read" 1200
C "focus:of the Devil*" 700; N Accept 1500
C "click:of the Devil*" 1500
N Menu 1200; C "click:Remove from Want to read" 1500
C "click:TV Discover tab" 2500; C "click:Refine: start from, tags and filters" 2000; C "click:Start from: Like*" 1800
foreach ($i in 1..4) { N Down 50 }; Start-Sleep 1; Shot "t8-refine"
C "key:Escape" 900; C "key:Escape" 1200
C "click:My Profile*" 1500; C "click:Edit name" 1000; T "Tester" 200; C "key:Return" 1200
Shot "t8-profile"
} finally { Stop-V }
Start-V $D -Tv -Exe $Pub
try {
C "click:My Profile*" 1500
Shot "t8-profile-restart"
C "click:Recently removed: of the Devil*" 1500
} finally { Stop-V }
Get-Content "$D\logs\vnlibrary.log" | Select-String "starting;|Start mode|poster v37866|Details closed|poster action|TV Refine: starting|preview|Debug key|My Profile: name|My Profile:|Recently removed|TV Mode off" | % { $_.Line.Substring(11) -replace '\[INFO\] ', '' } | Select-Object -First 60
