# Copyright (c) Microsoft Corporation
# The Microsoft Corporation licenses this file to you under the MIT license.
# See the LICENSE file in the project root for more information.

Describe 'PowerToys CI path filters' {
    $ci = Get-Content (Join-Path $PSScriptRoot '..\v2\ci.yml') -Raw
    $exclusions = @{}
    foreach ($event in 'trigger', 'pr') {
        $settings = [regex]::Match($ci, "(?m)^${event}:\r?\n((?:  [^\r\n]*\r?\n)*)").Groups[1].Value
        $paths = [regex]::Match($settings, '(?m)^  paths:\r?\n    exclude:\r?\n((?:      - [^\r\n]+\r?\n)+)').Groups[1].Value
        $exclusions[$event] = @([regex]::Matches($paths, '(?m)^      - ([^\r\n]+)') | ForEach-Object { $_.Groups[1].Value })
    }

    It 'keeps push and PR exclusions in sync' {
        ($exclusions['trigger'] -join "`n") -ceq ($exclusions['pr'] -join "`n") | Should Be $true
    }

    It '<Scenario>' -TestCases @(
        @{ Scenario = 'skips a CODEOWNERS-only change'; Paths = @('.github/CODEOWNERS'); ShouldBuild = $false }
        @{ Scenario = 'skips nested skill changes'; Paths = @('.github/skills/ui-tests-local-vm/scripts/Initialize-LocalVmHost.ps1'); ShouldBuild = $false }
        @{ Scenario = 'skips documentation and contributor guide changes'; Paths = @('doc/devdocs/core/architecture.md', 'AGENTS.md'); ShouldBuild = $false }
        @{ Scenario = 'builds when a mixed change touches source'; Paths = @('.github/CODEOWNERS', 'src/settings-ui/Settings.UI/PowerToys.Settings.csproj'); ShouldBuild = $true }
        @{ Scenario = 'builds for Azure pipeline changes'; Paths = @('.pipelines/v2/ci.yml'); ShouldBuild = $true }
        @{ Scenario = 'builds for GitHub workflow changes'; Paths = @('.github/workflows/spelling2.yml'); ShouldBuild = $true }
        @{ Scenario = 'builds for a documentation-tree icon used by Settings'; Paths = @('doc/images/icons/AdvancedPaste.png'); ShouldBuild = $true }
        @{ Scenario = 'builds for the third-party notice checked by CI'; Paths = @('NOTICE.md'); ShouldBuild = $true }
    ) {
        param($Scenario, $Paths, $ShouldBuild)

        foreach ($event in 'trigger', 'pr') {
            # Azure's excludes-only path filters include all paths not explicitly excluded.
            $included = @($Paths | Where-Object {
                $path = $_
                -not ($exclusions[$event] | Where-Object { $path -ceq $_ -or $path.StartsWith("$_/", [StringComparison]::Ordinal) })
            })
            ($included.Count -gt 0) | Should Be $ShouldBuild
        }
    }
}
