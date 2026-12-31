<#
Discus competitor benchmark (ANDROID-BUILD-PLAN.md section 5). Runs on one USB-attached phone.
Does not install, clear, sign in or edit anything. Per app: 30 s settle, 8 cold starts,
8 warm starts, idle memory after 60 s, scroll jank (8 rounds), APK size, compile state.

  powershell -ExecutionPolicy Bypass -File dev\bench.ps1 [-Serial R95NA04LF1Z] [-Out bench-results.json] [-Apps a,b]
#>
param(
  [string]$Serial = 'R95NA04LF1Z',
  [string]$Out = "$PSScriptRoot\bench-results.json",
  [string[]]$Apps = @('discus', 'ultrasonic', 'symfonium', 'jellyfin', 'ytmusic'),
  [int]$Runs = 8, [int]$SettleSec = 30, [int]$IdleSec = 60, [int]$SwipeRounds = 8
)
$adbExe = Join-Path $env:LOCALAPPDATA 'Android\Sdk\platform-tools\adb.exe'
function adb { & $adbExe -s $Serial @args }
$all = [ordered]@{
  discus     = 'org.moire.discus.debug'
  ultrasonic = 'org.moire.ultrasonic'
  symfonium  = 'app.symfonik.music.player'
  jellyfin   = 'org.jellyfin.mobile'
  ytmusic    = 'com.google.android.apps.youtube.music'
}
function Median($v) { $s = @($v | Sort-Object); if (-not $s.Count) { return $null }; $n = $s.Count
  if ($n % 2) { $s[($n - 1) / 2] } else { ($s[$n / 2 - 1] + $s[$n / 2]) / 2 } }
function StopAll { foreach ($p in $all.Values) { adb shell am force-stop $p | Out-Null } }
function Launch($act) {
  $o = (adb shell am start -W -n $act) -join "`n"
  [pscustomobject]@{
    Total = if ($o -match 'TotalTime:\s*(\d+)') { [int]$Matches[1] } else { $null }
    Wait  = if ($o -match 'WaitTime:\s*(\d+)') { [int]$Matches[1] } else { $null }
    State = if ($o -match 'LaunchState:\s*(\w+)') { $Matches[1] } else { '' } }
}
function Stat($v) { $x = @($v | Where-Object { $null -ne $_ }); if (-not $x.Count) { return $null }
  [pscustomobject]@{ n = $x.Count; min = ($x | Measure-Object -Minimum).Minimum; median = (Median $x); max = ($x | Measure-Object -Maximum).Maximum; all = $x } }
function Mem($p) {
  $t = (adb shell dumpsys meminfo $p) -join "`n"
  $pss = $null; $rss = $null
  if ($t -match 'TOTAL PSS:\s*(\d+)\s+TOTAL RSS:\s*(\d+)') { $pss = [int]$Matches[1]; $rss = [int]$Matches[2] }
  elseif ($t -match '\n\s*TOTAL\s+(\d+)') { $pss = [int]$Matches[1] }
  [pscustomobject]@{ pssKb = $pss; rssKb = $rss }
}
function Gfx($p) {
  $t = (adb shell dumpsys gfxinfo $p) -join "`n"
  $g = { param($r) if ($t -match $r) { [double]$Matches[1] } else { $null } }
  [pscustomobject]@{
    frames = (& $g 'Total frames rendered:\s*(\d+)'); janky = (& $g 'Janky frames:\s*(\d+)')
    jankyPct = (& $g 'Janky frames:\s*\d+\s*\(([\d.]+)%\)')
    p50 = (& $g '50th percentile:\s*(\d+)ms'); p90 = (& $g '90th percentile:\s*(\d+)ms')
    p95 = (& $g '95th percentile:\s*(\d+)ms'); p99 = (& $g '99th percentile:\s*(\d+)ms') }
}
function Thermal { $t = (adb shell dumpsys thermalservice) -join "`n"
  $s = if ($t -match 'Thermal Status:\s*(\d+)') { [int]$Matches[1] } else { $null }
  $b = (adb shell dumpsys battery) -join "`n"
  $temp = if ($b -match 'temperature:\s*(\d+)') { [int]$Matches[1] / 10 } else { $null }
  $lvl = if ($b -match 'level:\s*(\d+)') { [int]$Matches[1] } else { $null }
  [pscustomobject]@{ thermalStatus = $s; batteryC = $temp; batteryPct = $lvl } }

$res = [ordered]@{
  device = (adb shell getprop ro.product.model).Trim(); android = (adb shell getprop ro.build.version.release).Trim()
  when = (Get-Date -Format s)
  brightness = (adb shell settings get system screen_brightness).Trim(); airplane = (adb shell settings get global airplane_mode_on).Trim()
  charging = ((adb shell dumpsys battery) | Select-String 'AC powered|USB powered|Wireless powered') -join '; '
  apps = [ordered]@{} }

foreach ($key in $Apps) {
  $pkg = $all[$key]; $r = [ordered]@{ package = $pkg }
  $act = (adb shell cmd package resolve-activity --brief $pkg | Select-Object -Last 1).Trim()
  $dump = (adb shell dumpsys package $pkg) -join "`n"
  $r.versionName = if ($dump -match 'versionName=(\S+)') { $Matches[1] } else { '' }
  $r.lastUpdate = if ($dump -match 'lastUpdateTime=([^\n]+)') { $Matches[1].Trim() } else { '' }
  $r.compile = (($dump -split "`n" | Select-String 'Dexopt state' -Context 0, 3 | ForEach-Object { $_.Context.PostContext }) -join ' ').Trim() -replace '\s+', ' '
  $paths = @(adb shell pm path $pkg | ForEach-Object { $_.Trim() -replace '^package:', '' })
  $r.apkBytes = @($paths | ForEach-Object { $l = (adb shell ls -l $_) -split '\s+'; [pscustomobject]@{ file = (Split-Path $_ -Leaf); bytes = [int64]$l[4] } })
  $r.apkTotalBytes = ($r.apkBytes | Measure-Object bytes -Sum).Sum

  StopAll; adb shell input keyevent KEYCODE_WAKEUP | Out-Null; adb shell input keyevent KEYCODE_HOME | Out-Null
  Write-Host "[$key] settle $SettleSec s"; Start-Sleep $SettleSec
  $r.thermalBefore = Thermal

  $cold = foreach ($i in 1..$Runs) { adb shell am force-stop $pkg | Out-Null; Start-Sleep 3; adb shell input keyevent KEYCODE_HOME | Out-Null; Start-Sleep 1; Launch $act }
  $r.cold = Stat ($cold | ForEach-Object Total); $r.coldWait = Stat ($cold | ForEach-Object Wait); $r.coldStates = @($cold | ForEach-Object State) -join ','
  Write-Host "[$key] cold median $($r.cold.median)"

  # warm: process alive in background
  adb shell am force-stop $pkg | Out-Null; Start-Sleep 2; Launch $act | Out-Null; Start-Sleep 5
  $warm = foreach ($i in 1..$Runs) { adb shell input keyevent KEYCODE_HOME | Out-Null; Start-Sleep 3; Launch $act }
  $r.warm = Stat ($warm | ForEach-Object Total); $r.warmStates = @($warm | ForEach-Object State) -join ','
  Write-Host "[$key] warm median $($r.warm.median)"

  # idle memory after a fresh start
  adb shell am force-stop $pkg | Out-Null; Start-Sleep 3; Launch $act | Out-Null
  Write-Host "[$key] idle $IdleSec s"; Start-Sleep $IdleSec
  $r.idleMem = Mem $pkg

  # scroll jank: each round = 3 swipes down the list then 3 back up (short lists, so alternate)
  adb shell dumpsys gfxinfo $pkg reset | Out-Null
  foreach ($i in 1..$SwipeRounds) {
    foreach ($k in 1..3) { adb shell input swipe 360 1250 360 450 250 | Out-Null; Start-Sleep -Milliseconds 400 }
    foreach ($k in 1..3) { adb shell input swipe 360 450 360 1250 250 | Out-Null; Start-Sleep -Milliseconds 400 } }
  Start-Sleep 1
  $r.gfx = Gfx $pkg
  $r.afterScrollMem = Mem $pkg
  $r.thermalAfter = Thermal
  Write-Host "[$key] frames $($r.gfx.frames) janky% $($r.gfx.jankyPct)"
  adb shell input keyevent KEYCODE_HOME | Out-Null; adb shell am force-stop $pkg | Out-Null
  $res.apps[$key] = $r
  $res | ConvertTo-Json -Depth 8 | Set-Content -Path $Out -Encoding ASCII   # saved after each app
}
StopAll
Write-Host "done -> $Out"
