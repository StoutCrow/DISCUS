<#
Throwaway Navidrome for the tests in NavidromeTests.cs: two servers (A on 45331, B on 45332), this PC only,
generated silent music, test login admin / discus-test. Nothing is installed or set to start with Windows.
  .\tools\navidrome-test.ps1 start    # makes the music on first run, waits for the scan
  .\tools\navidrome-test.ps1 stop     # stops only what start launched; not while another session is testing
  .\tools\navidrome-test.ps1 reset    # stop, then delete music, databases and logs (keeps bin)
Needs ffmpeg, and navidrome.exe 0.65.0 (the official windows_amd64 zip) unpacked in <Root>\bin.
#>
param(
    [Parameter(Mandatory)][ValidateSet("start", "stop", "reset")][string]$Action,
    [string]$Root = $(if ($env:DISCUS_NAVIDROME_ROOT) { $env:DISCUS_NAVIDROME_ROOT } else { "$env:USERPROFILE\Documents\Apps\Dev\navidrome-test" })
)
$ErrorActionPreference = "Stop"
$exe = Join-Path $Root "bin\navidrome.exe"
$pidFile = Join-Path $Root "pids.txt"
$servers = @(@{ Name = "a"; Port = 45331; Songs = 136 }, @{ Name = "b"; Port = 45332; Songs = 71 })
$password = "discus-test"

function Stop-TestServers {
    if (-not (Test-Path $pidFile)) { return }
    foreach ($id in Get-Content $pidFile) {
        $p = Get-Process -Id $id -ErrorAction SilentlyContinue
        # a PID can be reused after a reboot: only ever stop our own exe
        if ($p -and $p.Path -eq $exe) { Stop-Process -Id $id -Force; $p.WaitForExit(10000) | Out-Null }
    }
    Remove-Item $pidFile
}

function New-Song($folder, $file, $tags, $lrc) {
    $dir = Join-Path $folder (Split-Path $file)
    New-Item -ItemType Directory -Force $dir | Out-Null
    $path = Join-Path $folder $file
    $meta = foreach ($k in $tags.Keys) { "-metadata"; "$k=$($tags[$k])" }
    & ffmpeg -nostdin -loglevel error -f lavfi -i anullsrc=r=8000:cl=mono -t 2 @meta -y $path
    if ($LASTEXITCODE -ne 0) { throw "ffmpeg failed for $file" }
    if ($lrc) { [IO.File]::WriteAllText([IO.Path]::ChangeExtension($path, "lrc"), $lrc) }
}

# The same songs for the same numbers on both servers; B holds a subset, so its ids come out different.
function New-Music($folder, $server) {
    # non-ASCII is built from char codes: Windows PowerShell reads a script without a BOM as ANSI
    $e = [char]0xE9
    $lrc = "[00:00.00]First line`n[00:01.00]Second line`n"
    $named = @(
        @{ f = "Edge/01.flac"; t = @{ title = "Caf$e del Mar"; artist = "Beyonc$e Test"; album = "Edge Cases"; genre = "Jazz"; track = "1" }; lrc = $lrc }
        @{ f = "Edge/02.flac"; t = @{ title = "Don't Stop (Live) [2011]"; artist = "The Apostrophe's"; album = "Edge Cases"; genre = "Jazz"; track = "2" } }
        @{ f = "Edge/03.flac"; t = @{ title = "Duet feat. Someone"; artist = "Alpha & Beta"; album = "Edge Cases"; genre = "Jazz"; track = "3" } }
        @{ f = "Edge/04.flac"; t = @{ title = "Twice Told"; artist = "Echo"; album = "Edge Cases"; genre = "Jazz"; track = "4" } }
        @{ f = "Edge/05.flac"; t = @{ title = "Identified"; artist = "Echo"; album = "Edge Cases"; genre = "Jazz"; track = "5"
                MUSICBRAINZ_TRACKID = "11111111-2222-3333-4444-555555555555"; ISRC = "GBAAA0000001" } }
        @{ f = "Again/01.flac"; t = @{ title = "Twice Told"; artist = "Echo"; album = "Second Telling"; genre = "Jazz"; track = "1" } }
    )
    foreach ($s in $named) { New-Song $folder $s.f $s.t $s.lrc }
    & ffmpeg -nostdin -loglevel error -f lavfi -i color=c=teal:s=64x64 -frames:v 1 -y (Join-Path $folder "Edge\cover.png")
    $numbers = if ($server -eq "a") { 1..130 } else { 1..130 | Where-Object { $_ % 2 -eq 0 } }
    foreach ($n in $numbers) {
        $album = [int][math]::Ceiling($n / 10)
        New-Song $folder ("Bulk/{0:D2}/{1:D3}.flac" -f $album, $n) @{
            title = "Song {0:D3}" -f $n; artist = "Artist $($album % 3)"; album = "Album {0:D2}" -f $album
            genre = "Rock"; track = "$n"
        }
    }
    if ($server -eq "a") {
        $smart = '{"name":"Smart Jazz","all":[{"is":{"genre":"Jazz"}}],"sort":"title"}'
        [IO.File]::WriteAllText((Join-Path $folder "Smart Jazz.nsp"), $smart)
    }
}

function Get-Api($port, $call) {
    $u = "http://127.0.0.1:$port/rest/$call.view?u=admin&p=$password&v=1.16.1&c=setup&f=json"
    (Invoke-RestMethod $u -TimeoutSec 10).'subsonic-response'
}

if ($Action -ne "start") {
    Stop-TestServers
    if ($Action -eq "reset") {
        foreach ($s in $servers) {
            $dir = Join-Path $Root $s.Name
            # Windows can hold a folder for a moment after the server exits (indexer, antivirus)
            for ($try = 1; Test-Path $dir; $try++) {
                try { Remove-Item -Recurse -Force $dir } catch { if ($try -ge 10) { throw }; Start-Sleep -Milliseconds 500 }
            }
        }
    }
    Write-Host "Done: $Action."
    return
}

if (-not (Test-Path $exe)) { throw "Put navidrome.exe 0.65.0 in $Root\bin (github.com/navidrome/navidrome/releases/tag/v0.65.0)." }
# another session may be testing against these right now: leave healthy servers alone
$up = foreach ($s in $servers) {
    try { if ((Get-Api $s.Port "getScanStatus").scanStatus.count -eq $s.Songs) { $s.Name } } catch { }
}
if (@($up).Count -eq $servers.Count) { Write-Host "Both test servers are already running."; return }
Stop-TestServers
foreach ($s in $servers) {
    if (Get-NetTCPConnection -State Listen -LocalPort $s.Port -ErrorAction SilentlyContinue) { throw "Port $($s.Port) is in use by something else." }
}

foreach ($s in $servers) {
    $dir = Join-Path $Root $s.Name
    $music = Join-Path $dir "music"
    if (-not (Test-Path (Join-Path $dir "music.done"))) {
        Write-Host "Making music for server $($s.Name)..."
        New-Item -ItemType Directory -Force $music | Out-Null
        New-Music $music $s.Name
        New-Item -ItemType File (Join-Path $dir "music.done") | Out-Null
    }
    $env:ND_ADDRESS = "127.0.0.1"
    $env:ND_PORT = "$($s.Port)"
    $env:ND_MUSICFOLDER = $music
    $env:ND_DATAFOLDER = Join-Path $dir "data"
    $env:ND_ENABLEINSIGHTSCOLLECTOR = "false"
    $env:ND_ENABLEEXTERNALSERVICES = "false"
    $env:ND_AUTHREQUESTLIMIT = "0"
    $p = Start-Process $exe -WindowStyle Hidden -PassThru -WorkingDirectory $dir `
        -RedirectStandardOutput (Join-Path $dir "server.log") -RedirectStandardError (Join-Path $dir "server.err.log")
    Add-Content $pidFile $p.Id
}

foreach ($s in $servers) {
    $deadline = (Get-Date).AddSeconds(60)
    while (-not (Get-NetTCPConnection -State Listen -LocalPort $s.Port -ErrorAction SilentlyContinue)) {
        if ((Get-Date) -gt $deadline) { throw "Server $($s.Name) did not start. See $Root\$($s.Name)\server.log" }
        Start-Sleep -Milliseconds 300
    }
    # first run only: make the test account
    try {
        Invoke-RestMethod "http://127.0.0.1:$($s.Port)/auth/createAdmin" -Method Post -ContentType "application/json" `
            -Body (@{ username = "admin"; password = $password } | ConvertTo-Json) | Out-Null
    } catch {
        if ($_.Exception.Response.StatusCode.value__ -ne 403) { throw }
    }
    Get-Api $s.Port "startScan" | Out-Null
    while ($true) {
        $st = (Get-Api $s.Port "getScanStatus").scanStatus
        if (-not $st.scanning -and $st.count -eq $s.Songs) { break }
        if ((Get-Date) -gt $deadline) { throw "Server $($s.Name) scanned $($st.count) songs, expected $($s.Songs). See its server.log." }
        Start-Sleep -Milliseconds 500
    }
    Write-Host "Server $($s.Name): http://127.0.0.1:$($s.Port)  admin / $password  $($s.Songs) songs"
}
