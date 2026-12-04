param([string]$Exe = "C:\Claude Projects\VN\publish\VNLibrary-win-x64-v1.36.0-preview\VNLibrary.exe", [string]$Pre = "base")
# the g1 gallery matrix, one result file per layout (_work\v1.37\results\g1-<tag>.txt)
$R = "C:\Claude Projects\VN\_work\v1.37\results"; New-Item -ItemType Directory -Force $R | Out-Null
foreach ($c in @(@("Default", "Single", "4K", "s4d"), @("Large", "Rail", "4K", "r4l"), @("Default", "Rail", "1080", "r1d"), @("Large", "Single", "1080", "s1l"))) {
    $tag = "$Pre-$($c[3])"
    & "C:\Claude Projects\VN\_work\v1.37\g1.ps1" -Size $c[0] -Layout $c[1] -Res $c[2] -Exe $Exe -Tag $tag *> "$R\g1-$tag.txt"
}
"done" | Out-File "$R\g1-$Pre-done.txt"
