# Runs the phone inbox bot on this PC (for testing, or as a stand-in until it is hosted).
#   pwsh -File run_local.ps1 -Setup     enter the bot token (hidden) and your numeric Telegram user id
#   pwsh -File run_local.ps1            run the bot + the API on http://127.0.0.1:8787 (Ctrl+C stops it)
# The config, the queue and the log live in %LOCALAPPDATA%\VNLibraryPhoneInbox (outside the project folder and its backups).
# The token is never printed or logged.
param([switch]$Setup, [string]$Dir = "$env:LOCALAPPDATA\VNLibraryPhoneInbox")
$ErrorActionPreference = "Stop"
$py = Join-Path $PSScriptRoot "vnl_inbox.py"
$cfg = Join-Path $Dir "config.json"
New-Item -ItemType Directory -Force $Dir | Out-Null
if ($Setup -or -not (Test-Path $cfg)) {
    python -I $py setup --config $cfg
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    if ($Setup) { exit 0 }
}
$c = Get-Content $cfg -Raw | ConvertFrom-Json
if (-not $c.telegram_token -or "$($c.telegram_token)".StartsWith("PASTE") -or -not $c.allowed_user_id) {
    Write-Host "Telegram isn't set up yet. Run: pwsh -File `"$PSCommandPath`" -Setup"; exit 1
}
Write-Host "Phone inbox running (log: $Dir\inbox.log). Ctrl+C to stop."
python -I $py run --config $cfg 2>&1 | Tee-Object -FilePath (Join-Path $Dir "inbox.log") -Append
