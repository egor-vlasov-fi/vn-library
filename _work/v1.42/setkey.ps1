param([string]$Profile, [string]$CodeFile)
Add-Type -AssemblyName System.Security
$code = (Get-Content $CodeFile -Raw).Trim()
$bytes = [System.Security.Cryptography.ProtectedData]::Protect([Text.Encoding]::UTF8.GetBytes($code), $null, 'CurrentUser')
[IO.File]::WriteAllBytes((Join-Path $Profile 'phone-inbox.key'), $bytes)
"key written"
