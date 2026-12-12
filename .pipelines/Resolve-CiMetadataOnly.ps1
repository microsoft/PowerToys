# Copyright (c) Microsoft Corporation
# The Microsoft Corporation licenses this file to you under the MIT license.
# See the LICENSE file in the project root for more information.

[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $RepoRoot,

    [Parameter(Mandatory)]
    [AllowEmptyString()]
    [string] $SourceBranch,

    [Parameter(Mandatory)]
    [AllowEmptyString()]
    [string] $SourceVersion
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false

if ($SourceBranch -cnotmatch '^refs/pull/[0-9]+/merge$' -or $SourceVersion -cnotmatch '^[0-9a-f]{40}$') {
    Write-Warning 'No GitHub PR merge commit was provided. The full build is required.'
    return $false
}

$head = & git -C $RepoRoot rev-parse --verify HEAD
if ($LASTEXITCODE -ne 0 -or $head -cne $SourceVersion) {
    Write-Warning 'The checkout does not match the requested PR merge commit. The full build is required.'
    return $false
}

$parents = (& git -C $RepoRoot show --no-patch --format=%P $head) -split ' '
if ($LASTEXITCODE -ne 0 -or $parents.Count -ne 2) {
    Write-Warning 'The PR merge parents could not be verified. The full build is required.'
    return $false
}

# Diff against the exact target parent used for the build. With rename detection off, both paths are considered.
$diffArgs = @('diff', '--quiet', '--no-ext-diff', '--no-renames', '--ignore-submodules=none', $parents[0], $head, '--')
& git -C $RepoRoot @diffArgs
if ($LASTEXITCODE -ne 1) {
    Write-Warning 'No nonempty PR diff could be verified. The full build is required.'
    return $false
}

# Explicitly exclude only non-build inputs. For example, doc/images, README.md, and NOTICE.md are used by CI.
$nonBuildPaths = @(
    '.claude'
    '.github/agents'
    '.github/CODEOWNERS'
    '.github/copilot-instructions.md'
    '.github/copilot-workspace'
    '.github/dependabot.yml'
    '.github/instructions'
    '.github/ISSUE_TEMPLATE'
    '.github/policies'
    '.github/prompts'
    '.github/pull_request_template.md'
    '.github/review-tools'
    '.github/skills'
    'AGENTS.md'
    'CODE_OF_CONDUCT.md'
    'COMMUNITY.md'
    'CONTRIBUTING.md'
    'DATA_AND_PRIVACY.md'
    'SECURITY.md'
    'SUPPORT.md'
    'doc/devdocs'
    'doc/devdocs-website'
    'doc/dsc'
    'doc/gpo'
    'doc/specs'
    'doc/thirdPartyRunPlugins.md'
)
$exclusions = $nonBuildPaths | ForEach-Object { ":(top,exclude,literal)$_" }
& git -C $RepoRoot @diffArgs '.' @exclusions
$diffResult = $LASTEXITCODE
if ($diffResult -notin 0, 1) {
    Write-Warning "Git could not classify the changed paths (exit $diffResult). The full build is required."
}
return ($diffResult -eq 0)
