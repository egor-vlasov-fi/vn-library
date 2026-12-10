param([string]$Exe = "C:\Claude Projects\VN\src\VNLibrary\bin\Debug\net10.0-windows\win-x64\VNLibrary.exe", [string]$Tag = "new", [string]$Size = "Compact", [string]$Rect = "")
# v1.48 VN smoke (isolated desktop, FakeGame entries, NO_LAUNCH): Continue › Details poster, a Series part's Details backdrop and Back,
# direct Discover Details backdrop, VN Library search typing.
. "C:\Claude Projects\VN\_work\v1.48\h.ps1"
$D = New-Prof "vn-$Tag-$Size" "--keepapps --set 'tvIdleScreen=false;activeShelf=vn;tvLastPage=Continue;tvUiSize=$Size'"
$envs = @{}; if ($Rect) { $envs["VNLIBRARY_DEBUG_TV_RECT"] = $Rect }
Start-I $D -Tv -Exe $Exe -Env $envs
$k = "$Tag-$Size$(if ($Rect) {'-1080'})"
function Lg([string]$p, [int]$n = 1) { "  " + ((L $p $n) -join "`n  ") }
try {
    Start-Sleep 3
    "== VN Library search typing"
    C "click:TvTabLibrary" 1500
    C "focus:TvSearchBox" 500
    C "type:Silent Hill" 500; Lg "Debug type"
    C "settext:TvSearchBox=" 300
    N Down 800
    "== Continue › Details (poster beside the title)"
    C "click:TV Continue" 2000
    C "where:cont" 300; Lg "Debug where \(cont\)"
    C "key:I" 3000; Lg "TV Details|Debug key: I" 2
    [void](Shot "vn-$k-1-continue-details")
    "== Series › another part's Details"
    C "click:ddseries" 3500; Lg "Series:" 2
    [void](Shot "vn-$k-2-series")
    N Right 700; C "where:part" 300; Lg "Debug where \(part\)"
    N Details 6000; Lg "Series: Details of|TV Details: backdrop|single title|Details: backdrop of" 3
    [void](Shot "vn-$k-3-part-details")
    N Back 2500; C "where:back" 300; Lg "Debug where \(back\)"
    N Back 1500; N Back 1500
    "== Discover Details (direct)"
    C "dd:v4" 8000; Lg "TV Details: backdrop|Details: backdrop of|TV Discover: Details" 3
    [void](Shot "vn-$k-4-discover-details")
} finally { Stop-V }
"errors: " + ((Get-Content "$D\logs\vnlibrary.log" | Select-String "\[ERROR\]|Exception" | Select-Object -First 5) -join ' / ')
