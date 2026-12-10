param([string]$Exe = "C:\Claude Projects\VN\src\VNLibrary\bin\Debug\net10.0-windows\win-x64\VNLibrary.exe", [string]$Name = "t1", [string]$Tag = "dbg")
# v1.45 stage 1: Series action menu icons. Discover Details of Utawarerumono: Futari no Hakuoro (v18717) › Series ›
# part 1 (Utawarerumono, 2002) › A or click › capture › B or Esc › focus must be back on the same poster.
. "C:\Claude Projects\VN\_work\v1.45\h.ps1"
$D = New-Prof "$Name" "--set 'tvIdleScreen=false;tvLastPage=Discover'"
Start-V $D -Tv -Exe $Exe
$part = "Series part 1 of 3: Utawarerumono*"
try {
    foreach ($how in @("A+Back", "A+Esc", "click+Back", "click+Esc")) {
        C "dd:v18717" 4500
        C "click:Series" 4000
        "[$how] series: " + ((L "Series: shelf opened" 1) -join '')
        C "focus:$part" 700
        $before = (L "Debug focus" 1) -join ''
        if ($how -like "A*") { N Accept 1500 } else { C "click:$part" 1500 }
        "  sheet: " + ((L "TV sheet" 1) -join '')
        [void](Shot "$Name-$Tag-$($how -replace '\+','-')-menu")
        if ($how -like "*Back") { N Back 900 } else { C "key:Escape" 900 }
        C "where:after $how" 300
        $after = (L "Debug where" 1) -join ''
        "  closed: " + ((L "TV sheet 'series part' closed" 1) -join '')
        "  before: $before"
        "  after:  $after"
        "  same poster: " + [bool]($after -match "Series part 1 of 3: Utawarerumono,")
        N Back 1200; N Back 1500  # Series › Details › page
    }
} finally { Stop-V }
"errors: " + ((Get-Content "$D\logs\vnlibrary.log" | Select-String "\[ERROR\]|Exception" | Select-Object -First 3) -join ' / ')
