# Creates review/CI artifacts only; never publishes a GitHub release or registers startup.
[CmdletBinding()]
param(
    [string]$DotnetPath = 'dotnet',
    [ValidatePattern('^\d+\.\d+\.\d+(?:-[0-9A-Za-z]+(?:\.[0-9A-Za-z]+)*)?$')]
    [string]$Version = '0.1.0-preview.1',
    [string]$OutputDirectory,
    [switch]$AllowDirty
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if ([Environment]::OSVersion.Platform -ne 'Win32NT') { throw 'Package on Windows using the .NET 10 SDK.' }
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..')).ProviderPath
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts\packages' }
New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
$OutputDirectory = (Resolve-Path $OutputDirectory).ProviderPath
$name = "GameShelf-$Version-win-x64"
$archive = Join-Path $OutputDirectory "$name.zip"
if (Test-Path $archive) { throw 'Archive already exists. Choose a new version/output directory.' }
$stage = Join-Path ([IO.Path]::GetTempPath()) ('GameShelf-package-' + [Guid]::NewGuid().ToString('N'))
$payload = Join-Path $stage $name
Push-Location $repo
try {
    # Scope trust to this explicitly invoked checkout, including WSL UNC checkouts; no global Git config change.
    $safeDirectory = 'safe.directory=' + $repo.Replace('\', '/')
    $commit = & git -c $safeDirectory rev-parse HEAD
    if ($LASTEXITCODE -ne 0 -or $commit -notmatch '^[a-f0-9]{40}$') { throw 'A Git source revision is required.' }
    $changes = @(& git -c $safeDirectory status --porcelain --untracked-files=normal)
    if ($LASTEXITCODE -ne 0) { throw 'Could not inspect source status.' }
    $dirty = $changes.Count -gt 0
    if ($dirty -and !$AllowDirty) { throw 'Commit source first, or use -AllowDirty for a labelled local candidate.' }
    $sdk = & $DotnetPath --version
    if ($LASTEXITCODE -ne 0 -or $sdk -notmatch '^10\.') { throw '.NET 10 SDK is required.' }
    # Global symbol settings also reach Core; do not ship local source paths in project-reference PDBs.
    & $DotnetPath publish src/GameShelf.App/GameShelf.App.csproj -c Release -p:PublishProfile=Portable -p:DebugType=none -p:DebugSymbols=false "-p:Version=$Version" "-p:SourceRevisionId=$commit" -o $payload
    if ($LASTEXITCODE -ne 0) { throw 'Self-contained publish failed.' }
    $config = Get-Content (Join-Path $payload 'GameShelf.App.runtimeconfig.json') -Raw | ConvertFrom-Json
    $frameworks = @($config.runtimeOptions.includedFrameworks)
    if ($frameworks.Count -ne 2) { throw 'Expected bundled .NET and Windows Desktop runtimes.' }
    $cacheLine = & $DotnetPath nuget locals global-packages --list
    if ($LASTEXITCODE -ne 0) { throw 'Could not locate runtime package notices.' }
    $cache = ($cacheLine -replace '^global-packages:\s*', '').Trim()
    $licenses = Join-Path $payload 'licenses'
    New-Item -ItemType Directory $licenses | Out-Null
    $noticeSources = @()
    foreach ($framework in $frameworks) {
        $pack = Join-Path $cache ($framework.name.ToLowerInvariant() + '.runtime.win-x64\' + $framework.version)
        $destination = Join-Path $licenses $framework.name
        New-Item -ItemType Directory $destination | Out-Null
        $patterns = @('LICENSE*')
        if ($framework.name -eq 'Microsoft.NETCore.App') { $patterns += '*THIRD*PARTY*NOTICES*' }
        foreach ($notice in $patterns) {
            $matches = @(Get-ChildItem -LiteralPath $pack -File | Where-Object Name -Like $notice)
            if ($matches.Count -ne 1) { throw "Missing or ambiguous $notice in $($framework.name) runtime pack." }
            Copy-Item -LiteralPath $matches[0].FullName -Destination $destination
        }
        if ($framework.name -eq 'Microsoft.WindowsDesktop.App') {
            # The Desktop runtime pack contains LICENSE but omits upstream WPF/WinForms notices.
            # Fetch both from the matching release tags; fail closed if either is unavailable.
            foreach ($component in @('wpf', 'winforms')) {
                $url = "https://raw.githubusercontent.com/dotnet/$component/v$($framework.version)/THIRD-PARTY-NOTICES.TXT"
                $noticePath = Join-Path $destination "$component-THIRD-PARTY-NOTICES.TXT"
                Invoke-WebRequest -UseBasicParsing -Uri $url -TimeoutSec 30 -OutFile $noticePath
                if ((Get-Item -LiteralPath $noticePath).Length -lt 100) { throw 'Invalid upstream Desktop notice.' }
                $noticeSources += [ordered]@{ component = $component; version = $framework.version; url = $url }
            }
        }
    }
    foreach ($document in @('PORTABLE.md', 'RELEASE_NOTES.md', 'THIRD_PARTY_NOTICES.md', 'MANUAL_REGRESSION.md')) {
        Copy-Item -LiteralPath (Join-Path $repo "docs\releases\$document") -Destination $payload
    }
    $files = @(Get-ChildItem -LiteralPath $payload -Recurse -File | Sort-Object FullName | ForEach-Object {
        [ordered]@{ path = $_.FullName.Substring($payload.Length + 1).Replace('\', '/'); bytes = $_.Length; sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant() }
    })
    [ordered]@{
        schemaVersion = 1; name = $name; version = $Version; runtimeIdentifier = 'win-x64'; selfContained = $true
        sourceCommit = $commit; sourceDirty = $dirty; sdkVersion = $sdk; createdUtc = [DateTime]::UtcNow.ToString('o')
        frameworks = $frameworks; noticeSources = $noticeSources; files = $files
    } | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $payload 'package-manifest.json') -Encoding UTF8
    Add-Type -AssemblyName System.IO.Compression.FileSystem, System.IO.Compression
    $stagedArchive = Join-Path $stage 'candidate.zip'
    $zip = [IO.Compression.ZipFile]::Open($stagedArchive, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($file in Get-ChildItem -LiteralPath $payload -Recurse -File) {
            # Standard ZIP entry separators even when built by Windows PowerShell/.NET Framework.
            $entry = $name + '/' + $file.FullName.Substring($payload.Length + 1).Replace('\', '/')
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $file.FullName, $entry, [IO.Compression.CompressionLevel]::Optimal) | Out-Null
        }
    } finally { $zip.Dispose() }
    $hash = (Get-FileHash -LiteralPath $stagedArchive -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $name.zip" | Set-Content -LiteralPath (Join-Path $stage 'candidate.sha256') -Encoding ASCII
    Move-Item -LiteralPath $stagedArchive -Destination $archive
    Move-Item -LiteralPath (Join-Path $stage 'candidate.sha256') -Destination "$archive.sha256"
    Write-Output $archive
} finally {
    Pop-Location
    if (Test-Path $stage) { Remove-Item -LiteralPath $stage -Recurse -Force }
}
