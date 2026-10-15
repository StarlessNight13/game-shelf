# No network, Git mutations or publishing. Exercise the selector used by the main workflow.
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'Get-ReleaseVersion.ps1')
$source = 'a' * 40
$other = 'b' * 40
function Tag([string]$Name, [string]$Commit = $other) { [pscustomobject]@{ name = $Name; commit = @{ sha = $Commit } } }
function Release([string]$Version, [bool]$Draft = $false, [bool]$Prerelease = $false) {
    [pscustomobject]@{ tag_name = "v$Version"; draft = $Draft; prerelease = $Prerelease; assets = @(
        @{ name = "GameShelf-$Version-win-x64.zip" }, @{ name = "GameShelf-$Version-win-x64.zip.sha256" },
        @{ name = "GameShelf-$Version-win-x64-Setup.exe" }, @{ name = "GameShelf-$Version-win-x64-Setup.exe.sha256" }
    ) }
}
function Check([object[]]$Tags, [object[]]$Releases, [string]$Expected, [bool]$Published = $false, [string]$Minimum = '1.0.0') {
    $result = Resolve-ReleaseVersion -Tags $Tags -Releases $Releases -SourceCommit $source -MinimumVersion $Minimum
    if ($result.Version -cne $Expected -or $result.Published -ne $Published) { throw "Unexpected version decision: $($result | ConvertTo-Json -Compress)" }
}
function Reject([scriptblock]$Action) {
    try { & $Action | Out-Null } catch { return }
    throw 'An invalid release history/version was accepted.'
}
Check @() @() '1.0.0'
Check @((Tag 'v0.1.0-preview.1'), (Tag 'v1.1.0'), (Tag 'v1.0.0')) @() '1.0.1'
Check @((Tag 'v1.0.9'), (Tag 'v1.0.2'), (Tag 'v1.0.10-preview.1')) @() '1.0.10'
Check @((Tag 'v1.0.0' $source), (Tag 'v1.0.2')) @((Release '1.0.0')) '1.0.0' $true
Check @((Tag 'v1.0.1' $source)) @() '1.0.1'
Check @((Tag 'v1.0.1' $source)) @((Release '1.0.1' $true)) '1.0.1'
Check @((Tag 'v1.0.1')) @((Release '1.0.2' $true)) '1.0.3'
Check @((Tag 'v1.0.0')) @() '1.0.5' $false '1.0.5'
$incomplete = Release '1.0.0'; $incomplete.assets = @()
Reject { Resolve-ReleaseVersion @((Tag 'v1.0.0' $source)) @($incomplete) $source '1.0.0' }
Reject { Resolve-ReleaseVersion @((Tag 'v1.0.0' $source)) @((Release '1.0.0' $false $true)) $source '1.0.0' }
Reject { Resolve-ReleaseVersion @() @() $source '1.0.0-preview.1' }
Reject { Resolve-ReleaseVersion @() @() 'not-a-commit' '1.0.0' }

# Exercise the CLI entry point with the paginated JSON shape returned by gh api.
$tagPages = '[[' + ((Tag 'v1.0.0') | ConvertTo-Json -Depth 6 -Compress) + '],[' + ((Tag 'v1.0.12') | ConvertTo-Json -Depth 6 -Compress) + ']]'
$failHistory = $false
function gh {
    $global:LASTEXITCODE = if ($failHistory) { 1 } else { 0 }
    if ($failHistory) { return }
    if ($args[-1].EndsWith('/tags?per_page=100')) { $tagPages } else { '[[]]' }
}
$decision = & (Join-Path $PSScriptRoot 'Get-ReleaseVersion.ps1') -Repository 'fixture/repository' -SourceCommit $source -MinimumVersion '1.0.0' | ConvertFrom-Json
if ($decision.Version -cne '1.0.13' -or $decision.Published) { throw 'Paginated GitHub history was not read correctly.' }
$failHistory = $true
Reject { & (Join-Path $PSScriptRoot 'Get-ReleaseVersion.ps1') -Repository 'fixture/repository' -SourceCommit $source -MinimumVersion '1.0.0' }
$global:LASTEXITCODE = 0
Write-Output 'PASS: initial/next/numeric patch selection, reruns, reserved drafts, version floor, paginated history and API failure rejection.'
