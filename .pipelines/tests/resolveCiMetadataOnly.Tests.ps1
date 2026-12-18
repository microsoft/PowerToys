# Copyright (c) Microsoft Corporation
# The Microsoft Corporation licenses this file to you under the MIT license.
# See the LICENSE file in the project root for more information.

$resolver = Join-Path $PSScriptRoot '..\Resolve-CiMetadataOnly.ps1'

function Invoke-FixtureGit {
    param([string] $RepoRoot, [string[]] $Arguments)

    $result = & git -C $RepoRoot @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "Fixture Git command failed: $Arguments"
    }
    return $result
}

function New-FixtureMerge {
    param([string[]] $ChangedFiles, [switch] $MoveSourceToSkills)

    $repo = Join-Path $TestDrive ([guid]::NewGuid().ToString())
    New-Item -ItemType Directory -Path $repo | Out-Null
    Invoke-FixtureGit $repo @('init', '--quiet', '--initial-branch=main')
    Invoke-FixtureGit $repo @('config', 'user.name', 'PowerToys Tests')
    Invoke-FixtureGit $repo @('config', 'user.email', 'tests@example.invalid')
    Invoke-FixtureGit $repo @('config', 'commit.gpgsign', 'false')
    New-Item -ItemType Directory -Path (Join-Path $repo 'src') | Out-Null
    Set-Content -LiteralPath (Join-Path $repo 'src\fixture.txt') -Value 'base source'
    Invoke-FixtureGit $repo @('add', '.')
    Invoke-FixtureGit $repo @('commit', '--quiet', '-m', 'Base')
    Invoke-FixtureGit $repo @('switch', '--quiet', '-c', 'incoming')
    foreach ($file in $ChangedFiles) {
        $path = Join-Path $repo $file
        New-Item -ItemType Directory -Path (Split-Path -Parent $path) -Force | Out-Null
        Set-Content -LiteralPath $path -Value 'incoming changes'
    }
    if ($MoveSourceToSkills) {
        New-Item -ItemType Directory -Path (Join-Path $repo '.github\skills') -Force | Out-Null
        Invoke-FixtureGit $repo @('mv', 'src/fixture.txt', '.github/skills/fixture.txt')
    }
    Invoke-FixtureGit $repo @('add', '.')
    Invoke-FixtureGit $repo @('commit', '--quiet', '--allow-empty', '-m', 'Change')
    Invoke-FixtureGit $repo @('switch', '--quiet', 'main')
    Invoke-FixtureGit $repo @('merge', '--quiet', '--no-ff', 'incoming', '-m', 'PR merge')
    return $repo
}

Describe 'Resolve CI metadata-only changes' {
    It '<Scenario>' -TestCases @(
        @{ Scenario = 'skips CODEOWNERS-only changes from a depth-two checkout'; Files = @('.github\CODEOWNERS'); MetadataOnly = $true; Shallow = $true }
        @{ Scenario = 'skips nested skills and documentation changes'; Files = @('.github\skills\example\helper.ps1', 'doc\devdocs\guide.md'); MetadataOnly = $true }
        @{ Scenario = 'requires a build for mixed metadata and source changes'; Files = @('.github\CODEOWNERS', 'src\fixture.txt'); MetadataOnly = $false }
        @{ Scenario = 'requires a build for pipeline changes'; Files = @('.pipelines\v2\ci.yml'); MetadataOnly = $false }
        @{ Scenario = 'requires a build for GitHub workflow changes'; Files = @('.github\workflows\ci.yml'); MetadataOnly = $false }
        @{ Scenario = 'requires a build for assets from the documentation tree'; Files = @('doc\images\icons\fixture.png'); MetadataOnly = $false }
    ) {
        param($Scenario, $Files, $MetadataOnly, $Shallow)

        $repo = New-FixtureMerge -ChangedFiles $Files
        if ($Shallow) {
            $checkout = Join-Path $TestDrive ([guid]::NewGuid().ToString())
            Invoke-FixtureGit $repo @('clone', '--quiet', '--no-local', '--depth=2', '--no-tags', $repo, $checkout)
            $repo = $checkout
            Invoke-FixtureGit $repo @('rev-parse', '--is-shallow-repository') | Should Be 'true'
        }
        $sha = Invoke-FixtureGit $repo @('rev-parse', 'HEAD')
        & $resolver -RepoRoot $repo -SourceBranch 'refs/pull/42/merge' -SourceVersion $sha | Should Be $MetadataOnly
    }

    It 'requires a build when source is moved into an excluded folder' {
        $repo = New-FixtureMerge -MoveSourceToSkills
        $sha = Invoke-FixtureGit $repo @('rev-parse', 'HEAD')
        & $resolver -RepoRoot $repo -SourceBranch 'refs/pull/42/merge' -SourceVersion $sha | Should Be $false
    }

    It 'requires a build if the checked-out merge is not the selected commit' {
        $repo = New-FixtureMerge -ChangedFiles '.github\CODEOWNERS'
        $sha = Invoke-FixtureGit $repo @('rev-parse', 'HEAD^1')
        & $resolver -RepoRoot $repo -SourceBranch 'refs/pull/42/merge' -SourceVersion $sha -WarningAction SilentlyContinue | Should Be $false
    }

    It 'requires a build when no changes can be verified' {
        $repo = New-FixtureMerge
        $sha = Invoke-FixtureGit $repo @('rev-parse', 'HEAD')
        & $resolver -RepoRoot $repo -SourceBranch 'refs/pull/42/merge' -SourceVersion $sha -WarningAction SilentlyContinue | Should Be $false
    }
}
