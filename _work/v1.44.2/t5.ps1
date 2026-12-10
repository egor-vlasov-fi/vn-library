param([string]$Exe = "", [string]$Name = "t5", [string]$Size = "Compact", [string[]]$Tabs = @("TV Discover tab", "TV Library", "TV My Collections tab", "TV Continue"))
# v1.44.2 return route: Favorites / Play Next / Want to read opened from My Profile → B / Esc at the top level → My Profile on the same tile;
# then B closes My Profile → the original tab. Nested: Details from the collection → B → collection → B → My Profile; a sheet first.
. "C:\Claude Projects\VN\_work\v1.44.2\h.ps1"
$D = New-Prof "$Name" "--keepapps --set 'tvIdleScreen=false;tvLastPage=Discover;tvUiSize=$Size'"
python "$W\played.py" $D | Out-Null
$a2 = @{ Tv = $true }; if ($Exe) { $a2.Exe = $Exe }
Start-V $D @a2
function Last([string]$pat) { (L $pat 1) -join '' }
try {
    foreach ($tab in $Tabs) {
        $t = ($tab -replace 'TV |\s|tab', '')
        C "click:$tab" 2500
        foreach ($tile in @(@{ K = "Favorites"; F = "Favorites, *" }, @{ K = "Play Next"; F = "Play Next, *" }, @{ K = "Want to read"; F = "Want to read, *" })) {
            foreach ($how in @("B", "Esc")) {
                C "focus:My Profile*" 400; N Accept 1800
                C "focus:$($tile.F)" 400; N Accept 2200
                "--- $t / $($tile.K) / $how"
                "    went: " + (Last "opened from My Profile over")
                "    focus: " + (Last "focus|Focus")
                if ($how -eq "B") { [void](Shot "$Name-$t-$($tile.K -replace ' ','')-dest") }
                if ($how -eq "B") { N Back 2200 } else { C "key:Escape" 2200 }
                "    back: " + (Last "My Profile › .*: (B|Esc).* → My Profile")
                "    focus: " + (Last "My Profile › .*: back; focus")
                if ($how -eq "B") { [void](Shot "$Name-$t-$($tile.K -replace ' ','')-back") }
                N Back 1800
                "    closed: " + (Last "My Profile closed")
            }
        }
        [void](Shot "$Name-$t-after")
        N Down 600
        "    input after: " + ((L "TV Discover|focus|Collections|TV Mode:|My Collections" 2) -join ' | ')
    }
    # nested: Details from the Favorites collection, then back to the collection, then My Profile
    "=== nested"
    C "click:TV Library" 2000
    C "focus:My Profile*" 400; N Accept 1800; C "focus:Favorites, *" 400; N Accept 2200
    N Details 2600; "    details: " + (Last "details for .* opened")
    [void](Shot "$Name-nested-details")
    N Back 2000; "    back 1: " + (Last "details closed")
    N Back 2200; "    back 2: " + (Last "My Profile › .*: B.* → My Profile")
    N Back 1600; "    closed: " + (Last "My Profile closed")
    # nested: a game sheet (X) in Play Next closes first
    C "focus:My Profile*" 400; N Accept 1800; C "focus:Play Next, *" 400; N Accept 2400
    N Menu 1500; "    sheet: " + (Last "TV sheet .* opened")
    N Back 1200; "    sheet closed: " + (Last "TV sheet .* closed")
    N Back 2200; "    back: " + (Last "My Profile › .*: B.* → My Profile")
    N Back 1600
    # a tab change ends the route: B on Want to read then keeps its normal behaviour
    C "focus:My Profile*" 400; N Accept 1800; C "focus:Favorites, *" 400; N Accept 2200
    N PrevTab 1500; N Back 1200
    "    after LB then B: " + (Last "route ended|My Profile opened|Desktop|focus")
    # Recently played Details from each tab
    foreach ($tab in @("TV Discover tab", "TV My Collections tab")) {
        C "click:$tab" 2000
        C "focus:My Profile*" 400; N Accept 1800; C "focus:Recently played:*" 400; N Accept 2200
        N Back 2200; "    $tab recently played back: " + (Last "My Profile opened \(back")
        N Back 1600; "    closed: " + (Last "My Profile closed")
    }
} finally { Stop-V }
"errors: " + ((Get-Content "$D\logs\vnlibrary.log" | Select-String "\[ERROR\]|Exception" | Select-Object -First 3) -join ' / ')
