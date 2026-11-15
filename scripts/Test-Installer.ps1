# Installs only into an owned temporary directory; demos use an isolated data profile.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$InstallerPath,
    [Parameter(Mandatory)][string]$ArchivePath,
    # For disposable CI accounts: exercise both foreign and owned Run-entry cleanup.
    [switch]$CheckStartupCleanup,
    [switch]$VerifyOnly,
    [string]$EvidencePath
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if ([Environment]::OSVersion.Platform -ne 'Win32NT') { throw 'Test installation on Windows.' }
$InstallerPath = (Resolve-Path -LiteralPath $InstallerPath).ProviderPath
$ArchivePath = (Resolve-Path -LiteralPath $ArchivePath).ProviderPath
$checksum = (Get-Content -LiteralPath "$InstallerPath.sha256" -Raw).Trim()
if ($checksum -notmatch '^([a-fA-F0-9]{64})  (.+)$' -or $Matches[2] -cne [IO.Path]::GetFileName($InstallerPath)) { throw 'Invalid installer checksum sidecar.' }
$installerHash = $Matches[1].ToLowerInvariant()
if ((Get-FileHash -LiteralPath $InstallerPath -Algorithm SHA256).Hash -ine $installerHash) { throw 'Installer SHA-256 mismatch.' }
& (Join-Path $PSScriptRoot 'Test-Portable.ps1') -ArchivePath $ArchivePath -VerifyOnly | Out-Null
$zip = [IO.Compression.ZipFile]::OpenRead($ArchivePath)
try {
    $entry = @($zip.Entries | Where-Object FullName -Like '*/package-manifest.json')[0]
    $reader = New-Object IO.StreamReader ($entry.Open())
    try { $manifest = $reader.ReadToEnd() | ConvertFrom-Json } finally { $reader.Dispose() }
} finally { $zip.Dispose() }
$registry = [Microsoft.Win32.RegistryKey]::OpenBaseKey([Microsoft.Win32.RegistryHive]::CurrentUser, [Microsoft.Win32.RegistryView]::Registry64)
$uninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{9B6E77BA-244C-4564-A213-9F9B14965389}_is1'
$runKey = 'Software\Microsoft\Windows\CurrentVersion\Run'
$work = Join-Path ([IO.Path]::GetTempPath()) ('GameShelf installer check ' + [Guid]::NewGuid().ToString('N'))
$installed = Join-Path $work 'application'
$data = Join-Path $work 'isolated data'
$process = $null
$testCommands = @(
    ('"' + (Join-Path $work 'unrelated\GameShelf.App.exe') + '" --logon')
    ('"' + (Join-Path $installed 'GameShelf.App.exe') + '" --logon')
)
function Read-Startup {
    $key = $registry.OpenSubKey($runKey)
    try {
        if (!$key -or $key.GetValueNames() -notcontains 'GameShelf') { return $null }
        return (@{ Kind = $key.GetValueKind('GameShelf').ToString(); Value = $key.GetValue('GameShelf', $null, [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames) } | ConvertTo-Json -Compress)
    } finally { if ($key) { $key.Dispose() } }
}
function Run-Setup([string]$Executable, [string]$Arguments) {
    $options = New-Object Diagnostics.ProcessStartInfo
    $fullExecutable = (Resolve-Path -LiteralPath $Executable).ProviderPath
    $options.FileName = [IO.Path]::GetFileName($fullExecutable)
    $options.WorkingDirectory = [IO.Path]::GetDirectoryName($fullExecutable)
    $options.Arguments = $Arguments; $options.UseShellExecute = $false
    $owned = [Diagnostics.Process]::Start($options)
    try {
        if (!$owned.WaitForExit(120000)) { $owned.Kill(); $owned.WaitForExit(); throw 'Installer/uninstaller timed out.' }
        if ($owned.ExitCode -ne 0) { throw "Installer/uninstaller exited with code $($owned.ExitCode)." }
    } finally { $owned.Dispose() }
}
function Install-Fixture {
    Run-Setup $InstallerPath ('/VERYSILENT /SUPPRESSMSGBOXES /SP- /NORESTART /NOICONS /TASKS="" /DIR="' + $installed + '"')
    $key = $registry.OpenSubKey($uninstallKey)
    try {
        if (!$key -or $key.GetValue('DisplayVersion') -cne $manifest.version -or
            $key.GetValue('InstallLocation').TrimEnd('\') -ine $installed) { throw 'Installed registration/version/location mismatch.' }
    } finally { if ($key) { $key.Dispose() } }
    foreach ($file in $manifest.files) {
        $path = Join-Path $installed $file.path
        if (!(Test-Path -LiteralPath $path -PathType Leaf) -or (Get-Item -LiteralPath $path).Length -ne $file.bytes -or
            (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ine $file.sha256) { throw 'Installed payload differs from the verified portable package.' }
    }
    $installedManifest = Get-Content -LiteralPath (Join-Path $installed 'package-manifest.json') -Raw | ConvertFrom-Json
    if ($installedManifest.sourceCommit -cne $manifest.sourceCommit -or $installedManifest.version -cne $manifest.version) { throw 'Installed provenance mismatch.' }
}
function Uninstall-Fixture {
    Run-Setup (Join-Path $installed 'unins000.exe') '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART'
    $key = $registry.OpenSubKey($uninstallKey)
    if ($key) { $key.Dispose(); throw 'Uninstaller retained the Apps & features entry.' }
    if (Test-Path -LiteralPath (Join-Path $installed 'GameShelf.App.exe')) { throw 'Uninstaller retained the application.' }
}
try {
    $existing = $registry.OpenSubKey($uninstallKey)
    if ($existing) { $existing.Dispose(); throw 'An installed Game Shelf already exists; test on a disposable account instead.' }
    $startupBefore = Read-Startup
    if ($CheckStartupCleanup -and $null -ne $startupBefore) { throw 'Startup-cleanup fixtures require a disposable account without a GameShelf Run entry.' }
    New-Item -ItemType Directory -Path $work | Out-Null
    Install-Fixture
    if ((Read-Startup) -cne $startupBefore) { throw 'Installation changed logon startup.' }
    if (!$VerifyOnly) {
        $options = New-Object Diagnostics.ProcessStartInfo
        $options.FileName = Join-Path $installed 'GameShelf.App.exe'; $options.UseShellExecute = $false
        $options.WorkingDirectory = $work
        $options.Arguments = '--preview --data-directory "' + $data + '"'
        $options.EnvironmentVariables['DOTNET_ROOT'] = Join-Path $work 'no-shared-runtime'
        $options.EnvironmentVariables['DOTNET_ROOT_X64'] = $options.EnvironmentVariables['DOTNET_ROOT']
        $options.EnvironmentVariables['PATH'] = "$env:SystemRoot\System32"
        $process = [Diagnostics.Process]::Start($options)
        $ready = $false
        for ($attempt = 0; $attempt -lt 100; $attempt++) {
            Start-Sleep -Milliseconds 200
            $process.Refresh()
            if ($process.HasExited) { throw 'Installed demo exited before creating its preview.' }
            if ($process.MainWindowHandle -ne [IntPtr]::Zero -and $process.MainWindowTitle -eq 'Game Shelf - Preview') { $ready = $true; break }
        }
        if (!$ready) { throw 'Installed demo startup timed out.' }
        $core = @($process.Modules | Where-Object ModuleName -EQ 'coreclr.dll')
        if ($core.Count -ne 1 -or $core[0].FileName -ine (Join-Path $installed 'coreclr.dll')) { throw 'Installed app did not load its bundled runtime.' }
        if (!$process.CloseMainWindow() -or !$process.WaitForExit(10000) -or $process.ExitCode -ne 0) { throw 'Installed demo did not exit cleanly.' }
        $process.Dispose(); $process = $null
    }
    # Uninstallation must preserve profile files; no normal user data is touched.
    New-Item -ItemType Directory -Force -Path $data | Out-Null
    $sentinel = Join-Path $data 'preserve.txt'
    [IO.File]::WriteAllText($sentinel, 'owned profile fixture')
    if ($CheckStartupCleanup) {
        $key = $registry.CreateSubKey($runKey)
        try { $key.SetValue('GameShelf', $testCommands[0], [Microsoft.Win32.RegistryValueKind]::String) } finally { $key.Dispose() }
        $foreign = Read-Startup
    }
    Uninstall-Fixture
    if (![IO.File]::Exists($sentinel) -or [IO.File]::ReadAllText($sentinel) -cne 'owned profile fixture') { throw 'Uninstaller removed isolated user data.' }
    if ($CheckStartupCleanup) {
        if ((Read-Startup) -cne $foreign) { throw 'Uninstaller removed a foreign startup command.' }
        $key = $registry.CreateSubKey($runKey)
        try { $key.DeleteValue('GameShelf', $false) } finally { $key.Dispose() }
        Install-Fixture
        $key = $registry.CreateSubKey($runKey)
        try { $key.SetValue('GameShelf', $testCommands[1], [Microsoft.Win32.RegistryValueKind]::String) } finally { $key.Dispose() }
        Uninstall-Fixture
    }
    if ((Read-Startup) -cne $startupBefore) { throw 'Startup state was not restored.' }
    $evidence = [ordered]@{
        osVersion = [Environment]::OSVersion.Version.ToString(); version = $manifest.version
        sourceCommit = $manifest.sourceCommit; sourceDirty = $manifest.sourceDirty; installerSha256 = $installerHash
        installedPayloadMatchesPortable = $true; bundledRuntimeObserved = !$VerifyOnly; startupExitUninstallPassed = !$VerifyOnly
        ownedAndForeignStartupCleanupPassed = [bool]$CheckStartupCleanup; isolatedDataPreserved = $true
        cleanMachineAcceptance = $false
    }
    if ($EvidencePath) { $evidence | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $EvidencePath -Encoding UTF8 }
    $evidence | ConvertTo-Json -Depth 4
} finally {
    if ($process) { if (!$process.HasExited) { $process.Kill(); $process.WaitForExit() }; $process.Dispose() }
    if (Test-Path -LiteralPath (Join-Path $installed 'unins000.exe')) {
        try { Uninstall-Fixture } catch { Write-Warning 'Installer fixture cleanup failed; inspect the owned temporary installation.' }
    }
    if ($CheckStartupCleanup) {
        $key = $registry.OpenSubKey($runKey, $true)
        try {
            if ($key -and $testCommands -ccontains $key.GetValue('GameShelf', $null)) { $key.DeleteValue('GameShelf', $false) }
        } finally { if ($key) { $key.Dispose() } }
    }
    $registry.Dispose()
    if (Test-Path -LiteralPath $work) { Remove-Item -LiteralPath $work -Recurse -Force }
}
