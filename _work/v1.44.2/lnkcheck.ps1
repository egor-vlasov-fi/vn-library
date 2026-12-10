Import-Module "C:\Claude Projects\VN\tools\harness\vndesk.psm1" -Force -WarningAction SilentlyContinue
$sh = New-Object -ComObject WScript.Shell
$D = "C:\Claude Projects\VN\_work\v1.44.2\p-lnk"
foreach ($p in @("C:\Claude Projects\VN\VN Library TV Mode Preview.lnk", "C:\Claude Projects\VN\VN Library Preview.lnk", (Join-Path ([Environment]::GetFolderPath("Desktop")) "VNLibrary.exe - Shortcut.lnk"))) {
    $l = $sh.CreateShortcut($p)
    $env:VNLIBRARY_DEBUG_NO_LAUNCH = "1"
    $id = [VnDesk]::Start($l.TargetPath, "$($l.Arguments) --data-dir `"$D`"".Trim())
    $deadline = (Get-Date).AddSeconds(40); $line = $null
    while ((Get-Date) -lt $deadline -and -not $line) { Start-Sleep 1; $line = Get-Content "$D\logs\vnlibrary.log" -EA 0 | Select-String "TV Mode on \(|Desktop Mode: focus|Start mode" | Select-Object -Last 1 }
    Start-Sleep 3
    $start = Get-Content "$D\logs\vnlibrary.log" | Select-String "starting; data at|Start mode:" | Select-Object -Last 2 | % { $_.Line }
    "{0} [{1}]`n   {2}`n   {3}" -f (Split-Path $p -Leaf), $l.Arguments, $start[0], $start[1]
    $proc = Get-Process -Id $id -EA 0
    "   exe of the running process: $($proc.Path)"
    $h = [VnDesk]::Main($id); if ($h -ne [IntPtr]::Zero) { [void][VnDesk]::PostMessage($h, 0x10, [IntPtr]::Zero, [IntPtr]::Zero) }
    if ($proc -and -not $proc.WaitForExit(10000)) { $proc.Kill() }
    Remove-Item "$D\logs\vnlibrary.log" -EA 0
}

