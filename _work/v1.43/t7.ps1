. "C:\Claude Projects\VN\_work\v1.43\h.ps1"
$D = New-Prof "t7" "--keepapps --set tvIdleScreen=false"
python (Join-Path $W "addwant.py") $D
Start-V $D -Tv
try {
C "click:TV Want to read" 1500
"--- double tap A on CLANNAD (Single layout: Play is focused at once)"
C "focus:CLANNAD*" 700
N Accept 120; N Accept 900
L "ignored|Play |Details for" 3
C "key:Escape" 1200
"--- Esc in the Manage sheet"
C "focus:of the Devil*" 600
N Menu 1200
L "sheet" 1
C "key:Escape" 1000
L "sheet|TV Mode off" 2
"--- Esc in Search saved (text field)"
C "focus:Search saved*" 600
Q "Mor" 900
C "key:Escape" 900
L "Search saved|search|TV Mode off" 3
"--- Esc in TV Settings"
C "click:TV Settings" 2200
C "key:Escape" 1500
L "Settings closed|TV Mode off" 2
"--- Esc on the on-screen keyboard (profile name)"
C "click:My Profile*" 1500
C "click:Edit name" 1200
C "key:Escape" 1000
L "keyboard|TV Mode off" 2
C "key:Escape" 1200
L "My Profile closed|TV Mode off" 2
"--- explicit Desktop Mode still works"
C "click:Desktop Mode" 2500
L "TV Mode off" 1
} finally { Stop-V }
