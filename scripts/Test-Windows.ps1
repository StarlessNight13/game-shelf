# Shared local/CI regression entry point. Run with Windows PowerShell 5.1 or PowerShell 7.
[CmdletBinding()]
param([string]$DotnetPath = 'dotnet')
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if ([Environment]::OSVersion.Platform -ne 'Win32NT') { throw 'Run these WPF/native checks on Windows.' }
Push-Location (Join-Path $PSScriptRoot '..')
try {
    & $DotnetPath restore GameShelf.slnx
    if ($LASTEXITCODE -ne 0) { throw 'Solution restore failed.' }
    & $DotnetPath build GameShelf.slnx -c Release --no-restore
    if ($LASTEXITCODE -ne 0) { throw 'Release build failed.' }
    foreach ($suite in @('Core', 'Discovery', 'Artwork', 'Launching', 'App', 'Hosting', 'Settings')) {
        & $DotnetPath run --project "tests/GameShelf.$suite.SmokeTests" -c Release --no-build --no-restore
        if ($LASTEXITCODE -ne 0) { throw "$suite checks failed." }
    }
} finally { Pop-Location }
