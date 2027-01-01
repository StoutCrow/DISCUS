# Builds a copy with its install and undo scripts into one folder. Needs the .NET 10 Desktop Runtime to run.
# The default folder is where the installed app looks for updates, so running this is how an update is offered.
param(
    [string]$Out = (Join-Path $PSScriptRoot '..\..\..\..\DiscusDesktop-update'),
    [string]$Configuration = 'Release', # Debug only for testing the updater
    # The Get music add-on's source. It is built in whenever it is there, so an update never leaves it out by mistake. '' leaves it out.
    [string]$AddOn = (Join-Path $PSScriptRoot '..\..\..\..\DiscusDesktop-getmusic')
)
$ErrorActionPreference = 'Stop'
$root = Join-Path $PSScriptRoot '..\..'
# The build is named after its commit, so what is built has to be what is committed.
if (git -C $root status --porcelain) { throw 'Commit first: there are uncommitted changes.' }
$commit, $time = (git -C $root show -s --format=%H%n%cI HEAD)
if ($AddOn -and -not (Test-Path $AddOn)) {
    if ($PSBoundParameters.ContainsKey('AddOn')) { throw "No add-on found in $AddOn." }
    $AddOn = ''
}
if ($AddOn -and (git -C $AddOn status --porcelain)) { throw 'Commit first: the add-on has uncommitted changes.' }

# Build aside and swap in at the end, so the app never sees half a build.
$app = Join-Path $Out 'app'
$new = Join-Path $Out 'app.new'
if (Test-Path $new) { Remove-Item $new -Recurse -Force }
dotnet publish (Join-Path $root 'src\DiscusDesktop.App') -c $Configuration -o $new "-p:AppCommit=$commit"
if ($LASTEXITCODE -ne 0) { throw 'The build failed.' }
if ($AddOn) {
    dotnet publish (Join-Path $AddOn 'src') -c $Configuration -o (Join-Path $new 'addons') "-p:AppCommit=$commit" "-p:Disctop=$((Resolve-Path $root).Path)"
    if ($LASTEXITCODE -ne 0) { throw 'The add-on did not build.' }
}
$new = (Resolve-Path $new).Path
$files = @{}
foreach ($file in Get-ChildItem $new -Recurse -File) {
    $files[$file.FullName.Substring($new.Length + 1)] = (Get-FileHash $file.FullName).Hash
}
@{ Commit = $commit; CommitTime = $time; Files = $files } | ConvertTo-Json | Set-Content (Join-Path $new 'build.json') -Encoding utf8
if (Test-Path $app) { Remove-Item $app -Recurse -Force }
Rename-Item $new 'app'
Copy-Item (Join-Path $PSScriptRoot 'install.ps1'), (Join-Path $PSScriptRoot 'undo.ps1') $Out
# The Stream Deck plugin travels beside the app. Its install.ps1 restarts Stream Deck, so an app update never runs it.
$deck = Join-Path $Out 'streamdeck'
if (Test-Path $deck) { Remove-Item $deck -Recurse -Force }
Copy-Item (Join-Path $root 'streamdeck') $deck -Recurse -Exclude 'test.mjs'
"Build $($commit.Substring(0, 7)) is in $Out, $(if ($AddOn) { 'with' } else { 'without' }) Get music."
