. "C:\Claude Projects\VN\_work\v1.43\h.ps1"
$D = New-Prof "t6" "--keepapps --set tvIdleScreen=false"
Start-V $D -Tv
try {
"--- remove of the Devil locally (Manage saved title)"
C "click:TV Want to read" 1500
C "focus:of the Devil*" 800
N Menu 1200
C "click:Remove from Want to read" 1500
L "removed|Recently removed" 3
"--- open My Profile from the header"
N Up 600
C "focus:My Profile*" 600
L "Hints" 1
N Accept 1800
L "My Profile" 3
Shot "t6-01-profile"
"--- edit name"
C "click:Edit name" 1200
T "Egor" 300
K 0x0D 1200
L "My Profile: name|keyboard" 3
"--- avatar from a game's poster"
C "click:Choose avatar" 1500
Shot "t6-02-avatar-sheet"
C "click:Use a game's poster" 1500
N Accept 1800
L "avatar" 2
Shot "t6-03-avatar-set"
"--- restore"
C "focus:Recently removed: of the Devil*" 600
N Accept 1800
L "Recently removed|restored|back in" 4
Shot "t6-04-restored"
N Back 1200
L "My Profile closed|focus" 2
Shot "t6-05-header"
} finally { Stop-V }
"--- persisted:"
$v = (Get-Content "$D\preview-data.json" -Raw | ConvertFrom-Json).settings.app.values
"name=$($v.profileName) avatar=$($v.profileAvatar)"; Test-Path (Join-Path $D $v.profileAvatar)
