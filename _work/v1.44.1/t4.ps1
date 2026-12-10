param([string]$Exe = "", [string]$Name = "t4")
# v1.44.1 Favorite VN chosen through Edit profile, then its tile → Details → B → My Profile (on the tile) → B → the page that opened it.
. "C:\Claude Projects\VN\_work\v1.44.1\h.ps1"
$D = New-Prof $Name "--keepapps --set 'tvIdleScreen=false;tvLastPage=Discover'"
$a2 = @{ Tv = $true }; if ($Exe) { $a2.Exe = $Exe }
Start-V $D @a2
try {
    foreach ($tab in @("TV Discover tab", "TV Library")) {
        foreach ($pick in @("Tsui no Sora Remake", "Subarashiki Hibi ~Furenzoku Sonzai~")) {
            C "click:$tab" 2200
            C "focus:My Profile*" 400; N Accept 1800
            C "focus:Edit profile" 400; N Accept 900; C "focus:Choose Favorite VN" 400; N Accept 1200
            C "focus:Favorite VN: $pick*" 400; N Accept 1500
            "--- $tab / ${pick}: " + ((L "Favorite VN →|background " 2) -join ' | ')
            "    focus: " + ((L "Hints:" 1) -join '')
            N Accept 2400   # A on the focused Favorite VN tile
            "    details: " + ((L "details for .* opened" 1) -join '')
            [void](Shot "$Name-$($tab -replace 'TV |\s|tab','')-$($pick.Substring(0,4))-details")
            N Back 2000; "    back: " + ((L "My Profile opened \(back|Hints:" 2) -join ' | ')
            N Back 1800; "    closed: " + ((L "My Profile closed|Hints:" 2) -join ' | ')
            [void](Shot "$Name-$($tab -replace 'TV |\s|tab','')-$($pick.Substring(0,4))-closed")
        }
    }
} finally { Stop-V }
"errors: " + ((Get-Content "$D\logs\vnlibrary.log" | Select-String "\[ERROR\]|Exception" | Select-Object -First 3) -join ' / ')
