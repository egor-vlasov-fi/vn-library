param([string]$Exe = "C:\Claude Projects\VN\publish\VNLibrary-win-x64-v1.36.0-preview\VNLibrary.exe", [string]$Pre = "base")
# d1 (low-resolution Discover preview, 4K + 1080 Large) and s2 (sort + Play Next, 4K Default + 1080 Large), results in _work\v1.37\results
$R = "C:\Claude Projects\VN\_work\v1.37\results"; New-Item -ItemType Directory -Force $R | Out-Null
& "C:\Claude Projects\VN\_work\v1.37\d1.ps1" -Exe $Exe -Tag "$Pre-4k" *> "$R\d1-$Pre-4k.txt"
& "C:\Claude Projects\VN\_work\v1.37\d1.ps1" -Exe $Exe -Tag "$Pre-1l" -Size Large -Res 1080 *> "$R\d1-$Pre-1l.txt"
& "C:\Claude Projects\VN\_work\v1.37\s2.ps1" -Exe $Exe -Tag "$Pre-4k" *> "$R\s2-$Pre-4k.txt"
& "C:\Claude Projects\VN\_work\v1.37\s2.ps1" -Exe $Exe -Tag "$Pre-1l" -Size Large -Res 1080 *> "$R\s2-$Pre-1l.txt"
"done" | Out-File "$R\ui2-$Pre-done.txt"
