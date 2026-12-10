# Opens VN Library v1.40.0 on the ISOLATED phone-test profile (_work\phone-bot\p-smoke), never the live one.
# Every game in this copy points at FakeGame and VNLIBRARY_DEBUG_NO_LAUNCH=1 is set, so nothing real can start.
# The profile is connected to the local inbox (http://127.0.0.1:8787) and syncs a few seconds after start-up.
$exe = "C:\Claude Projects\VN\publish\VNLibrary-win-x64-v1.40.0-preview\VNLibrary.exe"
$prof = "C:\Claude Projects\VN\_work\phone-bot\p-smoke"
$env:VNLIBRARY_DEBUG_NO_LAUNCH = "1"
Start-Process $exe -ArgumentList "--data-dir `"$prof`" --tv"
