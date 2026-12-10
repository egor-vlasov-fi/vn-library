$sh = New-Object -ComObject WScript.Shell
$new = "C:\Claude Projects\VN\publish\VNLibrary-win-x64-v1.44.0-preview\VNLibrary.exe"
if (-not (Test-Path $new)) { throw "published exe missing: $new" }
$desk = [Environment]::GetFolderPath("Desktop")
$links = @("C:\Claude Projects\VN\VN Library Preview.lnk", "C:\Claude Projects\VN\VN Library TV Mode Preview.lnk", (Join-Path $desk "VNLibrary.exe - Shortcut.lnk"))
$before = foreach ($p in $links) { $l = $sh.CreateShortcut($p); [pscustomobject]@{ Path = $p; Target = $l.TargetPath; Arguments = $l.Arguments; WorkingDirectory = $l.WorkingDirectory; Icon = $l.IconLocation } }
$before | ConvertTo-Json | Set-Content "C:\Claude Projects\VN\_work\v1.44\shortcuts-before.json" -Encoding utf8
foreach ($b in $before) {
    $l = $sh.CreateShortcut($b.Path)
    $l.TargetPath = $new; $l.Arguments = $b.Arguments; $l.WorkingDirectory = Split-Path $new; $l.IconLocation = "$new,0"
    $l.Save()
    $a = $sh.CreateShortcut($b.Path)
    "{0}`n   was {1} {2}`n   now {3} {4} (wd {5})" -f $b.Path, $b.Target, $b.Arguments, $a.TargetPath, $a.Arguments, $a.WorkingDirectory
}
