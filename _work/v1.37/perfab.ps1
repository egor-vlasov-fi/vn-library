# v1.36.0 vs the v1.37 test build, the same perf script (3 runs each, 10 cycles), alternating builds to spread any machine drift
$R = "C:\Claude Projects\VN\_work\v1.37\results"
Remove-Item "$R\perf-v136.jsonl", "$R\perf-v137.jsonl" -ErrorAction SilentlyContinue
foreach ($i in 1..3) {
    & "C:\Claude Projects\VN\_work\v1.37\perf.ps1" -Exe "C:\Claude Projects\VN\publish\VNLibrary-win-x64-v1.36.0-preview\VNLibrary.exe" -Tag v136 -Runs 1 -Cycles 10 *>> "$R\perfab.txt"
    & "C:\Claude Projects\VN\_work\v1.37\perf.ps1" -Exe "C:\Claude Projects\VN\_work\v1.37\build-test\VNLibrary.exe" -Tag v137 -Runs 1 -Cycles 10 *>> "$R\perfab.txt"
}
"done" | Out-File "$R\perfab-done.txt"
