<#
Checks a Subsonic-compatible server and installs the debug APK for manual testing.
The password is read from the environment variable DISCUS_TEST_PASS; it is never stored or printed.
Usage: $env:DISCUS_TEST_PASS = '...'; ./dev/test-server.ps1 -Url <server url> -User <user name> [-NoInstall]
#>
param(
    [Parameter(Mandatory = $true)][string]$Url,
    [Parameter(Mandatory = $true)][string]$User,
    [switch]$NoInstall
)

$ErrorActionPreference = 'Stop'
$pass = $env:DISCUS_TEST_PASS
if ([string]::IsNullOrEmpty($pass)) { Write-Host 'FAIL: set DISCUS_TEST_PASS first'; exit 1 }

# Token auth: t = md5(password + salt). One request only (Navidrome rate-limits logins).
$salt = -join ((48..57) + (97..122) | Get-Random -Count 12 | ForEach-Object { [char]$_ })
$md5 = [System.Security.Cryptography.MD5]::Create()
$token = ($md5.ComputeHash([Text.Encoding]::UTF8.GetBytes($pass + $salt)) | ForEach-Object { $_.ToString('x2') }) -join ''
$pass = $null

$base = $Url.TrimEnd('/')
$uri = "$base/rest/ping.view?u=$([uri]::EscapeDataString($User))&t=$token&s=$salt&v=1.16.1&c=discus-test&f=json"
try {
    $resp = Invoke-RestMethod -Uri $uri -TimeoutSec 15
    $status = $resp.'subsonic-response'.status
    if ($status -eq 'ok') { Write-Host "OK: ping succeeded ($base)" }
    else { Write-Host "FAIL: server answered status '$status'"; exit 1 }
} catch {
    # Type only: the exception text can contain the request URL, which holds the token.
    Write-Host "FAIL: could not reach the server ($($_.Exception.GetType().Name))"
    exit 1
}

if (-not $NoInstall) {
    $adb = (Get-Command adb -ErrorAction SilentlyContinue).Source
    if (-not $adb) { $adb = "$env:LOCALAPPDATA\Android\Sdk\platform-tools\adb.exe" }
    $apk = Get-ChildItem "$PSScriptRoot\..\ultrasonic\build\outputs\apk\debug\*.apk" -ErrorAction SilentlyContinue | Select-Object -First 1
    $devices = if (Test-Path $adb) { & $adb devices | Select-String "`tdevice$" } else { $null }
    if ($devices -and $apk) { & $adb install -r $apk.FullName }
    else { Write-Host 'Skipped install (no device, adb or debug APK; run ./gradlew assembleDebug)' }
}

Write-Host @'

Manual checklist (add the server in Discus with the same URL and user):
 [ ] Server album that also has files on the SD card: Local tracks join the list, no duplicates, badges say Server / Local
 [ ] Genres: open a genre, Local tracks of that genre are appended on the first page
 [ ] Starred: server stars show, plus tracks starred on the device
 [ ] Random: mix of Server and Local tracks, no repeats
 [ ] Settings > Mode: Simple/Complex switches while the player is open (cover and tint change in place)
 [ ] Play a track with no cover: notification shows the placeholder
'@
