<#
.SYNOPSIS
  Copies the publishable source (no local work, backups, builds, profiles, shortcuts or agent notes) into a clean folder for a new
  public repository, then scans it with scan_secrets.py. Default: _release\source-<version>.
#>
param([Parameter(Mandatory)][string]$Version, [string]$Out = '')
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
if (-not $Out) { $Out = Join-Path $root "_release\source-$Version" }
if (Test-Path $Out) { Remove-Item $Out -Recurse -Force }
New-Item -ItemType Directory -Force $Out | Out-Null
$files = '.gitignore', 'README.md', 'Directory.Build.props', 'VNLibrary.slnx'
foreach ($f in $files) { Copy-Item (Join-Path $root $f) $Out }
$dirs = 'src', 'tests', 'third_party', 'tools\PhoneInbox', 'tools\VNLibrary.Diag', 'tools\VNLibrary.FakeGame', 'tools\VNLibrary.TagArt'
$xd = @('bin', 'obj', '__pycache__', 'TestResults', '.vs')
foreach ($d in $dirs) {
    & robocopy (Join-Path $root $d) (Join-Path $Out $d) /E /NFL /NDL /NJH /NJS /NP /XD @xd /XF '*.user' 'launcher-v1.42.diff' | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "copy of $d failed ($LASTEXITCODE)" }
}
New-Item -ItemType Directory -Force (Join-Path $Out 'tools\release'), (Join-Path $Out 'docs') | Out-Null
Copy-Item (Join-Path $root 'tools\release\Package-VNLibrary.ps1'), (Join-Path $root 'tools\release\Export-Source.ps1'), (Join-Path $root 'tools\release\scan_secrets.py'), (Join-Path $root 'tools\release\START-HERE.ru.txt') (Join-Path $Out 'tools\release')
Copy-Item (Join-Path $root 'docs\FEATURES.md'), (Join-Path $root 'docs\RELEASING.md') (Join-Path $Out 'docs')
Get-ChildItem (Join-Path $root 'docs') -Filter 'release-notes-*.md' | Copy-Item -Destination (Join-Path $Out 'docs')
$n = (Get-ChildItem $Out -Recurse -File).Count
"exported $n files to $Out"
python -I (Join-Path $root 'tools\release\scan_secrets.py') tree $Out
