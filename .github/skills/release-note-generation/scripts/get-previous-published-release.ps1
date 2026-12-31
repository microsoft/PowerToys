<#
.SYNOPSIS
    Selects the published PowerToys release immediately preceding a candidate.

.DESCRIPTION
    Includes stable releases and prereleases, excludes drafts and the target
    tag, and selects the latest release published before the candidate build
    entered the queue. Prefers published releases on the same Major.Minor
    release train as TargetTag (and, when SourceBranch is supplied, the
    matching branch track on that train) before falling back to the latest
    published release overall for the first preview of a new minor version.

.EXAMPLE
    .\get-previous-published-release.ps1 -TargetTag v0.104.3631 -QueuedAt 2026-12-30T14:00:29Z -SourceBranch refs/heads/main
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$TargetTag,
    [Parameter(Mandatory)][datetime]$QueuedAt,
    [ValidateSet("", "refs/heads/main", "refs/heads/stable")][string]$SourceBranch = "",
    [string]$Repo = "microsoft/PowerToys",
    [string]$RepoPath = (Resolve-Path (Join-Path $PSScriptRoot "..\..\..\..")).Path,
    [string]$OutputPath,
    [string]$ReleasesJsonPath,
    [switch]$SkipSourceCommitResolution
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

function Get-ReleaseMinorTrain {
    param([string]$Tag)

    if ($Tag -match "^v?(\d+)\.(\d+)\.") {
        return [version]::new([int]$matches[1], [int]$matches[2])
    }
    return $null
}

function Get-ReleaseTrack {
    param(
        [Parameter(Mandatory)]$Release,
        $Manifest = $null
    )

    if ($Manifest -and $Manifest.sourceBranch) {
        $manifestBranch = [string]$Manifest.sourceBranch
        if ($manifestBranch -eq "refs/heads/main" -or $manifestBranch -eq "refs/heads/stable") {
            return $manifestBranch
        }
    }

    if (-not [bool]$Release.prerelease) {
        return "refs/heads/stable"
    }

    $name = [string]$Release.name
    if ($name -match "^Release preview\b") {
        return "refs/heads/stable"
    }
    if ($name -match "^(?:Dev|Development) preview\b") {
        return "refs/heads/main"
    }

    if ($Release.PSObject.Properties["target_commitish"]) {
        $targetRef = [string]$Release.target_commitish
        if ($targetRef -eq "stable" -or $targetRef -eq "refs/heads/stable") {
            return "refs/heads/stable"
        }
        if ($targetRef -eq "main" -or $targetRef -eq "refs/heads/main") {
            return "refs/heads/main"
        }
    }

    return $null
}

function Select-BaselineCandidate {
    param(
        [Parameter(Mandatory)][object[]]$Candidates,
        [string]$SourceBranch = ""
    )

    if (-not $SourceBranch) {
        return $Candidates[0]
    }

    foreach ($candidate in $Candidates) {
        $manifest = Get-ReleaseManifest -Release $candidate
        $track = Get-ReleaseTrack -Release $candidate -Manifest $manifest

        # Never silently skip a newer unclassifiable release, and never skip past
        # a newer non-prerelease (GA or promoted preview) on the selected train.
        if ($null -eq $track -or $track -eq $SourceBranch -or -not [bool]$candidate.prerelease) {
            return $candidate
        }
    }

    return $Candidates[0]
}

function Get-Releases {
    if ($ReleasesJsonPath) {
        return @(Get-Content -LiteralPath $ReleasesJsonPath -Raw | ConvertFrom-Json)
    }

    if (-not (Get-Command gh -ErrorAction SilentlyContinue)) {
        throw "GitHub CLI ('gh') is required. Install it and run 'gh auth login'."
    }

    $json = gh api --paginate --slurp "repos/$Repo/releases?per_page=100"
    if ($LASTEXITCODE -ne 0) {
        throw "Failed to list releases for $Repo."
    }

    $pages = $json | ConvertFrom-Json
    $all = @()
    foreach ($page in @($pages)) {
        $all += @($page)
    }
    return $all
}

function Get-ReleaseManifest {
    param([Parameter(Mandatory)]$Release)

    if ($ReleasesJsonPath -or -not $Release.assets) {
        return $null
    }

    $manifestAsset = @($Release.assets | Where-Object { $_.name -eq "release-manifest.json" }) | Select-Object -First 1
    if (-not $manifestAsset) {
        return $null
    }

    $temporaryDirectory = Join-Path ([System.IO.Path]::GetTempPath()) "pt-release-manifest-$([Guid]::NewGuid().ToString('N'))"
    try {
        New-Item -ItemType Directory -Path $temporaryDirectory -Force | Out-Null
        gh release download $Release.tag_name `
            --repo $Repo `
            --pattern "release-manifest.json" `
            --dir $temporaryDirectory `
            --clobber | Out-Null
        if ($LASTEXITCODE -ne 0) {
            return $null
        }

        $path = Join-Path $temporaryDirectory "release-manifest.json"
        if (Test-Path -LiteralPath $path) {
            return Get-Content -LiteralPath $path -Raw | ConvertFrom-Json
        }
        return $null
    }
    finally {
        Remove-Item -LiteralPath $temporaryDirectory -Recurse -Force -ErrorAction SilentlyContinue
    }
}

function Resolve-ReleaseCommit {
    param(
        [Parameter(Mandatory)]$Release,
        $Manifest
    )

    if ($Manifest -and [string]$Manifest.sourceCommit -match "^[0-9a-fA-F]{40}$") {
        return ([string]$Manifest.sourceCommit).ToLowerInvariant()
    }

    if ([string]$Release.target_commitish -match "^[0-9a-fA-F]{40}$") {
        return ([string]$Release.target_commitish).ToLowerInvariant()
    }

    if ($RepoPath -and (Test-Path -LiteralPath $RepoPath)) {
        $tagCommit = git -C $RepoPath rev-parse --verify "$($Release.tag_name)^{commit}" 2>$null
        if ($LASTEXITCODE -eq 0 -and [string]$tagCommit -match "^[0-9a-fA-F]{40}$") {
            return ([string]$tagCommit).Trim().ToLowerInvariant()
        }
    }

    if (-not $ReleasesJsonPath) {
        $commit = gh api "repos/$Repo/commits/$($Release.tag_name)" --jq ".sha" 2>$null
        if ($LASTEXITCODE -eq 0 -and [string]$commit -match "^[0-9a-fA-F]{40}$") {
            return ([string]$commit).Trim().ToLowerInvariant()
        }
    }

    throw "Could not resolve an immutable source commit for release '$($Release.tag_name)'."
}

$candidateQueueTime = $QueuedAt.ToUniversalTime()
$eligible = @(
    Get-Releases |
        Where-Object {
            -not [bool]$_.draft -and
            [string]$_.tag_name -ne $TargetTag -and
            $_.published_at -and
            ([datetime]$_.published_at).ToUniversalTime() -lt $candidateQueueTime
        } |
        Sort-Object { ([datetime]$_.published_at).ToUniversalTime() } -Descending
)

if ($eligible.Count -eq 0) {
    throw "No published PowerToys release predates candidate queue time $($candidateQueueTime.ToString('o'))."
}

$targetTrain = Get-ReleaseMinorTrain -Tag $TargetTag
$sameTrain = @(
    if ($targetTrain) {
        $eligible | Where-Object { (Get-ReleaseMinorTrain -Tag ([string]$_.tag_name)) -eq $targetTrain }
    }
)

if ($sameTrain.Count -gt 0) {
    $release = Select-BaselineCandidate -Candidates $sameTrain -SourceBranch $SourceBranch
}
elseif ($targetTrain) {
    $priorTrains = @(
        $eligible |
            ForEach-Object { Get-ReleaseMinorTrain -Tag ([string]$_.tag_name) } |
            Where-Object { $null -ne $_ -and $_ -lt $targetTrain } |
            Sort-Object -Descending -Unique
    )
    if ($priorTrains.Count -gt 0) {
        $highestPriorTrain = $priorTrains[0]
        $priorTrainCandidates = @($eligible | Where-Object { (Get-ReleaseMinorTrain -Tag ([string]$_.tag_name)) -eq $highestPriorTrain })
        $release = Select-BaselineCandidate -Candidates $priorTrainCandidates -SourceBranch $SourceBranch
    }
    else {
        $release = Select-BaselineCandidate -Candidates $eligible -SourceBranch $SourceBranch
    }
}
else {
    $release = Select-BaselineCandidate -Candidates $eligible -SourceBranch $SourceBranch
}
$manifest = Get-ReleaseManifest -Release $release
$sourceCommit = if ($SkipSourceCommitResolution) {
    $null
}
else {
    Resolve-ReleaseCommit -Release $release -Manifest $manifest
}

$resolvedSourceBranch = $null
if ($manifest -and $manifest.sourceBranch) {
    $resolvedSourceBranch = [string]$manifest.sourceBranch
}

$result = [ordered]@{
    schemaVersion = 1
    tag = [string]$release.tag_name
    name = [string]$release.name
    publishedAt = ([datetime]$release.published_at).ToUniversalTime().ToString("o")
    prerelease = [bool]$release.prerelease
    url = if ($release.html_url) { [string]$release.html_url } else { $null }
    sourceBranch = $resolvedSourceBranch
    sourceCommit = $sourceCommit
    source = if ($manifest) { "release-manifest" } else { "release-tag" }
}

if ($OutputPath) {
    $parent = Split-Path -Parent $OutputPath
    if ($parent) {
        New-Item -ItemType Directory -Path $parent -Force | Out-Null
    }
    $result | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $OutputPath -Encoding utf8
}

[pscustomobject]$result
