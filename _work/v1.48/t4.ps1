param([string]$Exe, [string]$Tag)
. "C:\Claude Projects\VN\_work\v1.48\h.ps1"
$D = New-Prof "keys-$Tag" "--set 'tvIdleScreen=false;activeShelf=games;gameTvLastPage=Discover'"
python -I "$W\mkgs.py" $D 2>$null | Out-Null
Start-I $D -Tv -Exe $Exe
try {
    Start-Sleep 3
    C "focus:gssearch" 600
    foreach ($vk in 0x53,0x49,0x4C,0x45,0x4E,0x54,0x20,0x48,0x49,0x4C,0x4C) { K $vk 150 }
    Start-Sleep 1
    [void](Shot "keys-$Tag")
    "  " + ((L "Game Details:|Debug" 3) -join "`n  ")
} finally { Stop-V }
