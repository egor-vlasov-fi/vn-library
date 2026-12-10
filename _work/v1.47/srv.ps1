# srv.ps1 (dot-source): this repo's VN Inbox on 127.0.0.1:8871 (fake Telegram 8872), IGDB mode real|fake|dead|off, data in _work\v1.47\srv.
$SrvDir = "C:\Claude Projects\VN\_work\v1.47"
function Start-Srv([switch]$Fresh, [string]$Igdb = "real") {
    if ($Fresh) { Remove-Item "$SrvDir\srv" -Recurse -Force -EA 0; New-Item -ItemType Directory "$SrvDir\srv" | Out-Null }
    $script:Srv = Start-Process python -ArgumentList "-I `"$SrvDir\dev.py`" --port 8871 --data `"$SrvDir\srv`" --igdb $Igdb" -PassThru -WindowStyle Hidden `
        -RedirectStandardOutput "$SrvDir\srv-out-$Igdb.log" -RedirectStandardError "$SrvDir\srv-err-$Igdb.log"
    for ($i = 0; $i -lt 40; $i++) { try { Invoke-RestMethod http://127.0.0.1:8871/healthz -TimeoutSec 1 | Out-Null; break } catch { Start-Sleep -Milliseconds 300 } }
    "server pid $($script:Srv.Id) (IGDB $Igdb)"
}
function Stop-Srv { if ($script:Srv) { taskkill /T /F /PID $script:Srv.Id 2>&1 | Out-Null; Start-Sleep 1; "server stopped" } }
function P { python -I "$SrvDir\phone.py" 8871 @args }
