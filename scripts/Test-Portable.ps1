# Verifies a trusted candidate, then exercises only inert demo cases in an isolated store.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$ArchivePath,
    [ValidatePattern('^[a-fA-F0-9]{64}$')][string]$ExpectedSha256,
    [switch]$VerifyOnly,
    [string]$EvidencePath
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if ([Environment]::OSVersion.Platform -ne 'Win32NT') { throw 'Verify the Windows package on Windows.' }
Add-Type -AssemblyName System.IO.Compression.FileSystem, System.IO.Compression
$ArchivePath = (Resolve-Path -LiteralPath $ArchivePath).ProviderPath
if (!$ExpectedSha256) {
    $checksum = (Get-Content -LiteralPath "$ArchivePath.sha256" -Raw).Trim()
    if ($checksum -notmatch '^([a-fA-F0-9]{64})  (.+)$' -or $Matches[2] -cne [IO.Path]::GetFileName($ArchivePath)) { throw 'Invalid archive checksum sidecar.' }
    $ExpectedSha256 = $Matches[1]
}
if ((Get-FileHash -LiteralPath $ArchivePath -Algorithm SHA256).Hash -ine $ExpectedSha256) { throw 'Archive SHA-256 mismatch.' }
$work = Join-Path ([IO.Path]::GetTempPath()) ('GameShelf package check ' + [Guid]::NewGuid().ToString('N'))
$unpacked = Join-Path $work 'extracted'
$data = Join-Path $work 'data'
$process = $null
function Assert-SafeArchive([string]$Path) {
    $zip = [IO.Compression.ZipFile]::OpenRead($Path)
    try {
        if ($zip.Entries.Count -eq 0 -or $zip.Entries.Count -gt 3000) { throw 'Invalid archive entry count.' }
        $seen = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
        $total = [long]0
        foreach ($entry in $zip.Entries) {
            # .NET Framework's ZipFile writes backslashes; normalize before validating on Windows.
            $path = $entry.FullName.Replace('\', '/').TrimEnd('/')
            if ($path -notmatch '^[A-Za-z0-9_.+/-]+$' -or @($path.Split('/') | Where-Object { $_ -eq '.' -or $_ -eq '..' -or $_ -eq '' -or $_.EndsWith('.') }).Count -gt 0 -or
                !$seen.Add($path) -or (($entry.ExternalAttributes -shr 16) -band 0xf000) -eq 0xa000) { throw 'Unsafe or duplicate archive path.' }
            $total += $entry.Length
            if ($total -gt 512MB) { throw 'Archive exceeds the extraction limit.' }
        }
    } finally { $zip.Dispose() }
}
function Assert-Payload([string]$Root) {
    $manifestPath = Join-Path $Root 'package-manifest.json'
    if ((Get-Item -LiteralPath $manifestPath).Length -gt 1MB) { throw 'Oversized package manifest.' }
    $manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
    if ($manifest.schemaVersion -ne 1 -or $manifest.runtimeIdentifier -cne 'win-x64' -or $manifest.selfContained -ne $true -or
        $manifest.sourceCommit -notmatch '^[a-f0-9]{40}$' -or $manifest.version -notmatch '^\d+\.\d+\.\d+(?:-[0-9A-Za-z]+(?:\.[0-9A-Za-z]+)*)?$' -or
        $manifest.sdkVersion -notmatch '^10\.' -or $manifest.name -cne "GameShelf-$($manifest.version)-win-x64") { throw 'Invalid package identity.' }
    $seen = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    foreach ($file in $manifest.files) {
        if ($file.path -like '*.pdb') { throw 'Debug symbols must not ship in this candidate.' }
        if ($file.path -notmatch '^[A-Za-z0-9_.+/-]+$' -or @($file.path.Split('/') | Where-Object { $_ -eq '.' -or $_ -eq '..' -or $_ -eq '' -or $_.EndsWith('.') }).Count -gt 0 -or
            !$seen.Add($file.path) -or $file.sha256 -notmatch '^[a-f0-9]{64}$' -or $file.bytes -lt 0) { throw 'Invalid manifest file entry.' }
        $path = Join-Path $Root $file.path
        if (!(Test-Path -LiteralPath $path -PathType Leaf) -or (Get-Item -LiteralPath $path).Length -ne $file.bytes -or
            (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ine $file.sha256) { throw 'Payload SHA-256 or size mismatch.' }
    }
    $actual = @(Get-ChildItem -LiteralPath $Root -Recurse -File | Where-Object FullName -NE $manifestPath)
    if ($actual.Count -ne $seen.Count) { throw 'Unlisted payload files.' }
    foreach ($required in @('GameShelf.App.exe', 'GameShelf.App.dll', 'GameShelf.Core.dll', 'GameShelf.App.deps.json', 'GameShelf.App.runtimeconfig.json',
        'coreclr.dll', 'hostfxr.dll', 'hostpolicy.dll', 'PresentationFramework.dll', 'PORTABLE.md', 'RELEASE_NOTES.md', 'THIRD_PARTY_NOTICES.md', 'MANUAL_REGRESSION.md')) {
        if (!$seen.Contains($required)) { throw "Missing required package file: $required" }
    }
    $config = Get-Content -LiteralPath (Join-Path $Root 'GameShelf.App.runtimeconfig.json') -Raw | ConvertFrom-Json
    if (@($config.runtimeOptions.includedFrameworks).Count -ne 2 -or @($manifest.frameworks).Count -ne 2) { throw 'Package is not self-contained.' }
    foreach ($frameworkName in @('Microsoft.NETCore.App', 'Microsoft.WindowsDesktop.App')) {
        $framework = @($config.runtimeOptions.includedFrameworks | Where-Object name -CEQ $frameworkName)
        $claimed = @($manifest.frameworks | Where-Object name -CEQ $frameworkName)
        if ($framework.Count -ne 1 -or $claimed.Count -ne 1 -or $framework[0].version -notmatch '^10\.\d+\.\d+$' -or
            $framework[0].version -cne $claimed[0].version) { throw 'Runtime identity mismatch.' }
        if (@($seen | Where-Object { $_ -like "licenses/$frameworkName/LICENSE*" }).Count -ne 1) { throw 'Missing runtime license.' }
        $noticeCount = if ($frameworkName -eq 'Microsoft.NETCore.App') { 1 } else { 2 }
        if (@($seen | Where-Object { $_ -like "licenses/$frameworkName/*THIRD*PARTY*NOTICES*" }).Count -ne $noticeCount) { throw 'Missing runtime notices.' }
    }
    $binary = [IO.File]::OpenRead((Join-Path $Root 'GameShelf.App.exe'))
    $reader = New-Object IO.BinaryReader $binary
    try {
        if ($reader.ReadUInt16() -ne 0x5a4d) { throw 'Invalid executable header.' }
        $binary.Position = 0x3c
        $binary.Position = $reader.ReadUInt32()
        if ($reader.ReadUInt32() -ne 0x4550 -or $reader.ReadUInt16() -ne 0x8664) { throw 'Expected an x64 executable.' }
    } finally { $reader.Dispose() }
    $productVersion = (Get-Item -LiteralPath (Join-Path $Root 'GameShelf.App.exe')).VersionInfo.ProductVersion
    if (!$productVersion.StartsWith($manifest.version + '+') -or !$productVersion.Contains($manifest.sourceCommit)) { throw 'Executable version/provenance mismatch.' }
    return $manifest
}
function Expect-Rejection([scriptblock]$Action, [string]$Message) {
    try { & $Action | Out-Null } catch { if ($_.Exception.Message -like "*$Message*") { return }; throw }
    throw 'Invalid candidate was accepted.'
}
function Start-Demo([string]$Root) {
    $options = New-Object Diagnostics.ProcessStartInfo
    $options.FileName = Join-Path $Root 'GameShelf.App.exe'
    $options.UseShellExecute = $false
    $options.Arguments = '--preview --data-directory "' + $data + '"'
    $options.WorkingDirectory = $work # app must not depend on its current directory
    $options.EnvironmentVariables['DOTNET_ROOT'] = Join-Path $work 'no-shared-runtime'
    $options.EnvironmentVariables['DOTNET_ROOT_X64'] = $options.EnvironmentVariables['DOTNET_ROOT']
    $options.EnvironmentVariables['PATH'] = "$env:SystemRoot\System32"
    $started = [Diagnostics.Process]::Start($options)
    try {
        for ($i = 0; $i -lt 100; $i++) {
            Start-Sleep -Milliseconds 200
            $started.Refresh()
            if ($started.HasExited) { throw 'Packaged app exited before creating its preview.' }
            if ($started.MainWindowHandle -ne [IntPtr]::Zero -and $started.MainWindowTitle -eq 'Game Shelf - Preview') { return $started }
        }
        throw 'Packaged preview startup timed out.'
    } catch { if (!$started.HasExited) { $started.Kill(); $started.WaitForExit() }; $started.Dispose(); throw }
}
function Case-Ids($Process) {
    $root = [Windows.Automation.AutomationElement]::FromHandle($Process.MainWindowHandle)
    $condition = New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::ControlTypeProperty),([Windows.Automation.ControlType]::Button)
    return @($root.FindAll([Windows.Automation.TreeScope]::Descendants, $condition) | Where-Object {
        $_.Current.AutomationId -like 'demo-*' -and $_.Current.BoundingRectangle.Width -gt 0 -and $_.Current.BoundingRectangle.Height -gt 0
    } |
        Sort-Object { $_.Current.BoundingRectangle.Left } | ForEach-Object { $_.Current.AutomationId })
}
function Wait-Cases($Process, [string[]]$Expected) {
    # Item count can settle before UIA reports their final rendered positions. Wait
    # for the exact visual order, retaining the full preference assertion and timeout.
    $ids = @()
    for ($i = 0; $i -lt 50; $i++) {
        $ids = @(Case-Ids $Process)
        if (($ids -join ',') -ceq ($Expected -join ',')) { return }
        Start-Sleep -Milliseconds 200
    }
    throw ('Packaged rendered case order did not settle. Expected [' + ($Expected -join ',') + '], observed [' + ($ids -join ',') + '].')
}
function Stop-Demo($Process) {
    if (!$Process.CloseMainWindow() -or !$Process.WaitForExit(10000) -or $Process.ExitCode -ne 0) { throw 'Packaged app did not exit cleanly.' }
    $Process.Dispose()
}
function Read-Startup {
    $key = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey('Software\Microsoft\Windows\CurrentVersion\Run')
    try {
        if (!$key -or $key.GetValueNames() -notcontains 'GameShelf') { return $null }
        return (@{ kind = $key.GetValueKind('GameShelf').ToString(); value = $key.GetValue('GameShelf', $null, [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames) } | ConvertTo-Json -Compress)
    } finally { if ($key) { $key.Dispose() } }
}
try {
    Assert-SafeArchive $ArchivePath
    [IO.Compression.ZipFile]::ExtractToDirectory($ArchivePath, $unpacked)
    $roots = @(Get-ChildItem -LiteralPath $unpacked)
    if ($roots.Count -ne 1 -or !$roots[0].PSIsContainer) { throw 'Expected one package root folder.' }
    $root = $roots[0].FullName
    $manifest = Assert-Payload $root
    if ($roots[0].Name -cne $manifest.name) { throw 'Archive root/manifest mismatch.' }

    # Negative checks happen before process creation and are undone in our temporary extraction.
    $doc = Join-Path $root 'PORTABLE.md'
    $original = [IO.File]::ReadAllBytes($doc)
    [IO.File]::AppendAllText($doc, 'tamper fixture')
    Expect-Rejection { Assert-Payload $root } 'Payload SHA-256'
    [IO.File]::WriteAllBytes($doc, $original)
    $extra = Join-Path $root 'unlisted.txt'
    [IO.File]::WriteAllText($extra, 'fixture')
    Expect-Rejection { Assert-Payload $root } 'Unlisted payload'
    Remove-Item -LiteralPath $extra
    foreach ($entries in @(@('../escape.txt'), @('case.txt', 'CASE.txt'))) {
        $bad = Join-Path $work ('bad-' + [Guid]::NewGuid().ToString('N') + '.zip')
        $zip = [IO.Compression.ZipFile]::Open($bad, [IO.Compression.ZipArchiveMode]::Create)
        try { foreach ($entry in $entries) { $zip.CreateEntry($entry) | Out-Null } } finally { $zip.Dispose() }
        Expect-Rejection { Assert-SafeArchive $bad } 'Unsafe or duplicate'
    }
    if (!$VerifyOnly) {
        Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
        $startupBefore = Read-Startup
        $process = Start-Demo $root
        Wait-Cases $process @('demo-01','demo-02','demo-03','demo-04','demo-05','demo-06','demo-07','demo-08')
        $core = @($process.Modules | Where-Object ModuleName -EQ 'coreclr.dll')
        if ($core.Count -ne 1 -or $core[0].FileName -ine (Join-Path $root 'coreclr.dll')) { throw 'App did not load its bundled runtime.' }
        Stop-Demo $process; $process = $null
        # Read persisted preferences from a different process without invoking any game or registry write.
        New-Item -ItemType Directory -Force -Path $data | Out-Null
        $settings = Join-Path $data 'settings.json'
        # JsonSettingsStore writes UTF-8 without a BOM; PowerShell 5.1's UTF8 encoding adds one.
        [IO.File]::WriteAllText($settings, '{"version":1,"gameOrder":["demo-08"],"hiddenGames":["demo-01"],"horizontalPosition":0.25,"bottomOffset":40}')
        $settingsHash = (Get-FileHash -LiteralPath $settings).Hash
        $process = Start-Demo $root
        Wait-Cases $process @('demo-08','demo-02','demo-03','demo-04','demo-05','demo-06','demo-07')
        Stop-Demo $process; $process = $null
        if ((Get-FileHash -LiteralPath $settings).Hash -ne $settingsHash) { throw 'Loading preferences rewrote settings.' }
        $startupAfter = Read-Startup
        if ($startupBefore -cne $startupAfter) { throw 'Package startup changed the logon registration.' }
        Assert-Payload $root | Out-Null # launching did not write into the application folder
    }
    $evidence = [ordered]@{
        osVersion = [Environment]::OSVersion.Version.ToString(); sourceCommit = $manifest.sourceCommit; sourceDirty = $manifest.sourceDirty
        version = $manifest.version; archiveSha256 = $ExpectedSha256.ToLowerInvariant(); files = $manifest.files.Count; frameworks = $manifest.frameworks
        integrityAndRejectionPassed = $true; packagedStartupExitAndPreferencesPassed = !$VerifyOnly; bundledRuntimeObserved = !$VerifyOnly
        cleanMachineAcceptance = $false
    }
    if ($EvidencePath) { $evidence | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $EvidencePath -Encoding UTF8 }
    $evidence | ConvertTo-Json -Depth 5
} finally {
    if ($process) { if (!$process.HasExited) { $process.Kill(); $process.WaitForExit() }; $process.Dispose() }
    if (Test-Path $work) { Remove-Item -LiteralPath $work -Recurse -Force }
}
