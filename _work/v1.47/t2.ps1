param([string]$Exe = "C:\Claude Projects\VN\src\VNLibrary\bin\Debug\net10.0-windows\win-x64\VNLibrary.exe")
# v1.47 fallback smoke: the service has credentials but IGDB/Twitch are unreachable. Saved (IGDB-matched) cards keep working from the
# cache, search falls back to the keyless sources (live Wikidata / Steam / GOG), the phone says so.
. "C:\Claude Projects\VN\_work\v1.47\h.ps1"
. "C:\Claude Projects\VN\_work\v1.47\srv.ps1"
$D = "$W\p-sh-live"
Start-Srv -Fresh -Igdb dead
Start-I $D -Tv -Exe $Exe
try {
    Start-Sleep 4
    C "settext:Search the game catalog=Silent Hill 3" 300
    C "click:gsgo" 15000
    "  " + ((L "Game catalog: '|Game Shelf: 'Silent" 2) -join "`n  ")
    [void](Shot "dead-1-search")
    C "gdentry:Silent Hill 2" 3000
    "  " + ((L "Game Details:|catalog couldn't|cached from" 2) -join "`n  ")
    [void](Shot "dead-2-sh2-details")
    N Back 1200
    "  phone search: " + (P search "Silent Hill 3")
    "  phone details igdb:481 (never cached on this fresh service): " + (P game igdb:481)
    "  phone details wd:Q837338: " + (P game wd:Q837338)
    "  health: " + ((P health | ConvertFrom-Json).catalog | ConvertTo-Json -Compress)
} finally { Stop-V; Stop-Srv | Out-Null }
"errors: " + ((Get-Content "$D\logs\vnlibrary.log" | Select-String "\[ERROR\]|Exception" | Select-Object -First 5) -join ' / ')
