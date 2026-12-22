# Signal a running Start-App.ps1 instance to rebuild and restart once.
# Call this only when edits are finished; Start-App polls the signal file in its
# idle loop, consumes (deletes) it, and rebuilds like pressing R in its console.
# Compatible with Windows PowerShell 5.1 and PowerShell 7.
[CmdletBinding()]
param(
    [string]$SignalPath
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

if ($SignalPath) {
    $SignalPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($SignalPath)
} else {
    $projectRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
    $SignalPath = Join-Path $projectRoot 'artifacts\rebuild.request'
}

$signalDirectory = Split-Path -Parent $SignalPath
if ($signalDirectory -and !(Test-Path -LiteralPath $signalDirectory -PathType Container)) {
    New-Item -ItemType Directory -Path $signalDirectory -Force | Out-Null
}

# Write via a temporary file so Start-App never observes a partial signal.
$temporaryPath = $SignalPath + '.' + [Guid]::NewGuid().ToString('N') + '.tmp'
[IO.File]::WriteAllText($temporaryPath, (Get-Date).ToString('o'))
Move-Item -LiteralPath $temporaryPath -Destination $SignalPath -Force

Write-Host "Rebuild requested: $SignalPath (Start-App will rebuild when it sees this)."
