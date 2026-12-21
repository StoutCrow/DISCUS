<#
Discus scroll jank + memory trials on the Songs and Albums lists, per UI mode.
Per trial: force-stop, launch, open the tab, 30 s settle, meminfo, gfxinfo reset, 8 swipe rounds
(3 down + 3 up), gfxinfo, meminfo. After the 5 trials: 5 batches of 3 more rounds with meminfo
after each batch (plateau check). Mode must be set by hand first (Settings > Mode).
  powershell -File dev\bench-jank-mem.ps1 -Mode simple -List songs -Out r.json
#>
param([string]$Serial = 'R95NA04LF1Z', [ValidateSet('simple', 'complex')][string]$Mode, [ValidateSet('songs', 'albums')][string]$List,
  [string]$Out, [int]$Trials = 5, [int]$Settle = 30)
$adbExe = Join-Path $env:LOCALAPPDATA 'Android\Sdk\platform-tools\adb.exe'
function adb { & $adbExe -s $Serial @args }
$pkg = 'org.moire.discus.debug'; $act = "$pkg/org.moire.ultrasonic.activity.NavigationActivity"
$tabX = @{ songs = 60; albums = 195 }[$List]
function Mem { $t = (adb shell dumpsys meminfo $pkg) -join "`n"
  $o = [ordered]@{}
  if ($t -match 'TOTAL PSS:\s*(\d+)\s+TOTAL RSS:\s*(\d+)') { $o.pss = [int]$Matches[1]; $o.rss = [int]$Matches[2] }
  foreach ($k in 'Java Heap', 'Native Heap', 'Code', 'Stack', 'Graphics', 'Private Other', 'System') {
    if ($t -match "(?m)^\s*$k\s*:?\s+(\d+)") { $o[$k] = [int]$Matches[1] } }
  [pscustomobject]$o }
function Gfx { $t = (adb shell dumpsys gfxinfo $pkg) -join "`n"; $g = { param($r) if ($t -match $r) { [double]$Matches[1] } else { $null } }
  [pscustomobject]@{ frames = (& $g 'Total frames rendered:\s*(\d+)'); jankyPct = (& $g 'Janky frames:\s*\d+\s*\(([\d.]+)%\)')
    p50 = (& $g '50th percentile:\s*(\d+)ms'); p90 = (& $g '90th percentile:\s*(\d+)ms'); p99 = (& $g '99th percentile:\s*(\d+)ms') } }
function Rounds($n) { foreach ($i in 1..$n) {
    foreach ($k in 1..3) { adb shell input swipe 360 1250 360 450 250 | Out-Null; Start-Sleep -Milliseconds 400 }
    foreach ($k in 1..3) { adb shell input swipe 360 450 360 1250 250 | Out-Null; Start-Sleep -Milliseconds 400 } } }
adb shell input keyevent KEYCODE_WAKEUP | Out-Null
$res = [ordered]@{ mode = $Mode; list = $List; trials = @() }
foreach ($t in 1..$Trials) {
  adb shell am force-stop $pkg | Out-Null; Start-Sleep 2
  adb shell am start -W -n $act | Out-Null; Start-Sleep 3
  adb shell input tap $tabX 1400 | Out-Null
  Start-Sleep $Settle
  $m0 = Mem; adb shell dumpsys gfxinfo $pkg reset | Out-Null
  Rounds 8; Start-Sleep 1
  $g = Gfx; $m1 = Mem
  $res.trials += [pscustomobject]@{ trial = $t; gfx = $g; memBefore = $m0; memAfter = $m1 }
  Write-Host "[$Mode/$List] trial $t janky $($g.jankyPct)% p50 $($g.p50) frames $($g.frames) pss $($m0.pss)->$($m1.pss)"
}
$plateau = @(); foreach ($b in 1..5) { Rounds 3; Start-Sleep 1; $m = Mem; $plateau += $m.pss; Write-Host "plateau batch $b pss $($m.pss)" }
$res.plateauPss = $plateau
$res.meminfoFull = (adb shell dumpsys meminfo $pkg) -join "`n"
adb shell am force-stop $pkg | Out-Null
$res | ConvertTo-Json -Depth 8 | Set-Content -Path $Out -Encoding ASCII
