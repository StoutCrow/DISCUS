# Undoes install.ps1: puts the previous version back, or, if there was none, removes the app and its shortcuts.
# Settings in %APPDATA%\DiscusDesktop are left alone.
param(
    [string]$Target = (Join-Path $env:LOCALAPPDATA 'Programs\DiscusDesktop'),
    [string[]]$ShortcutFolders = @([Environment]::GetFolderPath('Desktop'), [Environment]::GetFolderPath('Programs'))
)
$ErrorActionPreference = 'Stop'
if (-not (Test-Path $Target)) { throw "Nothing is installed in $Target." }
$running = Get-Process DiscusDesktop.App -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith($Target + '\', 'OrdinalIgnoreCase') }
if ($running) { throw 'Disctop is open. Close it and run this again.' }

$previous = "$Target.previous"
if (-not (Test-Path (Join-Path $Target 'installed-by-discus.txt'))) { throw "$Target was not made by the installer, so it is left alone." }
if (Test-Path $previous) {
    # moved aside first and removed last, so a failure never leaves no app at all
    $old = "$Target.old"
    if (Test-Path $old) { Remove-Item $old -Recurse -Force }
    # plain renames, which move all or nothing (Move-Item splits a folder when a file in it is locked)
    [IO.Directory]::Move($Target, $old)
    try { [IO.Directory]::Move($previous, $Target) }
    catch {
        [IO.Directory]::Move($old, $Target)
        throw
    }
    Remove-Item $old -Recurse -Force -ErrorAction SilentlyContinue
    "The previous version is back in $Target."
    return
}
Remove-Item $Target -Recurse -Force
$shell = New-Object -ComObject WScript.Shell
foreach ($folder in $ShortcutFolders) {
    foreach ($path in (Join-Path $folder 'Disctop.lnk'), (Join-Path $folder 'Discus Desktop.lnk')) {
        # only a shortcut that points at what was just removed
        if ((Test-Path $path) -and $shell.CreateShortcut($path).TargetPath.StartsWith($Target + '\', 'OrdinalIgnoreCase')) { Remove-Item $path }
    }
}
"Removed Disctop."