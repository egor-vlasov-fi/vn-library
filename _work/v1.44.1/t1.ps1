param([string]$Exe = "", [string]$Name = "t1", [string]$Size = "Compact")
# v1.44.1 Back from Favorite VN / Recently played Details, from Discover, Library and My Collections, several cycles, B and Esc.
. "C:\Claude Projects\VN\_work\v1.44.1\h.ps1"
$D = New-Prof $Name "--keepapps --set 'tvIdleScreen=false;tvLastPage=Discover;tvUiSize=$Size'"
if ($Exe) { Start-V $D -Tv -Exe $Exe } else { Start-V $D -Tv }
function Focus { L "focus|Focus" 1 }
try {
    foreach ($tab in @("TV Discover tab", "TV Library", "TV My Collections tab")) {
        $t = ($tab -replace 'TV |\s|tab', '')
        C "click:$tab" 2500
        foreach ($cycle in 1..3) {
            C "focus:My Profile*" 500; N Accept 1800
            if ($cycle -eq 1) { C "focus:Favorite VN:*" 500; N Accept 2200 } else { C "focus:Recently played:*" 500; N Accept 2200 }
            if ($cycle -eq 1) { [void](Shot "$Name-$t-details") }
            "--- $t cycle $cycle details: " + ((L "details for .* opened|Details opened" 1) -join '')
            if ($cycle -eq 2) { C "key:Escape" 2000 } else { N Back 2000 }
            "    back: " + ((L "My Profile opened \(back" 1) -join '')
            if ($cycle -eq 1) { [void](Shot "$Name-$t-backprofile") }
            if ($cycle -eq 3) { C "key:Escape" 1800 } else { N Back 1800 }
            "    closed: " + ((L "My Profile closed" 1) -join '')
            if ($cycle -eq 1) { [void](Shot "$Name-$t-closed") }
        }
        # extra input after the cycles must reach the tab page (not Details): one Down
        N Down 600
        "    after: " + ((L "TV Discover|focus|Collections|TV Mode:" 2) -join ' | ')
    }
} finally { Stop-V }
"errors: " + ((Get-Content "$D\logs\vnlibrary.log" | Select-String "\[ERROR\]|Exception" | Select-Object -First 3) -join ' / ')
