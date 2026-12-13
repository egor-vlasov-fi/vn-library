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
  v1.59: the feed is also built into the exe (Directory.Build.props VNLibraryUpdateRepo); VNLibrary.defaults.json is what a 1.57–1.58
  build reads, so a copy of it next to an old VNLibrary.exe lets that copy find this release.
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

Extract the whole ZIP into a folder of its own (for example C:\Games\VN Library) and run VNLibrary.exe. No .NET install is needed.
Your library, artwork and settings are stored in %LOCALAPPDATA%\VNLibrary, not in this folder.

Updates: Settings > About & updates (TV Mode: Settings > About & updates) > Check for updates > Update > Restart now.
VN Library downloads the new version from GitHub Releases, checks its SHA-256, closes, replaces its own files and opens again.
Your library, settings, artwork and phone pairing are kept. The previous version stays beside this folder ("<folder>.previous")
and is put back automatically if the new one doesn't start.

TV Mode opens by default. Phone app: TV Settings > Add from phone > Pair with code (the code comes from the Mini App's Account page).
Windows SmartScreen may warn the first time because the build isn't code-signed: More info > Run anyway.

Third-party: SDL3 (zlib licence, licenses\SDL3-LICENSE.txt); Microsoft Edge WebView2 SDK (Microsoft's licence).
"@ | Set-Content (Join-Path $stage 'README-FIRST.txt') -Encoding utf8
$ru = Join-Path $PSScriptRoot 'START-HERE.ru.txt'
if (Test-Path $ru) { (Get-Content $ru -Raw -Encoding utf8).Replace('{VERSION}', $Version) | Set-Content (Join-Path $stage 'START-HERE.txt') -Encoding utf8BOM -NoNewline }

# nothing personal in the package
$bad = Get-ChildItem $stage -Recurse -File | Where-Object { $_.Name -match '\.(pdb|key|log|sqlite3|lnk)$|^(library|settings|preview-data|phone-inbox|wallpaper-sets|my-artwork|games)\.json$' }
if ($bad) { throw "unexpected files in the package: $($bad.Name -join ', ')" }
$leak = Get-ChildItem $stage -Recurse -File -Include *.json, *.txt, *.config | Select-String -Pattern ([regex]::Escape($env:USERNAME)) -SimpleMatch:$false -List
if ($leak) { throw "the user name appears in: $($leak.Path -join ', ')" }
$exeText = [IO.File]::ReadAllText((Join-Path $stage 'VNLibrary.dll'), [Text.Encoding]::Unicode) + [IO.File]::ReadAllText((Join-Path $stage 'VNLibrary.dll'), [Text.Encoding]::ASCII)
if ($exeText -match [regex]::Escape($root)) { throw 'the build still contains the local source path' }

$zipName = "VNLibrary-win-x64-$Version.zip"
$zip = Join-Path $out $zipName
# v1.59 entries with "/" separators (what any unzip and the updater expect), files at the root of the archive
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($stage, $zip, [IO.Compression.CompressionLevel]::Optimal, $false)
# check the archive as the updater will: nothing outside its folder, VNLibrary.exe at the root, the right version
$z = [IO.Compression.ZipFile]::OpenRead($zip)
try {
    $names = $z.Entries | ForEach-Object FullName
    $badNames = $names | Where-Object { $_ -match '\\|^/|:|(^|/)\.\.(/|$)' }
    if ($badNames) { throw "unsafe entry names in the ZIP: $($badNames -join ', ')" }
    if ($names -notcontains 'VNLibrary.exe') { throw 'VNLibrary.exe is not at the root of the ZIP' }
}
finally { $z.Dispose() }
$check = Join-Path $out 'zip-check'
[IO.Compression.ZipFile]::ExtractToDirectory($zip, $check)
$zv = (Get-Item (Join-Path $check 'VNLibrary.exe')).VersionInfo.ProductVersion
Remove-Item $check -Recurse -Force
if (-not "$zv".StartsWith($Version)) { throw "the ZIP's VNLibrary.exe is version '$zv', expected $Version" }
$hash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
"$hash  $zipName" | Set-Content (Join-Path $out 'SHA256SUMS.txt') -Encoding ascii -NoNewline
Add-Content (Join-Path $out 'SHA256SUMS.txt') "`n" -NoNewline

if ($NotesFile) { Copy-Item $NotesFile (Join-Path $out 'release-notes.md') }
Remove-Item $stage -Recurse -Force
[pscustomobject]@{ Zip = $zip; Bytes = (Get-Item $zip).Length; Sha256 = $hash; Sums = (Join-Path $out 'SHA256SUMS.txt'); Defaults = ($defaults | ConvertTo-Json -Compress) }
