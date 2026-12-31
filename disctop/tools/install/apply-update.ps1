# Run by Disctop itself: waits for it to close, installs the new build (or puts the previous one back), then opens it again.
param(
    [Parameter(Mandatory)][int]$WaitFor,
    [Parameter(Mandatory)][ValidateSet('Update', 'Back')][string]$Action,
    [Parameter(Mandatory)][string]$Target,
    [Parameter(Mandatory)][string]$Source,
    [Parameter(Mandatory)][string]$ErrorFile,
    [string]$ShortcutFolder
)
$ErrorActionPreference = 'Stop'
Remove-Item -LiteralPath $ErrorFile -ErrorAction SilentlyContinue
try {
    $old = Get-Process -Id $WaitFor -ErrorAction SilentlyContinue
    if ($old -and -not $old.WaitForExit(60000)) { throw 'Disctop did not close, so nothing was changed.' }
    $where = @{ Target = $Target }
    if ($ShortcutFolder) { $where.ShortcutFolders = @($ShortcutFolder) }
    if ($Action -eq 'Update') { & (Join-Path $Source 'install.ps1') -Source $Source @where | Out-Null }
    else { & (Join-Path $PSScriptRoot 'undo.ps1') @where | Out-Null }
}
catch {
    Set-Content -LiteralPath $ErrorFile -Value $_.Exception.Message -Encoding utf8
    if (-not (Test-Path $Target) -and (Test-Path "$Target.previous")) { [IO.Directory]::Move("$Target.previous", $Target) }
}
$exe = Join-Path $Target 'DiscusDesktop.App.exe'
$open = Get-Process DiscusDesktop.App -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe }
if (-not $open -and (Test-Path $exe)) { Start-Process $exe -WorkingDirectory $Target }
