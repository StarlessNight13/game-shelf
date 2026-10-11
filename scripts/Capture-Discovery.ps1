# Synthetic provider manifests only; game titles/art below are fixtures, not visual acceptance.
[CmdletBinding()]
param([string]$OutputDirectory, [string]$Prefix = 'installed', [switch]$SkipInteraction, [switch]$IsolateDesktop)
$ErrorActionPreference = 'Stop'
if (!$OutputDirectory) { $OutputDirectory = Join-Path $PSScriptRoot '..\artifacts\phase-03' }
$fixtureRoot = Join-Path ([System.IO.Path]::GetTempPath()) ('GameShelf-capture-' + [Guid]::NewGuid().ToString('N'))
try {
    $steam = Join-Path $fixtureRoot 'Steam'
    $steamapps = Join-Path $steam 'steamapps'
    $epic = Join-Path $fixtureRoot 'EpicManifests'
    New-Item -ItemType Directory -Force -Path $steamapps,$epic | Out-Null
    for ($i = 1; $i -le 4; $i++) {
        New-Item -ItemType Directory -Force -Path (Join-Path $steamapps "common\Fixture$i") | Out-Null
        $manifest = '"AppState" { "appid" "' + (100+$i) + '" "name" "FIXTURE STEAM ' + $i + '" "StateFlags" "4" "installdir" "Fixture' + $i + '" }'
        [IO.File]::WriteAllText((Join-Path $steamapps "appmanifest_$(100+$i).acf"), $manifest)
    }
    for ($i = 1; $i -le 4; $i++) {
        $install = Join-Path $fixtureRoot "EpicGame$i"
        New-Item -ItemType Directory -Force -Path $install | Out-Null
        $manifest = @{ AppName="capture-$i"; DisplayName="FIXTURE EPIC $i"; AppCategories=@('games'); InstallLocation=$install; bIsIncompleteInstall=$false; bIsExecutable=$true }
        [IO.File]::WriteAllText((Join-Path $epic "capture-$i.item"), ($manifest | ConvertTo-Json -Compress))
    }
    [IO.File]::WriteAllText((Join-Path $epic 'malformed.item'), '{')
    # Windows file paths cannot contain a double quote; quote each path for Start-Process.
    $arguments = '--installed --steam-root "' + $steam + '" --epic-manifests "' + $epic + '"'
    & (Join-Path $PSScriptRoot 'Capture-Preview.ps1') -ApplicationArguments $arguments -OutputDirectory $OutputDirectory -Prefix $Prefix -CheckInteraction:(!$SkipInteraction) -CheckLibrary -IsolateDesktop:$IsolateDesktop
} finally {
    if (Test-Path $fixtureRoot) { Remove-Item $fixtureRoot -Recurse -Force }
}
