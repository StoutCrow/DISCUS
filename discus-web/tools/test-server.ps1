# Own throwaway Navidrome for this app: port 45340, under /music like the real one, this PC only.
# Test login admin / discus-test. Uses navidrome.exe from Dev\navidrome-test\bin; needs ffmpeg.
#   .\tools\test-server.ps1 start|stop
param([Parameter(Mandatory)][ValidateSet("start", "stop")][string]$Action, [int]$Port = 45340)
$ErrorActionPreference = "Stop"
$exe = "$env:USERPROFILE\Documents\Apps\Dev\navidrome-test\bin\navidrome.exe"
$root = Join-Path (Split-Path $PSScriptRoot) ".testdata"
$pidFile = Join-Path $root "pid.txt"

if ($Action -eq "stop") {
    if (Test-Path $pidFile) {
        $p = Get-Process -Id (Get-Content $pidFile) -ErrorAction SilentlyContinue
        if ($p -and $p.Path -eq $exe) { Stop-Process -Id $p.Id -Force }
        Remove-Item $pidFile
    }
    return
}

$music = Join-Path $root "music"
if (-not (Test-Path (Join-Path $root "music.done"))) {
    function New-Song($file, $seconds, $hz, $tags, $lrc) {
        $path = Join-Path $music $file
        New-Item -ItemType Directory -Force (Split-Path $path) | Out-Null
        $meta = foreach ($k in $tags.Keys) { "-metadata"; "$k=$($tags[$k])" }
        & ffmpeg -nostdin -loglevel error -f lavfi -i "sine=frequency=${hz}:duration=$seconds" -af volume=0.15 @meta -y $path
        if ($LASTEXITCODE -ne 0) { throw "ffmpeg failed for $file" }
        if ($lrc) { [IO.File]::WriteAllText([IO.Path]::ChangeExtension($path, "lrc"), $lrc) }
    }
    $words = "[00:01.00]<00:01.00>Word <00:02.00>by <00:03.00>word <00:04.00>line <00:05.00>`n[00:06.00]<00:06.00>Second <00:07.50>line <00:09.00>here <00:10.00>`n[00:20.00]Third line without words`n"
    $plain = "[00:00.50]First line`n[00:04.00]Second line`n[00:08.00]Third line`n"
    New-Song "Tones/01.flac" 40 330 @{ title = "Word Times"; artist = "Sine Trio"; album = "Tones"; track = "1"; genre = "Test" } $words
    New-Song "Tones/02.mp3" 25 392 @{ title = "Plain Lines"; artist = "Sine Trio"; album = "Tones"; track = "2"; genre = "Test" } $plain
    New-Song "Tones/03.opus" 30 440 @{ title = "Opus Song"; artist = "Sine Trio"; album = "Tones"; track = "3"; genre = "Test" }
    New-Song "Tones/04.m4a" 20 494 @{ title = "A very long title that keeps going well past the width of any phone screen (Remastered Live Version)"; artist = "Sine Trio"; album = "Tones"; track = "4"; genre = "Test" }
    & ffmpeg -nostdin -loglevel error -f lavfi -i "color=c=0x2f6f6a:s=300x300" -frames:v 1 -y (Join-Path $music "Tones/cover.png")
    foreach ($a in 1..40) {
        New-Song ("Bulk/{0:D2}/1.mp3" -f $a) 3 (200 + $a * 10) @{ title = "Filler $a"; artist = "Artist $($a % 5)"; album = "Album {0:D2}" -f $a; track = "1" }
    }
    New-Item -ItemType File (Join-Path $root "music.done") | Out-Null
}

$env:ND_ADDRESS = "127.0.0.1"; $env:ND_PORT = "$Port"; $env:ND_BASEURL = "/music"
$env:ND_MUSICFOLDER = $music; $env:ND_DATAFOLDER = Join-Path $root "data"
$env:ND_ENABLEINSIGHTSCOLLECTOR = "false"; $env:ND_ENABLEEXTERNALSERVICES = "false"; $env:ND_AUTHREQUESTLIMIT = "0"
$p = Start-Process $exe -WindowStyle Hidden -PassThru -WorkingDirectory $root `
    -RedirectStandardOutput (Join-Path $root "server.log") -RedirectStandardError (Join-Path $root "server.err.log")
Set-Content $pidFile $p.Id
foreach ($i in 1..100) { try { Invoke-RestMethod http://127.0.0.1:$Port/music/ping | Out-Null; break } catch { Start-Sleep -Milliseconds 300 } }
try {
    Invoke-RestMethod http://127.0.0.1:$Port/music/auth/createAdmin -Method Post -ContentType "application/json" -Body '{"username":"admin","password":"discus-test"}' | Out-Null
} catch { if ($_.Exception.Response.StatusCode.value__ -ne 403) { throw } }
Write-Host "http://127.0.0.1:$Port/music  admin / discus-test"
