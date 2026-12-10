. "C:\Claude Projects\VN\_work\v1.43\h.ps1"
$D = New-Prof "t1" "--keepapps --set tvIdleScreen=false"
Start-V $D -Tv
C "click:TV Want to read" 1500
C "focus:of the Devil*" 900
L "Debug focus|poster" 3
Shot "t1-01-want-focus"
N Accept 1800
L "poster|Details for|primary" 6
Shot "t1-02-details-A"
N Back 1500
L "Details closed|focus" 4
Shot "t1-03-back"
C "lclick:of the Devil*" 1800
L "lclick|poster|Details for" 5
Shot "t1-04-details-click"
Hook 0x0204 0 300
N Back 1500
L "Details closed" 2
# Escape (keyboard) from Details
C "focus:Sakura no Uta*" 700
N Accept 1800
L "poster|primary" 4
Shot "t1-05-sakura-details"
Send-DKey $script:VP 0x1B 1200
L "Details closed|TV Mode off" 3
Stop-V
