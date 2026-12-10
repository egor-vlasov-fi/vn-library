. "C:\Claude Projects\VN\_work\v1.43\h.ps1"
$D = New-Prof "t3" "--keepapps --set tvIdleScreen=false"
Start-V $D -Tv
try {
C "click:TV Want to read" 1500
N Down 400; N Down 400
C "focus:of the Devil*" 900
"--- left click (Open Details)"
C "lclick:of the Devil*" 2000
L "lclick|poster|Details for" 4
Shot "t3-01-details-click"
"--- Esc closes Details"
C "key:Escape" 1500
L "Details closed|TV Mode off" 2
"--- search saved filter kept"
C "focus:Search saved*" 600
Q "Fata" 1200
C "focus:Fata Morgana*" 800
N Accept 1800
L "poster|Details for" 2
N Back 1500
L "Details closed|Pad Back settled" 2
Shot "t3-02-filter-kept"
} finally { Stop-V }
