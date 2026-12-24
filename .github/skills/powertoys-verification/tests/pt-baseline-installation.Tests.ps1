# Copyright (c) Microsoft Corporation. All rights reserved.
# Licensed under the MIT license. See LICENSE file in the project root for full license information.

$scriptPath = Join-Path $PSScriptRoot '..\scripts\pt-baseline-installation.ps1'

function Assert-TestThrows {
    param(
        [Parameter(Mandatory)][scriptblock]$Action,
        [string]$ExpectedPattern = ''
    )

    $caught = $null
    try {
        & $Action | Out-Null
    }
    catch {
        $caught = $_
    }
    ($null -ne $caught) | Should Be $true
    if ($ExpectedPattern) {
        $caught.Exception.Message | Should Match $ExpectedPattern
    }
}

function New-MockSelection {
    param(
        [Parameter(Mandatory)][string]$Version,
        [string]$Tag = '',
        [string]$Scope = 'PerUser',
        [string]$Architecture = 'x64',
        [string]$SourceKind = 'GitHubRelease',
        [string]$LocalSourcePath = '',
        [string]$Sha256 = ('A' * 64)
    )

    $resolvedTag = if ($Tag) { $Tag } else { "v$($Version -replace '\.0$', '')" }
    $prefix = if ($Scope -eq 'PerUser') { 'PowerToysUserSetup' } else { 'PowerToysSetup' }
    $assetName = "$prefix-$Version-$Architecture.exe"
    $url = if ($SourceKind -eq 'GitHubRelease') {
        "https://github.com/microsoft/PowerToys/releases/download/$resolvedTag/$assetName"
    } else {
        ''
    }
    [pscustomobject]@{
        SourceKind      = $SourceKind
        Version         = $Version
        Channel         = if ($SourceKind -eq 'LocalValidatedInstaller') { 'LocalCandidate' } else { 'DevPreview' }
        Architecture    = $Architecture
        Scope           = $Scope
        Tag             = $resolvedTag
        Commit          = ('1' * 40)
        BuildId         = if ($SourceKind -eq 'LocalValidatedInstaller') { '168920916' } else { '' }
        AssetName       = $assetName
        LocalSourcePath = $LocalSourcePath
        Url             = $url
        Size            = [long]1024
        Digest          = "sha256:$Sha256"
        ReleaseId       = $null
        AssetId         = $null
    }
}

function New-MockInstallation {
    param(
        [bool]$Installed = $true,
        [string]$Version = '0.103.3551.0',
        [string]$Architecture = 'x64',
        [string]$Scope = 'PerUser',
        [string]$Path = 'C:\Users\tester\AppData\Local\PowerToys\PowerToys.exe',
        [string]$Sha256 = ''
    )

    if (-not $Installed) {
        return [pscustomobject]@{
            Installed = $false; Version = ''; Architecture = ''; Scope = ''; Path = ''; Sha256 = ''
        }
    }
    $resolvedHash = if ($Sha256) { $Sha256 } else { ($Version.Replace('.', '') + ('0' * 64)).Substring(0, 64).ToUpperInvariant() }
    [pscustomobject]@{
        Installed    = $true
        Version      = $Version
        Architecture = $Architecture
        Scope        = $Scope
        Path         = $Path
        Sha256       = $resolvedHash
        RegistryKey  = 'CurrentUser\Registry64\mock-bundle'
    }
}

Describe 'Resolve-PtLocalReleaseInstaller and Assert-PtBaselineInstaller' {
    BeforeAll {
        . $scriptPath
    }

    It 'rejects invalid ExpectedSha256 format before touching disk' {
        Assert-TestThrows -ExpectedPattern '64-character hexadecimal SHA-256' -Action {
            Resolve-PtLocalReleaseInstaller -Path 'C:\nonexistent\PowerToysUserSetup-0.104.3561.0-x64.exe' `
                -Version '0.104.3561.0' -ExpectedSha256 'not-a-hash' -Architecture x64 -Scope PerUser
        }
    }

    It 'rejects non-matching tag version' {
        Assert-TestThrows -ExpectedPattern 'tag does not match' -Action {
            Resolve-PtLocalReleaseInstaller -Path 'C:\nonexistent\PowerToysUserSetup-0.104.3561.0-x64.exe' `
                -Version '0.104.3561.0' -Tag 'v0.103.3551' -ExpectedSha256 ('B' * 64) -Architecture x64 -Scope PerUser
        }
    }

    It 'rejects unsigned local installer file' {
        $tempDir = Join-Path $env:TEMP ("pt-local-installer-test-" + [guid]::NewGuid().ToString('N'))
        New-Item -ItemType Directory -Path $tempDir -Force | Out-Null
        try {
            $exePath = Join-Path $tempDir 'PowerToysUserSetup-0.104.3561.0-x64.exe'
            [IO.File]::WriteAllBytes($exePath, [Text.Encoding]::UTF8.GetBytes('not-a-signed-pe'))
            $hash = (Get-FileHash -LiteralPath $exePath -Algorithm SHA256).Hash

            Assert-TestThrows -ExpectedPattern 'valid Microsoft Authenticode signature' -Action {
                Resolve-PtLocalReleaseInstaller -Path $exePath -Version '0.104.3561.0' `
                    -Tag 'v0.104.3561' -ExpectedSha256 $hash -Architecture x64 -Scope PerUser
            }
        }
        finally {
            Remove-Item -LiteralPath $tempDir -Recurse -Force -ErrorAction SilentlyContinue
        }
    }

    It 'rejects LocalValidatedInstaller when expected digest is missing or URL is set' {
        $tempDir = Join-Path $env:TEMP ("pt-assert-installer-test-" + [guid]::NewGuid().ToString('N'))
        New-Item -ItemType Directory -Path $tempDir -Force | Out-Null
        try {
            $exePath = Join-Path $tempDir 'PowerToysUserSetup-0.104.3561.0-x64.exe'
            [IO.File]::WriteAllBytes($exePath, [Text.Encoding]::UTF8.GetBytes('stub-installer'))
            $hash = (Get-FileHash -LiteralPath $exePath -Algorithm SHA256).Hash
            $len = (Get-Item -LiteralPath $exePath).Length

            Mock Get-AuthenticodeSignature {
                [pscustomobject]@{
                    Status            = 'Valid'
                    SignerCertificate = [pscustomobject]@{ Subject = 'CN=Microsoft Corporation, O=Microsoft Corporation, L=Redmond, S=Washington, C=US' }
                }
            }
            Mock Get-Item {
                [pscustomobject]@{
                    FullName    = $exePath
                    Name        = 'PowerToysUserSetup-0.104.3561.0-x64.exe'
                    Length      = $len
                    Attributes  = [IO.FileAttributes]::Normal
                    VersionInfo = [pscustomobject]@{ FileVersion = '0.104.3561.0' }
                }
            }

            $validSelection = New-MockSelection -Version '0.104.3561.0' -Tag 'v0.104.3561' -SourceKind 'LocalValidatedInstaller' -LocalSourcePath $exePath -Sha256 $hash
            $validSelection.Size = $len
            Assert-PtBaselineInstaller ([pscustomobject]@{ Path = $exePath; Selection = $validSelection; Sha256 = $hash })

            $noDigest = $validSelection.PSObject.Copy()
            $noDigest.Digest = ''
            Assert-TestThrows -ExpectedPattern 'explicit SHA-256 digest' -Action {
                Assert-PtBaselineInstaller ([pscustomobject]@{ Path = $exePath; Selection = $noDigest; Sha256 = $hash })
            }

            $withUrl = $validSelection.PSObject.Copy()
            $withUrl.Url = 'https://example.invalid/installer.exe'
            Assert-TestThrows -ExpectedPattern 'must not specify a download URL' -Action {
                Assert-PtBaselineInstaller ([pscustomobject]@{ Path = $exePath; Selection = $withUrl; Sha256 = $hash })
            }

            $githubBadUrl = New-MockSelection -Version '0.104.3561.0' -Tag 'v0.104.3561' -SourceKind 'GitHubRelease' -Sha256 $hash
            $githubBadUrl.Size = $len
            $githubBadUrl.Url = 'https://evil.example/PowerToysUserSetup-0.104.3561.0-x64.exe'
            Assert-TestThrows -ExpectedPattern 'Non-official installer source' -Action {
                Assert-PtBaselineInstaller ([pscustomobject]@{ Path = $exePath; Selection = $githubBadUrl; Sha256 = $hash })
            }
        }
        finally {
            Remove-Item -LiteralPath $tempDir -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
}

Describe 'New-PtReleaseComparisonPlan' {
    BeforeAll {
        . $scriptPath
    }

    It 'plans zero baseline switch and zero uninstall when Original matches Baseline with KeepTarget and Target > Baseline' {
        Mock Get-PtBaselineInstallation { New-MockInstallation -Version '0.103.3551.0' }
        $baseline = New-MockSelection -Version '0.103.3551.0' -SourceKind 'GitHubRelease'
        $target = New-MockSelection -Version '0.104.3561.0' -SourceKind 'LocalValidatedInstaller' -LocalSourcePath 'C:\assets\PowerToysUserSetup-0.104.3561.0-x64.exe'

        $plan = New-PtReleaseComparisonPlan -Baseline $baseline -Target $target -PostRunAction KeepTarget
        $plan.Schema | Should Be 'pt-release-comparison-plan/v1'
        $plan.SwitchToBaselineRequired | Should Be $false
        $plan.TargetUpgradeInPlace | Should Be $true
        $plan.OriginalMatchesBaseline | Should Be $true
        $plan.OriginalMatchesTarget | Should Be $false
        $plan.UninstallPlanned | Should Be $false
    }

    It 'plans baseline switch and uninstall when Original matches Target (needs downgrade to baseline then upgrade back)' {
        Mock Get-PtBaselineInstallation { New-MockInstallation -Version '0.104.3561.0' }
        $baseline = New-MockSelection -Version '0.103.3551.0' -SourceKind 'GitHubRelease'
        $target = New-MockSelection -Version '0.104.3561.0' -SourceKind 'LocalValidatedInstaller' -LocalSourcePath 'C:\assets\PowerToysUserSetup-0.104.3561.0-x64.exe'

        $plan = New-PtReleaseComparisonPlan -Baseline $baseline -Target $target -PostRunAction RestoreOriginal
        $plan.SwitchToBaselineRequired | Should Be $true
        $plan.TargetUpgradeInPlace | Should Be $true
        $plan.OriginalMatchesTarget | Should Be $true
        $plan.UninstallPlanned | Should Be $true
    }

    It 'rejects same Baseline and Target versions, cross-scope, and cross-architecture plans' {
        Mock Get-PtBaselineInstallation { New-MockInstallation -Version '0.103.3551.0' -Scope PerUser -Architecture x64 }
        $b = New-MockSelection -Version '0.103.3551.0'
        $same = New-MockSelection -Version '0.103.3551.0' -SourceKind 'LocalValidatedInstaller' -LocalSourcePath 'C:\a.exe'
        $machine = New-MockSelection -Version '0.104.3561.0' -Scope PerMachine
        $arm64 = New-MockSelection -Version '0.104.3561.0' -Architecture arm64

        Assert-TestThrows -ExpectedPattern 'distinct PowerToys versions' -Action {
            New-PtReleaseComparisonPlan -Baseline $b -Target $same
        }
        Assert-TestThrows -ExpectedPattern 'same installation scope' -Action {
            New-PtReleaseComparisonPlan -Baseline $b -Target $machine
        }
        Assert-TestThrows -ExpectedPattern 'same architecture' -Action {
            New-PtReleaseComparisonPlan -Baseline $b -Target $arm64
        }
    }
}

Describe 'Invoke-PtReleaseComparison end-to-end state machine' {
    BeforeAll {
        . $scriptPath
    }

    It 'switches Original (Target) -> uninstall + install Baseline -> Phase 1 -> in-place upgrade to Target -> Phase 2 -> zero extra reinstall at RestoreOriginal' {
        $script:currentInstall = New-MockInstallation -Version '0.104.3561.0'
        $script:ops = [Collections.Generic.List[string]]::new()
        $recoveryDir = Join-Path $env:LOCALAPPDATA ('PowerToys-Verification-Test-' + [guid]::NewGuid().ToString('N'))

        Mock Get-PtBaselineInstallation { $script:currentInstall }
        Mock Get-PtBaselineBootState { [pscustomobject]@{ Boot = '2026-12-24T00:00:00.0000000Z'; RebootPending = $false } }
        Mock Assert-PtBaselineQuiescent { }
        Mock Assert-PtBaselineInstaller { }
        Mock Save-PtBaselineInstaller {
            param($Selection, $Directory)
            [void][IO.Directory]::CreateDirectory($Directory)
            $p = Join-Path $Directory $Selection.AssetName
            [IO.File]::WriteAllText($p, $Selection.Version)
            [pscustomobject]@{ Path = $p; Selection = $Selection; Sha256 = $Selection.Digest.Substring(7) }
        }
        Mock Invoke-PtBaselineInstaller {
            param($Session, $Artifact, $Operation)
            $Session.InstallationTouched = $true
            $Session.Installer = [pscustomobject]@{ Operation = $Operation; Path = $Artifact.Path; ProcessId = 42; StartTimeUtc = '2026-12-24T00:01:00Z'; Completed = $true; LaunchFailed = $false; ExitCode = 0 }
            $script:ops.Add("$Operation`:$($Artifact.Selection.Version)")
            if ($Operation -eq 'Uninstall') {
                $script:currentInstall = New-MockInstallation -Installed $false
            }
            else {
                $script:currentInstall = New-MockInstallation -Version $Artifact.Selection.Version
            }
            Save-PtBaselineSession $Session 'InstallerCompleted'
        }
        Mock Confirm-PtBaselineRuntime {
            param($Installation, $ProcessId)
            [pscustomobject]@{ ProcessId = $ProcessId; StartTimeUtc = '2026-12-24T00:02:00Z'; Binary = $Installation }
        }
        Mock Assert-PtBaselineRollbackMaterial { }

        $baseline = New-MockSelection -Version '0.103.3551.0' -SourceKind 'GitHubRelease'
        $target = New-MockSelection -Version '0.104.3561.0' -SourceKind 'LocalValidatedInstaller' -LocalSourcePath 'C:\assets\PowerToysUserSetup-0.104.3561.0-x64.exe'

        try {
            $res = Invoke-PtReleaseComparison `
                -AcquirePlan { New-PtReleaseComparisonPlan -Baseline $baseline -Target $target -PostRunAction RestoreOriginal } `
                -Directory $recoveryDir `
                -PreserveState {
                    param($dir)
                    $r = Join-Path $dir 'orig.json'
                    '{"ok":true}' | Set-Content -LiteralPath $r
                    $r
                } `
                -Quiesce { param($s) $script:ops.Add('Quiesce') } `
                -StartRuntime { param($s) 1234 } `
                -CaptureBaseline {
                    param($s)
                    $script:ops.Add("Phase1:$($script:currentInstall.Version)")
                    [pscustomobject]@{ Status = 'Captured'; Staged = @('PR52585') }
                } `
                -CaptureTarget {
                    param($s, $prev)
                    $script:ops.Add("Phase2:$($script:currentInstall.Version)")
                    [pscustomobject]@{ Verified = 1; BaselineStatus = $prev.BaselineStatus }
                } `
                -RestoreState { param($r, $s) $script:ops.Add('RestoreState') } `
                -VerifyState { param($r, $s) $true } `
                -VaultReader { @() } `
                -AllowInstall

            $res.BaselineStatus | Should Be 'Captured'
            $res.TargetTransitioned | Should Be $true
            $res.TargetExecuted | Should Be $true
            $res.TargetError | Should BeNullOrEmpty
            $res.FinalInstallation | Should Be 'Original'
            $res.Recovery.Restored | Should Be $true

            ($script:ops -join ' -> ') | Should Be 'Quiesce -> Uninstall:0.104.3561.0 -> Install:0.103.3551.0 -> Phase1:0.103.3551.0 -> Quiesce -> Install:0.104.3561.0 -> Phase2:0.104.3561.0 -> Quiesce -> RestoreState'

            $verifiedSession = Get-PtBaselineSession -Directory $recoveryDir
            $verifiedSession.Schema | Should Be 'pt-release-comparison-session/v1'
            $verifiedSession.Phase | Should Be 'Restored'
        }
        finally {
            Remove-Item -LiteralPath $recoveryDir -Recurse -Force -ErrorAction SilentlyContinue
        }
    }

    It 'runs zero uninstalls when Original == Baseline and PostRunAction == KeepTarget even with at-risk PasswordVault credentials' {
        $script:currentInstall = New-MockInstallation -Version '0.103.3551.0'
        $script:ops = [Collections.Generic.List[string]]::new()
        $recoveryDir = Join-Path $env:LOCALAPPDATA ('PowerToys-Verification-Test-' + [guid]::NewGuid().ToString('N'))
        $vaultEntries = @([pscustomobject]@{ Resource = 'https://platform.openai.com/api-keys'; UserName = 'PowerToys_AdvancedPaste_OpenAI' })

        Mock Get-PtBaselineInstallation { $script:currentInstall }
        Mock Get-PtBaselineBootState { [pscustomobject]@{ Boot = '2026-12-24T00:00:00.0000000Z'; RebootPending = $false } }
        Mock Assert-PtBaselineQuiescent { }
        Mock Assert-PtBaselineInstaller { }
        Mock Assert-PtBaselinePreinstalledProvenance { }
        Mock Save-PtBaselineInstaller {
            param($Selection, $Directory)
            [void][IO.Directory]::CreateDirectory($Directory)
            $p = Join-Path $Directory $Selection.AssetName
            [IO.File]::WriteAllText($p, $Selection.Version)
            [pscustomobject]@{ Path = $p; Selection = $Selection; Sha256 = $Selection.Digest.Substring(7) }
        }
        Mock Invoke-PtBaselineInstaller {
            param($Session, $Artifact, $Operation)
            $Session.InstallationTouched = $true
            $Session.Installer = [pscustomobject]@{ Operation = $Operation; Path = $Artifact.Path; ProcessId = 42; StartTimeUtc = '2026-12-24T00:01:00Z'; Completed = $true; LaunchFailed = $false; ExitCode = 0 }
            $script:ops.Add("$Operation`:$($Artifact.Selection.Version)")
            $script:currentInstall = New-MockInstallation -Version $Artifact.Selection.Version
            Save-PtBaselineSession $Session 'InstallerCompleted'
        }
        Mock Confirm-PtBaselineRuntime {
            param($Installation, $ProcessId)
            [pscustomobject]@{ ProcessId = $ProcessId; StartTimeUtc = '2026-12-24T00:02:00Z'; Binary = $Installation }
        }

        $baseline = New-MockSelection -Version '0.103.3551.0' -SourceKind 'GitHubRelease'
        $target = New-MockSelection -Version '0.104.3561.0' -SourceKind 'LocalValidatedInstaller' -LocalSourcePath 'C:\assets\PowerToysUserSetup-0.104.3561.0-x64.exe'

        try {
            $res = Invoke-PtReleaseComparison `
                -AcquirePlan { New-PtReleaseComparisonPlan -Baseline $baseline -Target $target -PostRunAction KeepTarget } `
                -Directory $recoveryDir `
                -PreserveState {
                    param($dir)
                    $r = Join-Path $dir 'orig.json'
                    '{"ok":true}' | Set-Content -LiteralPath $r
                    $r
                } `
                -Quiesce { param($s) $script:ops.Add('Quiesce') } `
                -StartRuntime { param($s) 1234 } `
                -CaptureBaseline {
                    param($s)
                    $script:ops.Add("Phase1:$($script:currentInstall.Version)")
                    [pscustomobject]@{ Status = 'Reproduced' }
                } `
                -CaptureTarget {
                    param($s, $prev)
                    $script:ops.Add("Phase2:$($script:currentInstall.Version)")
                    [pscustomobject]@{ Verified = 1 }
                } `
                -RestoreState { param($r, $s) $script:ops.Add('RestoreState') } `
                -VerifyState { param($r, $s) $true } `
                -VaultReader { $vaultEntries } `
                -AllowInstall

            $res.FinalInstallation | Should Be 'Target'
            $res.Recovery.Restored | Should Be $true
            $script:currentInstall.Version | Should Be '0.104.3561.0'
            ($script:ops -join ' -> ') | Should Be 'Phase1:0.103.3551.0 -> Quiesce -> Install:0.104.3561.0 -> Phase2:0.104.3561.0 -> Quiesce -> RestoreState'
        }
        finally {
            Remove-Item -LiteralPath $recoveryDir -Recurse -Force -ErrorAction SilentlyContinue
        }
    }

    It 'refuses uninstall when at-risk PasswordVault credentials exist without -AllowCredentialPreservation' {
        $script:currentInstall = New-MockInstallation -Version '0.102.0.0'
        $recoveryDir = Join-Path $env:LOCALAPPDATA ('PowerToys-Verification-Test-' + [guid]::NewGuid().ToString('N'))
        $vaultEntries = @([pscustomobject]@{ Resource = 'https://platform.openai.com/api-keys'; UserName = 'PowerToys_AdvancedPaste_OpenAI' })

        Mock Get-PtBaselineInstallation { $script:currentInstall }
        Mock Get-PtBaselineBootState { [pscustomobject]@{ Boot = '2026-12-24T00:00:00.0000000Z'; RebootPending = $false } }

        $baseline = New-MockSelection -Version '0.103.3551.0' -SourceKind 'GitHubRelease'
        $target = New-MockSelection -Version '0.104.3561.0' -SourceKind 'LocalValidatedInstaller' -LocalSourcePath 'C:\assets\PowerToysUserSetup-0.104.3561.0-x64.exe'

        try {
            $res = Invoke-PtReleaseComparison `
                -AcquirePlan { New-PtReleaseComparisonPlan -Baseline $baseline -Target $target -PostRunAction RestoreOriginal } `
                -Directory $recoveryDir `
                -PreserveState { param($dir) throw 'Should not reach PreserveState' } `
                -Quiesce { } `
                -StartRuntime { 1 } `
                -CaptureBaseline { [pscustomobject]@{ Status = 'Unavailable' } } `
                -CaptureTarget { [pscustomobject]@{} } `
                -RestoreState { } `
                -VerifyState { $true } `
                -VaultReader { $vaultEntries } `
                -AllowInstall

            $res.BaselineError | Should Match 'UnsetAdvancedPasteAPIKeyCA'
            $res.TargetExecuted | Should Be $false
            $script:currentInstall.Version | Should Be '0.102.0.0'
        }
        finally {
            Remove-Item -LiteralPath $recoveryDir -Recurse -Force -ErrorAction SilentlyContinue
        }
    }

    It 'continues to Target upgrade and Phase 2 even when Phase 1 CaptureBaseline throws, and restores Original X' {
        $script:currentInstall = New-MockInstallation -Version '0.102.0.0'
        $script:ops = [Collections.Generic.List[string]]::new()
        $recoveryDir = Join-Path $env:LOCALAPPDATA ('PowerToys-Verification-Test-' + [guid]::NewGuid().ToString('N'))

        Mock Get-PtBaselineInstallation { $script:currentInstall }
        Mock Get-PtBaselineBootState { [pscustomobject]@{ Boot = '2026-12-24T00:00:00.0000000Z'; RebootPending = $false } }
        Mock Assert-PtBaselineQuiescent { }
        Mock Assert-PtBaselineInstaller { }
        Mock Resolve-PtBaselineRelease { New-MockSelection -Version '0.102.0.0' -SourceKind 'GitHubRelease' }
        Mock Save-PtBaselineInstaller {
            param($Selection, $Directory)
            [void][IO.Directory]::CreateDirectory($Directory)
            $p = Join-Path $Directory $Selection.AssetName
            [IO.File]::WriteAllText($p, $Selection.Version)
            [pscustomobject]@{ Path = $p; Selection = $Selection; Sha256 = $Selection.Digest.Substring(7) }
        }
        Mock Invoke-PtBaselineInstaller {
            param($Session, $Artifact, $Operation)
            $Session.InstallationTouched = $true
            $Session.Installer = [pscustomobject]@{ Operation = $Operation; Path = $Artifact.Path; ProcessId = 42; StartTimeUtc = '2026-12-24T00:01:00Z'; Completed = $true; LaunchFailed = $false; ExitCode = 0 }
            $script:ops.Add("$Operation`:$($Artifact.Selection.Version)")
            if ($Operation -eq 'Uninstall') {
                $script:currentInstall = New-MockInstallation -Installed $false
            }
            else {
                $script:currentInstall = New-MockInstallation -Version $Artifact.Selection.Version
            }
            Save-PtBaselineSession $Session 'InstallerCompleted'
        }
        Mock Confirm-PtBaselineRuntime {
            param($Installation, $ProcessId)
            [pscustomobject]@{ ProcessId = $ProcessId; StartTimeUtc = '2026-12-24T00:02:00Z'; Binary = $Installation }
        }
        Mock Assert-PtBaselineRollbackMaterial { }

        $baseline = New-MockSelection -Version '0.103.3551.0' -SourceKind 'GitHubRelease'
        $target = New-MockSelection -Version '0.104.3561.0' -SourceKind 'LocalValidatedInstaller' -LocalSourcePath 'C:\assets\PowerToysUserSetup-0.104.3561.0-x64.exe'

        try {
            $res = Invoke-PtReleaseComparison `
                -AcquirePlan { New-PtReleaseComparisonPlan -Baseline $baseline -Target $target -PostRunAction RestoreOriginal } `
                -Directory $recoveryDir `
                -PreserveState {
                    param($dir)
                    $r = Join-Path $dir 'orig.json'
                    '{"ok":true}' | Set-Content -LiteralPath $r
                    $r
                } `
                -Quiesce { param($s) $script:ops.Add('Quiesce') } `
                -StartRuntime { param($s) 1234 } `
                -CaptureBaseline { throw 'baseline UI timeout' } `
                -CaptureTarget {
                    param($s, $prev)
                    $script:ops.Add("Phase2:$($script:currentInstall.Version)")
                    [pscustomobject]@{ Mode = 'AfterOnly' }
                } `
                -RestoreState { param($r, $s) $script:ops.Add('RestoreState') } `
                -VerifyState { param($r, $s) $true } `
                -VaultReader { @() } `
                -AllowInstall

            $res.BaselineStatus | Should Be 'Unavailable'
            $res.BaselineError | Should Match 'baseline UI timeout'
            $res.TargetTransitioned | Should Be $true
            $res.TargetExecuted | Should Be $true
            $res.Target.Mode | Should Be 'AfterOnly'
            $res.FinalInstallation | Should Be 'Original'
            $res.Recovery.Restored | Should Be $true
            $script:currentInstall.Version | Should Be '0.102.0.0'
            ($script:ops -join ' -> ') | Should Be 'Quiesce -> Uninstall:0.102.0.0 -> Install:0.103.3551.0 -> Quiesce -> Install:0.104.3561.0 -> Phase2:0.104.3561.0 -> Quiesce -> Uninstall:0.104.3561.0 -> Install:0.102.0.0 -> RestoreState'
        }
        finally {
            Remove-Item -LiteralPath $recoveryDir -Recurse -Force -ErrorAction SilentlyContinue
        }
    }

    It 'rolls back to Original when Target upgrade fails even under KeepTarget' {
        $script:currentInstall = New-MockInstallation -Version '0.103.3551.0'
        $script:ops = [Collections.Generic.List[string]]::new()
        $recoveryDir = Join-Path $env:LOCALAPPDATA ('PowerToys-Verification-Test-' + [guid]::NewGuid().ToString('N'))

        Mock Get-PtBaselineInstallation { $script:currentInstall }
        Mock Get-PtBaselineBootState { [pscustomobject]@{ Boot = '2026-12-24T00:00:00.0000000Z'; RebootPending = $false } }
        Mock Assert-PtBaselineQuiescent { }
        Mock Assert-PtBaselineInstaller { }
        Mock Save-PtBaselineInstaller {
            param($Selection, $Directory)
            [void][IO.Directory]::CreateDirectory($Directory)
            $p = Join-Path $Directory $Selection.AssetName
            [IO.File]::WriteAllText($p, $Selection.Version)
            [pscustomobject]@{ Path = $p; Selection = $Selection; Sha256 = $Selection.Digest.Substring(7) }
        }
        Mock Invoke-PtBaselineInstaller {
            param($Session, $Artifact, $Operation)
            $Session.InstallationTouched = $true
            $script:ops.Add("$Operation`:$($Artifact.Selection.Version)")
            if ($Operation -eq 'Install' -and $Artifact.Selection.Version -eq '0.104.3561.0') {
                $Session.Installer = [pscustomobject]@{ Operation = $Operation; Path = $Artifact.Path; ProcessId = 42; StartTimeUtc = '2026-12-24T00:01:00Z'; Completed = $true; LaunchFailed = $false; ExitCode = 1603 }
                Save-PtBaselineSession $Session 'InstallerCompleted'
                throw 'PowerToys Install failed: exit 1603.'
            }
            $Session.Installer = [pscustomobject]@{ Operation = $Operation; Path = $Artifact.Path; ProcessId = 42; StartTimeUtc = '2026-12-24T00:01:00Z'; Completed = $true; LaunchFailed = $false; ExitCode = 0 }
            $script:currentInstall = New-MockInstallation -Version $Artifact.Selection.Version
            Save-PtBaselineSession $Session 'InstallerCompleted'
        }
        Mock Confirm-PtBaselineRuntime {
            param($Installation, $ProcessId)
            [pscustomobject]@{ ProcessId = $ProcessId; StartTimeUtc = '2026-12-24T00:02:00Z'; Binary = $Installation }
        }

        $baseline = New-MockSelection -Version '0.103.3551.0' -SourceKind 'GitHubRelease'
        $target = New-MockSelection -Version '0.104.3561.0' -SourceKind 'LocalValidatedInstaller' -LocalSourcePath 'C:\assets\PowerToysUserSetup-0.104.3561.0-x64.exe'

        try {
            $res = Invoke-PtReleaseComparison `
                -AcquirePlan { New-PtReleaseComparisonPlan -Baseline $baseline -Target $target -PostRunAction KeepTarget } `
                -Directory $recoveryDir `
                -PreserveState {
                    param($dir)
                    $r = Join-Path $dir 'orig.json'
                    '{"ok":true}' | Set-Content -LiteralPath $r
                    $r
                } `
                -Quiesce { param($s) $script:ops.Add('Quiesce') } `
                -StartRuntime { param($s) 1234 } `
                -CaptureBaseline { [pscustomobject]@{ Status = 'Captured' } } `
                -CaptureTarget { throw 'Should not run CaptureTarget after failed upgrade' } `
                -RestoreState { param($r, $s) $script:ops.Add('RestoreState') } `
                -VerifyState { param($r, $s) $true } `
                -VaultReader { @() } `
                -AllowInstall

            $res.TargetTransitioned | Should Be $false
            $res.TargetExecuted | Should Be $false
            $res.TargetError | Should Match 'exit 1603'
            $res.FinalInstallation | Should Be 'Original'
            $res.Recovery.Restored | Should Be $true
            $script:currentInstall.Version | Should Be '0.103.3551.0'
            ($script:ops -join ' -> ') | Should Be 'Quiesce -> Install:0.104.3561.0 -> Quiesce -> Repair:0.103.3551.0 -> RestoreState'
        }
        finally {
            Remove-Item -LiteralPath $recoveryDir -Recurse -Force -ErrorAction SilentlyContinue
        }
    }

    It 'blocks unverified same-version AfterOnly reuse when Baseline is refused, and allows it only with verified target provenance and runtime confirmation' {
        $script:currentInstall = New-MockInstallation -Version '0.104.3561.0'
        $recoveryDir1 = Join-Path $env:LOCALAPPDATA ('PowerToys-Verification-Test-' + [guid]::NewGuid().ToString('N'))
        $recoveryDir2 = Join-Path $env:LOCALAPPDATA ('PowerToys-Verification-Test-' + [guid]::NewGuid().ToString('N'))
        $vaultEntries = @([pscustomobject]@{ Resource = 'https://platform.openai.com/api-keys'; UserName = 'PowerToys_AdvancedPaste_OpenAI' })

        Mock Get-PtBaselineInstallation { $script:currentInstall }
        Mock Get-PtBaselineBootState { [pscustomobject]@{ Boot = '2026-12-24T00:00:00.0000000Z'; RebootPending = $false } }
        Mock Confirm-PtBaselineRuntime {
            param($Installation, $ProcessId)
            [pscustomobject]@{ ProcessId = $ProcessId; StartTimeUtc = '2026-12-24T00:02:00Z'; Binary = $Installation }
        }

        $baseline = New-MockSelection -Version '0.103.3551.0' -SourceKind 'GitHubRelease'
        $target = New-MockSelection -Version '0.104.3561.0' -SourceKind 'LocalValidatedInstaller' -LocalSourcePath 'C:\assets\PowerToysUserSetup-0.104.3561.0-x64.exe'

        try {
            # Without verified TargetRunnerSha256, AfterOnly fallback must block rather than trusting version/scope/arch alone
            $resBlocked = Invoke-PtReleaseComparison `
                -AcquirePlan { New-PtReleaseComparisonPlan -Baseline $baseline -Target $target -PostRunAction RestoreOriginal } `
                -Directory $recoveryDir1 `
                -PreserveState { param($dir) throw 'Should not touch state when preflight refuses uninstall' } `
                -Quiesce { } `
                -StartRuntime { 1 } `
                -CaptureBaseline { throw 'Should not run Phase 1' } `
                -CaptureTarget { throw 'Should not run CaptureTarget without verified provenance' } `
                -RestoreState { } `
                -VerifyState { $true } `
                -VaultReader { $vaultEntries } `
                -AllowInstall

            $resBlocked.BaselineStatus | Should Be 'Unavailable'
            $resBlocked.BaselineError | Should Match 'UnsetAdvancedPasteAPIKeyCA'
            $resBlocked.TargetExecuted | Should Be $false
            $resBlocked.TargetError | Should Match 'BLOCKED:.*provenance'

            # With verified target provenance + state preservation + runtime confirmation, AfterOnly Target capture succeeds and restores state
            Mock Assert-PtBaselineTargetProvenance { }
            Mock Assert-PtBaselineQuiescent { }
            $script:afterOnlyRestored = $false
            $resOk = Invoke-PtReleaseComparison `
                -AcquirePlan { New-PtReleaseComparisonPlan -Baseline $baseline -Target $target -PostRunAction RestoreOriginal } `
                -Directory $recoveryDir2 `
                -PreserveState {
                    param($dir)
                    $r = Join-Path $dir 'orig.json'
                    '{"ok":true}' | Set-Content -LiteralPath $r
                    $r
                } `
                -Quiesce { } `
                -StartRuntime { 1 } `
                -CaptureBaseline { throw 'Should not run Phase 1' } `
                -CaptureTarget { param($s, $prev) [pscustomobject]@{ Mode = 'AfterOnly'; Reason = $prev.BaselineError } } `
                -RestoreState { param($r, $s) $script:afterOnlyRestored = $true } `
                -VerifyState { $true } `
                -VaultReader { $vaultEntries } `
                -TargetRunnerSha256 $script:currentInstall.Sha256 `
                -AllowInstall

            $resOk.TargetTransitioned | Should Be $false
            $resOk.TargetExecuted | Should Be $true
            $resOk.Target.Mode | Should Be 'AfterOnly'
            $script:afterOnlyRestored | Should Be $true
            $resOk.Recovery.Restored | Should Be $true
            $resOk.Recovery.TargetRuntime.ProcessId | Should Be 1
            $resOk.Recovery.TargetCompleted | Should Be $true
            $script:currentInstall.Version | Should Be '0.104.3561.0'
        }
        finally {
            Remove-Item -LiteralPath $recoveryDir1, $recoveryDir2 -Recurse -Force -ErrorAction SilentlyContinue
        }
    }

    It 'performs clean Baseline uninstall before Target install when ForceCleanTargetInstall is set, and rejects schema mismatch or tampered receipts' {
        $script:currentInstall = New-MockInstallation -Version '0.103.3551.0'
        $script:ops = [Collections.Generic.List[string]]::new()
        $recoveryDir = Join-Path $env:LOCALAPPDATA ('PowerToys-Verification-Test-' + [guid]::NewGuid().ToString('N'))

        Mock Get-PtBaselineInstallation { $script:currentInstall }
        Mock Get-PtBaselineBootState { [pscustomobject]@{ Boot = '2026-12-24T00:00:00.0000000Z'; RebootPending = $false } }
        Mock Assert-PtBaselineQuiescent { }
        Mock Assert-PtBaselineInstaller { }
        Mock Assert-PtBaselineRollbackMaterial { }
        Mock Save-PtBaselineInstaller {
            param($Selection, $Directory)
            [void][IO.Directory]::CreateDirectory($Directory)
            $p = Join-Path $Directory $Selection.AssetName
            [IO.File]::WriteAllText($p, $Selection.Version)
            [pscustomobject]@{ Path = $p; Selection = $Selection; Sha256 = $Selection.Digest.Substring(7) }
        }
        Mock Invoke-PtBaselineInstaller {
            param($Session, $Artifact, $Operation)
            $Session.InstallationTouched = $true
            $Session.Installer = [pscustomobject]@{ Operation = $Operation; Path = $Artifact.Path; ProcessId = 42; StartTimeUtc = '2026-12-24T00:01:00Z'; Completed = $true; LaunchFailed = $false; ExitCode = 0 }
            $script:ops.Add("$Operation`:$($Artifact.Selection.Version)")
            if ($Operation -eq 'Uninstall') {
                $script:currentInstall = New-MockInstallation -Installed $false
            }
            else {
                $script:currentInstall = New-MockInstallation -Version $Artifact.Selection.Version
            }
            Save-PtBaselineSession $Session 'InstallerCompleted'
        }
        Mock Confirm-PtBaselineRuntime {
            param($Installation, $ProcessId)
            [pscustomobject]@{ ProcessId = $ProcessId; StartTimeUtc = '2026-12-24T00:02:00Z'; Binary = $Installation }
        }

        $baseline = New-MockSelection -Version '0.103.3551.0' -SourceKind 'GitHubRelease'
        $target = New-MockSelection -Version '0.104.3561.0' -SourceKind 'LocalValidatedInstaller' -LocalSourcePath 'C:\assets\PowerToysUserSetup-0.104.3561.0-x64.exe'

        try {
            $res = Invoke-PtReleaseComparison `
                -AcquirePlan { New-PtReleaseComparisonPlan -Baseline $baseline -Target $target -PostRunAction KeepTarget -ForceCleanTargetInstall } `
                -Directory $recoveryDir `
                -PreserveState {
                    param($dir)
                    $r = Join-Path $dir 'orig.json'
                    '{"ok":true}' | Set-Content -LiteralPath $r
                    $r
                } `
                -Quiesce { param($s) $script:ops.Add('Quiesce') } `
                -StartRuntime { param($s) 1234 } `
                -CaptureBaseline { [pscustomobject]@{ Status = 'Captured' } } `
                -CaptureTarget { [pscustomobject]@{ Verified = 1 } } `
                -RestoreState { param($r, $s) $script:ops.Add('RestoreState') } `
                -VerifyState { param($r, $s) $true } `
                -VaultReader { @() } `
                -AllowInstall

            $res.FinalInstallation | Should Be 'Target'
            ($script:ops -join ' -> ') | Should Be 'Quiesce -> Uninstall:0.103.3551.0 -> Install:0.104.3561.0 -> Quiesce -> RestoreState'

            Assert-TestThrows -ExpectedPattern 'Complete-PtReleaseComparison' -Action {
                Restore-PtBaselineInstallation -Directory $recoveryDir -Quiesce { } -RestoreState { } -VerifyState { $true }
            }

            $firstReceipt = Join-Path $recoveryDir 'receipt-00001.json'
            Add-Content -LiteralPath $firstReceipt -Value ' '
            Assert-TestThrows -ExpectedPattern 'Invalid or relocated baseline recovery receipt chain' -Action {
                Get-PtBaselineSession -Directory $recoveryDir
            }
        }
        finally {
            Remove-Item -LiteralPath $recoveryDir -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
}

Describe 'Get-PtBaselineInstallation and Test-PtBaselinePendingFileRenames' {
    BeforeAll {
        . $scriptPath
    }

    It 'matches a PerUser Burn bundle with empty InstallLocation against its HKLM payload MSI in LOCALAPPDATA' {
        $defaultUserDir = Join-Path $env:LOCALAPPDATA 'PowerToys'
        $defaultUserExe = Join-Path $defaultUserDir 'PowerToys.exe'
        Mock Get-PtBaselineRegistrations {
            @(
                [pscustomobject]@{ Scope = 'PerUser'; RegistrationId = '{BUNDLE-1}'; Key = 'CurrentUser\Registry64\{BUNDLE-1}'; Version = '0.104.3561.0'; Location = ''; Kind = 'Bundle' }
                [pscustomobject]@{ Scope = 'PerMachine'; RegistrationId = '{MSI-1}'; Key = 'LocalMachine\Registry64\{MSI-1}'; Version = '0.104.3561.0'; Location = "$defaultUserDir\"; Kind = 'Msi' }
            )
        }
        Mock Get-PtBaselineBinaryIdentity {
            param($Path)
            [pscustomobject]@{ Path = $Path; Architecture = 'x64'; Version = '0.104.3561.0'; Sha256 = ('B' * 64) }
        }
        Mock Test-Path { $false } -ParameterFilter { $LiteralPath -and $LiteralPath -ne $defaultUserExe }

        $actual = Get-PtBaselineInstallation
        $actual.Installed | Should Be $true
        $actual.Version | Should Be '0.104.3561.0'
        $actual.Scope | Should Be 'PerUser'
        $actual.Path | Should Be $defaultUserExe
    }

    It 'still rejects an orphaned HKLM MSI whose InstallLocation disagrees with the PerUser Burn bundle default path' {
        Mock Get-PtBaselineRegistrations {
            @(
                [pscustomobject]@{ Scope = 'PerUser'; RegistrationId = '{BUNDLE-1}'; Key = 'CurrentUser\Registry64\{BUNDLE-1}'; Version = '0.104.3561.0'; Location = ''; Kind = 'Bundle' }
                [pscustomobject]@{ Scope = 'PerMachine'; RegistrationId = '{MSI-1}'; Key = 'LocalMachine\Registry64\{MSI-1}'; Version = '0.104.3561.0'; Location = 'C:\Program Files\PowerToys\'; Kind = 'Msi' }
            )
        }

        $caught = $null
        try { Get-PtBaselineInstallation | Out-Null } catch { $caught = $_ }
        ($null -ne $caught) | Should Be $true
        $caught.Exception.Message | Should Match 'Standalone or orphaned PowerToys MSI registration'
    }

    It 'ignores unrelated PendingFileRenameOperations entries and flags PowerToys or CmdPal entries' {
        $unrelated = @(
            '*1\??\C:\Program Files (x86)\Microsoft\Copilot\Temp\old_copilotapp.exe', '',
            '*1\??\C:\Program Files (x86)\Microsoft\Edge\Temp\old_msedge.exe', '',
            '*1\??\C:\Config.Msi\15c10eef.rbf', ''
        )
        Test-PtBaselinePendingFileRenames -Entries $unrelated | Should Be $false
        Test-PtBaselinePendingFileRenames -Entries @() | Should Be $false

        $withPt = $unrelated + @('\??\C:\Users\tester\AppData\Local\PowerToys\PowerToys.exe', '')
        Test-PtBaselinePendingFileRenames -Entries $withPt | Should Be $true

        $withCmdPal = @('\??\C:\Program Files\WindowsApps\Microsoft.CommandPalette\Microsoft.CmdPal.UI.exe', '')
        Test-PtBaselinePendingFileRenames -Entries $withCmdPal | Should Be $true

        $withCmdPalPkg = @('\??\C:\Program Files\WindowsApps\Microsoft.CommandPalette_0.14.13562.0_x64__8wekyb3d8bbwe\resources.pri', '')
        Test-PtBaselinePendingFileRenames -Entries $withCmdPalPkg | Should Be $true
    }

    It 'refuses rollback uninstall when the installed executable is unsigned/sideloaded' {
        $unsignedExe = Join-Path $env:TEMP ('pt-unsigned-' + [guid]::NewGuid().ToString('N').Substring(0,8) + '.exe')
        [IO.File]::WriteAllText($unsignedExe, 'not-a-signed-pe')
        Mock Assert-PtBaselineInstaller { }
        try {
            $inst = [pscustomobject]@{ Installed = $true; Path = $unsignedExe; Sha256 = (Get-FileHash -LiteralPath $unsignedExe).Hash }
            $caught = $null
            try { Assert-PtBaselineRollbackMaterial -Installation $inst -Installer ([pscustomobject]@{ Path = $unsignedExe }) } catch { $caught = $_ }
            ($null -ne $caught) | Should Be $true
            $caught.Exception.Message | Should Match 'not validly Microsoft-signed'
        }
        finally {
            Remove-Item -LiteralPath $unsignedExe -Force -ErrorAction SilentlyContinue
        }
    }

    It 'rechecks live PasswordVault before uninstall and refuses credentials added or rotated after PreserveState' {
        $origCred = [pscustomobject]@{ Resource = 'https://platform.openai.com/api-keys'; UserName = 'PowerToys_AdvancedPaste_OpenAI'; Password = 'sk-original-secret-value' }
        $rotatedCred = [pscustomobject]@{ Resource = 'https://platform.openai.com/api-keys'; UserName = 'PowerToys_AdvancedPaste_OpenAI'; Password = 'sk-rotated-secret-value' }
        $newCred  = [pscustomobject]@{ Resource = 'https://api.mistral.ai/v1'; UserName = 'PowerToys_AdvancedPaste_Mistral'; Password = 'sk-new-secret-value' }
        $stateDir = Join-Path $env:TEMP ('pt-vault-witness-test-' + [guid]::NewGuid().ToString('N').Substring(0,8))
        New-Item -ItemType Directory -Path $stateDir -Force | Out-Null
        try {
            $origSnap = Get-PtBaselineUninstallAtRiskCredentials -VaultReader { @($origCred) }
            $session = [pscustomobject]@{
                AtRiskCredentials = $origSnap
                CredentialPreservationAuthorized = $true
            }
            Save-PtBaselineVaultWitness -Session $session -StateDirectory $stateDir -VaultReader { @($origCred) }
            # Verify no plaintext secret is stored on disk in the witness file
            ([IO.File]::ReadAllText($session.VaultWitnessPath) -match 'sk-original-secret-value') | Should Be $false

            # Unchanged covered credential passes
            $liveOk = Assert-PtBaselineVaultSafeForUninstall -Session $session -VaultReader { @($origCred) } -Context 'test uninstall'
            $liveOk.Count | Should Be 1

            # Credential added mid-run after PreserveState is rejected even when -AllowCredentialPreservation was granted
            $caughtNew = $null
            try {
                Assert-PtBaselineVaultSafeForUninstall -Session $session -VaultReader { @($origCred, $newCred) } -Context 'test uninstall' | Out-Null
            } catch { $caughtNew = $_ }
            ($null -ne $caughtNew) | Should Be $true
            $caughtNew.Exception.Message | Should Match 'not covered by the preservation receipt'

            # Unrelated differently-cased entry does not trigger witness mismatch (Ordinal matching matches UnsetAdvancedPasteAPIKeyCA)
            $diffCaseUnrelated = [pscustomobject]@{ Resource = 'HTTPS://PLATFORM.OPENAI.COM/API-KEYS'; UserName = 'other_user'; Password = 'unrelated-changed-secret' }
            $liveWithUnrelated = Assert-PtBaselineVaultSafeForUninstall -Session $session -VaultReader { @($origCred, $diffCaseUnrelated) } -Context 'test uninstall'
            $liveWithUnrelated.Count | Should Be 1

            # Secret rotated in place (same Resource + UserName, different Password) is rejected before uninstall
            $caughtRot = $null
            try {
                Assert-PtBaselineVaultSafeForUninstall -Session $session -VaultReader { @($rotatedCred) } -Context 'test uninstall' | Out-Null
            } catch { $caughtRot = $_ }
            ($null -ne $caughtRot) | Should Be $true
            $caughtRot.Exception.Message | Should Match 'changed or rotated after PreserveState'

            # Per-credential witness: if a prior uninstall partially deleted 1 of 2 covered credentials,
            # the unchanged surviving credential still passes rollback uninstall while a rotated survivor still fails.
            $cred2 = [pscustomobject]@{ Resource = 'https://ai.google.dev/'; UserName = 'PowerToys_AdvancedPaste_Google'; Password = 'sk-google-secret' }
            $snap2 = Get-PtBaselineUninstallAtRiskCredentials -VaultReader { @($origCred, $cred2) }
            $session2 = [pscustomobject]@{ AtRiskCredentials = $snap2; CredentialPreservationAuthorized = $true }
            Save-PtBaselineVaultWitness -Session $session2 -StateDirectory $stateDir -VaultReader { @($origCred, $cred2) }
            $survivingOk = Assert-PtBaselineVaultSafeForUninstall -Session $session2 -VaultReader { @($origCred) } -Context 'rollback after partial delete'
            $survivingOk.Count | Should Be 1
        }
        finally {
            Remove-Item -LiteralPath $stateDir -Recurse -Force -ErrorAction SilentlyContinue
        }
    }

    It 'continues safely to Target upgrade when Baseline installs cleanly but Baseline Runner startup fails' {
        $script:currentInstall = New-MockInstallation -Version '0.103.3551.0'
        $script:startCalls = 0
        $recoveryDir = Join-Path $env:LOCALAPPDATA ('PowerToys-Verification-Test-' + [guid]::NewGuid().ToString('N'))

        Mock Get-PtBaselineInstallation { $script:currentInstall }
        Mock Get-PtBaselineBootState { [pscustomobject]@{ Boot = '2026-12-24T00:00:00.0000000Z'; RebootPending = $false } }
        Mock Assert-PtBaselineQuiescent { }
        Mock Assert-PtBaselineInstaller { }
        Mock Assert-PtBaselineRollbackMaterial { }
        Mock Assert-PtBaselinePreinstalledProvenance { }
        Mock Save-PtBaselineInstaller {
            param($Selection, $Directory)
            [void][IO.Directory]::CreateDirectory($Directory)
            $p = Join-Path $Directory $Selection.AssetName
            [IO.File]::WriteAllText($p, $Selection.Version)
            [pscustomobject]@{ Path = $p; Selection = $Selection; Sha256 = $Selection.Digest.Substring(7) }
        }
        Mock Invoke-PtBaselineInstaller {
            param($Session, $Artifact, $Operation)
            $Session.InstallationTouched = $true
            $Session.Installer = [pscustomobject]@{ Operation = $Operation; Path = $Artifact.Path; ProcessId = 42; StartTimeUtc = '2026-12-24T00:01:00Z'; Completed = $true; LaunchFailed = $false; ExitCode = 0 }
            $script:currentInstall = New-MockInstallation -Version $Artifact.Selection.Version
            Save-PtBaselineSession $Session 'InstallerCompleted'
        }
        Mock Confirm-PtBaselineRuntime {
            param($Installation, $ProcessId)
            [pscustomobject]@{ ProcessId = $ProcessId; StartTimeUtc = '2026-12-24T00:02:00Z'; Binary = $Installation }
        }

        $baseline = New-MockSelection -Version '0.103.3551.0' -SourceKind 'GitHubRelease'
        $target = New-MockSelection -Version '0.104.3561.0' -SourceKind 'LocalValidatedInstaller' -LocalSourcePath 'C:\assets\PowerToysUserSetup-0.104.3561.0-x64.exe'

        try {
            $res = Invoke-PtReleaseComparison `
                -AcquirePlan { New-PtReleaseComparisonPlan -Baseline $baseline -Target $target -PostRunAction KeepTarget } `
                -Directory $recoveryDir `
                -PreserveState {
                    param($dir)
                    $r = Join-Path $dir 'orig.json'
                    '{"ok":true}' | Set-Content -LiteralPath $r
                    $r
                } `
                -Quiesce { } `
                -StartRuntime {
                    $script:startCalls++
                    if ($script:startCalls -eq 1) { throw 'baseline runner crashed on startup' }
                    2222
                } `
                -CaptureBaseline { throw 'Should not run CaptureBaseline when Baseline startup failed' } `
                -CaptureTarget { [pscustomobject]@{ Verified = 1 } } `
                -RestoreState { } `
                -VerifyState { $true } `
                -VaultReader { @() } `
                -AllowInstall

            $res.BaselineStatus | Should Be 'Unavailable'
            $res.BaselineError | Should Match 'baseline runner crashed on startup'
            $res.TargetTransitioned | Should Be $true
            $res.TargetExecuted | Should Be $true
            $res.TargetError | Should BeNullOrEmpty
            $res.FinalInstallation | Should Be 'Target'
            $res.Recovery.Restored | Should Be $true
        }
        finally {
            Remove-Item -LiteralPath $recoveryDir -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
}

Describe 'Assert-PtBaselinePreinstalledProvenance' {
    BeforeAll {
        . $scriptPath
    }

    It 'marks BEFORE unavailable when pre-installed baseline lacks Microsoft signature while still transitioning safely to Target' {
        $unsignedBase = Join-Path $env:TEMP ('pt-unsigned-base-' + [guid]::NewGuid().ToString('N').Substring(0,8) + '.exe')
        [IO.File]::WriteAllText($unsignedBase, 'unsigned-local-build')
        $script:currentInstall = New-MockInstallation -Version '0.103.3551.0' -Path $unsignedBase
        $recoveryDir = Join-Path $env:LOCALAPPDATA ('PowerToys-Verification-Test-' + [guid]::NewGuid().ToString('N'))

        Mock Get-PtBaselineInstallation { $script:currentInstall }
        Mock Get-PtBaselineBootState { [pscustomobject]@{ Boot = '2026-12-24T00:00:00.0000000Z'; RebootPending = $false } }
        Mock Assert-PtBaselineQuiescent { }
        Mock Assert-PtBaselineInstaller { }
        Mock Save-PtBaselineInstaller {
            param($Selection, $Directory)
            [void][IO.Directory]::CreateDirectory($Directory)
            $p = Join-Path $Directory $Selection.AssetName
            [IO.File]::WriteAllText($p, $Selection.Version)
            [pscustomobject]@{ Path = $p; Selection = $Selection; Sha256 = $Selection.Digest.Substring(7) }
        }
        Mock Invoke-PtBaselineInstaller {
            param($Session, $Artifact, $Operation)
            $Session.InstallationTouched = $true
            $Session.Installer = [pscustomobject]@{ Operation = $Operation; Path = $Artifact.Path; ProcessId = 42; StartTimeUtc = '2026-12-24T00:01:00Z'; Completed = $true; LaunchFailed = $false; ExitCode = 0 }
            $script:currentInstall = New-MockInstallation -Version $Artifact.Selection.Version
            Save-PtBaselineSession $Session 'InstallerCompleted'
        }
        Mock Confirm-PtBaselineRuntime {
            param($Installation, $ProcessId)
            [pscustomobject]@{ ProcessId = $ProcessId; StartTimeUtc = '2026-12-24T00:02:00Z'; Binary = $Installation }
        }

        $baseline = New-MockSelection -Version '0.103.3551.0' -SourceKind 'GitHubRelease'
        $target = New-MockSelection -Version '0.104.3561.0' -SourceKind 'LocalValidatedInstaller' -LocalSourcePath 'C:\assets\PowerToysUserSetup-0.104.3561.0-x64.exe'

        try {
            $res = Invoke-PtReleaseComparison `
                -AcquirePlan { New-PtReleaseComparisonPlan -Baseline $baseline -Target $target -PostRunAction KeepTarget } `
                -Directory $recoveryDir `
                -PreserveState {
                    param($dir)
                    $r = Join-Path $dir 'orig.json'
                    '{"ok":true}' | Set-Content -LiteralPath $r
                    $r
                } `
                -Quiesce { } `
                -StartRuntime { 3333 } `
                -CaptureBaseline { throw 'Must not capture BEFORE on unsigned pre-installed baseline' } `
                -CaptureTarget { [pscustomobject]@{ Verified = 1 } } `
                -RestoreState { } `
                -VerifyState { $true } `
                -VaultReader { @() } `
                -AllowInstall

            $res.BaselineStatus | Should Be 'Unavailable'
            $res.BaselineError | Should Match 'Microsoft Corporation Authenticode signature'
            $res.TargetTransitioned | Should Be $true
            $res.TargetExecuted | Should Be $true
            $res.FinalInstallation | Should Be 'Target'
            $res.Recovery.Restored | Should Be $true
        }
        finally {
            Remove-Item -LiteralPath $unsignedBase -Force -ErrorAction SilentlyContinue
            Remove-Item -LiteralPath $recoveryDir -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
}

