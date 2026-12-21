# Wraps the verified portable payload in a per-user installer; publishing is handled by CI.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$ArchivePath,
    [string]$OutputDirectory,
    [string]$IsccPath
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if ([Environment]::OSVersion.Platform -ne 'Win32NT') { throw 'Build the Windows installer on Windows.' }
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..')).ProviderPath
$ArchivePath = (Resolve-Path -LiteralPath $ArchivePath).ProviderPath
if (!$OutputDirectory) { $OutputDirectory = Split-Path $ArchivePath }
New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
$OutputDirectory = (Resolve-Path -LiteralPath $OutputDirectory).ProviderPath
if (!$IsccPath) {
    $command = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    if ($command) { $IsccPath = $command.Source }
    else {
        foreach ($base in @(${env:ProgramFiles(x86)}, $env:ProgramFiles, $env:LOCALAPPDATA)) {
            if (!$base) { continue }
            $candidate = Join-Path $base 'Inno Setup 6\ISCC.exe'
            if (Test-Path -LiteralPath $candidate) { $IsccPath = $candidate; break }
        }
    }
}
if (!$IsccPath) { throw 'Inno Setup 6 is required. Install its compiler or pass -IsccPath <ISCC.exe>.' }
$IsccPath = (Resolve-Path -LiteralPath $IsccPath).ProviderPath
# Reuse archive path, checksum, inventory, provenance and runtime-license checks.
& (Join-Path $PSScriptRoot 'Test-Portable.ps1') -ArchivePath $ArchivePath -VerifyOnly | Out-Null
$stage = Join-Path ([IO.Path]::GetTempPath()) ('GameShelf-installer-' + [Guid]::NewGuid().ToString('N'))
try {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::ExtractToDirectory($ArchivePath, $stage)
    $payload = @(Get-ChildItem -LiteralPath $stage -Directory)[0].FullName
    $manifest = Get-Content -LiteralPath (Join-Path $payload 'package-manifest.json') -Raw | ConvertFrom-Json
    $installer = Join-Path $OutputDirectory "GameShelf-$($manifest.version)-win-x64-Setup.exe"
    if ((Test-Path -LiteralPath $installer) -or (Test-Path -LiteralPath "$installer.sha256")) { throw 'Installer output already exists. Choose a fresh output directory.' }
    $numericVersion = ($manifest.version -split '-')[0] + '.0'
    & $IsccPath '/Qp' "/DPayloadDir=$payload" "/DAppVersion=$($manifest.version)" "/DNumericVersion=$numericVersion" "/O$stage" (Join-Path $repo 'packaging\GameShelf.iss')
    if ($LASTEXITCODE -ne 0) { throw 'Installer compilation failed.' }
    $built = Join-Path $stage ([IO.Path]::GetFileName($installer))
    if (!(Test-Path -LiteralPath $built)) { throw 'Compiler did not produce the expected installer.' }
    # The in-app updater only installs quietly when this marker survives compilation intact.
    if ((Get-Item -LiteralPath $built).VersionInfo.FileDescription.Trim() -cne 'Game Shelf Setup (Updater Restart Support) (Silent Update)') {
        throw 'Installer is missing its complete silent-update marker.'
    }
    $hash = (Get-FileHash -LiteralPath $built -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $([IO.Path]::GetFileName($installer))" | Set-Content -LiteralPath (Join-Path $stage 'installer.sha256') -Encoding ASCII
    Move-Item -LiteralPath $built -Destination $installer
    Move-Item -LiteralPath (Join-Path $stage 'installer.sha256') -Destination "$installer.sha256"
    Write-Output $installer
} finally {
    if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse -Force }
}
