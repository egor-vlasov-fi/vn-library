param([string]$Win = "4080,1130,1440,880", [string]$Exe = "", [string]$Tag = "a", [int]$Recent = 5, [string]$Size = "Default", [int]$Runs = 3, [string]$Start = "Continue")
# Continue carousel centring on a cold start (and away/back, Details return). Reads the fitted geometry from the log and captures.
. "C:\Claude Projects\VN\_work\v1.37\h.ps1"
$out = New-Object System.Collections.Generic.List[string]
for ($run = 1; $run -le $Runs; $run++) {
  $wel = if ($Start -eq "Discover") { "--welcome 1" } else { "" }
  $D = Prof "p-c1-$Tag" "--size $Size --recent $Recent --lastpage $Start $wel"
  $a = @{ Data = $D; Tv = $true; DryRun = $true; Window = $Win }; if ($Exe) { $a.Exe = $Exe }
  $p = Start-VND @a
  Start-Sleep -Milliseconds 2200
  if ($Start -eq "Discover") { Send-DNav $p Accept 1500; $out.Add("   welcome A → " + (F $p)); Send-DNav $p PrevTab 700; Send-DNav $p PrevTab 1200 }
  Shot $p "c1-$Tag-r$run-01-cold"
  $fit = (Get-Content "$($p.Data)\logs\vnlibrary.log" | Select-String "Continue carousel: covers") | Select-Object -First 3
  $out.Add("run $run cold: fits=" + @($fit).Count + " " + (($fit | ForEach-Object { $_.Line -replace '^.*Continue carousel: ', '' }) -join ' / '))
  $out.Add("   focus " + (F $p))
  # away and back
  Send-DNav $p NextTab 900; Send-DNav $p PrevTab 1200; Shot $p "c1-$Tag-r$run-02-back"
  $out.Add("   after RB/LB: " + (F $p))
  # Details and back
  Send-DNav $p Details 1500; Send-DNav $p Back 1500; Shot $p "c1-$Tag-r$run-03-details"
  $out.Add("   after Y/B: " + (F $p))
  Stop-VND $p
  $out.Add("   errors: " + (Errs $p))
}
$out
