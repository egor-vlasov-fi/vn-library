. "C:\Claude Projects\VN\_work\v1.43\h.ps1"
$D = New-Prof "t2" "--keepapps --set tvIdleScreen=false"
Start-V $D -Tv
try {
C "click:TV Want to read" 1500
C "focus:of the Devil*" 900
"--- left click (Open Details)"
C "lclick:of the Devil*" 2000
L "lclick|poster|Details for" 4
Shot "t2-01-details-click"
"--- Esc closes Details"
K 0x1B 1500
L "Details closed|TV Mode off|Pad Back" 3
"--- Esc on a poster stays in TV"
K 0x1B 1200
L "TV Mode off|focus|Hints" 3
K 0x1B 1200
L "TV Mode off|LeaveTvHeader|TV header|Hints" 3
Shot "t2-02-esc-top"
"--- switch to Focus actions panel in TV Settings"
C "click:TV Settings" 2500
C "focus:Want to read poster action*" 800
L "Debug focus" 1
N Right 900
L "poster action" 2
Shot "t2-03-settings"
N Back 1500
C "click:TV Want to read" 1500
C "focus:of the Devil*" 900
N Accept 1500
L "poster|Details for" 3
Shot "t2-04-actions-A"
N Back 900
C "focus:of the Devil*" 900
C "lclick:of the Devil*" 1500
L "poster" 2
Shot "t2-05-actions-click"
} finally { Stop-V }
"--- restart: persisted?"
(Get-Content "$D\preview-data.json" -Raw | ConvertFrom-Json).settings.app.values.tvWantPosterAction
Start-V $D -Tv
try {
C "click:TV Want to read" 1500
C "focus:of the Devil*" 900
N Accept 1500
L "poster" 2
} finally { Stop-V }
