# Missing synthetic game only. This helper never dispatches an installed user game.
[CmdletBinding()]
param([string]$OutputDirectory, [switch]$IsolateDesktop)
$ErrorActionPreference = 'Stop'
if (!$OutputDirectory) { $OutputDirectory = Join-Path $PSScriptRoot '..\artifacts\phase-05' }
$fixtureRoot = Join-Path ([IO.Path]::GetTempPath()) ('GameShelf-launch-capture-' + [Guid]::NewGuid().ToString('N'))
try {
    $steam = Join-Path $fixtureRoot 'Steam'
    $steamapps = Join-Path $steam 'steamapps'
    $epic = Join-Path $fixtureRoot 'Epic'
    New-Item -ItemType Directory -Force -Path $steamapps,$epic | Out-Null
    [IO.File]::WriteAllText((Join-Path $steamapps 'appmanifest_101.acf'), '"AppState" { "appid" "101" "name" "AAA MISSING LAUNCH FIXTURE" "StateFlags" "4" "installdir" "Absent" }')
    $arguments = '--installed --steam-root "' + $steam + '" --epic-manifests "' + $epic + '"'
    & (Join-Path $PSScriptRoot 'Capture-Preview.ps1') -ApplicationArguments $arguments -OutputDirectory $OutputDirectory -Prefix 'missing' -CheckInvocation Missing -IsolateDesktop:$IsolateDesktop
} finally {
    if (Test-Path $fixtureRoot) { Remove-Item $fixtureRoot -Recurse -Force }
}
