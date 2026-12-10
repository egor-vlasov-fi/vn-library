# srv.ps1 (dot-source): the branch's VN Inbox on 127.0.0.1:8845 (fake Telegram on 8846, real catalog), data in _work\v1.45\srv.
$SrvDir = "C:\Claude Projects\VN\_work\v1.45"
$env:VNL_SRC = "C:\Users\Amadeo\AppData\Local\Temp\claude\9df78a1d7477b659\817685e2-57a1-4938-9703-f5b81a50ba22\scratchpad\vnrepo\tools\PhoneInbox"
function Start-Srv([switch]$Fresh) {
    if ($Fresh) { Remove-Item "$SrvDir\srv" -Recurse -Force -EA 0; New-Item -ItemType Directory "$SrvDir\srv" | Out-Null }
    $script:Srv = Start-Process python -ArgumentList "-I `"$SrvDir\dev.py`" --port 8845 --fake-port 8846 --data `"$SrvDir\srv`" --vndb fake" -PassThru -WindowStyle Hidden `
        -RedirectStandardOutput "$SrvDir\srv-out.log" -RedirectStandardError "$SrvDir\srv-err.log"
    for ($i = 0; $i -lt 40; $i++) { try { Invoke-RestMethod http://127.0.0.1:8845/healthz -TimeoutSec 1 | Out-Null; break } catch { Start-Sleep -Milliseconds 300 } }
    "server pid $($script:Srv.Id)"
}
function Stop-Srv { if ($script:Srv) { taskkill /T /F /PID $script:Srv.Id 2>&1 | Out-Null; Start-Sleep 1; "server stopped" } }
function P { python -I "$SrvDir\phone.py" 8845 @args }
