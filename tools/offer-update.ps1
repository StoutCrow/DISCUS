# Builds Discus from the current commit and offers it to the phone: Syncthing carries the folder
# DiscusEdits there, and the app shows "Update ready". Nothing is installed.
param([string]$Shared = (Join-Path $env:USERPROFILE 'DiscusEdits'))
$ErrorActionPreference = 'Stop'
$root = Join-Path $PSScriptRoot '..'
# The app knows its age by its commit, so what is built has to be what is committed.
if (git -C $root status --porcelain) { throw 'Commit first: there are uncommitted changes.' }
if (-not (Test-Path $Shared)) { throw "There is no folder $Shared." }
$commit, $time = (git -C $root show -s --format=%h%n%ct HEAD)

Push-Location $root
try {
    .\gradlew.bat -q -Pperf :ultrasonic:assemblePerf
    if ($LASTEXITCODE -ne 0) { throw 'The build failed.' }
} finally { Pop-Location }
$apk = Join-Path $root 'ultrasonic\build\outputs\apk\perf\ultrasonic-perf.apk'

$folder = Join-Path $Shared 'app'
[void](New-Item -ItemType Directory -Force $folder)
$name = "discus-$commit.apk"
Copy-Item $apk (Join-Path $folder $name) -Force
$details = [ordered]@{
    file = $name
    builtAt = [long]$time
    size = (Get-Item $apk).Length
    sha256 = (Get-FileHash $apk -Algorithm SHA256).Hash.ToLower()
} | ConvertTo-Json
# Without a byte order mark, which the phone's reader would stumble over.
[IO.File]::WriteAllText((Join-Path $folder 'update.json'), $details)
Get-ChildItem $folder -Filter 'discus-*.apk' | Where-Object Name -ne $name | Remove-Item
"Discus $commit is ready for the phone in $folder."