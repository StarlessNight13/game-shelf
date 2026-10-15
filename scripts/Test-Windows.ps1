# Shared local/CI regression entry point. Run with Windows PowerShell 5.1 or PowerShell 7.
[CmdletBinding()]
param([string]$DotnetPath = 'dotnet', [ValidateRange(0,32)][int]$MonitorIndex = 0, [switch]$Background)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if ([Environment]::OSVersion.Platform -ne 'Win32NT') { throw 'Run these WPF/native checks on Windows.' }
if (!$Background -and $MonitorIndex -ne 0) { throw 'Monitor selection currently applies to -Background checks; interactive suites require an uninterrupted desktop.' }
if ($Background -and $MonitorIndex -eq 0) { throw 'Select a secondary monitor with -MonitorIndex for background checks.' }
Push-Location (Join-Path $PSScriptRoot '..')
try {
    & $DotnetPath restore GameShelf.slnx
    if ($LASTEXITCODE -ne 0) { throw 'Solution restore failed.' }
    & $DotnetPath build GameShelf.slnx -c Release --no-restore
    if ($LASTEXITCODE -ne 0) { throw 'Release build failed.' }
    foreach ($suite in @('Core', 'Discovery', 'Artwork', 'Launching', 'App', 'Hosting', 'Settings')) {
        $arguments = @()
        if ($Background -and $suite -in @('Artwork','App','Hosting','Settings')) { $arguments = @('--background','--monitor',"$MonitorIndex") }
        & $DotnetPath run --project "tests/GameShelf.$suite.SmokeTests" -c Release --no-build --no-restore -- @arguments
        if ($LASTEXITCODE -ne 0) { throw "$suite checks failed." }
    }
    if ($Background) { Write-Output 'Background suites passed; skipped physical input/focus/dialog/drag acceptance remains pending.' }
} finally { Pop-Location }
