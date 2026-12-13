<#
.SYNOPSIS
  Builds the shareable Windows x64 release: a self-contained VNLibrary-win-x64-<version>.zip (runs without a .NET install),
  SHA256SUMS.txt for it, and release-notes.md, in _release\<version>\ (git-ignored). Upload the ZIP and SHA256SUMS.txt to the GitHub
  Release tagged v<version>; the in-app updater needs both.

.EXAMPLE
  .\tools\release\Package-VNLibrary.ps1 -Version 1.57.0
  .\tools\release\Package-VNLibrary.ps1 -Version 1.57.0 -UpdateRepo owner/vn-library -PhoneInboxUrl https://inbox.example.org

.NOTES
  -UpdateRepo / -PhoneInboxUrl write VNLibrary.defaults.json into the ZIP (the update feed, the inbox address for pairing codes).
  No PDBs and no local source paths are shipped (PathMap); the ZIP is checked for profile files, keys and logs before it is written.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version,
    [ValidatePattern('^$|^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$')][string]$UpdateRepo = '',
    [ValidatePattern('^$|^https://')][string]$PhoneInboxUrl = '',
    [string]$NotesFile = '',
    [string]$OutRoot = ''
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
if (-not $OutRoot) { $OutRoot = Join-Path $root '_release' }
$out = Join-Path $OutRoot $Version
$stage = Join-Path $out 'VNLibrary'
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
New-Item -ItemType Directory -Force $stage | Out-Null

$dotnet = if (Test-Path "$env:USERPROFILE\.dotnet\dotnet.exe") { "$env:USERPROFILE\.dotnet\dotnet.exe" } else { 'dotnet' }
& $dotnet publish (Join-Path $root 'src\VNLibrary') -c Release -r win-x64 --self-contained true -o $stage -nologo `
    "-p:Version=$Version" -p:DebugType=none -p:DebugSymbols=false -p:Deterministic=true "-p:PathMap=$root=src"
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }
$pv = (Get-Item (Join-Path $stage 'VNLibrary.exe')).VersionInfo.ProductVersion
if (-not "$pv".StartsWith($Version)) { throw "VNLibrary.exe is version '$pv', expected $Version" }

# optional defaults for this copy (the update feed; the phone inbox address used with typed pairing codes)
$defaults = [ordered]@{}
if ($UpdateRepo) { $defaults.updateRepo = $UpdateRepo }
if ($PhoneInboxUrl) { $defaults.phoneInboxUrl = $PhoneInboxUrl.TrimEnd('/') }
if ($defaults.Count) { $defaults | ConvertTo-Json | Set-Content (Join-Path $stage 'VNLibrary.defaults.json') -Encoding utf8 }

# third-party notices and a first-run note
New-Item -ItemType Directory -Force (Join-Path $stage 'licenses') | Out-Null
Copy-Item (Join-Path $root 'third_party\SDL3\LICENSE.txt') (Join-Path $stage 'licenses\SDL3-LICENSE.txt')
@"
VN Library $Version (Windows x64, self-contained)

Run VNLibrary.exe. Keep this folder together. Your library, artwork and settings are stored in %LOCALAPPDATA%\VNLibrary,
not in this folder, so you can replace the folder (or use Settings > About & updates) without losing anything.

TV Mode opens by default. Phone app: TV Settings > Add from phone > Pair with code (the code comes from the Mini App's Account page).
Windows SmartScreen may warn the first time because the build isn't code-signed: More info > Run anyway.

Third-party: SDL3 (zlib licence, licenses\SDL3-LICENSE.txt); Microsoft Edge WebView2 SDK (Microsoft's licence).
"@ | Set-Content (Join-Path $stage 'README-FIRST.txt') -Encoding utf8

# nothing personal in the package
$bad = Get-ChildItem $stage -Recurse -File | Where-Object { $_.Name -match '\.(pdb|key|log|sqlite3|lnk)$|^(library|settings|preview-data|phone-inbox|wallpaper-sets|my-artwork|games)\.json$' }
if ($bad) { throw "unexpected files in the package: $($bad.Name -join ', ')" }
$leak = Get-ChildItem $stage -Recurse -File -Include *.json, *.txt, *.config | Select-String -Pattern ([regex]::Escape($env:USERNAME)) -SimpleMatch:$false -List
if ($leak) { throw "the user name appears in: $($leak.Path -join ', ')" }
$exeText = [IO.File]::ReadAllText((Join-Path $stage 'VNLibrary.dll'), [Text.Encoding]::Unicode) + [IO.File]::ReadAllText((Join-Path $stage 'VNLibrary.dll'), [Text.Encoding]::ASCII)
if ($exeText -match [regex]::Escape($root)) { throw 'the build still contains the local source path' }

$zipName = "VNLibrary-win-x64-$Version.zip"
$zip = Join-Path $out $zipName
Compress-Archive -Path "$stage\*" -DestinationPath $zip -CompressionLevel Optimal
$hash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
"$hash  $zipName" | Set-Content (Join-Path $out 'SHA256SUMS.txt') -Encoding ascii -NoNewline
Add-Content (Join-Path $out 'SHA256SUMS.txt') "`n" -NoNewline

if ($NotesFile) { Copy-Item $NotesFile (Join-Path $out 'release-notes.md') }
Remove-Item $stage -Recurse -Force
[pscustomobject]@{ Zip = $zip; Bytes = (Get-Item $zip).Length; Sha256 = $hash; Sums = (Join-Path $out 'SHA256SUMS.txt'); Defaults = ($defaults | ConvertTo-Json -Compress) }
