# Copies the Disctop plugin into Stream Deck, then restarts Stream Deck so it is picked up.
# It adds no keys and changes no profile: drag the Disctop actions onto keys yourself.
# To remove it: delete the folder it names, or right-click an action in Stream Deck and uninstall the plugin.
$ErrorActionPreference = 'Stop'
$name = 'com.olipheus.discus.sdPlugin'
$plugins = Join-Path $env:APPDATA 'Elgato\StreamDeck\Plugins'
if (-not (Test-Path $plugins)) { throw "Stream Deck's plugin folder was not found: $plugins" }
$target = Join-Path $plugins $name

$running = Get-Process StreamDeck -ErrorAction SilentlyContinue
$exe = if ($running) { $running[0].Path } else { Join-Path $env:ProgramFiles 'Elgato\StreamDeck\StreamDeck.exe' }
if ($running) { $running | Stop-Process -Force; $running | Wait-Process -Timeout 15 }
if (Test-Path $target) { Remove-Item -Recurse -Force $target }
Copy-Item -Recurse (Join-Path $PSScriptRoot $name) $target
if (Test-Path $exe) { Start-Process $exe }
Write-Host "Installed to $target"
