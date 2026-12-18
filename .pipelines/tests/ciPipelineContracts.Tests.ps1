# Copyright (c) Microsoft Corporation
# The Microsoft Corporation licenses this file to you under the MIT license.

$pipelinesV2 = Join-Path $PSScriptRoot '..\v2'
$templates = Join-Path $pipelinesV2 'templates'

Describe 'CI pipeline caching, slimming, analysis, and installer contracts' {
    It 'uses ne(IsFork, True) for MSBuild caching across all CI pipelines' {
        $v2Files = Get-ChildItem -LiteralPath $pipelinesV2 -Filter '*.yml' -File -Recurse
        foreach ($file in $v2Files) {
            $content = Get-Content -LiteralPath $file.FullName -Raw
            $content | Should Not Match "eq\(variables\['System\.PullRequest\.IsFork'\],\s*'False'\)"
        }

        foreach ($name in @('ci.yml', 'ci-test-with-canary-webview2.yml', 'ci-using-the-latest-winappsdk.yml')) {
            $content = Get-Content -LiteralPath (Join-Path $pipelinesV2 $name) -Raw
            $content | Should Match "\$\{\{ if ne\(variables\['System\.PullRequest\.IsFork'\], 'True'\) \}\}:"
        }
    }

    It 'slims ci-nightly.yml while keeping MSBuildCache build targets identical to PR CI' {
        $pipeline = Get-Content -LiteralPath (Join-Path $templates 'pipeline-ci-build.yml') -Raw
        $pipeline | Should Match '(?m)^  - name: buildInstallers\r?\n    type: boolean\r?\n    default: true'
        $pipeline | Should Match '(?m)^  - name: buildSdk\r?\n    type: boolean\r?\n    default: true'
        $pipeline | Should Match '(?m)^  - name: publishArtifacts\r?\n    type: boolean\r?\n    default: true'
        $pipeline | Should Match '(?m)^  - name: artifactProfile\r?\n    type: string\r?\n    default: full'
        $pipeline | Should Match '\$\{\{ if eq\(parameters\.buildSdk, true\) \}\}:\r?\n    - stage: Build_SDK'

        $nightly = Get-Content -LiteralPath (Join-Path $pipelinesV2 'ci-nightly.yml') -Raw
        $nightly | Should Match '(?m)^\s+buildInstallers: false\b'
        $nightly | Should Match '(?m)^\s+buildSdk: false\b'
        $nightly | Should Match '(?m)^\s+publishArtifacts: false\b'
        $nightly | Should Match '(?m)^\s+artifactProfile: slim\b'
        $nightly | Should Not Match '(?m)^\s+runTests:\s*false\b'
    }

    It 'shares exact-key vcpkg caching without restoreKeys and preserves build key parity' {
        $vcpkgTemplate = Get-Content -LiteralPath (Join-Path $templates 'steps-cache-vcpkg.yml') -Raw
        $vcpkgTemplate | Should Match "(?m)^  - name: platform\r?\n    type: string\r?\n    default: '\$\(BuildPlatform\)'"
        $vcpkgTemplate | Should Match 'key: ''"vcpkg-archives" \| "\$\(Agent\.OS\)" \| "\$\{\{ parameters\.platform \}\}" \| "\$\(VcpkgToolVersion\)" \| "\$\(VcpkgScriptsVersion\)" \| "\$\(VcpkgMsvcToolsets\)" \| vcpkg\.json \| vcpkg-configuration\.json \| deps/vcpkg-overlays/\*\*'''
        $vcpkgTemplate | Should Match 'key: ''"vcpkg-registries" \| "\$\(Agent\.OS\)" \| vcpkg\.json'''
        $vcpkgTemplate | Should Not Match '(?mi)^\s*restoreKeys\s*:'

        $buildJob = Get-Content -LiteralPath (Join-Path $templates 'job-build-project.yml') -Raw
        $buildJob | Should Match 'template: \.\\steps-cache-vcpkg\.yml'
        # verifyNugetPackages.ps1 must stay before NuGet Cache@2 in job-build-project.yml.
        $verifyIndex = $buildJob.IndexOf('verifyNugetPackages.ps1')
        $cacheIndex = $buildJob.IndexOf('Cache nuget packages (PackageReference)')
        $verifyIndex | Should BeGreaterThan -1
        $cacheIndex | Should BeGreaterThan $verifyIndex

        $analyzeJob = Get-Content -LiteralPath (Join-Path $templates 'job-analyze-cpp.yml') -Raw
        $analyzeJob | Should Match 'key: ''"PackageReference-cpp" \| "v2" \| "\$\(Agent\.OS\)" \| Directory\.Packages\.props'''
        $analyzeJob | Should Match 'key: ''"packages\.config-cpp" \| "v2" \| "\$\(Agent\.OS\)" \| \*\*/packages\.config'''
        $analyzeJob | Should Not Match 'key: ''"PackageReference" \|'
        $analyzeJob | Should Not Match '(?mi)^\s*restoreKeys\s*:'
        $analyzeJob | Should Match '(?ms)template: steps-cache-vcpkg\.yml\r?\n\s+parameters:\r?\n\s+platform: x64'
    }

    It 'passes /p:CppAnalyzeOnly=true in job-analyze-cpp.yml' {
        $analyzeJob = Get-Content -LiteralPath (Join-Path $templates 'job-analyze-cpp.yml') -Raw
        ([regex]::Matches($analyzeJob, '/p:CppAnalyzeOnly=true')).Count | Should Be 2
    }

    It 'does not clean shared C++ outputs before building installer support DLLs' {
        $installer = Get-Content -LiteralPath (Join-Path $templates 'steps-build-installer-vnext.yml') -Raw
        $supportStep = [regex]::Match($installer, '(?ms)^  - task: VSBuild@1\r?\n    displayName: Build Shared Support DLLs.*?(?=^  - |\z)').Value
        $supportStep | Should Not BeNullOrEmpty
        $supportStep | Should Match '(?m)^\s+clean: false\b'
        $supportStep | Should Not Match '(?m)^\s+clean: true\b'
    }

    It 'uses slim artifacts only for PR CI while keeping full default for release and non-PR builds' {
        $ci = Get-Content -LiteralPath (Join-Path $pipelinesV2 'ci.yml') -Raw
        $ci | Should Match "(?ms)\$\{\{ if eq\(variables\['Build\.Reason'\], 'PullRequest'\) \}\}:\r?\n\s+artifactProfile: slim"

        $release = Get-Content -LiteralPath (Join-Path $pipelinesV2 'release.yml') -Raw
        $release | Should Not Match '\bartifactProfile\b'

        $buildJob = Get-Content -LiteralPath (Join-Path $templates 'job-build-project.yml') -Raw
        $buildJob | Should Match '(?m)^  - name: artifactProfile\r?\n    type: string\r?\n    default: full\r?\n    values:\r?\n      - full\r?\n      - slim'
        $buildJob | Should Match '(?ms)\$\{\{ if eq\(parameters\.artifactProfile, ''full''\) \}\}:\r?\n    - pwsh: \|-.*?displayName: Stage Unique Symbols \(as hard links\)'
        $buildJob | Should Match 'if \(''\$\{\{ parameters\.artifactProfile \}\}'' -eq ''slim''\)'
        $buildJob | Should Match '\$\(Build\.SourcesDirectory\)\\\$\(BuildPlatform\)\\\$\(BuildConfiguration\)'
        $buildJob | Should Match '\$\(JobOutputDirectory\)\\\$\(BuildPlatform\)\\\$\(BuildConfiguration\)\\\$\(BuildPlatform\)\\\$\(BuildConfiguration\)'
    }

    It 'stages only *UITest* folders in slim mode while leaving product and non-UI test outputs in place' {
        $buildJob = Get-Content -LiteralPath (Join-Path $templates 'job-build-project.yml') -Raw
        $match = [regex]::Match($buildJob, '(?m)^      - pwsh: \|-\r?\n(?<body>(?:^ {10}[^\r\n]*\r?\n|^ *\r?\n)+)^        displayName: Stage UI test outputs \(slim\)')
        $match.Success | Should Be $true

        $caseRoot = Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))
        $srcRoot = Join-Path $caseRoot 'src'
        $outRoot = Join-Path $caseRoot 'artifact\build-x64-Release'
        $productDir = Join-Path $srcRoot 'x64\Release'
        $testsDir = Join-Path $productDir 'tests'
        $null = New-Item -ItemType Directory -Path (Join-Path $testsDir 'ColorPicker.UITests\net10.0-windows') -Force
        $null = New-Item -ItemType Directory -Path (Join-Path $testsDir 'MouseWithoutBorders.UITests\Payload') -Force
        $null = New-Item -ItemType Directory -Path (Join-Path $testsDir 'ColorPicker.UnitTests') -Force
        $null = New-Item -ItemType Directory -Path (Join-Path $testsDir 'FancyZones.FuzzTests') -Force
        $null = New-Item -ItemType Directory -Path $outRoot -Force
        Set-Content -LiteralPath (Join-Path $productDir 'PowerToys.exe') -Value 'product'
        Set-Content -LiteralPath (Join-Path $productDir 'PowerToys.MouseWithoutBorders.dll') -Value 'mwb'
        Set-Content -LiteralPath (Join-Path $testsDir 'ColorPicker.UITests\net10.0-windows\ColorPicker.UITests.exe') -Value 'uitest'
        Set-Content -LiteralPath (Join-Path $testsDir 'MouseWithoutBorders.UITests\MouseWithoutBorders.UITests.exe') -Value 'mwb-uitest'
        Set-Content -LiteralPath (Join-Path $testsDir 'ColorPicker.UnitTests\ColorPicker.UnitTests.dll') -Value 'unittest'
        Set-Content -LiteralPath (Join-Path $testsDir 'FancyZones.FuzzTests\FancyZones.FuzzTests.exe') -Value 'fuzztest'

        $body = [regex]::Replace($match.Groups['body'].Value, '(?m)^ {10}', '').
            Replace('$(Build.SourcesDirectory)', $srcRoot).
            Replace('$(JobOutputDirectory)', $outRoot).
            Replace('$(BuildPlatform)', 'x64').
            Replace('$(BuildConfiguration)', 'Release')
        & ([scriptblock]::Create($body))

        # Product binaries and non-UI test folders stay in source output directory (needed by MWB preparation).
        Test-Path -LiteralPath (Join-Path $productDir 'PowerToys.exe') | Should Be $true
        Test-Path -LiteralPath (Join-Path $productDir 'PowerToys.MouseWithoutBorders.dll') | Should Be $true
        Test-Path -LiteralPath (Join-Path $testsDir 'ColorPicker.UnitTests\ColorPicker.UnitTests.dll') | Should Be $true
        Test-Path -LiteralPath (Join-Path $testsDir 'FancyZones.FuzzTests\FancyZones.FuzzTests.exe') | Should Be $true

        # Only *UITest* folders are staged under x64\Release\tests\.
        Test-Path -LiteralPath (Join-Path $outRoot 'x64\Release\tests\ColorPicker.UITests\net10.0-windows\ColorPicker.UITests.exe') | Should Be $true
        Test-Path -LiteralPath (Join-Path $outRoot 'x64\Release\tests\MouseWithoutBorders.UITests\MouseWithoutBorders.UITests.exe') | Should Be $true
        Test-Path -LiteralPath (Join-Path $outRoot 'x64\Release\PowerToys.exe') | Should Be $false
        Test-Path -LiteralPath (Join-Path $outRoot 'x64\Release\tests\ColorPicker.UnitTests') | Should Be $false
        Test-Path -LiteralPath (Join-Path $outRoot 'x64\Release\tests\FancyZones.FuzzTests') | Should Be $false
    }
}
