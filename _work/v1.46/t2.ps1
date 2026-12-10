param([string]$Exe = "C:\Claude Projects\VN\src\VNLibrary\bin\Debug\net10.0-windows\win-x64\VNLibrary.exe", [string]$Tag = "new", [switch]$AssumeActive, [switch]$Manual, [int]$Runs = 2)
# v1.46 phone → running launcher timing: the Mini App saves a game (phone.py, signed initData) and we time until the launcher's log
# says it applied it. Local server (srv.ps1, port 8855), isolated profile + desktop, FakeGame entries, NO_LAUNCH.
. "C:\Claude Projects\VN\_work\v1.46\h.ps1"
. "C:\Claude Projects\VN\_work\v1.46\srv.ps1"
$D = New-Prof "sync-$Tag" "--set 'tvIdleScreen=false;activeShelf=games;gameTvLastPage=WantToRead'"
python "$W\mkgames.py" $D "C:\Claude Projects\VN\_work\v1.45\p-t3" | Out-Null
python -c "import json,sys;p=sys.argv[1]+'/games.json';g=json.load(open(p,encoding='utf-8'));g['want']=[w for w in g['want'] if w['id'] not in ('wd:Q837338','gog:1141086411')];json.dump(g,open(p,'w',encoding='utf-8'),indent=1)" $D
Start-Srv -Fresh | Out-Null
(P code | ConvertFrom-Json) | Set-Content "$W\code.txt" -NoNewline
& "C:\Claude Projects\VN\_work\v1.42\setkey.ps1" -Profile $D -CodeFile "$W\code.txt" | Out-Null
function Wait-Applied([string]$id, [Diagnostics.Stopwatch]$sw, [int]$max = 70) {
    $log = "$D\logs\vnlibrary.log"
    while ($sw.Elapsed.TotalSeconds -lt $max) {
        $hit = Get-Content $log | Select-String "Game Shelf phone: #\d+ \w+ $([regex]::Escape($id)) .*→" | Select-Object -Last 1
        if ($hit -and $hit.Line -notin $script:seen) { $script:seen += $hit.Line; return ("{0:0.0} s  ({1})" -f $sw.Elapsed.TotalSeconds, ($hit.Line -replace '^.*→ ', '→ ')) }
        Start-Sleep -Milliseconds 200
    }
    "not applied within $max s"
}
$script:seen = @()
$envs = @{}; if ($AssumeActive) { $envs["VNLIBRARY_DEBUG_ASSUME_ACTIVE"] = "1" }
Start-I $D -Tv -Exe $Exe -Env $envs
try {
    Start-Sleep 8
    "start-up: " + ((L "Add from phone: next check|Game Shelf phone: sync" 3) -join ' | ')
    C "where:before" 300; "focus before: " + ((L "Debug where \(before\)" 1) -join '' -replace '.*focus ', '')
    $ids = @("wd:Q837338", "gog:1141086411"); $titles = @("Silent Hill 3", "Silent Hill 4: The Room")
    for ($i = 0; $i -lt $Runs; $i++) {
        $id = $ids[$i % 2]; $t = $titles[$i % 2]
        if ($i -ge 2) { $sw0 = [Diagnostics.Stopwatch]::StartNew(); P remove $id | Out-Null; "  (remove $id) " + (Wait-Applied $id $sw0) }
        Start-Sleep -Milliseconds (Get-Random -Minimum 0 -Maximum 4000)   # the phone tap lands at a random point of the schedule
        $sw = [Diagnostics.Stopwatch]::StartNew()
        P add $id $t | Out-Null
        $tap = $sw.Elapsed.TotalSeconds
        if ($Manual) { C "click:TvPhoneSyncButton" 50; C "click:TvPhoneSyncButton" 50 }   # pressed twice: must not run twice
        "run $($i+1) $t ($Tag$(if ($AssumeActive) {', in use'})$(if ($Manual) {', Sync from phone'})): phone call {0:0.0} s, applied after " -f $tap + (Wait-Applied $id $sw)
    }
    Start-Sleep 2
    C "where:after" 300; "focus after: " + ((L "Debug where \(after\)" 1) -join '' -replace '.*focus ', '')
    if ($Manual) {
        "manual log: " + ((L "Sync from phone|not started twice" 6) -join "`n   ")
        "== offline: server stopped, Sync from phone"
        Stop-Srv | Out-Null
        C "click:TvPhoneSyncButton" 4000
        "offline: " + ((L "Sync from phone|Couldn't|sync failed" 3) -join ' | ')
        [void](Shot "sync-$Tag-offline")
        Start-Sleep 25
        "backoff: " + ((L "next check in|backing off" 4) -join ' | ')
    }
    [void](Shot "sync-$Tag-want")
    "phone queue: " + (P queue)
    $g = Get-Content "$D\games.json" -Raw | ConvertFrom-Json
    "pc want: " + (($g.want | % { "$($_.id) $($_.title)" }) -join '; ')
    "schedule: " + ((L "next check in" 5) -join ' | ')
    "errors: " + ((Get-Content "$D\logs\vnlibrary.log" | Select-String "\[ERROR\]|Exception" | Select-Object -First 3) -join ' / ')
} finally { Stop-V; Stop-Srv | Out-Null }
