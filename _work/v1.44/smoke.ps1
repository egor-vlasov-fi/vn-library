param([string]$Exe = "C:\Claude Projects\VN\_work\v1.44\pub-final\VNLibrary.exe")
# v1.44 smoke test of a published exe: Want to read poster action (both settings) + B / Esc back on the same poster, My Profile
# open → favorite Details → B back on the favorite → Edit profile → Esc → B closes on the avatar, Refine picker moves.
. "C:\Claude Projects\VN\_work\v1.44\h.ps1"
$D = New-Prof "smoke" "--keepapps --set 'tvIdleScreen=false;tvLastPage=Continue;profileFavorite=v3144'"
Start-V $D -Tv -Exe $Exe
try {
C "click:TV Want to read" 1500
C "focus:of the Devil*" 700; N Accept 1800
L "poster action|Details for" 2
N Back 1500; L "Details closed" 1
C "click:of the Devil*" 1800; C "key:Escape" 1500; L "Details closed" 1
C "click:TV Settings" 2200; C "focus:Want to read poster action*" 700; N Right 900; C "key:Escape" 900; C "key:Escape" 1500
C "click:TV Want to read" 1200
C "focus:of the Devil*" 700; N Accept 1500; L "poster v|Focus actions|actions panel" 2
N Back 1200
C "focus:My Profile*" 600; N Accept 2000
N Right 500; N Accept 2500; L "details for|Details" 1
N Back 2500; L "My Profile opened|game menu" 2
C "focus:Edit profile" 500; N Accept 1300; C "key:Escape" 1000
N Back 1500; L "My Profile closed|focus" 2
C "click:TV Discover tab" 2500; C "click:Refine: start from, tags and filters" 2000; C "click:Start from: Like*" 1800
foreach ($i in 1..4) { N Up 60 }; Start-Sleep 1; L "Refine|preview" 2
C "key:Escape" 900; C "key:Escape" 1200
} finally { Stop-V }
"errors: " + ((Get-Content "$D\logs\vnlibrary.log" | Select-String "\[ERROR\]|Exception" | Select-Object -First 3) -join ' / ')
Get-Content "$D\logs\vnlibrary.log" | Select-String "starting;" | Select-Object -First 1 | % { $_.Line }
