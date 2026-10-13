# Owned synthetic images only. No API keys, network requests or user artwork/cache modifications.
[CmdletBinding()]
param([string]$OutputDirectory, [switch]$IsolateDesktop, [switch]$CheckUpdates)
$ErrorActionPreference = 'Stop'
if (!$OutputDirectory) { $OutputDirectory = Join-Path $PSScriptRoot '..\artifacts\phase-04' }
$fixtureRoot = Join-Path ([IO.Path]::GetTempPath()) ('GameShelf-artwork-capture-' + [Guid]::NewGuid().ToString('N'))
try {
    New-Item -ItemType Directory -Path $fixtureRoot | Out-Null
    $fixtureTool = Join-Path $PSScriptRoot '..\tests\GameShelf.Artwork.SmokeTests\bin\Release\net10.0-windows\GameShelf.Artwork.SmokeTests.exe'
    & $fixtureTool --prepare-capture $fixtureRoot
    if ($LASTEXITCODE -ne 0) { throw 'Could not prepare artwork cache fixtures.' }
    $arguments = '--artwork-cache "' + $fixtureRoot + '"'
    & (Join-Path $PSScriptRoot 'Capture-Preview.ps1') -ApplicationArguments $arguments -OutputDirectory $OutputDirectory -Prefix 'cached' -CheckInteraction -CheckArtwork -CheckArtworkUpdates:$CheckUpdates -IsolateDesktop:$IsolateDesktop
} finally {
    if (Test-Path $fixtureRoot) { Remove-Item $fixtureRoot -Recurse -Force }
}
