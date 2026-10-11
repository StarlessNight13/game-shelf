# Rebuild the current source and keep the console open until the app exits.
# Compatible with Windows PowerShell 5.1 and PowerShell 7.
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug',
    [string]$DotnetPath = 'dotnet',
    [switch]$Desktop,
    [switch]$Preview,
    [switch]$Installed,
    [switch]$Demo,
    [string]$DataDirectory,
    [string]$SampleArtwork
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

try {
    if ([Environment]::OSVersion.Platform -ne 'Win32NT') {
        throw 'Game Shelf requires Windows 10/11. Run Start-App.cmd on Windows.'
    }
    if ($Installed -and $Demo) { throw 'Choose either -Installed or -Demo.' }
    if ($Desktop -and $Preview) { throw 'Choose either -Desktop or -Preview.' }

    # Reuse the user-local SDK used by the existing development/check helpers.
    if (!$PSBoundParameters.ContainsKey('DotnetPath')) {
        $localSdk = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'GameShelf\dotnet-sdk\dotnet.exe'
        if (Test-Path -LiteralPath $localSdk -PathType Leaf) { $DotnetPath = $localSdk }
    }
    $dotnetCommand = Get-Command $DotnetPath -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($null -eq $dotnetCommand) {
        throw 'Install the .NET 10 SDK, or pass -DotnetPath with the full path to dotnet.exe.'
    }
    $sdkVersions = @(& $dotnetCommand.Source --list-sdks)
    if ($LASTEXITCODE -ne 0 -or !($sdkVersions -match '^10\.')) {
        throw 'The .NET 10 SDK is required (the runtime alone is insufficient). Install it, or select it with -DotnetPath.'
    }

    $appArguments = @('--desktop')
    if ($Preview) { $appArguments = @('--preview') }
    if ($Installed) { $appArguments += '--installed' }
    if ($Demo) { $appArguments += '--demo' }
    if ($DataDirectory) {
        $appArguments += @('--data-directory', $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($DataDirectory))
    }
    if ($SampleArtwork) {
        $appArguments += @('--sample-artwork', $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($SampleArtwork))
    }

    Push-Location (Join-Path $PSScriptRoot '..')
    try {
        Write-Host "Building and starting Game Shelf ($Configuration). Close the app before rebuilding after edits."
        & $dotnetCommand.Source run --project src/GameShelf.App/GameShelf.App.csproj -c $Configuration -- @appArguments
        if ($LASTEXITCODE -ne 0) {
            throw "Build or app startup failed (exit code $LASTEXITCODE). Check the output above; exit any running Game Shelf instance before trying again."
        }
    } finally { Pop-Location }
} catch {
    Write-Host "Game Shelf could not start: $($_.Exception.Message)" -ForegroundColor Red
    exit 1
}
exit 0
