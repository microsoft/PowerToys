# Copyright (c) Microsoft Corporation. All rights reserved.
# Licensed under the MIT license. See LICENSE file in the project root for full license information.

$skillRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$reportScript = Join-Path $skillRoot 'scripts\pt-verification-report.ps1'

function New-MinimalTestMp4 {
    param(
        [Parameter(Mandatory)][string]$Path,
        [uint32]$Timescale = 1000,
        [uint32]$DurationTicks = 12000
    )
    function BigEndian32([uint32]$Value) {
        $b = [BitConverter]::GetBytes($Value)
        [Array]::Reverse($b)
        ,$b
    }
    function Box([string]$Type, [byte[]]$Payload) {
        $len = [uint32](8 + $Payload.Length)
        $out = [Collections.Generic.List[byte]]::new()
        $out.AddRange([byte[]](BigEndian32 $len))
        $out.AddRange([byte[]]([Text.Encoding]::ASCII.GetBytes($Type)))
        $out.AddRange([byte[]]$Payload)
        ,$out.ToArray()
    }
    # ftyp box: isom
    $ftypPayload = [Collections.Generic.List[byte]]::new()
    $ftypPayload.AddRange([byte[]]([Text.Encoding]::ASCII.GetBytes('isom')))
    $ftypPayload.AddRange([byte[]](0,0,2,0))
    $ftypPayload.AddRange([byte[]]([Text.Encoding]::ASCII.GetBytes('isommp41')))
    [byte[]]$ftyp = Box 'ftyp' $ftypPayload.ToArray()

    # mvhd v0 box (100 bytes payload: 4 ver/flags + 4 ctime + 4 mtime + 4 timescale + 4 duration + 80 tail)
    $mvhdPayload = [byte[]]::new(100)
    [byte[]]$ts = BigEndian32 $Timescale
    [byte[]]$du = BigEndian32 $DurationTicks
    [Array]::Copy($ts, 0, $mvhdPayload, 12, 4)
    [Array]::Copy($du, 0, $mvhdPayload, 16, 4)
    [byte[]]$mvhd = Box 'mvhd' $mvhdPayload
    [byte[]]$moov = Box 'moov' $mvhd

    # Non-empty mdat box
    [byte[]]$mdat = Box 'mdat' ([byte[]](1,2,3,4,5,6,7,8))

    $all = [Collections.Generic.List[byte]]::new()
    $all.AddRange($ftyp)
    $all.AddRange($moov)
    $all.AddRange($mdat)
    [IO.File]::WriteAllBytes($Path, $all.ToArray())
}

function New-CompletedScenarioBArchive {
    param(
        [Parameter(Mandatory)][string]$ArchivePath,
        [Parameter(Mandatory)][int]$PrNumber,
        [switch]$WithPresentation
    )
    $chkFile = Join-Path $env:TEMP ("pt-test-chk-$PrNumber-" + [guid]::NewGuid().ToString('N').Substring(0,8) + '.md')
    '# Test Checklist' | Set-Content -LiteralPath $chkFile -Encoding utf8
    try {
        $items = @(
            @{
                Id = "PR$PrNumber-MAIN"
                Description = "Verify PR #$PrNumber behavior"
                Admin = 'NO'
                Clarity = 'CLEAR'
                UserVisible = $true
                Assertions = @(
                    @{ Id = "PR$PrNumber-MAIN.check"; Description = "Observed expected fix for PR #$PrNumber." }
                )
            }
        )
        $videoPlan = @(
            @{
                Id = 'main-flow'
                Description = "Main visual flow for PR #$PrNumber"
                Requirement = 'Required'
                Assertions = @("PR$PrNumber-MAIN/PR$PrNumber-MAIN.check")
            }
        )
        $inputs = @(Get-PtVerificationInputs -Skill $skillRoot -Inputs @(
            @{ Path = $chkFile; Name = "pr-$PrNumber-checklist.md"; Role = 'Checklist' }
        ))
        $run = New-PtVerificationRun -Workspace $ArchivePath -Module 'PowerToys Run' `
            -Bits 'installed shipped artifact 0.104.3571.0 (read-only)' -Scenario 'B' `
            -Items $items -Inputs $inputs -VideoPlan $videoPlan

        $pre = Start-PtVerificationAttempt -Run $run -Context Preflight -Kind Normal -Name 'Preflight' -Activate
        Set-PtVerificationPrContext -Run $run -Number $PrNumber -Title "Fix PR #$PrNumber" `
            -Url "https://github.com/microsoft/PowerToys/pull/$PrNumber" -Author 'tester' -State 'MERGED' `
            -Modules @('PowerToys Run') -BuildProvenance 'test-build' -ComparisonMode 'BeforeAfter'
        Invoke-PtVerificationStep -Attempt $pre -Name 'Check' -Command 'probe' -Action { 'ok' } | Out-Null
        Stop-PtVerificationAttempt $pre -Reason 'done'

        $case = Start-PtVerificationAttempt -Run $run -ItemId "PR$PrNumber-MAIN" -Kind Normal -Name 'Capture raw clips' -Activate
        Invoke-PtVerificationStep -Attempt $case -Name 'Record raw clips' -Command 'record' -Action {
            $bPath = New-PtVerificationArtifactPath -Attempt $case -Name 'before-raw.mp4'
            $aPath = New-PtVerificationArtifactPath -Attempt $case -Name 'after-raw.mp4'
            New-MinimalTestMp4 -Path $bPath -DurationTicks 6000
            New-MinimalTestMp4 -Path $aPath -DurationTicks 6000
            $bArt = Add-PtVerificationArtifact -Attempt $case -Path $bPath -Kind Video -Description 'Raw BEFORE clip' -StepId $case.LastStepId
            $aArt = Add-PtVerificationArtifact -Attempt $case -Path $aPath -Kind Video -Description 'Raw AFTER clip' -StepId $case.LastStepId
            $obs = Add-PtVerificationObservation -Attempt $case -AssertionId "PR$PrNumber-MAIN.check" `
                -Actual 'Before reproduced; after fixed.' -Evidence @($bArt, $aArt) `
                -MediaRanges @(
                    @{ Path = $bArt.Path; Label = 'Raw BEFORE'; StartSeconds = 0.0; EndSeconds = 5.5 }
                    @{ Path = $aArt.Path; Label = 'Raw AFTER'; StartSeconds = 0.0; EndSeconds = 5.5 }
                )
            Add-PtVerificationAssertion -Attempt $case -AssertionId "PR$PrNumber-MAIN.check" -ObservationSequence $obs `
                -Verdict PASS -Category 'Visual check' -Reason 'Verified before and after.'
        } | Out-Null
        Stop-PtVerificationAttempt $case -Reason 'done'
        Complete-PtVerificationItem -Run $run -ItemId "PR$PrNumber-MAIN" -Reason 'Passed' | Out-Null

        $clean = Start-PtVerificationAttempt -Run $run -Context Cleanup -Kind Normal -Name 'Cleanup' -Activate
        Invoke-PtVerificationStep -Attempt $clean -Name 'Restore' -Command 'restore' -Action {
            $rPath = New-PtVerificationArtifactPath -Attempt $clean -Name 'restored.json'
            '{"ok":true}' | Set-Content -LiteralPath $rPath -Encoding utf8
            $rArt = Add-PtVerificationArtifact -Attempt $clean -Path $rPath -Kind Restoration -Description 'Restored' -StepId $clean.LastStepId
            Add-PtVerificationRestoration -Attempt $clean -Verdict PASS -Reason 'Restored cleanly' -Evidence @($rArt)
        } | Out-Null
        Stop-PtVerificationAttempt $clean -Reason 'done'

        if ($WithPresentation) {
            $rep = Start-PtVerificationAttempt -Run $run -Context Diagnostic -Kind Diagnostic -Name 'Report preparation' -Activate
            Invoke-PtVerificationStep -Attempt $rep -Name 'Register captioned presentation' -Command 'assemble' -Action {
                $pPath = New-PtVerificationArtifactPath -Attempt $rep -Name "pr$PrNumber-before-after-presentation.mp4"
                New-MinimalTestMp4 -Path $pPath -DurationTicks 12000
                $pArt = Add-PtVerificationArtifact -Attempt $rep -Path $pPath -Kind Video `
                    -Description 'Captioned BEFORE -> AFTER presentation' -StepId $rep.LastStepId
                Set-PtVerificationPresentationVideo -Run $run -Video $pArt `
                    -Title "BEFORE -> AFTER captioned comparison (PR #$PrNumber)" `
                    -MediaRanges @(
                        @{ Label = 'BEFORE (v0.104.3561): bug'; StartSeconds = 0.0; EndSeconds = 6.0 }
                        @{ Label = 'AFTER (v0.104.3571): fixed'; StartSeconds = 6.0; EndSeconds = 12.0 }
                    )
            } | Out-Null
            Stop-PtVerificationAttempt $rep -Reason 'done'
        }

        Complete-PtVerificationRun -Run $run -NoFriction | Out-Null
        Test-PtVerificationArchive -Workspace $ArchivePath | Out-Null
    }
    finally {
        Remove-Item -LiteralPath $chkFile -Force -ErrorAction SilentlyContinue
    }
}

Describe 'Set-PtVerificationPresentationVideo, report.html featured layout, and Export-PtBatchReport' {
    BeforeAll {
        . $reportScript
    }

    It 'features the captioned BEFORE -> AFTER video in report.html with raw captures as side materials and links the exact same single video in batch index.html' {
        $batchDir = Join-Path $env:TEMP ('pt-pres-batch-' + [guid]::NewGuid().ToString('N').Substring(0,8))
        New-Item -ItemType Directory -Path $batchDir -Force | Out-Null
        try {
            $pr1Dir = Join-Path $batchDir 'PowerToysRun-PR52718'
            $pr2Dir = Join-Path $batchDir 'PowerToysRun-PR52928'
            New-CompletedScenarioBArchive -ArchivePath $pr1Dir -PrNumber 52718 -WithPresentation
            New-CompletedScenarioBArchive -ArchivePath $pr2Dir -PrNumber 52928

            # 1. Single-PR report.html with presentation video: featured card + raw side materials in same section
            $html1 = Get-Content -LiteralPath (Join-Path $pr1Dir 'report.html') -Raw
            $html1 | Should Match 'class="video-card video-featured"'
            $html1 | Should Match 'Primary Before \+ After'
            $html1 | Should Match 'pr52718-before-after-presentation\.mp4'
            $html1 | Should Match 'Raw source captures \(side materials\)'
            $html1 | Should Match 'before-raw\.mp4'
            $html1 | Should Match 'after-raw\.mp4'
            # Featured card must appear before Raw source captures heading
            ($html1.IndexOf('video-card video-featured') -lt $html1.IndexOf('Raw source captures (side materials)')) | Should Be $true

            # 2. Batch Export-PtBatchReport links at most one primary video per PR matching report.html 1:1
            $batch = Export-PtBatchReport -BatchDirectory $batchDir -Entries @(
                @{ PrNumber = 52718; Status = 'Executed'; ArchiveDir = 'PowerToysRun-PR52718' }
                @{ PrNumber = 52928; Status = 'Executed'; ArchiveDir = 'PowerToysRun-PR52928' }
            )
            $batchResults = Get-Content -LiteralPath $batch.Results -Raw | ConvertFrom-Json
            $row1 = @($batchResults.Entries | Where-Object PrNumber -eq 52718)[0]
            $row2 = @($batchResults.Entries | Where-Object PrNumber -eq 52928)[0]

            $row1.IsPresentationVideo | Should Be $true
            $row1.PrimaryVideoPath | Should Match 'PowerToysRun-PR52718/.*pr52718-before-after-presentation\.mp4$'
            # Backwards compatibility: legacy archive without PresentationVideo falls back to first MediaRanges clip
            $row2.IsPresentationVideo | Should Be $false
            $row2.PrimaryVideoPath | Should Match 'PowerToysRun-PR52928/.*(?:before|after)-raw\.mp4$'

            $indexHtml = Get-Content -LiteralPath $batch.Index -Raw
            $indexHtml | Should Match 'Watch captioned MP4'
            $indexHtml | Should Match 'pr52718-before-after-presentation\.mp4'
        }
        finally {
            Remove-Item -LiteralPath $batchDir -Recurse -Force -ErrorAction SilentlyContinue
        }
    }

    It 'rejects non-Video artifacts and out-of-bounds chapter ranges on Set-PtVerificationPresentationVideo' {
        $ws = Join-Path $env:TEMP ('pt-pres-err-' + [guid]::NewGuid().ToString('N').Substring(0,8))
        $chkFile = Join-Path $env:TEMP ('pt-pres-err-chk-' + [guid]::NewGuid().ToString('N').Substring(0,8) + '.md')
        '# Check' | Set-Content -LiteralPath $chkFile -Encoding utf8
        try {
            $items = @(@{ Id = 'I1'; Description = 'Item 1'; Admin = 'NO'; Clarity = 'CLEAR'; UserVisible = $true; Assertions = @(@{ Id = 'I1.a'; Description = 'Check' }) })
            $inputs = @(Get-PtVerificationInputs -Skill $skillRoot -Inputs @(@{ Path = $chkFile; Name = 'chk.md'; Role = 'Checklist' }))
            $run = New-PtVerificationRun -Workspace $ws -Module 'PowerToys Run' -Bits 'test' -Scenario 'B' -Items $items -Inputs $inputs
            $att = Start-PtVerificationAttempt -Run $run -Context Diagnostic -Kind Diagnostic -Name 'Test' -Activate
            Invoke-PtVerificationStep -Attempt $att -Name 'Artifacts' -Command 'mk' -Action {
                $txtPath = New-PtVerificationArtifactPath -Attempt $att -Name 'note.txt'
                'hello' | Set-Content -LiteralPath $txtPath -Encoding utf8
                $txtArt = Add-PtVerificationArtifact -Attempt $att -Path $txtPath -Kind Evidence -Description 'text' -StepId $att.LastStepId

                $caughtNonVideo = $null
                try { Set-PtVerificationPresentationVideo -Run $run -Video $txtArt } catch { $caughtNonVideo = $_ }
                ($null -ne $caughtNonVideo) | Should Be $true
                $caughtNonVideo.Exception.Message | Should Match 'registered Video artifact'

                # Forged reference that relabels a registered Evidence text file as Kind='Video' must also be rejected
                $forged = [pscustomobject]@{ Path = $txtArt.Path; Kind = 'Video'; Length = $txtArt.Length; Sha256 = $txtArt.Sha256 }
                $caughtForged = $null
                try { Set-PtVerificationPresentationVideo -Run $run -Video $forged } catch { $caughtForged = $_ }
                ($null -ne $caughtForged) | Should Be $true
                $caughtForged.Exception.Message | Should Match "registered Kind is 'Evidence'"

                $caughtForgedCtx = $null
                try {
                    Set-PtVerificationPrContext -Run $run -Number 123 -Title 'Test' -PresentationVideo $forged
                } catch { $caughtForgedCtx = $_ }
                ($null -ne $caughtForgedCtx) | Should Be $true
                $caughtForgedCtx.Exception.Message | Should Match "registered Kind is 'Evidence'"

                $mp4Path = New-PtVerificationArtifactPath -Attempt $att -Name 'clip.mp4'
                New-MinimalTestMp4 -Path $mp4Path -DurationTicks 5000
                $mp4Art = Add-PtVerificationArtifact -Attempt $att -Path $mp4Path -Kind Video -Description 'clip' -StepId $att.LastStepId
                $script:mp4ArtForReuse = $mp4Art

                $caughtRange = $null
                try {
                    Set-PtVerificationPresentationVideo -Run $run -Video $mp4Art -MediaRanges @(
                        @{ Label = 'Too long'; StartSeconds = 0.0; EndSeconds = 9.0 }
                    )
                } catch { $caughtRange = $_ }
                ($null -ne $caughtRange) | Should Be $true
                $caughtRange.Exception.Message | Should Match 'outside the video duration'
            } | Out-Null
            Stop-PtVerificationAttempt $att -Reason 'done'

            # Re-registering the same video path in a second attempt produces a ReferenceOnly ArtifactAdded event;
            # Set-PtVerificationPresentationVideo must still resolve the original registration cleanly.
            $att2 = Start-PtVerificationAttempt -Run $run -Context Diagnostic -Kind Diagnostic -Name 'Reuse video' -Activate
            Invoke-PtVerificationStep -Attempt $att2 -Name 'Reuse clip' -Command 'reuse' -Action {
                $reusedPath = Resolve-PtReportPath $run $script:mp4ArtForReuse.Path
                $reusedArt = Add-PtVerificationArtifact -Attempt $att2 -Path $reusedPath -Kind Video -Description 'Reused clip' -StepId $att2.LastStepId
                $reusedArt.ReferenceOnly | Should Be $true
                Set-PtVerificationPresentationVideo -Run $run -Video $reusedArt -Title 'Reused presentation'
            } | Out-Null
            Stop-PtVerificationAttempt $att2 -Reason 'done'
        }
        finally {
            Remove-Item -LiteralPath $ws -Recurse -Force -ErrorAction SilentlyContinue
            Remove-Item -LiteralPath $chkFile -Force -ErrorAction SilentlyContinue
        }
    }
}

Describe 'Test-PtDriverScript input roles and transitive step-recording helper detection' {
    BeforeAll {
        . (Join-Path $skillRoot 'scripts\pt-driver-lint.ps1')
    }

    It 'rejects unsupported Template input Role and accepts step-recording helpers inside Start-PtVerificationAttempt' {
        $tmp1 = Join-Path $env:TEMP ('pt-lint-test-role-' + [guid]::NewGuid().ToString('N').Substring(0,8) + '.ps1')
        $tmp2 = Join-Path $env:TEMP ('pt-lint-test-helper-' + [guid]::NewGuid().ToString('N').Substring(0,8) + '.ps1')
        $tmp3 = Join-Path $env:TEMP ('pt-lint-test-empty-' + [guid]::NewGuid().ToString('N').Substring(0,8) + '.ps1')
        try {
            '$inputs = @(@{ Path = "foo.ps1"; Name = "foo.ps1"; Role = "Template" })' | Set-Content -LiteralPath $tmp1 -Encoding utf8
            $r1 = Test-PtDriverScript -Path $tmp1
            $r1.Valid | Should Be $false
            @($r1.Issues | Where-Object Kind -eq 'InvalidInputRole').Count | Should Be 1

            # Select-PtComboBoxItem records steps internally via Invoke-PtWinApp; must not false-flag EmptyVerificationAttempt
            @'
$a = Start-PtVerificationAttempt -Run $run -Context Preflight -Kind Normal -Name 'Select' -Activate
Select-PtComboBoxItem -Hwnd 123 -ComboAutomationId 'Mode' -ItemText 'Normal'
Stop-PtVerificationAttempt $a -Reason 'done'
'@ | Set-Content -LiteralPath $tmp2 -Encoding utf8
            $r2 = Test-PtDriverScript -Path $tmp2
            @($r2.Issues | Where-Object Kind -eq 'EmptyVerificationAttempt').Count | Should Be 0

            # Attempt calling only Set-PtVerificationPrContext (no step-producing helper) must still be flagged
            @'
$a = Start-PtVerificationAttempt -Run $run -Context Diagnostic -Kind Diagnostic -Name 'Empty' -Activate
Set-PtVerificationPrContext -Run $run -Number 1 -Title 'Only context'
Stop-PtVerificationAttempt $a -Reason 'done'
'@ | Set-Content -LiteralPath $tmp3 -Encoding utf8
            $r3 = Test-PtDriverScript -Path $tmp3
            @($r3.Issues | Where-Object Kind -eq 'EmptyVerificationAttempt').Count | Should Be 1

            # Driver-local wrapper calling Invoke-PtWinApp must be recognized, unrelated $fixture.Status -eq 'Ok'
            # and same-named $result in another function or after reassignment must not false-flag.
            $tmp4 = Join-Path $env:TEMP ('pt-lint-test-local-' + [guid]::NewGuid().ToString('N').Substring(0,8) + '.ps1')
            @'
function Drive-LocalStep { Invoke-PtWinApp -Arguments @('inspect') }
function Check-Ui {
    $result = Get-PtUiObservation -Hwnd 123 -AutomationId 'Toggle'
    if ($result.Status -eq 'Ok') { }
    $result = Get-OtherFixture
    if ($result.Status -eq 'Ok') { }
}
function Check-Fixture {
    $result = Get-OtherFixture
    if ($result.Status -eq 'Ok') { }
}
$a = Start-PtVerificationAttempt -Run $run -Context Preflight -Kind Normal -Name 'Local' -Activate
Drive-LocalStep
Stop-PtVerificationAttempt $a -Reason 'done'
'@ | Set-Content -LiteralPath $tmp4 -Encoding utf8
            try {
                $r4 = Test-PtDriverScript -Path $tmp4
                @($r4.Issues | Where-Object Kind -eq 'EmptyVerificationAttempt').Count | Should Be 0
                # Only line 4 ($result immediately after Get-PtUiObservation) is flagged; lines 6 (reassigned) and 10 (other scope) are not
                $obsIssues = @($r4.Issues | Where-Object Kind -eq 'InvalidObservationStatus')
                $obsIssues.Count | Should Be 1
                $obsIssues[0].Line | Should Be 4
            } finally {
                Remove-Item -LiteralPath $tmp4 -Force -ErrorAction SilentlyContinue
            }
        }
        finally {
            Remove-Item -LiteralPath $tmp1, $tmp2, $tmp3 -Force -ErrorAction SilentlyContinue
        }
    }
}
