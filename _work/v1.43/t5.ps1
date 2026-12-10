param([string]$Size = "Compact")
. "C:\Claude Projects\VN\_work\v1.43\h.ps1"
$D = New-Prof "t5$Size" "--keepapps --set 'tvIdleScreen=false;tvUiSize=$Size'"
if ($Size -eq "Large") { python (Join-Path $W "noart.py") $D }
Start-V $D -Tv
try {
C "click:TV Discover tab" 2500
C "click:Refine: start from, tags and filters" 2000
C "click:Start from: Like*" 1800
L "Refine|preview" 4
Shot "t5-$Size-01-open"
"--- fast moves"
foreach ($i in 1..4) { N Down 60 }
Start-Sleep -Milliseconds 1500
L "preview|Pad Down settled" 6
Shot "t5-$Size-02-after-fast"
N Up 120; N Up 120; N Up 120
Start-Sleep -Milliseconds 1500
Shot "t5-$Size-03-up"
"--- choose and back"
N Accept 1200
L "starting game|Refine" 3
} finally { Stop-V }
