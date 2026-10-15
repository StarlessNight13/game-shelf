# Read-only version selection. Main workflows are queued until publication completes.
[CmdletBinding()]
param(
    [string]$Repository = $env:GH_REPO,
    [string]$SourceCommit = $env:GITHUB_SHA,
    [string]$MinimumVersion
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function Resolve-ReleaseVersion {
    param([object[]]$Tags, [object[]]$Releases, [string]$SourceCommit, [string]$MinimumVersion)
    if ($MinimumVersion -notmatch '^\d+\.\d+\.\d+$') { throw 'The release base must be a stable major.minor.patch version.' }
    if ($SourceCommit -notmatch '^[a-f0-9]{40}$') { throw 'An exact source commit is required.' }
    $minimum = [Version]$MinimumVersion
    $prefix = 'v' + $minimum.Major + '.' + $minimum.Minor + '.'
    $pattern = '^' + [regex]::Escape($prefix) + '(0|[1-9]\d*)$'
    $maximum = $minimum.Build - 1
    $existing = @()
    foreach ($tag in $Tags) {
        if ($tag.name -cmatch $pattern) {
            $patch = [int]$Matches[1]
            $maximum = [Math]::Max($maximum, $patch)
            if ($patch -ge $minimum.Build -and $tag.commit.sha -ceq $SourceCommit) { $existing += $patch }
        }
    }
    foreach ($release in $Releases) {
        if ($release.tag_name -cmatch $pattern) { $maximum = [Math]::Max($maximum, [int]$Matches[1]) }
    }
    # Reuse a tag already assigned to this commit, including an interrupted publication.
    $patch = if ($existing.Count) { ($existing | Measure-Object -Maximum).Maximum } else { $maximum + 1 }
    $version = "$($minimum.Major).$($minimum.Minor).$patch"
    $published = @($Releases | Where-Object { $_.tag_name -ceq "v$version" -and !$_.draft })
    if ($published.Count) {
        if (!$existing.Count -or $published.Count -ne 1 -or $published[0].prerelease) { throw 'The existing release does not match a stable release of this commit.' }
        $names = @($published[0].assets | ForEach-Object { $_.name })
        foreach ($required in @("GameShelf-$version-win-x64.zip", "GameShelf-$version-win-x64.zip.sha256", "GameShelf-$version-win-x64-Setup.exe", "GameShelf-$version-win-x64-Setup.exe.sha256")) {
            if ($names -cnotcontains $required) { throw 'The published release is missing a required package/checksum.' }
        }
    }
    [pscustomobject]@{ Version = $version; Published = $published.Count -eq 1 }
}

# Dot sourcing exposes only the pure selector for independent contract checks.
if ($MyInvocation.InvocationName -eq '.') { return }
if ($Repository -notmatch '^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$') { throw 'Pass -Repository owner/repository or set GH_REPO.' }
if (!$MinimumVersion) {
    $project = [xml](Get-Content (Join-Path $PSScriptRoot '..\src\GameShelf.App\GameShelf.App.csproj') -Raw)
    $MinimumVersion = $project.SelectSingleNode('/Project/PropertyGroup/Version').InnerText
}
function Read-GitHubPages([string]$Endpoint) {
    $json = & gh api --paginate --slurp $Endpoint
    if ($LASTEXITCODE -ne 0) { throw 'Could not read release history; refusing to guess a version.' }
    foreach ($page in (($json -join "`n") | ConvertFrom-Json)) { foreach ($item in $page) { $item } }
}
$tags = @(Read-GitHubPages "repos/$Repository/tags?per_page=100")
$releases = @(Read-GitHubPages "repos/$Repository/releases?per_page=100")
Resolve-ReleaseVersion -Tags $tags -Releases $releases -SourceCommit $SourceCommit -MinimumVersion $MinimumVersion | ConvertTo-Json -Compress
