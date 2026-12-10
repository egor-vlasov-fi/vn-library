. "C:\Claude Projects\VN\_work\v1.43\h.ps1"
$D = New-Prof "t4" "--keepapps --set tvIdleScreen=false"
python "$W\addwant.py" $D
Start-V $D -Tv
try {
C "click:TV Want to read" 1500
foreach ($t in @("CLANNAD*", "Subarashiki*", "Sakura no Uta*", "of the Devil*")) {
  C "focus:$t" 700
  C "click:$t" 1800
  L "primary" 1
  Shot ("t4-" + ($t -replace '[^A-Za-z]', ''))
  "  A within 450 ms (ignored?)"
  N Accept 200
  L "ignored|Launch|Play" 2
  K 0x1B 1300
}
} finally { Stop-V }
