param([string]$Exe = "C:\Claude Projects\VN\src\VNLibrary\bin\Debug\net10.0-windows\win-x64\VNLibrary.exe",
      [string]$OldExe = "C:\Claude Projects\VN\publish\VNLibrary-win-x64-v1.44.2-preview\VNLibrary.exe", [string]$Name = "t7")
# v1.45 stage 3 end to end: phone changes while the PC is off, server restart, launcher sync + confirmation, a removal picked up by
# the 45-second check, and the v1.44.2 launcher against the same server (it must ignore games). Isolated desktop, NO_LAUNCH.
. "C:\Claude Projects\VN\_work\v1.45\h.ps1"
. "C:\Claude Projects\VN\_work\v1.45\srv.ps1"
function Prof([string]$n) {
    $d = New-Prof $n "--set 'tvIdleScreen=false;activeShelf=games;gameTvLastPage=WantToRead'"
    python "$W\mkgames.py" $d "$W\p-t3" | Out-Null
    (P code | ConvertFrom-Json) | Set-Content "$W\code.txt" -NoNewline
    & "C:\Claude Projects\VN\_work\v1.42\setkey.ps1" -Profile $d -CodeFile "$W\code.txt" | Out-Null
    $d
}
Start-Srv -Fresh
try {
    "== PC off: the phone saves two games"
    P add wd:Q837338 "Silent Hill 3"
    P add wd:Q114770599 "SILENT HILL 2"
    "== server restart"; Stop-Srv; Start-Srv
    "pending after restart: " + (P queue)
    "VN items (older launchers read these): " + (P items)

    "== updated launcher starts and syncs"
    $D = Prof $Name
    Start-I $D -Tv -Exe $Exe
    Start-Sleep 12
    L "Game Shelf phone|Add from phone" 8
    "server queue: " + (P queue)
    "phone want: " + (P want)
    $g = Get-Content "$D\games.json" -Raw | ConvertFrom-Json
    foreach ($w in $g.want) { "  pc want {0} '{1}' origin={2} entry={3}" -f $w.id, $w.title, $w.origin, $w.entryId }
    "entries: " + $g.entries.Count

    "== the phone removes the remake while the launcher runs (45 s check)"
    P remove wd:Q114770599
    Start-Sleep 52
    L "Game Shelf phone" 3
    "server queue: " + (P queue)
    "phone want: " + (P want)
    $g = Get-Content "$D\games.json" -Raw | ConvertFrom-Json
    "pc want now: " + (($g.want | % id) -join ', ') + "; entries " + $g.entries.Count
    Stop-V

    "== v1.44.2 launcher against the updated server"
    P add gog:1141086411 "Silent Hill 4: The Room"
    $D2 = Prof "$Name-old"
    Start-I $D2 -Tv -Exe $OldExe
    Start-Sleep 12
    $script:VD = $D2
    "old log: " + ((L "Add from phone|phone|inbox" 6) -join ' | ')
    "old errors: " + ((Get-Content "$D2\logs\vnlibrary.log" | Select-String "\[ERROR\]|Exception" | Select-Object -First 3) -join ' / ')
    "server queue (gog op must still wait): " + (P queue)
    "old profile has the game? " + [bool]((Get-ChildItem $D2 -Recurse -File -Include *.json | Select-String -SimpleMatch "1141086411" | Select-Object -First 1))
    Stop-V
} finally { Stop-V; Stop-Srv }
