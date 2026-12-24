# Copyright (c) Microsoft Corporation. All rights reserved.
# Licensed under the MIT license. See LICENSE file in the project root for full license information.

$skillRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$lintScript = Join-Path $skillRoot 'scripts\pt-driver-lint.ps1'
$uiaScript = Join-Path $skillRoot 'scripts\pt-uia.ps1'
$safetyScript = Join-Path $skillRoot 'scripts\pt-session-safety.ps1'

Describe 'Scenario B driver ergonomics, lint checks, and helper contracts' {
    BeforeAll {
        . $lintScript
        . $uiaScript
        . $safetyScript
    }

    Context 'Test-PtDriverScript static contract checks' {
        BeforeEach {
            $script:tmpDir = Join-Path $env:TEMP ('pt-ergo-test-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
            New-Item -ItemType Directory -Path $script:tmpDir -Force | Out-Null
        }

        AfterEach {
            if ($script:tmpDir -and (Test-Path -LiteralPath $script:tmpDir)) {
                Remove-Item -LiteralPath $script:tmpDir -Recurse -Force -ErrorAction SilentlyContinue
            }
        }

        It 'flags boolean Admin, missing UserVisible, invalid Role, Status -eq Ok, and empty Start-PtVerificationAttempt' {
            $badDriver = Join-Path $script:tmpDir 'bad-driver.ps1'
            @'
$items = @(
    @{
        Id = 'PR1-MAIN'
        Admin = $false
        Clarity = 'CLEAR'
        Description = 'Test item'
        Assertions = @(
            @{ Id = 'check'; Description = 'Check behavior' }
        )
    }
)
$inputs = @(
    @{ Path = 'C:\temp\driver.ps1'; Name = 'driver.ps1'; Role = 'Driver' }
)
$obs = Get-PtUiObservation -Target $id -AutomationId 'Btn' -ControlType 'Button' -Property 'IsEnabled'
if ($obs.Status -eq 'Ok') { Write-Host 'ok' }

$bad = {
    param($run)
    $a = Start-PtVerificationAttempt -Run $run -Context Diagnostic -Kind Diagnostic -Name 'Draft' -Activate
    Add-PtVerificationArtifact -Attempt $a -Path 'C:\temp\x.md' -Kind Evidence -Description 'Draft'
    Stop-PtVerificationAttempt -Attempt $a -Reason 'done'
}
'@ | Set-Content -LiteralPath $badDriver -Encoding utf8

            $res = Test-PtDriverScript -Path $badDriver -ScriptsRoot (Join-Path $skillRoot 'scripts')
            $res.Valid | Should Be $false
            @($res.Issues | Where-Object { $_.Kind -eq 'InvalidItemSchema' -and $_.Detail -match "Admin.*string 'NO' or 'YES'" }).Count | Should Be 1
            @($res.Issues | Where-Object { $_.Kind -eq 'InvalidItemSchema' -and $_.Detail -match 'UserVisible' }).Count | Should Be 1
            @($res.Issues | Where-Object { $_.Kind -eq 'InvalidInputRole' -and $_.Detail -match "Role 'Driver'" }).Count | Should Be 1
            @($res.Issues | Where-Object { $_.Kind -eq 'InvalidObservationStatus' -and $_.Detail -match "Status='Observed'" }).Count | Should Be 1
            @($res.Issues | Where-Object { $_.Kind -eq 'EmptyVerificationAttempt' }).Count | Should Be 1
        }

        It 'accepts valid Scenario B items, VideoPlan flows, Roles, Status Observed, and step-bearing attempts' {
            $goodDriver = Join-Path $script:tmpDir 'good-driver.ps1'
            @'
$items = @(
    @{
        Id = 'PR1-MAIN'
        Admin = 'NO'
        Clarity = 'CLEAR'
        UserVisible = $true
        Description = 'Test item'
        Assertions = @(
            @{ Id = 'check'; Description = 'Check behavior' }
        )
    }
)
$videoPlan = @(
    @{
        Id = 'main-flow'
        Description = 'Visual flow'
        Requirement = 'Required'
        Assertions = @('PR1-MAIN/check')
    }
)
$inputs = @(
    @{ Path = 'C:\temp\driver.ps1'; Name = 'driver.ps1'; Role = 'Other' }
    @{ Path = 'C:\temp\checklist.md'; Name = 'checklist.md'; Role = 'Checklist' }
)
$obs = Get-PtUiObservation -Target $id -AutomationId 'Chk' -ControlType 'CheckBox' -Property 'ToggleState'
if ($obs.Status -eq 'Observed') { Write-Host $obs.Value }

$good = {
    param($run)
    $a = Start-PtVerificationAttempt -Run $run -Context Diagnostic -Kind Diagnostic -Name 'Check' -Activate
    Invoke-PtVerificationStep -Attempt $a -Name 'Step' -Command 'probe' -Action { 'ok' } | Out-Null
    Stop-PtVerificationAttempt -Attempt $a -Reason 'done'
}
Close-PtOwnedProcessWindow -Creation $creation -PrimaryWindowIdentity $winId | Out-Null
'@ | Set-Content -LiteralPath $goodDriver -Encoding utf8

            $res = Test-PtDriverScript -Path $goodDriver -ScriptsRoot (Join-Path $skillRoot 'scripts')
            $res.Valid | Should Be $true
            $res.IssueCount | Should Be 0
        }
    }

    Context 'Get-PtUiObservation ToggleState support' {
        It 'includes ToggleState in the Property ValidateSet' {
            $param = (Get-Command Get-PtUiObservation).Parameters['Property']
            $validateSet = $param.Attributes | Where-Object { $_ -is [System.Management.Automation.ValidateSetAttribute] } | Select-Object -First 1
            ('ToggleState' -in $validateSet.ValidValues) | Should Be $true
        }

        It 'maps TogglePattern ToggleState 0/1/2 to Off/On/Indeterminate and throws Unsupported when absent' {
            Initialize-PtUiAutomation
            $fakeTarget = [pscustomobject]@{ hwnd = 1; processId = 1; processStartTicks = 1; className = 'Test' }

            foreach ($pair in @(
                @{ State = [Windows.Automation.ToggleState]::Off; Expected = 'Off' }
                @{ State = [Windows.Automation.ToggleState]::On; Expected = 'On' }
                @{ State = [Windows.Automation.ToggleState]::Indeterminate; Expected = 'Indeterminate' }
            )) {
                $mockPattern = [pscustomobject]@{ Current = [pscustomobject]@{ ToggleState = $pair.State } }
                $mockEl = [pscustomobject]@{}
                $mockEl | Add-Member -MemberType ScriptMethod -Name TryGetCurrentPattern -Value {
                    param($pat, [ref]$outPat)
                    $outPat.Value = $mockPattern
                    return $true
                }.GetNewClosure()

                $res = Read-PtUiObservationValue -Element $mockEl -Property 'ToggleState' -Target $fakeTarget -MaxTextLength 16384
                $res.Value | Should Be $pair.Expected
                $res.Source | Should Be 'TogglePattern.ToggleState'
            }

            $noToggleEl = [pscustomobject]@{}
            $noToggleEl | Add-Member -MemberType ScriptMethod -Name TryGetCurrentPattern -Value {
                param($pat, [ref]$outPat)
                $outPat.Value = $null
                return $false
            }
            $caught = $null
            try {
                Read-PtUiObservationValue -Element $noToggleEl -Property 'ToggleState' -Target $fakeTarget -MaxTextLength 16384
            } catch {
                $caught = $_
            }
            ($null -ne $caught) | Should Be $true
            $caught.Exception.Message | Should Match 'TogglePattern is not supported'
        }
    }

    Context 'Close-PtOwnedProcessWindow helper' {
        It 'is discovered by Get-PtHelperSignatures with expected parameters and return keys' {
            $sig = @(Get-PtHelperSignatures -Pattern '^Close-PtOwnedProcessWindow$' -ScriptsRoot (Join-Path $skillRoot 'scripts'))
            $sig.Count | Should Be 1
            $sig[0].Script | Should Be 'pt-session-safety.ps1'
            ('Creation' -in ($sig[0].Parameters | ForEach-Object Name)) | Should Be $true
            ('PrimaryWindowIdentity' -in ($sig[0].Parameters | ForEach-Object Name)) | Should Be $true
            ('TimeoutSeconds' -in ($sig[0].Parameters | ForEach-Object Name)) | Should Be $true
            ('RegisteredSiblings' -in $sig[0].ReturnKeys) | Should Be $true
        }

        It 'requires an active resource session' {
            $saved = $global:PtActiveResourceSession
            try {
                $global:PtActiveResourceSession = $null
                $caught = $null
                try {
                    Close-PtOwnedProcessWindow -Creation ([pscustomobject]@{ Id = 'c1'; ProcessId = 999999; ProcessStartTicks = 1 })
                } catch {
                    $caught = $_
                }
                ($null -ne $caught) | Should Be $true
                $caught.Exception.Message | Should Match 'resource session'
            } finally {
                $global:PtActiveResourceSession = $saved
            }
        }
    }
}
