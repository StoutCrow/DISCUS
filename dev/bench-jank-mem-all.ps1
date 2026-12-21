# Runs bench-jank-mem.ps1 for simple then complex x songs, albums. Switches the Discus Mode through the Settings UI
# (fixed coordinates for the 720x1560 A11; verifies the label afterwards). Ends in Simple mode.
param([string]$Serial = 'R95NA04LF1Z', [string]$OutDir = $PSScriptRoot)
$adbExe = Join-Path $env:LOCALAPPDATA 'Android\Sdk\platform-tools\adb.exe'
function adb { & $adbExe -s $Serial @args }
$act = 'org.moire.discus.debug/org.moire.ultrasonic.activity.NavigationActivity'
function SetMode($m) {
  adb shell am force-stop org.moire.discus.debug | Out-Null; adb shell am start -W -n $act | Out-Null; Start-Sleep 3
  adb shell input tap 48 133 | Out-Null; Start-Sleep 1.5; adb shell input tap 200 382 | Out-Null; Start-Sleep 2
  adb shell input tap 60 466 | Out-Null; Start-Sleep 1.5
  $y = if ($m -eq 'simple') { 735 } else { 819 }; adb shell input tap 300 $y | Out-Null; Start-Sleep 1.5
  adb shell uiautomator dump /sdcard/u.xml | Out-Null; $t = (adb shell cat /sdcard/u.xml) -join ''
  $want = if ($m -eq 'simple') { 'Light on battery' } else { 'Large artwork and colour' }
  if ($t -notmatch $want) { throw "mode not set to $m" }
  adb shell am force-stop org.moire.discus.debug | Out-Null }
foreach ($m in 'simple', 'complex') {
  SetMode $m
  foreach ($l in 'songs', 'albums') {
    & "$PSScriptRoot\bench-jank-mem.ps1" -Serial $Serial -Mode $m -List $l -Out "$OutDir\jm-$m-$l.json" }
}
SetMode 'simple'
Write-Host 'ALL DONE'
