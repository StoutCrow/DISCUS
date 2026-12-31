# Copies the build beside this script into place and adds Desktop and Start menu shortcuts.
# The version it replaces is kept next to it; undo.ps1 puts that back. Settings are not touched.
param(
    [string]$Target = (Join-Path $env:LOCALAPPDATA 'Programs\DiscusDesktop'),
    [string]$Source = (Join-Path $PSScriptRoot 'app'),
    [string[]]$ShortcutFolders = @([Environment]::GetFolderPath('Desktop'), [Environment]::GetFolderPath('Programs'))
)
$ErrorActionPreference = 'Stop'
$exeName = 'DiscusDesktop.App.exe'
if (-not (Test-Path (Join-Path $source $exeName))) { throw "No build found in $source." }
$running = Get-Process DiscusDesktop.App -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith($Target + '\', 'OrdinalIgnoreCase') }
if ($running) { throw 'The installed Disctop is open. Close it and run this again.' }

# Copy first, so a failed copy leaves the installed version as it was.
$new = "$Target.new"
$previous = "$Target.previous"
# Only folders this script made (they hold the marker file) are ever replaced or removed.
$marker = 'installed-by-discus.txt'
foreach ($folder in $Target, $previous, $new) {
    if ((Test-Path $folder) -and -not (Test-Path (Join-Path $folder $marker))) {
        throw "$folder exists and was not made by this installer. Move it away and run this again."
    }
}
if (Test-Path $new) { Remove-Item $new -Recurse -Force }
New-Item -ItemType Directory -Force (Split-Path $Target) | Out-Null
New-Item -ItemType Directory $new | Out-Null
Set-Content (Join-Path $new $marker) 'Made by the Disctop install script.'
Copy-Item (Join-Path $source '*') $new -Recurse
# where the app looks for its next update
Set-Content (Join-Path $new 'update-folder.txt') (Split-Path $Source -Parent) -Encoding utf8
if (Test-Path $Target) {
    # Running the same build again must not replace the kept version with a copy of this one.
    $different = Get-ChildItem $source -Recurse -File | Where-Object {
        $installed = Join-Path $Target $_.FullName.Substring($source.Length + 1)
        -not (Test-Path $installed) -or (Get-FileHash $installed).Hash -ne (Get-FileHash $_.FullName).Hash
    }
    if ($different) {
        # Plain renames, which move all or nothing. Move-Item splits a folder when one file in it is locked.
        $gone = "$previous.gone"
        if (Test-Path $gone) { Remove-Item $gone -Recurse -Force }
        if (Test-Path $previous) { [IO.Directory]::Move($previous, $gone) }
        try { [IO.Directory]::Move($Target, $previous) }
        catch {
            if (Test-Path $gone) { [IO.Directory]::Move($gone, $previous) } # keep the way back
            throw
        }
        if (Test-Path $gone) { Remove-Item $gone -Recurse -Force -ErrorAction SilentlyContinue }
    }
    else {
        Remove-Item $Target -Recurse -Force
    }
}
[IO.Directory]::Move($new, $Target)

$shell = New-Object -ComObject WScript.Shell
foreach ($folder in $ShortcutFolders) {
    $path = Join-Path $folder 'Disctop.lnk'
    # The app was called Discus Desktop before: its shortcut takes the new name, with the icon it had.
    $before = Join-Path $folder 'Discus Desktop.lnk'
    if ((Test-Path $before) -and $shell.CreateShortcut($before).TargetPath.StartsWith($Target + '\', 'OrdinalIgnoreCase')) {
        if (-not (Test-Path $path)) { Move-Item $before $path }
        elseif ($shell.CreateShortcut($path).TargetPath.StartsWith($Target + '\', 'OrdinalIgnoreCase')) { Remove-Item $before }
    }
    $link = $shell.CreateShortcut($path)
    if ((Test-Path $path) -and -not $link.TargetPath.StartsWith($Target + '\', 'OrdinalIgnoreCase')) {
        Write-Warning "$path points somewhere else and was left alone."
        continue
    }
    $link.TargetPath = Join-Path $Target $exeName
    $link.WorkingDirectory = $Target
    $link.Save()
}
"Installed in $Target."
if (Test-Path $previous) { "The version before it is in $previous. undo.ps1 puts it back." }