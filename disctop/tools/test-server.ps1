<#
Manual check of the app against a real Subsonic/Navidrome server.
  $env:DISCUS_TEST_PASS = "..."      # read from the environment only; never pass or store it elsewhere
  .\tools\test-server.ps1 -Url https://host:port/base -User name
Pings once (Navidrome rate-limits logins: no retries), then starts the Debug app auto-connected.
The URL may include a base path such as /music; the client appends /rest/... to it.
#>
param(
    [Parameter(Mandatory)][string]$Url,
    [Parameter(Mandatory)][string]$User
)
$ErrorActionPreference = "Stop"
$pass = $env:DISCUS_TEST_PASS
if (-not $pass) { throw "Set DISCUS_TEST_PASS in the environment first." }

# Subsonic token auth: t = md5(password + salt)
$salt = [guid]::NewGuid().ToString("N").Substring(0, 12)
$md5 = [System.Security.Cryptography.MD5]::Create()
$token = ($md5.ComputeHash([Text.Encoding]::UTF8.GetBytes($pass + $salt)) | ForEach-Object { $_.ToString("x2") }) -join ""
$ping = "$($Url.TrimEnd('/'))/rest/ping.view?u=$([uri]::EscapeDataString($User))&t=$token&s=$salt&v=1.16.1&c=DiscusDesktop&f=json"
try {
    $r = Invoke-RestMethod -Uri $ping -TimeoutSec 15
} catch {
    throw "Ping failed: $($_.Exception.Message)"
}
if ($r.'subsonic-response'.status -ne "ok") { throw "Server answered: $($r.'subsonic-response'.error.message)" }
Write-Host "Ping OK."

Write-Host @"

Manual checklist (Debug build only; the hook does not exist in Release):
 [ ] Header shows host and user with Sign out; the window stays responsive
 [ ] Songs tab: first page arrives quickly; More loads the next page 
 [ ] Albums and Artists tabs: lists appear; pick one, its tracks load
 [ ] Genres tab: list appears; pick one, tracks load; More loads the next page
 [ ] Random tab: 25 tracks; New random list changes them
 [ ] Search tab (Ctrl+F), type a word: results arrive after a short pause, More works
 [ ] Starred tab: your server stars appear; Star/Unstar on a server track changes it on the server
 [ ] Add music folder: local tracks follow the server tracks in each list, no duplicates of server tracks
 [ ] Star a local track (Star), restart, it is still starred and listed under Starred
 [ ] Play a server track and a local track; seek, next, previous; Space, Ctrl+Left/Right, media keys, Windows media overlay
 [ ] Stop the server or network, search again: a message shows and local music still works
 [ ] Simple <-> Complex switch applies live
"@

$env:DISCUS_AUTOCONNECT = "1"
$env:DISCUS_TEST_URL = $Url
$env:DISCUS_TEST_USER = $User
dotnet run --project (Join-Path $PSScriptRoot "..\src\DiscusDesktop.App") -c Debug
