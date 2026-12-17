#requires -Version 7.0
<#
.SYNOPSIS
Dependency-free, offline reporter acceptance. All evidence is synthetic; no desktop/state access.
.EXAMPLE
pwsh -NoProfile -File .\Test-PtVerificationReport.ps1 -Workspace C:\temp\pt-report-acceptance-unique
#>
param(
    [string]$Workspace = (Join-Path $env:TEMP "pt-report-acceptance-$([Guid]::NewGuid().ToString('N'))")
)

function Invoke-PtVerificationReportAcceptance {
    param([Parameter(Mandatory)][string]$Workspace)
    $ErrorActionPreference = 'Stop'
    . "$PSScriptRoot\..\pt-verification-report.ps1"
    $Workspace = [IO.Path]::GetFullPath($Workspace)
    if (Test-Path -LiteralPath $Workspace) { throw 'Use a new acceptance workspace.' }
    [IO.Directory]::CreateDirectory($Workspace) | Out-Null
    $results = [Collections.Generic.List[object]]::new()
    function Require([bool]$Condition, [string]$Message) { if (-not $Condition) { throw $Message } }
    function Reject([scriptblock]$Action, [string]$Pattern) {
        try { & $Action | Out-Null }
        catch { if ($_.Exception.Message -notmatch $Pattern) { throw }; return }
        throw "Expected rejection: $Pattern"
    }
    function Check([string]$Name, [scriptblock]$Action) {
        $clock = [Diagnostics.Stopwatch]::StartNew()
        try {
            & $Action | Out-Null
            $results.Add([pscustomobject]@{ Name = $Name; Status = 'PASS'; Milliseconds = $clock.ElapsedMilliseconds })
        } catch {
            $results.Add([pscustomobject]@{ Name = $Name; Status = 'FAIL'; Milliseconds = $clock.ElapsedMilliseconds; Error = $_.ToString(); Stack = $_.ScriptStackTrace })
            throw
        } finally {
            [IO.File]::WriteAllText("$Workspace\acceptance-results.json", (ConvertTo-Json -InputObject $results.ToArray() -Depth 10))
        }
    }
    $unicode = ([string][char]0x4E2D) + [char]0x6587 + ' | `ticks` <tag> & [link](url)' + "`r`nsecond line"
    $source = "$Workspace\source.txt"
    [IO.File]::WriteAllText($source, $unicode)
    $fixture = "$Workspace\probe.txt"
    [IO.File]::WriteAllText($fixture, "SYNTHETIC OFFLINE OBSERVATION ONLY`n$unicode")
    $png = "$Workspace\synthetic.png"
    [IO.File]::WriteAllBytes($png, [Convert]::FromBase64String('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aWZkAAAAASUVORK5CYII='))
    # One-second, two-frame blue fixture; tests need no encoder or desktop.
    $mp4 = "$Workspace\synthetic.mp4"
    [IO.File]::WriteAllBytes($mp4, [Convert]::FromBase64String('AAAAIGZ0eXBpc29tAAACAGlzb21pc28yYXZjMW1wNDEAAAMwbW9vdgAAAGxtdmhkAAAAAAAAAAAAAAAAAAAD6AAAA+gAAQAAAQAAAAAAAAAAAAAAAAEAAAAAAAAAAAAAAAAAAAABAAAAAAAAAAAAAAAAAABAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAgAAAlt0cmFrAAAAXHRraGQAAAADAAAAAAAAAAAAAAABAAAAAAAAA+gAAAAAAAAAAAAAAAAAAAAAAAEAAAAAAAAAAAAAAAAAAAABAAAAAAAAAAAAAAAAAABAAAAAABAAAAAQAAAAAAAkZWR0cwAAABxlbHN0AAAAAAAAAAEAAAPoAAAAAAABAAAAAAHTbWRpYQAAACBtZGhkAAAAAAAAAAAAAAAAAABAAAAAQABVxAAAAAAALWhkbHIAAAAAAAAAAHZpZGUAAAAAAAAAAAAAAABWaWRlb0hhbmRsZXIAAAABfm1pbmYAAAAUdm1oZAAAAAEAAAAAAAAAAAAAACRkaW5mAAAAHGRyZWYAAAAAAAAAAQAAAAx1cmwgAAAAAQAAAT5zdGJsAAAAvnN0c2QAAAAAAAAAAQAAAK5hdmMxAAAAAAAAAAEAAAAAAAAAAAAAAAAAAAAAABAAEABIAAAASAAAAAAAAAABFExhdmM2My4xLjEwMiBsaWJ4MjY0AAAAAAAAAAAAAAAAGP//AAAANGF2Y0MBZAAK/+EAF2dkAAqs2V7ARAAAAwAEAAADABA8SJZYAQAGaOvjyyLA/fj4AAAAABBwYXNwAAAAAQAAAAEAAAAUYnRydAAAAAAAABa4AAAAAAAAABhzdHRzAAAAAAAAAAEAAAACAAAgAAAAABRzdHNzAAAAAAAAAAEAAAABAAAAHHN0c2MAAAAAAAAAAQAAAAEAAAACAAAAAQAAABxzdHN6AAAAAAAAAAAAAAACAAACywAAAAwAAAAUc3RjbwAAAAAAAAABAAADYAAAAGF1ZHRhAAAAWW1ldGEAAAAAAAAAIWhkbHIAAAAAAAAAAG1kaXJhcHBsAAAAAAAAAAAAAAAALGlsc3QAAAAkqXRvbwAAABxkYXRhAAAAAQAAAABMYXZmNjMuMS4xMDIAAAAIZnJlZQAAAt9tZGF0AAACrQYF//+p3EXpvebZSLeWLNgg2SPu73gyNjQgLSBjb3JlIDE2NSByMzIyMyAwNDgwY2IwIC0gSC4yNjQvTVBFRy00IEFWQyBjb2RlYyAtIENvcHlsZWZ0IDIwMDMtMjAyNSAtIGh0dHA6Ly93d3cudmlkZW9sYW4ub3JnL3gyNjQuaHRtbCAtIG9wdGlvbnM6IGNhYmFjPTEgcmVmPTMgZGVibG9jaz0xOjA6MCBhbmFseXNlPTB4MzoweDExMyBtZT1oZXggc3VibWU9NyBwc3k9MSBwc3lfcmQ9MS4wMDowLjAwIG1peGVkX3JlZj0xIG1lX3JhbmdlPTE2IGNocm9tYV9tZT0xIHRyZWxsaXM9MSA4eDhkY3Q9MSBjcW09MCBkZWFkem9uZT0yMSwxMSBmYXN0X3Bza2lwPTEgY2hyb21hX3FwX29mZnNldD0tMiB0aHJlYWRzPTEgbG9va2FoZWFkX3RocmVhZHM9MSBzbGljZWRfdGhyZWFkcz0wIG5yPTAgZGVjaW1hdGU9MSBpbnRlcmxhY2VkPTAgYmx1cmF5X2NvbXBhdD0wIGNvbnN0cmFpbmVkX2ludHJhPTAgYmZyYW1lcz0zIGJfcHlyYW1pZD0yIGJfYWRhcHQ9MSBiX2JpYXM9MCBkaXJlY3Q9MSB3ZWlnaHRiPTEgb3Blbl9nb3A9MCB3ZWlnaHRwPTIga2V5aW50PTI1MCBrZXlpbnRfbWluPTIgc2NlbmVjdXQ9NDAgaW50cmFfcmVmcmVzaD0wIHJjX2xvb2thaGVhZD00MCByYz1jcmYgbWJ0cmVlPTEgY3JmPTIzLjAgcWNvbXA9MC42MCBxcG1pbj0wIHFwbWF4PTY5IHFwc3RlcD00IGlwX3JhdGlvPTEuNDAgYXE9MToxLjAwAIAAAAAWZYiEABT//uzafgU3DFb59dMhveABgQAAAAhBmiFsQS/+4A=='))
    $inputs = @(
        @{ Name = 'skill.txt'; Role = 'Skill'; Path = $source }
        @{ Name = 'profile.txt'; Role = 'Profile'; Path = $source }
        @{ Name = 'checklist.txt'; Role = 'Checklist'; Path = $source }
        @{ Name = 'reporter.ps1'; Role = 'Helper'; Path = "$PSScriptRoot\..\pt-verification-report.ps1" }
    )
    function Item([string]$Id, [bool]$Visible = $false) {
        @{ Id = $Id; Description = $unicode; Admin = 'NO'; Clarity = 'CLEAR'; UserVisible = $Visible
           Assertions = @(
               @{ Id = 'opens'; Description = "Observed opening: $unicode" }
               @{ Id = 'content'; Description = 'Observed content' }
           ) }
    }
    function NewRun([string]$Name, [object[]]$Items = @((Item 'L1'))) {
        New-PtVerificationRun -Workspace "$Workspace\$Name" -Module 'Synthetic reporter acceptance' -Bits 'SYNTHETIC files only; no installed product exercised' `
            -Scenario InfrastructureAcceptance -Items $Items -Inputs $inputs
    }
    function Observe($Attempt, [switch]$Image) {
        Invoke-PtVerificationStep -Attempt $Attempt -Name 'Synthetic probe' -Command $unicode -Action { $unicode } | Out-Null
        $evidence = Add-PtVerificationArtifact $Attempt $fixture Evidence 'Synthetic probe result, not product behavior' -Synthetic
        $proof = @($evidence)
        if ($Image) {
            $proof += Invoke-PtVerificationStep $Attempt -Name 'Import synthetic PNG, not a product capture' `
                -Command 'Add-PtVerificationArtifact -Path synthetic.png -Kind Screenshot -Synthetic' -Action {
                    Add-PtVerificationArtifact $Attempt $png Screenshot 'Synthetic 1x1 PNG, not a product capture' -Synthetic
                }
        }
        foreach ($id in 'opens','content') {
            Add-PtVerificationAssertion $Attempt $id PASS 'synthetic fixture comparison' 'Explicit offline fixture observation' -Evidence $proof
        }
        $evidence
    }
    function Preflight($Run) {
        $attempt = Start-PtVerificationAttempt $Run -Context Preflight -Kind Normal -Name 'Offline fixture preflight'
        Invoke-PtVerificationStep $attempt -Name 'Synthetic preflight' -Command "'offline, not an interactive session probe'" -Action { 'offline' } | Out-Null
        Stop-PtVerificationAttempt $attempt -Reason 'Synthetic preflight recorded'
    }
    function Cleanup($Run, [string]$Verdict = 'PASS') {
        $attempt = Start-PtVerificationAttempt $Run -Context Cleanup -Kind Normal -Name 'Offline fixture restoration receipt'
        Invoke-PtVerificationStep $attempt -Name 'Synthetic baseline comparison' -Command "'No product state was touched'" -Action { 'No product state was touched' } | Out-Null
        $proof = Add-PtVerificationArtifact $attempt $fixture Restoration 'Synthetic no-mutation baseline comparison' -Synthetic
        Add-PtVerificationRestoration $attempt -Verdict $Verdict -Reason 'Offline fixture receipt; no desktop or settings interaction' -Evidence @($proof)
        Stop-PtVerificationAttempt $attempt -Reason 'Synthetic cleanup context completed'
    }

    function PolicyRun([string]$Name,[object[]]$Items=@((Item 'L1' $true)),[object[]]$Plan) {
        $arguments=@{Workspace="$Workspace\$Name";Module='OFFLINE video-policy acceptance';Bits='SYNTHETIC fixtures, not a product signoff'
            Scenario='B';Items=$Items;Inputs=$inputs}
        if($PSBoundParameters.ContainsKey('Plan')){$arguments.VideoPlan=$Plan}
        New-PtVerificationRun @arguments
    }
    function PolicyImage($Attempt) {
        # Controlled fixture references exercise the production gate; no product behavior is claimed.
        Invoke-PtVerificationStep $Attempt -Name 'Offline image fixture' -Command 'Import controlled PNG fixture' -Action {
            Add-PtVerificationArtifact $Attempt $png Screenshot 'OFFLINE fixture only'
        }
    }
    function PolicyVideo($Attempt,[switch]$Synthetic) {
        Invoke-PtVerificationStep $Attempt -Name 'Offline video fixture' -Command 'Import controlled MP4 fixture' -Action {
            Add-PtVerificationArtifact $Attempt $mp4 Video 'OFFLINE fixture only' -Synthetic:$Synthetic
        }
    }
    function PolicyJudgment($Attempt,[string]$Id,$Image,$Video,[switch]$NoRange,[string]$Verdict='PASS') {
        $arguments=@{Attempt=$Attempt;AssertionId=$Id;Verdict=$Verdict
            Category=$(if($Verdict -eq 'FAIL'){'product'}else{'offline comparison'});Reason='OFFLINE controlled observation'
            Evidence=@($Image)}
        if($Video){
            $arguments.Evidence+=@($Video)
            if(-not $NoRange){$arguments.MediaRanges=@(@{Path=$Video.Path;Label='Observed action';StartSeconds=0.1;EndSeconds=0.9})}
        }
        Add-PtVerificationAssertion @arguments
    }

    Check 'Video plans are frozen, exhaustive and default to required even for nonvisual flags' {
        $plan=@(@{Id='flow';Description='Shared story';Requirement='Required';Assertions=@('L1/opens','L1/content')})
        $run=PolicyRun 'video-frozen' -Plan $plan
        $plan[0].Description='caller mutation'
        $state=Get-PtReportState $run
        Require ($state.Metadata.VideoPolicy.Version -eq 1 -and $state.VideoCoverage.Flows[0].Description -eq 'Shared story') 'Video plan was not frozen'
        foreach($bad in @(
            @(@{Id='x';Description='Missing';Requirement='Required';Assertions=@('L1/opens')}),
            @(@{Id='x';Description='Duplicate';Requirement='Required';Assertions=@('L1/opens','L1/opens','L1/content')}),
            @(@{Id='x';Description='Unknown';Requirement='Required';Assertions=@('L1/opens','L1/unknown')}),
            @(@{Id='x';Description='No reason';Requirement='Exempt';Reason=' ';Assertions=@('L1/opens','L1/content')})
        )){
            Reject {PolicyRun ('bad-plan-'+[guid]::NewGuid().ToString('N')) -Plan $bad} 'video|Video'
        }
        Reject {PolicyRun 'empty-video-plan' -Plan @()} 'Video plan'
        Reject {New-PtVerificationRun -Workspace "$Workspace\a-plan" -Module offline -Bits offline -Scenario A -Items @((Item L1)) -Inputs $inputs -VideoPlan $plan} 'only.*Scenario B'
        $nonvisual=PolicyRun 'unexplained-nonvisual' -Items @((Item L1))
        Require ((Get-PtReportState $nonvisual).VideoCoverage.Flows[0].Status -eq 'Missing') 'UserVisible=false silently waived video classification'
    }

    Check 'Screenshot-only PR results stay PASS but video delivery is Missing or explicitly Blocked' {
        $run=PolicyRun 'video-screenshot-only'
        Preflight $run
        $a=Start-PtVerificationAttempt $run -ItemId L1 -Kind Normal -Name 'Offline successful behavior'
        $image=PolicyImage $a
        foreach($id in 'opens','content'){PolicyJudgment $a $id $image}
        Stop-PtVerificationAttempt $a -Reason observed
        Complete-PtVerificationItem $run L1 -Reason observed
        $review=Get-PtVerificationReview $run
        Require ($review.Items[0].Verdict -eq 'PASS' -and $review.VideoCoverage.Flows[0].Status -eq 'Missing') 'Video changed the product verdict or screenshot satisfied video'
        Reject {Add-PtVerificationVideoBlocker $a unknown BLK-ENV 'Offline obstacle' @($image)} 'required flow'
        Reject {Add-PtVerificationVideoBlocker $a L1 BLK-INCOMPLETE 'Did not record' @($image)} 'Missing'
        Add-PtVerificationVideoBlocker $a L1 BLK-ENV "$unicode owner's capture" @($image)
        $review=Get-PtVerificationReview $run
        Require ($review.VideoCoverage.Flows[0].Status -eq 'Blocked' -and $review.Items[0].Assertions[0].Verdict -eq 'PASS') 'Capture obstacle changed an assertion judgment'
        Require ((Get-PtVerificationReview $run).RecomputedItems -eq 0) 'Unchanged policy review reprojected items'
        Cleanup $run
        $export=Complete-PtVerificationRun $run -Retrospective @(@{
            Source='ENVIRONMENT';Severity='LOW';Friction='Synthetic capture obstacle';Cost='No live work';SuggestedFix='Offline test fixture'
        })
        Require ($export.Signoff -eq 'WITHHELD' -and (Get-PtReportState $run).Items[0].Verdict -eq 'PASS') 'Missing/blocked video did not independently hold signoff'
        $report=[IO.File]::ReadAllText($export.Report)
        Require ($report.Contains('PR video coverage') -and $report.Contains('<strong>Blocked</strong>') -and -not $report.Contains('<tag>')) 'Video coverage/escaping missing in compact report'
        Require ([Net.WebUtility]::HtmlDecode($report).Contains("owner's capture") -and -not $report.Contains('owner&&#35;39;s')) 'Video blocker text was double-escaped'
        Require ([IO.File]::ReadAllText($export.Details).Contains('Video capture blocker history')) 'Detailed blocker history missing'
    }

    Check 'One real-path video can cover twelve assertions and supersede a retained capture blocker' {
        $item=Item L1 $true
        $item.Assertions=@(1..12|ForEach-Object {@{Id="c$_";Description="Offline condition $_"}})
        $run=PolicyRun 'video-twelve' @($item)
        Preflight $run
        $a=Start-PtVerificationAttempt $run -ItemId L1 -Kind Normal -Name 'Offline shared flow'
        $image=PolicyImage $a
        Add-PtVerificationVideoBlocker $a L1 BLK-ENV 'Earlier offline unavailable capture' @($image)
        $video=PolicyVideo $a
        foreach($id in $item.Assertions.Id){PolicyJudgment $a $id $image $video}
        Stop-PtVerificationAttempt $a -Reason observed
        Complete-PtVerificationItem $run L1 -Reason observed
        Cleanup $run
        $review=Get-PtVerificationReview $run
        Require ($review.VideoCoverage.Complete -and $review.VideoCoverage.Flows[0].Status -eq 'Produced') 'Shared video did not cover all claims'
        Require ($review.VideoCoverage.Flows[0].CoveredAssertions.Count -eq 12 -and $review.VideoCoverage.Flows[0].MediaRanges.Count -eq 1) 'Coverage was capped or identical ranges duplicated'
        Require ($review.VideoCoverage.BlockerHistory.Count -eq 1) 'Recovered blocker history was erased'
        $export=Complete-PtVerificationRun $run -NoFriction
        Require ($export.Signoff -eq 'APPROVED') 'Produced coverage still held signoff'
        $state=Get-PtReportState $run
        $before=ConvertTo-Json $state -Depth 60 -Compress
        & {param($s); Set-StrictMode -Version Latest; . "$PSScriptRoot\..\pt-verification-render.ps1"
            ConvertTo-PtVerificationSummary $s details.md results.json artifact-manifest.json|Out-Null
        } $state
        Require ((ConvertTo-Json $state -Depth 60 -Compress) -ceq $before) 'Video renderer mutated supplied state'
        Move-Item $run.Workspace "$Workspace\video-twelve-moved"
        Require (Test-PtVerificationArchive "$Workspace\video-twelve-moved").Valid 'Policy/ranges did not survive relocation'
    }

    Check 'Missing a second changed feature is visible even when the first has a video' {
        $run=PolicyRun 'video-feature-gap' -Plan @(
            @{Id='pick';Description='I shortcut';Requirement='Required';Assertions=@('L1/opens')},
            @{Id='delete';Description='Delete shortcut';Requirement='Required';Assertions=@('L1/content')}
        )
        Preflight $run
        $a=Start-PtVerificationAttempt $run -ItemId L1 -Kind Normal -Name 'Offline partial video'
        $image=PolicyImage $a;$video=PolicyVideo $a
        PolicyJudgment $a opens $image $video
        PolicyJudgment $a content $image
        Stop-PtVerificationAttempt $a -Reason observed
        Complete-PtVerificationItem $run L1 -Reason observed
        Cleanup $run
        $state=Get-PtReportState $run
        Require ($state.VideoCoverage.Flows[0].Status -eq 'Produced' -and $state.VideoCoverage.Flows[1].Status -eq 'Missing') 'One feature video covered an unrelated missing feature'
        Require ($state.VideoCoverage.Flows[1].MissingAssertions[0] -eq 'L1/content') 'Missing claim identity lost'
        Require ((Complete-PtVerificationRun $run -NoFriction).Signoff -eq 'WITHHELD') 'Incomplete feature coverage approved'
    }

    Check 'Justified nonvisual exemption needs no video and never waives behavioral coverage' {
        foreach($verdict in 'PASS','FAIL'){
            $run=PolicyRun "video-exempt-$verdict" @((Item L1)) @(
                @{Id='unit';Description='Internal arithmetic tests';Requirement='Exempt';Reason='Test-only arithmetic assertions have no UI or UX change.';Assertions=@('L1/opens','L1/content')}
            )
            Preflight $run
            $a=Start-PtVerificationAttempt $run -ItemId L1 -Kind Normal -Name 'Offline nonvisual test'
            Invoke-PtVerificationStep $a -Name 'Offline test' -Command 'No product interaction' -Action {'fixture'}|Out-Null
            $proof=Add-PtVerificationArtifact $a $fixture Evidence 'OFFLINE fixture'
            PolicyJudgment $a opens $proof -Verdict $verdict
            PolicyJudgment $a content $proof
            Reject {Add-PtVerificationVideoBlocker $a unit BLK-ENV 'Wrong classification' @($proof)} 'required flow'
            Stop-PtVerificationAttempt $a -Reason observed
            Complete-PtVerificationItem $run L1 -Reason observed
            Cleanup $run
            $export=Complete-PtVerificationRun $run -NoFriction
            $state=Get-PtReportState $run
            Require ($state.VideoCoverage.Flows[0].Status -eq 'Exempt' -and $state.Items[0].Verdict -eq $verdict) 'Exemption changed product result'
            Require (($export.Signoff -eq 'APPROVED') -eq ($verdict -eq 'PASS')) 'Exemption waived a product failure'
        }
    }

    Check 'PR-wide video review includes unselected items and shared same-run capture provenance' {
        $run=PolicyRun 'video-cross-item' @((Item L1 $true),(Item L2 $true)) @(
            @{Id='shared';Description='One captured story';Requirement='Required'
                Assertions=@('L1/opens','L1/content','L2/opens','L2/content')}
        )
        Preflight $run
        $a=Start-PtVerificationAttempt $run -ItemId L1 -Kind Normal -Name 'Offline owner'
        $image=PolicyImage $a;$video=PolicyVideo $a
        foreach($id in 'opens','content'){PolicyJudgment $a $id $image $video}
        Stop-PtVerificationAttempt $a -Reason observed
        Complete-PtVerificationItem $run L1 -Reason observed
        $b=Start-PtVerificationAttempt $run -ItemId L2 -Kind Normal -Name 'Offline independent observation'
        $secondImage=PolicyImage $b
        $shared=Add-PtVerificationArtifact $b (Resolve-PtReportPath $run $video.Path) Video 'Same-run supporting capture'
        Require $shared.ReferenceOnly 'Cross-attempt provenance was lost'
        Reject {Add-PtVerificationVideoBlocker $b shared BLK-ENV 'Old reference only' @($shared)} 'fresh observed'
        foreach($id in 'opens','content'){PolicyJudgment $b $id $secondImage $shared}
        Stop-PtVerificationAttempt $b -Reason observed
        Complete-PtVerificationItem $run L2 -Reason observed
        $review=Get-PtVerificationReview $run -ItemId L1
        Require ($review.Items.Count -eq 1 -and $review.VideoCoverage.Flows[0].CoveredAssertions.Count -eq 4) 'Filtered review lost PR-wide coverage'
        Require ((Get-PtVerificationReview $run -ItemId L1).RecomputedItems -eq 0) 'Unchanged cross-item review reprojected state'
        Cleanup $run
        Require ((Complete-PtVerificationRun $run -NoFriction).Signoff -eq 'APPROVED') 'Same-run supporting footage changed fresh product observations'
    }

    Check 'Diagnostic, synthetic, unmapped and unfinished videos cannot satisfy the PR video gate' {
        foreach($mode in 'diagnostic','synthetic','no-step','no-range'){
            $run=PolicyRun "video-origin-$mode"
            $a=Start-PtVerificationAttempt $run -ItemId L1 -Kind Normal -Name 'Offline origin check'
            $image=PolicyImage $a
            if($mode -eq 'diagnostic'){
                $diag=Start-PtVerificationAttempt $run -ItemId L1 -Kind Diagnostic -Name 'Offline historical clip'
                $old=PolicyVideo $diag
                Stop-PtVerificationAttempt $diag -Reason done
                $video=Add-PtVerificationArtifact $a (Resolve-PtReportPath $run $old.Path) Video 'Offline reference'
                Reject {Add-PtVerificationVideoBlocker $diag L1 BLK-ENV 'Diagnostic only' @($old)} 'Normal'
            }elseif($mode -eq 'no-step'){
                $video=Add-PtVerificationArtifact $a $mp4 Video 'Offline video with no producing step'
            }else{$video=PolicyVideo $a -Synthetic:($mode -eq 'synthetic')}
            foreach($id in 'opens','content'){PolicyJudgment $a $id $image $video -NoRange:($mode -eq 'no-range')}
            Stop-PtVerificationAttempt $a -Reason observed
            Require ((Get-PtVerificationReview $run).VideoCoverage.Flows[0].Status -eq 'Missing') "Video bypassed $mode restriction"
        }
        $run=PolicyRun 'video-unfinished'
        $a=Start-PtVerificationAttempt $run -ItemId L1 -Kind Normal -Name 'Offline unfinished producer'
        $image=PolicyImage $a
        $activeVideo=Invoke-PtVerificationStep $a -Name 'Producing video' -Command 'Offline active producer fixture' -Action {
            $video=Add-PtVerificationArtifact $a $mp4 Video 'Offline active step'
            foreach($id in 'opens','content'){PolicyJudgment $a $id $image $video}
            Require ((Get-PtVerificationReview $run).VideoCoverage.Flows[0].Status -eq 'Missing') 'Active producer counted as completed video'
            $video
        }
        Require ((Get-PtVerificationReview $run).VideoCoverage.Flows[0].Status -eq 'Produced') 'Completed producer did not update incremental coverage'
        PolicyJudgment $a opens $image $activeVideo -Verdict FAIL
        Require ((Get-PtVerificationReview $run).VideoCoverage.Flows[0].Status -eq 'Produced') 'A demonstrated product failure lost its video coverage'
    }

    Check 'Module checklist verdict follows all reviewed assertions, separately from media and closeout' {
        $run=New-PtVerificationRun -Workspace "$Workspace\module-assertions-only" -Module 'Offline module rollup fixture' `
            -Bits 'Controlled inputs only; no product behavior claimed' -Scenario A -Items @((Item L1 $true)) -Inputs $inputs
        Preflight $run
        $a=Start-PtVerificationAttempt $run -ItemId L1 -Kind Normal -Name 'Read controlled text fixture'
        $proof=Invoke-PtVerificationStep $a -Name 'Observe content' -Command 'Register text observation, not media' -Action {
            Add-PtVerificationArtifact $a $fixture Evidence 'Controlled text readback for reporter acceptance'
        }
        Add-PtVerificationAssertion $a opens PASS 'text comparison' 'Observed first condition' -Evidence @($proof)
        Require ((Get-PtVerificationReview $run).Items[0].Verdict -eq 'BLOCKED') 'Missing second assertion passed'
        Add-PtVerificationAssertion $a content PASS 'text comparison' 'Observed second condition' -Evidence @($proof)
        $review=(Get-PtVerificationReview $run).Items[0]
        Require ($review.Verdict -eq 'PASS' -and -not @($review.Issues -match 'screenshot|video').Count) 'Incremental review imposed an extra item gate'
        Reject { Invoke-PtVerificationStep $a -Name 'Unrelated driver error' -Command 'throw' -Action {throw 'fixture error'} } 'fixture error'
        Stop-PtVerificationAttempt $a -Reason 'Recorded error after both observations'
        $state=Get-PtReportState $run
        Require ($state.Items[0].Verdict -eq 'PASS' -and $state.Signoff -eq 'WITHHELD' -and
            @($state.SignoffReasons -match 'execution errors').Count -and @($state.SignoffReasons -match 'awaiting explicit completion').Count) 'Run issues changed or disappeared behind the item verdict'
        $a=Start-PtVerificationAttempt $run -ItemId L1 -Kind Normal -Name 'Recheck the failed probe'
        Invoke-PtVerificationStep $a -Name 'Recovered probe' -Command 'Test-Path fixture' -Action { Test-Path -LiteralPath $fixture }|Out-Null
        Stop-PtVerificationAttempt $a -Reason 'Recovered'
        Complete-PtVerificationItem $run L1 -Reason 'All assertions reviewed'
        Cleanup $run
        $export=Complete-PtVerificationRun $run -NoFriction
        Require ($export.Signoff -eq 'APPROVED' -and (Test-PtVerificationArchive $run.Workspace).Signoff -eq 'APPROVED') 'A complete module checklist needed media on export or replay'
    }

    Check 'Scenario A and pre-policy archives retain their recorded media rules' {
        foreach($scenario in 'A','legacy-A','legacy-B'){
            $run=New-PtVerificationRun -Workspace "$Workspace\video-compat-$scenario" -Module 'OFFLINE compatibility fixture' `
                -Bits 'SYNTHETIC, not a product signoff' -Scenario A -Items @((Item L1 $true)) -Inputs $inputs
            if($scenario -like 'legacy-*'){
                # Construct an old-format fixture before any observations; never rewrite a real archive.
                $metadata=ConvertFrom-PtReportJson ([IO.File]::ReadAllText("$($run.Workspace)\run.json"))
                $metadata.PSObject.Properties.Remove('ItemVerdictPolicy')
                $metadata.Scenario=$scenario.Substring(7)
                [IO.File]::WriteAllText("$($run.Workspace)\run.json",($metadata|ConvertTo-Json -Depth 30))
                [IO.File]::WriteAllText("$($run.Workspace)\events.jsonl",'')
                $run.Sequence=0;$run.LastHash='';$run.EventCache=$null;$run.JournalLength=-1L;$run.JournalWriteTicks=-1L
                Add-PtReportEvent $run RunStarted @{Metadata=Get-PtReportFileReference $run 'run.json' Inventory 'Legacy fixture'}
            }
            Preflight $run
            $a=Start-PtVerificationAttempt $run -ItemId L1 -Kind Normal -Name 'Offline screenshot coverage'
            $proof=if($scenario -eq 'legacy-A'){
                Invoke-PtVerificationStep $a -Name 'Read text fixture' -Command 'Register nonvisual observation' -Action {
                    Add-PtVerificationArtifact $a $fixture Evidence 'Nonvisual fixture'
                }
            }else{PolicyImage $a}
            foreach($id in 'opens','content'){PolicyJudgment $a $id $proof}
            Stop-PtVerificationAttempt $a -Reason observed
            Complete-PtVerificationItem $run L1 -Reason observed
            Cleanup $run
            $export=Complete-PtVerificationRun $run -NoFriction
            $state=Get-PtReportState $run
            if($scenario -eq 'legacy-A'){
                Require ($export.Signoff -eq 'WITHHELD' -and $state.Items[0].Verdict -eq 'BLOCKED' -and
                    @($state.Items[0].Issues -match 'Missing Normal-path screenshot').Count) 'Legacy module visual gate was lost'
            }else{Require ($export.Signoff -eq 'APPROVED') 'Screenshot-only compatibility lost'}
            Require ($null -eq $state.VideoCoverage) 'PR video policy was retroactively applied'
            Require (-not [IO.File]::ReadAllText($export.Report).Contains('PR video coverage')) 'Legacy rendering changed'
            Require (Test-PtVerificationArchive $run.Workspace).Valid 'Legacy archive failed validation'
        }
    }

    Check 'Definitions only when dot-sourced; validates explicit inventory, real inputs and safe paths' {
        Require ($null -eq (Get-PtActiveVerificationAttempt)) 'Ambient context must be opt-in'
        Reject { NewRun 'bad-empty' @() } 'empty|inventory'
        $bad = Item 'L1'
        $bad.UserVisible = 'true'
        Reject { NewRun 'bad-bool' @($bad) } 'boolean'
        Reject { NewRun 'bad-duplicate' @((Item 'L1'),(Item 'L1')) } 'Duplicate item'
        Reject { NewRun 'bad-path' @((Item '..\escape')) } 'Unsafe name'
        $badInputs = @($inputs) + @(@{ Name = 'SKILL.txt'; Role = 'Other'; Path = $source })
        Reject { New-PtVerificationRun -Workspace "$Workspace\bad-inputs" -Module fixture -Bits fixture -Scenario InfrastructureAcceptance -Items @((Item 'L1')) -Inputs $badInputs } 'Duplicate input'
        $badInputs = @(@{ Name = 'source'; Role = 'Skill'; Path = "$Workspace\absent" })
        Reject { New-PtVerificationRun -Workspace "$Workspace\missing-input" -Module fixture -Bits fixture -Scenario InfrastructureAcceptance -Items @((Item 'L1')) -Inputs $badInputs } 'real file'
        Require (-not (Test-Path "$Workspace\bad-duplicate")) 'Invalid inventory created a workspace'
    }

    Check 'New inventories reject optional assertions instead of silently changing coverage' {
        $bad=Item L1
        $bad.Assertions[1].Required=$false
        Reject {NewRun optional-rejected @($bad)} 'Optional assertions are not supported'
        Require (-not (Test-Path "$Workspace\optional-rejected")) 'Rejected optional inventory created a run'
        $bad.Assertions[1].Required='true'
        Reject {NewRun string-required @($bad)} 'Required.*boolean true'
        $bad.Assertions[1].Required=$null
        Reject {NewRun null-required @($bad)} 'Required.*boolean true'
        $bad.Assertions[1]=[pscustomobject]@{Id='content';Description='Optional object';Required=$false}
        Reject {NewRun object-optional @($bad)} 'Optional assertions are not supported'
    }

    Check 'Every declared assertion is mandatory without a Required flag and retains its actual outcome' {
        foreach($outcome in 'PASS','FAIL','BLOCKED','NOT-OBSERVED'){
            $item=Item L1
            $before=ConvertTo-Json $item -Depth 8 -Compress
            $run=NewRun "mandatory-$outcome" @($item)
            Require ((ConvertTo-Json $item -Depth 8 -Compress) -ceq $before) 'Inventory registration mutated the caller'
            Preflight $run
            $a=Start-PtVerificationAttempt $run -ItemId L1 -Kind Normal -Name outcome
            Invoke-PtVerificationStep $a -Name observation -Command 'Synthetic required and conditional observations' -Action {'observed'}|Out-Null
            $proof=Add-PtVerificationArtifact $a $fixture Evidence 'Synthetic observed value' -Synthetic
            Add-PtVerificationAssertion $a opens PASS synthetic 'Observed expected value' -Evidence @($proof)
            $category=switch($outcome){PASS {'synthetic'} FAIL {'product'} BLOCKED {'BLK-ENV'} default {'not-observed'}}
            $reason=switch($outcome){
                PASS {'Observed expected value'}
                FAIL {'Observed a value contrary to the expectation'}
                BLOCKED {'Declared second-monitor condition is unsatisfied in this synthetic fixture'}
                default {'No observation was collected; this is unfinished coverage, not an optional assertion'}
            }
            Add-PtVerificationAssertion $a content $outcome $category $reason -Evidence @($proof)
            Stop-PtVerificationAttempt $a -Reason 'Explicit outcome retained'
            Complete-PtVerificationItem $run L1 -Reason 'Outcome reviewed'
            Cleanup $run
            $export=Complete-PtVerificationRun $run -NoFriction
            $state=Get-PtReportState $run
            $expectedItem=if($outcome -eq 'NOT-OBSERVED'){'BLOCKED'}else{$outcome}
            Require ($state.Items[0].Verdict -eq $expectedItem) 'A declared assertion was treated as optional'
            Require (@($state.Items[0].Assertions|Where-Object {-not $_.Required}).Count -eq 0) 'Implicit mandatory assertions were not projected'
            Require ($state.Items[0].Assertions[1].Reason -ceq $reason) 'Condition or unfinished-coverage reason was changed'
            Require (($export.Signoff -eq 'APPROVED') -eq ($outcome -eq 'PASS')) 'Non-passing coverage was approved'
            Require (-not ([IO.File]::ReadAllText($export.Report)).Contains('required:')) 'New report still advertises an optional/required choice'
            Require (Test-PtVerificationArchive $run.Workspace).Valid 'Mandatory assertion archive is invalid'
        }
    }

    Check 'Legacy true is accepted as metadata without changing the caller inventory' {
        $item=Item L1
        $item.Assertions[1]=[pscustomobject]@{Id='content';Description='Legacy caller';Required=$true}
        $before=ConvertTo-Json $item -Depth 8 -Compress
        $run=NewRun legacy-true @($item)
        Require ((ConvertTo-Json $item -Depth 8 -Compress) -ceq $before) 'Legacy caller inventory was rewritten'
        Require ((Get-PtReportState $run).Items[0].Verdict -eq 'BLOCKED') 'Legacy true bypassed missing coverage'
    }

    Check 'Legacy false never excludes an assertion from review, item verdict or passing categories' {
        foreach($outcome in 'MISSING','PASS','FAIL','BLOCKED','NOT-OBSERVED'){
            $run=NewRun "legacy-$outcome"
            $initial=@(Read-PtReportEvents $run)
            Require ($initial.Count -eq 1 -and $initial[0].Type -eq 'RunStarted') 'Legacy fixture must have no attempts'
            # Construct the old on-disk format only in this fresh synthetic fixture.
            $metadataPath=Join-Path $run.Workspace 'run.json'
            $metadata=ConvertFrom-PtReportJson ([IO.File]::ReadAllText($metadataPath))
            $metadata.Items[0].Assertions[1]|Add-Member NoteProperty Required $false
            [IO.File]::WriteAllText($metadataPath,(ConvertTo-Json $metadata -Depth 30))
            $initial[0].Data.Metadata=Get-PtReportFileReference $run 'run.json' Inventory 'Synthetic legacy inventory'
            $payload=ConvertTo-Json $initial[0] -Depth 40 -Compress
            $envelope=@{Payload=$payload;Sha256=(Get-PtReportHash ([Text.Encoding]::UTF8.GetBytes($payload)))}
            $journalPath=Join-Path $run.Workspace 'events.jsonl'
            [IO.File]::WriteAllText($journalPath,((ConvertTo-Json $envelope -Compress)+"`n"))
            $originalMetadataHash=(Get-FileHash -LiteralPath $metadataPath).Hash
            $originalJournal=[IO.File]::ReadAllText($journalPath)
            $run=Open-PtVerificationRun $run.Workspace
            Preflight $run
            $a=Start-PtVerificationAttempt $run -ItemId L1 -Kind Normal -Name 'Continue synthetic legacy run'
            Invoke-PtVerificationStep $a -Name observation -Command 'Synthetic declared assertion outcomes' -Action {'observed'}|Out-Null
            $proof=Add-PtVerificationArtifact $a $fixture Evidence 'Synthetic legacy observation' -Synthetic
            Add-PtVerificationAssertion $a opens PASS synthetic 'Observed expected value' -Evidence @($proof)
            if($outcome -ne 'MISSING'){
                $category=switch($outcome){PASS {'legacy-proof'} FAIL {'product'} BLOCKED {'BLK-ENV'} default {'not-observed'}}
                $reason=switch($outcome){
                    PASS {'Observed the second expected value'}
                    FAIL {'Observed a value contrary to the expectation'}
                    BLOCKED {'Declared second-monitor condition is unsatisfied in this synthetic fixture'}
                    default {'No usable observation was collected'}
                }
                Add-PtVerificationAssertion $a content $outcome $category $reason -Evidence @($proof)
            }
            Stop-PtVerificationAttempt $a -Reason 'Synthetic continuation recorded'
            Complete-PtVerificationItem $run L1 -Reason 'All declared outcomes reviewed'
            $expectedItem=if($outcome -in 'MISSING','NOT-OBSERVED'){'BLOCKED'}else{$outcome}
            $review=Get-PtVerificationReview -Run $run
            Require ($review.Items[0].Verdict -eq $expectedItem) "Legacy false excluded $outcome from incremental review"
            Cleanup $run
            $export=Complete-PtVerificationRun $run -NoFriction
            $state=Get-PtReportState $run
            Require ($state.Items[0].Verdict -eq $expectedItem) "Legacy false excluded $outcome from the item verdict"
            Require ($state.Items[0].Assertions[1].Required -ceq $false) 'Original legacy metadata was erased'
            if($outcome -eq 'PASS'){
                Require ($state.Items[0].Category -match 'legacy-proof') 'Legacy false excluded a passing assertion category'
            }
            Require (($export.Signoff -eq 'APPROVED') -eq ($outcome -eq 'PASS')) 'Legacy metadata changed acceptance'
            Require ((Get-FileHash -LiteralPath $metadataPath).Hash -ceq $originalMetadataHash) 'Legacy inventory was rewritten'
            Require ([IO.File]::ReadAllText($journalPath).StartsWith($originalJournal,[StringComparison]::Ordinal)) 'Legacy event history was rewritten'
            Require (Test-PtVerificationArchive $run.Workspace).Valid 'Legacy assertion archive is invalid'
        }
    }

    Check 'Mixed inventory: Normal pass, sticky Normal failure, diagnostic recovery, unobserved children' {
        $script:mixed = NewRun 'mixed' @((Item 'L1' $true),(Item 'L2'),(Item 'L3'),(Item 'L4'))
        Preflight $mixed
        $a = Start-PtVerificationAttempt $mixed -ItemId L1 -Kind Normal -Name 'Synthetic visible Normal path'
        Observe $a -Image | Out-Null
        Stop-PtVerificationAttempt $a -Reason done
        Complete-PtVerificationItem $mixed L1 -Reason 'Observed both synthetic assertions'
        $normal = Start-PtVerificationAttempt $mixed -ItemId L2 -Kind Normal -Name 'Normal reopen failed'
        Invoke-PtVerificationStep $normal -Name 'Synthetic normal reopen' -Command "'normal returned wrong state'" -Action { 'wrong state' } | Out-Null
        $proof = Add-PtVerificationArtifact $normal $fixture Evidence 'Synthetic wrong-state observation' -Synthetic
        Add-PtVerificationAssertion $normal opens FAIL product 'Normal reopen is wrong in this synthetic fixture' -Evidence @($proof)
        Stop-PtVerificationAttempt $normal -Reason 'Failure retained'
        $diagnostic = Start-PtVerificationAttempt $mixed -ItemId L2 -Kind Diagnostic -Name 'Diagnostic restart recovery only'
        Observe $diagnostic | Out-Null
        Stop-PtVerificationAttempt $diagnostic -Reason 'Diagnostic success is not Normal reopen'
        Complete-PtVerificationItem $mixed L2 -Reason 'Normal failed; restart only diagnosed recovery'
        $a = Start-PtVerificationAttempt $mixed -ItemId L3 -Kind Normal -Name 'Only first subassertion observed'
        Invoke-PtVerificationStep $a -Name probe -Command "'fixture'" -Action { 'fixture' } | Out-Null
        $proof = Add-PtVerificationArtifact $a $fixture Evidence 'Synthetic observation' -Synthetic
        Add-PtVerificationAssertion $a opens PASS 'synthetic comparison' 'First child observed' -Evidence @($proof)
        Stop-PtVerificationAttempt $a -Reason 'Second child not observed'
        Complete-PtVerificationItem $mixed L3 -Reason 'Not all coverage performed'
        Cleanup $mixed
        $script:mixedExport = Complete-PtVerificationRun $mixed -Retrospective @(
            @{ Friction = $unicode; Source = 'HELPER-FLAW'; Severity = 'LOW'; Cost = 'synthetic: 0 minutes, 1 fixture'; SuggestedFix = 'No product fix; exercise report escaping' }
        )
        $state = Get-Content $mixedExport.Results -Raw | ConvertFrom-Json
        Require ($state.Items.Count -eq 4) 'Inventory item disappeared'
        Require ($state.Items[0].Verdict -eq 'PASS') 'Normal visible fixture should pass'
        Require ($state.Items[1].Verdict -eq 'FAIL') 'Diagnostic pass erased Normal failure'
        Require ($state.Items[1].Assertions[1].Verdict -eq 'NOT-OBSERVED') 'Unobserved child disappeared under FAIL'
        Require ($state.Items[2].Verdict -eq 'BLOCKED') 'Unobserved child allowed PASS'
        Require ($state.Items[3].Verdict -eq 'BLOCKED') 'Untouched inventory item allowed PASS'
        Require ($state.Signoff -eq 'WITHHELD') 'Mixed run incorrectly approved'
        Require (Test-PtVerificationArchive $mixed.Workspace).Valid 'Mixed archive did not validate'
        Reject { NewRun 'mixed' } 'already exist'
        Reject { Start-PtVerificationAttempt $mixed -ItemId L1 -Kind Normal -Name late } 'completed'
    }

    Check 'Unicode and Markdown preserved in raw artifacts; all commands and attempts rendered' {
        $state = Get-Content $mixedExport.Results -Raw | ConvertFrom-Json
        Require ($state.Metadata.Items[0].Description -ceq $unicode) 'Verbatim Unicode inventory lost'
        Require ($state.Steps[0].Name -eq 'Synthetic preflight') 'Step name was overwritten by recorder locals'
        $report = [IO.File]::ReadAllText($mixedExport.Details)
        Require ($report.Contains('&#124;') -and $report.Contains('&#96;') -and $report.Contains('&lt;tag&gt;')) 'Markdown metacharacters not escaped'
        Require ($report.Contains('**NOT-OBSERVED**')) 'Unobserved assertions not prominent'
        Require ($report.Contains('**Diagnostic**')) 'Diagnostic attempts hidden'
        foreach ($step in $state.Steps) {
            $command = $step.Sources | Where-Object { $_.Path.EndsWith('\command.txt') }
            Require ([IO.File]::ReadAllText((Join-Path $mixed.Workspace $command.Path)) -ceq $step.Command) 'Exact command artifact mismatch'
            Require ($report.Contains($command.Path.Replace('\','/'))) 'Command missing from report'
            Require ($report.Contains($step.AttemptId)) 'Attempt missing from command table'
        }
        $step = $state.Steps | Where-Object Command -CEQ $unicode | Select-Object -First 1
        $stdout = $step.Outputs | Where-Object { $_.Path.EndsWith('\stdout.txt') }
        Require ([IO.File]::ReadAllText((Join-Path $mixed.Workspace $stdout.Path)) -ceq $unicode) 'Raw stdout Unicode/newlines changed'
        foreach ($line in $report -split "`n" | Where-Object { $_.StartsWith('|') }) {
            Require (-not $line.Contains('<tag>')) 'Unsafe HTML in table'
        }
    }

    Check 'Source snapshots survive edits; finalized archive remains portable after moving' {
        [IO.File]::WriteAllText($source, 'SOURCE CHANGED AFTER INITIALIZATION')
        Require ([IO.File]::ReadAllText("$($mixed.Workspace)\inputs\skill.txt") -ceq $unicode) 'Source snapshot changed with source'
        $destination = "$Workspace\moved-mixed"
        Move-Item -LiteralPath $mixed.Workspace -Destination $destination
        Require (Test-PtVerificationArchive $destination).Valid 'Moved relative-path archive failed'
        $script:moved = Open-PtVerificationRun $destination
        $state = Get-Content "$destination\results.json" -Raw | ConvertFrom-Json
        foreach ($reference in $state.References) {
            Require (-not [IO.Path]::IsPathRooted($reference.Path)) 'Absolute evidence path leaked'
            Require (-not $reference.Path.Contains('..')) 'Parent traversal in evidence path'
        }
    }

    Check 'Missing, changed, omitted and traversing evidence reject export/archive without overwrites' {
        $file = "$($moved.Workspace)\inputs\profile.txt"
        $bytes = [IO.File]::ReadAllBytes($file)
        [IO.File]::WriteAllText($file, 'corrupted')
        Reject { Export-PtVerificationReport $moved } 'Changed evidence'
        Reject { Test-PtVerificationArchive $moved.Workspace } 'Changed evidence'
        [IO.File]::WriteAllBytes($file, $bytes)
        Move-Item $file "$file.missing"
        Reject { Export-PtVerificationReport $moved } 'Missing evidence'
        Move-Item "$file.missing" $file
        Require (@(Get-ChildItem $moved.Workspace -Filter 'export-failure-*.txt').Count -eq 2) 'Export failures lost diagnostic artifacts'
        Reject { Export-PtVerificationReport $moved -Final } 'overwrite'
        $manifestPath = "$($moved.Workspace)\artifact-manifest.json"
        $manifest = Get-Content $manifestPath -Raw | ConvertFrom-Json
        $manifest.Files = @($manifest.Files | Where-Object Path -ne 'inputs\profile.txt')
        [IO.File]::WriteAllText("$($moved.Workspace)\omitted.json", ($manifest | ConvertTo-Json -Depth 15))
        Reject { Test-PtVerificationArchive $moved.Workspace -ManifestName omitted.json } 'omits'
        $manifest.Files[0].Path = '..\escape'
        [IO.File]::WriteAllText("$($moved.Workspace)\traversal.json", ($manifest | ConvertTo-Json -Depth 15))
        Reject { Test-PtVerificationArchive $moved.Workspace -ManifestName traversal.json } 'Unsafe'
    }

    Check 'Unique artifact names, reservations, and cross-attempt evidence isolation' {
        $run = NewRun 'unique'
        $a = Start-PtVerificationAttempt $run -ItemId L1 -Kind Normal -Name first
        $first = New-PtVerificationArtifactPath $a -Name screenshot.png
        [IO.File]::WriteAllBytes($first, [IO.File]::ReadAllBytes($png))
        $proof = Add-PtVerificationArtifact $a $first Screenshot 'Synthetic screenshot' -Synthetic
        $reused = Add-PtVerificationArtifact $a $first Screenshot duplicate -Synthetic
        Require ($reused.Path -ceq $proof.Path) 'Same-attempt reference did not reuse the original artifact'
        $second = New-PtVerificationArtifactPath $a -Name screenshot.png
        [IO.File]::WriteAllBytes($second, [IO.File]::ReadAllBytes($png))
        Add-PtVerificationArtifact $a $second Screenshot 'Second synthetic screenshot' -Synthetic | Out-Null
        Stop-PtVerificationAttempt $a -Reason done
        $b = Start-PtVerificationAttempt $run -ItemId L1 -Kind Diagnostic -Name second
        $third = New-PtVerificationArtifactPath $b -Name screenshot.png
        Require ($first -ne $second -and $second -ne $third) 'Repeated screenshot name overwrote artifact'
        $long = New-PtVerificationArtifactPath $b -Name (('a' * 90) + '.png')
        Require ($long.EndsWith(('.png'))) 'Long safe friendly artifact name rejected'
        Require ([IO.File]::Exists($first)) 'First screenshot disappeared'
        Reject { Add-PtVerificationAssertion $b opens PASS fixture 'Cross-attempt reference' -Evidence @($proof) } 'this attempt'
        Reject { New-PtVerificationArtifactPath $b '..\screenshot.png' } 'Unsafe'
        Reject { Add-PtVerificationAssertion $b opens FAIL infrastructure wrong } 'taxonomy'
        Reject { Add-PtVerificationAssertion $b opens BLOCKED invented wrong } 'taxonomy'
        Reject { Add-PtVerificationAssertion $b opens PASS fixture 'Command success only' } 'evidence'
        Reject { Add-PtVerificationAssertion $b unknown NOT-OBSERVED not-observed wrong } 'Unknown inventory'
        Require ((Export-PtVerificationReport $run).Signoff -eq 'WITHHELD') 'Unwritten reservations must stay incomplete'
    }

    Check 'Throwing step retains stdout/error/source, rethrows original, and does not imply product FAIL' {
        $run = NewRun 'throw'
        $a = Start-PtVerificationAttempt $run -ItemId L1 -Kind Normal -Name throwing -Activate
        Require ((Get-PtActiveVerificationAttempt).Id -eq $a.Id) 'Ambient context not set'
        Reject {
            Invoke-PtVerificationStep $a -Name throws -Command "'before'; throw 'original fixture error'" -Action {
                'before'
                Write-Warning 'synthetic warning'
                throw 'original fixture error'
            }
        } 'original fixture error'
        Stop-PtVerificationAttempt $a -Reason 'Caught original fixture error'
        Require ($null -eq (Get-PtActiveVerificationAttempt)) 'Ambient context not cleared'
        $export = Export-PtVerificationReport $run
        $state = Get-Content $export.Results -Raw | ConvertFrom-Json
        Require ($state.Steps.Count -eq 1 -and $state.Steps[0].Status -eq 'Error') 'Throwing step not recorded'
        Require ($state.Steps[0].Error.Message -eq 'original fixture error') 'Original error replaced'
        Require ($state.Items[0].Verdict -eq 'BLOCKED' -and $state.Items[0].Category -eq 'BLK-INFRASTRUCTURE') 'Execution error was treated as product result'
        $raw = $state.Steps[0].Outputs
        Require ([IO.File]::ReadAllText((Join-Path $run.Workspace ($raw | Where-Object Path -Like '*stdout.txt').Path)) -eq 'before') 'Partial stdout lost'
        Require ([IO.File]::ReadAllText((Join-Path $run.Workspace ($raw | Where-Object Path -Like '*error.txt').Path)).Contains('original fixture error')) 'Raw error missing'
        Require ([IO.File]::ReadAllText((Join-Path $run.Workspace ($raw | Where-Object Path -Like '*streams.jsonl').Path)).Contains('synthetic warning')) 'Warning stream missing'
        Require ($state.Signoff -eq 'WITHHELD') 'Partial run approved'
    }

    Check 'Recording failure in finally never masks original action error' {
        $run = NewRun 'finally-error'
        $a = Start-PtVerificationAttempt $run -ItemId L1 -Kind Normal -Name 'Synthetic capture failure'
        $caught = $null
        try {
            Invoke-PtVerificationStep $a -Name 'Remove only owned stdout fixture' -Command 'synthetic recorder fault; throw original' -Action {
                $stepPath = Join-Path $a.Run.Workspace "attempts\$($a.Id)\$($a.StepStack[-1])\stdout.txt"
                [IO.File]::Delete($stepPath)
                throw 'root action error survives'
            }
        } catch { $caught = $_ }
        Require ($caught.Exception.Message -eq 'root action error survives') 'Finally masked original action error'
        Require ([bool]$caught.Exception.Data['PtVerificationRecordingFailure']) 'Secondary recording failure was swallowed'
        $events = @(Read-PtReportEvents $run)
        Require (@($events | Where-Object Type -eq 'StepStarted').Count -eq 1) 'Interrupted step start missing'
        Require (@($events | Where-Object Type -eq 'StepEnded').Count -eq 0) 'Recording failure fabricated completed step'
    }

    Check 'Actual process interruption leaves incomplete start and raw output in portable partial report' {
        $run = NewRun 'interrupted'
        $childFile = "$Workspace\interrupt-fixture.ps1"
        $helperLiteral = ("$PSScriptRoot\..\pt-verification-report.ps1").Replace("'", "''")
        $rootLiteral = $run.Workspace.Replace("'", "''")
        $childText = @"
. '$helperLiteral'
`$run = Open-PtVerificationRun '$rootLiteral'
`$attempt = Start-PtVerificationAttempt `$run -ItemId L1 -Kind Normal -Name interrupted
Invoke-PtVerificationStep `$attempt -Name interruption -Command '[Environment]::Exit(23)' -Action { 'before interruption'; [Environment]::Exit(23) }
"@
        [IO.File]::WriteAllText($childFile, $childText)
        & (Get-Command pwsh -ErrorAction Stop).Source -NoProfile -File $childFile
        Require ($LASTEXITCODE -eq 23) 'Offline child did not interrupt as intended'
        $run = Open-PtVerificationRun $run.Workspace
        $export = Export-PtVerificationReport $run
        $state = Get-Content $export.Results -Raw | ConvertFrom-Json
        Require ($state.Steps[0].Status -eq 'INCOMPLETE') 'Interrupted step vanished'
        Require ($null -eq $state.Steps[0].End -and $null -eq $state.Steps[0].DurationMs) 'Interrupted step invented completion'
        Require (-not $state.Attempts[0].Complete -and $state.Signoff -eq 'WITHHELD') 'Interrupted attempt approved'
    }

    Check 'Nested ambient command recording preserves every helper probe, output type and implementation' {
        $run = NewRun 'nested'
        $a = Start-PtVerificationAttempt $run -Context Diagnostic -Kind Diagnostic -Name 'Synthetic helper probes' -Activate
        function Invoke-FakeWinApp {
            param([string[]]$Arguments, [int]$TimeoutSeconds = 17, [switch]$SkipRecording)
            $active = Get-PtActiveVerificationAttempt
            if ($active -and -not $SkipRecording) {
                return Invoke-PtVerificationStep -Attempt $active -Name 'winapp (synthetic)' `
                    -Command ('winapp ' + (($Arguments | ForEach-Object { "'" + $_.Replace("'", "''") + "'" }) -join ' ')) `
                    -Implementation ${function:Invoke-FakeWinApp} -ArgumentList @($Arguments, $TimeoutSeconds) `
                    -Action { param($argv, $timeout) Invoke-FakeWinApp -Arguments $argv -TimeoutSeconds $timeout -SkipRecording }
            }
            if ($TimeoutSeconds -ne 17) { throw 'Timeout argument was changed or lost' }
            "SYNTHETIC raw: $($Arguments -join '|')"
        }
        $output = @(Invoke-PtVerificationStep $a -Name 'Outer helper script' -Command 'Invoke-FakeWinApp discovery; Invoke-FakeWinApp internal-probe' -Action {
            Invoke-FakeWinApp -Arguments @('list-windows',"a'b",$unicode)
            Invoke-FakeWinApp -Arguments @('inspect','internal-probe')
        })
        Require ($output.Count -eq 2 -and $output[0] -is [string]) 'Wrapper altered returned stdout type/count'
        Require ($output[0] -ceq "SYNTHETIC raw: list-windows|a'b|$unicode") 'Winapp integration changed Unicode/quoted arguments'
        Stop-PtVerificationAttempt $a -Reason 'All synthetic nested probes captured'
        $export = Export-PtVerificationReport $run
        $state = Get-Content $export.Results -Raw | ConvertFrom-Json
        Require ($state.Steps.Count -eq 3) 'Helper-generated discovery/probe command was lost'
        Require (@($state.Steps | Where-Object ParentStepId).Count -eq 2) 'Nested parent IDs missing'
        Require (@($state.References | Where-Object Path -Like '*implementation.ps1').Count -eq 2) 'Executed helper implementation missing'
    }

    Check 'Script-file revisions execute from their original paths with distinct archived sources; native failure is infrastructure only' {
        $run = NewRun 'script-files'
        $a = Start-PtVerificationAttempt $run -ItemId L1 -Kind Normal -Name scripts
        $scriptFile = "$Workspace\version.ps1"
        [IO.File]::WriteAllText($scriptFile, "param(`$value) 'version-one:' + `$value")
        $output = Invoke-PtVerificationStep $a -Name version-one -Command '.\version.ps1 payload' -ScriptFile $scriptFile -ArgumentList @('payload')
        Require ($output -eq 'version-one:payload') 'Original script revision not executed'
        [IO.File]::WriteAllText($scriptFile, "'version-two'")
        $output = Invoke-PtVerificationStep $a -Name version-two -Command '.\version.ps1' -ScriptFile $scriptFile
        Require ($output -eq 'version-two') 'Second script revision not executed'
        Reject {
            Invoke-PtVerificationStep $a -Name 'Synthetic native nonzero' -Command 'pwsh -NoProfile -Command exit 7' -Action {
                & (Get-Command pwsh).Source -NoProfile -Command 'exit 7'
            }
        } '7|non-zero'
        Stop-PtVerificationAttempt $a -Reason 'Versions and native failure recorded'
        $state = Get-Content (Export-PtVerificationReport $run).Results -Raw | ConvertFrom-Json
        $versions = @($state.References | Where-Object Path -Like '*executed.ps1')
        Require ($versions.Count -eq 3 -and $versions[0].Sha256 -ne $versions[1].Sha256) 'Script revisions collapsed'
        Require ($state.Items[0].Verdict -eq 'BLOCKED') 'Native exit code implied a product verdict'
    }

    Check 'Successful finalization requires explicit cleanup; missing visual evidence and cleanup failures withhold' {
        $run = NewRun 'approved' @((Item 'L1' $true))
        Preflight $run
        $a = Start-PtVerificationAttempt $run -ItemId L1 -Kind Normal -Name pass
        Observe $a -Image | Out-Null
        Stop-PtVerificationAttempt $a -Reason done
        Complete-PtVerificationItem $run L1 -Reason observed
        $partial = Get-Content (Export-PtVerificationReport $run).Results -Raw | ConvertFrom-Json
        Require ($partial.Signoff -eq 'WITHHELD') 'Missing cleanup approved'
        $snapshot = Export-PtVerificationReport $run
        Cleanup $run
        $export = Complete-PtVerificationRun $run -NoFriction
        Require ($export.Signoff -eq 'APPROVED') 'Complete synthetic fixture run not approved'
        Require (Test-PtVerificationArchive $run.Workspace).Valid 'Approved archive invalid'
        Require (Test-PtVerificationArchive $run.Workspace -ManifestName ([IO.Path]::GetFileName($snapshot.Manifest))).Valid 'Partial snapshot invalidated by later journal entries'
        $run = NewRun 'no-screenshot' @((Item 'L1' $true))
        Preflight $run
        $a = Start-PtVerificationAttempt $run -ItemId L1 -Kind Normal -Name pass
        Observe $a | Out-Null
        Stop-PtVerificationAttempt $a -Reason done
        Complete-PtVerificationItem $run L1 -Reason observed
        Cleanup $run 'FAIL'
        $state = Get-Content (Complete-PtVerificationRun $run -NoFriction).Results -Raw | ConvertFrom-Json
        Require ($state.Items[0].Verdict -eq 'BLOCKED') 'Visible item passed without screenshot or video'
        Require ($state.Signoff -eq 'WITHHELD') 'Cleanup failure approved'
        Require (@($state.SignoffReasons | Where-Object { $_ -match 'cleanup failed' }).Count -eq 1) 'Cleanup failure hidden'
    }

    Check 'Video-only Normal evidence passes and bundled frame paths survive relocation with integrity coverage' {
        $bundleSource = "$Workspace\capture.frames"
        [IO.Directory]::CreateDirectory("$bundleSource\frames") | Out-Null
        [IO.Directory]::CreateDirectory("$bundleSource\thumbnails") | Out-Null
        [IO.Directory]::CreateDirectory("$bundleSource\empty") | Out-Null
        [IO.File]::Copy($png, "$bundleSource\frames\frame-000001.png")
        [IO.File]::Copy($png, "$bundleSource\thumbnails\frame-000001.png")
        [IO.File]::WriteAllText("$bundleSource\frames.ndjson", '{"file":"frames/frame-000001.png","elapsedMs":500}')
        [IO.File]::WriteAllText("$bundleSource\manifest.json", '{"frames":{"index":"frames.ndjson"}}')
        $run = NewRun 'video-only' @((Item L1 $true))
        Preflight $run
        $a = Start-PtVerificationAttempt $run -ItemId L1 -Kind Normal -Name 'Synthetic video observation'
        $media = Invoke-PtVerificationStep $a -Name 'Import synthetic media' -Command 'Import a finalized fixture and its relative frame bundle' -Action {
            $video = Add-PtVerificationArtifact $a $mp4 Video 'Synthetic blue clip, not a product recording' -Synthetic
            $bundle = Add-PtVerificationArtifactBundle $a $bundleSource take.frames 'Synthetic frame bundle' -Synthetic
            [pscustomobject]@{Video=$video;Bundle=$bundle}
        }
        foreach ($id in 'opens','content') {
            Add-PtVerificationAssertion $a $id PASS synthetic 'Explicit offline fixture observation' -Evidence @($media.Video)
        }
        Stop-PtVerificationAttempt $a -Reason observed
        Complete-PtVerificationItem $run L1 -Reason 'Video-only fixture reviewed'
        Cleanup $run
        $export = Complete-PtVerificationRun $run -NoFriction
        Require ($export.Signoff -eq 'APPROVED') 'Video-only visible evidence did not pass'
        Require (@((Get-PtReportState $run).References | Where-Object Kind -eq 'Screenshot').Count -eq 0) 'Test accidentally relied on a screenshot'
        Require ([IO.File]::ReadAllText($export.Report).Contains('>Video (synthetic)</a>')) 'Compact report hid the video'
        Require ([IO.File]::ReadAllText($export.Details).Contains('video:')) 'Details omitted the video label'
        Require ($media.Bundle.Files.Count -eq 4) 'Bundle did not register every file'
        $movedPath = "$Workspace\video-relocated"
        Move-Item -LiteralPath $run.Workspace -Destination $movedPath
        Require (Test-PtVerificationArchive $movedPath).Valid 'Relocated video archive failed'
        $moved = Open-PtVerificationRun $movedPath
        $bundlePath = Resolve-PtReportPath $moved $media.Bundle.Path
        $index = ConvertFrom-PtReportJson ([IO.File]::ReadAllText("$bundlePath\frames.ndjson"))
        $frame = Join-Path $bundlePath $index.file.Replace('/', '\')
        Require ([IO.File]::Exists($frame) -and [IO.Directory]::Exists("$bundlePath\empty")) 'Bundle internal paths were flattened'
        Require ([IO.File]::Exists("$bundlePath\thumbnails\frame-000001.png")) 'Equal basenames in different directories collided'
        $manifest = ConvertFrom-PtReportJson ([IO.File]::ReadAllText("$movedPath\artifact-manifest.json"))
        Require ([IO.Path]::GetRelativePath($movedPath, $frame) -cin $manifest.Files.Path) 'Playback frame is outside the archive manifest'
        Require ((Get-FileHash "$bundlePath\frames.ndjson").Hash -ceq (Get-FileHash "$bundleSource\frames.ndjson").Hash) 'Bundle index was rewritten'
        [IO.File]::AppendAllText($frame, 'tamper')
        Reject { Test-PtVerificationArchive $movedPath } 'Changed evidence'
    }

    Check 'Twelve assertions share before/after videos with validated portable time ranges' {
        $item=Item 'FLOW' $true
        $item.Assertions=@(1..12|ForEach-Object {@{Id="assert$_";Description="Observed condition $_"}})
        $run=NewRun 'media-ranges' @($item)
        Preflight $run
        $a=Start-PtVerificationAttempt $run -ItemId FLOW -Kind Normal -Name 'One flow, twelve conditions'
        $media=Invoke-PtVerificationStep $a -Name 'Capture fixtures' -Command 'Synthetic before and after videos' -Action {
            @(
                Add-PtVerificationArtifact $a $mp4 Video before -Name before.mp4 -Synthetic
                Add-PtVerificationArtifact $a $mp4 Video after -Name after.mp4 -Synthetic
            )
        }
        Require ((Get-PtReportVideoDuration $mp4) -eq 1) 'MP4 movie duration was not parsed'
        . (Join-Path $PSScriptRoot '..\pt-verification-render.ps1')
        $preciseLinks=ConvertTo-PtMediaRangeLinks @(@{Path='clip.mp4';Label='Fine interval';StartSeconds=0.0000001;EndSeconds=0.0000002})
        Require ($preciseLinks.Contains('#t=0.0000001,0.0000002')) 'Media cue precision was rounded away or written in exponent notation'
        $ranges=@(
            @{Path=$media[0].Path;Label='Before [unsafe](url)';StartSeconds=0.1;EndSeconds=0.45},
            @{Path=$media[1].Path;Label='After';StartSeconds=0.5;EndSeconds=0.9}
        )
        foreach($id in $item.Assertions.Id){
            $sequence=Add-PtVerificationObservation $a -AssertionId $id -Actual 'Synthetic flow observation' -Evidence $media -MediaRanges $ranges
            Add-PtVerificationAssertion $a -AssertionId $id -ObservationSequence $sequence -Verdict PASS -Category synthetic -Reason observed
        }
        foreach($invalid in @(
            @{Path=$media[0].Path;Label='bad';StartSeconds=-1;EndSeconds=0.5},
            @{Path=$media[0].Path;Label='bad';StartSeconds=0.5;EndSeconds=0.5},
            @{Path=$media[0].Path;Label='bad';StartSeconds=0;EndSeconds=2},
            @{Path=$media[0].Path;Label='bad';StartSeconds=[double]::NaN;EndSeconds=1},
            @{Path=$media[0].Path;Label='bad';StartSeconds=0;EndSeconds=[double]::PositiveInfinity},
            @{Path=$media[0].Path;Label='bad';StartSeconds='0';EndSeconds=1},
            @{Path=$media[0].Path;Label='bad';StartSeconds=0;EndSeconds=1;DurationSeconds=2},
            @{Path='other.mp4';Label='bad';StartSeconds=0;EndSeconds=1}
        )){
            Reject {Add-PtVerificationObservation $a assert1 'Invalid range' -Evidence $media -MediaRanges @($invalid)} 'Media'
        }
        $ranges[0].StartSeconds=0.2
        $review=Get-PtVerificationReview $run
        Require ($review.Items[0].Assertions.Count -eq 12) 'Assertion count was capped'
        Require ($review.Items[0].Assertions[0].MediaRanges[0].StartSeconds -eq 0.1) 'Caller changed recorded ranges'
        Stop-PtVerificationAttempt $a -Reason observed
        Complete-PtVerificationItem $run FLOW -Reason 'All twelve observed'
        Cleanup $run
        $export=Complete-PtVerificationRun $run -NoFriction
        Require ($export.Signoff -eq 'APPROVED') 'Mapped media lost Normal visual credit'
        $report=[IO.File]::ReadAllText($export.Report)
        Require ([regex]::Matches($report,'#t=0\.1,0\.45').Count -eq 12) 'Before time links were lost'
        Require ([regex]::Matches($report,'#t=0\.5,0\.9').Count -eq 12) 'After time links were lost'
        Require (-not $report.Contains('href="url"')) 'Media labels injected an HTML link'
        Require ([IO.File]::ReadAllText($export.Details).Contains('#t=0.1,0.45')) 'Detailed report lost ranges'
        Move-Item $run.Workspace "$Workspace\media-ranges-moved"
        Require (Test-PtVerificationArchive "$Workspace\media-ranges-moved").Valid 'Range links broke archive relocation'
    }

    Check 'Video duration handles version-one headers and rejects unknown/truncated metadata' {
        function BigEndian($Value) {
            $bytes=[BitConverter]::GetBytes($Value)
            [Array]::Reverse($bytes)
            ,$bytes
        }
        $path="$Workspace\duration-header-only.mp4"
        $header=[byte[]](1,0,0,0)+[byte[]]::new(16)+(BigEndian ([uint32]1000))+(BigEndian ([uint64]5000))
        $child=(BigEndian ([uint32](8+$header.Length)))+[Text.Encoding]::ASCII.GetBytes('mvhd')+$header
        $bytes=(BigEndian ([uint32](8+$child.Length)))+[Text.Encoding]::ASCII.GetBytes('moov')+$child
        [IO.File]::WriteAllBytes($path,$bytes)
        Require ((Get-PtReportVideoDuration $path) -eq 5) '64-bit movie duration was not parsed'
        $bytes[36]=0;$bytes[37]=0;$bytes[38]=0;$bytes[39]=0
        [IO.File]::WriteAllBytes($path,$bytes)
        Reject {Get-PtReportVideoDuration $path} 'unknown or empty'
        [IO.File]::WriteAllBytes($path,$bytes[0..($bytes.Length-2)])
        Reject {Get-PtReportVideoDuration $path} 'bounds'
    }

    Check 'Rejected unused reservations close without hiding history or permitting evidence deletion' {
        $run=NewRun 'rejected-capture'
        Preflight $run
        $a=Start-PtVerificationAttempt $run -ItemId L1 -Kind Normal -Name 'Rejected take'
        $unused=Invoke-PtVerificationStep $a -Name 'Produce rejected fixture' -Command 'Synthetic unsafe output only' -Action {
            $path=New-PtVerificationArtifactPath $a rejected.png
            Write-PtReportText $path 'Synthetic rejected pixels'
            Reject {Reject-PtVerificationArtifact $a $path 'too early' -RemoveFile} 'Stop the producing'
            $path
        }
        Stop-PtVerificationAttempt $a -Reason 'Producer stopped'
        $a=Get-PtVerificationAttempt $run $a.Id
        Reject {Reject-PtVerificationArtifact $a $unused 'unsafe'} 'RemoveFile'
        $other=Start-PtVerificationAttempt $run -ItemId L1 -Kind Normal -Name 'Accepted take'
        Reject {Reject-PtVerificationArtifact $other $unused 'wrong owner' -RemoveFile} 'exact reserved'
        Reject-PtVerificationArtifact $a $unused 'Occluding private fixture; output deliberately rejected' -RemoveFile
        Require (-not(Test-Path $unused)) 'Rejected file remained'
        Reject {Reject-PtVerificationArtifact $a $unused 'repeat'} 'already rejected'
        [IO.File]::WriteAllText($unused,'synthetic resurrection')
        Reject {Add-PtVerificationArtifact $other $unused Evidence 'reused rejected output'} 'Rejected reservation'
        Reject {Get-PtReportState $run} 'reappeared'
        [IO.File]::Delete($unused)
        $proof=Observe $other
        Reject {Reject-PtVerificationArtifact $other (Resolve-PtReportPath $run $proof.Path) 'registered' -RemoveFile} 'Registered evidence'
        $absent=New-PtVerificationArtifactPath $other never-created.png
        Reject-PtVerificationArtifact $other $absent 'Recorder failed before creating pixels'
        Stop-PtVerificationAttempt $other -Reason observed
        Complete-PtVerificationItem $run L1 -Reason observed
        Cleanup $run
        $export=Complete-PtVerificationRun $run -NoFriction
        Require ($export.Signoff -eq 'APPROVED') 'Explicit rejected outputs still blocked successful coverage'
        Require ((Get-PtReportState $run).RejectedArtifacts.Count -eq 2) 'Rejection history disappeared'
        Require ([IO.File]::ReadAllText($export.Details).Contains('Occluding private fixture')) 'Rejection reason missing'
        Require (Test-PtVerificationArchive $run.Workspace).Valid 'Rejected-reservation archive invalid'
        $failed=NewRun 'rejected-still-failed'
        Preflight $failed
        $a=Start-PtVerificationAttempt $failed -ItemId L1 -Kind Normal -Name 'Failure survives rejection'
        $proof=Observe $a
        Add-PtVerificationAssertion $a opens FAIL product 'Synthetic product-failure fixture' -Evidence @($proof)
        $unused=New-PtVerificationArtifactPath $a unused.png
        Reject-PtVerificationArtifact $a $unused 'Unused output, not a judgment correction'
        Stop-PtVerificationAttempt $a -Reason 'Failure retained'
        Complete-PtVerificationItem $failed L1 -Reason 'Observed failure'
        Cleanup $failed
        $failedExport=Complete-PtVerificationRun $failed -NoFriction
        Require ($failedExport.Signoff -eq 'WITHHELD' -and (Get-PtReportState $failed).Items[0].Verdict -eq 'FAIL') 'Rejecting an output hid a product FAIL'
        $pending=NewRun 'still-pending'
        $a=Start-PtVerificationAttempt $pending -ItemId L1 -Kind Normal -Name pending
        New-PtVerificationArtifactPath $a pending.png|Out-Null
        Require ((Get-PtReportState $pending).SignoffReasons -contains 'Unregistered artifact reservations remain.') 'Unresolved reservation was ignored'
    }

    Check 'Invalid recordings and unsafe or oversized bundles are rejected' {
        $run = NewRun 'invalid-media'
        $a = Start-PtVerificationAttempt $run -ItemId L1 -Kind Normal -Name validation
        Reject { Add-PtVerificationArtifact $a $fixture Video 'Not a video' } 'MP4'
        $truncated = "$Workspace\truncated.mp4"
        $bytes = [IO.File]::ReadAllBytes($mp4)
        [IO.File]::WriteAllBytes($truncated, $bytes[0..31])
        Reject { Add-PtVerificationArtifact $a $truncated Video 'No finalized movie' } 'finalized MP4'
        [IO.File]::WriteAllBytes($truncated, $bytes[0..($bytes.Length - 3)])
        Reject { Add-PtVerificationArtifact $a $truncated Video 'Truncated media payload' } 'MP4 box size'
        Reject { Add-PtVerificationArtifactBundle $a "$Workspace\capture.frames" '..\escape' fixture } 'Unsafe'
        Reject { Add-PtVerificationArtifactBundle $a "$Workspace\capture.frames" frames fixture -MaxFiles 1 } 'limit'
        Reject { Add-PtVerificationArtifactBundle $a "$Workspace\capture.frames" frames fixture -MaxBytes 1 } 'limit'
        Reject { Add-PtVerificationArtifactBundle $a $run.Workspace recursive fixture } 'inside its source'
    }

    Check 'Video evidence retains Normal origin, producing-step and synthetic-data restrictions' {
        foreach ($mode in 'history','no-step','generic-evidence','synthetic-product') {
            $run = if ($mode -eq 'synthetic-product') {
                New-PtVerificationRun -Workspace "$Workspace\video-$mode" -Module 'Offline gate fixture' -Bits 'Synthetic only' `
                    -Scenario B -Items @((Item L1 $true)) -Inputs $inputs
            } else { NewRun "video-$mode" @((Item L1 $true)) }
            Preflight $run
            if ($mode -eq 'history') {
                $diagnostic = Start-PtVerificationAttempt $run -ItemId L1 -Kind Diagnostic -Name 'Historical fixture'
                $old = Invoke-PtVerificationStep $diagnostic -Name imported -Command 'Synthetic diagnostic video' -Action {
                    Add-PtVerificationArtifact $diagnostic $mp4 Video fixture -Synthetic
                }
                Stop-PtVerificationAttempt $diagnostic -Reason done
            }
            $a = Start-PtVerificationAttempt $run -ItemId L1 -Kind Normal -Name 'Gate observation'
            if ($mode -eq 'history') {
                $proof = Add-PtVerificationArtifact $a (Resolve-PtReportPath $run $old.Path) Video fixture -Synthetic
            } elseif ($mode -eq 'no-step') {
                $proof = Add-PtVerificationArtifact $a $mp4 Video fixture -Synthetic
            } else {
                $kind = if ($mode -eq 'generic-evidence') { 'Evidence' } else { 'Video' }
                $proof = Invoke-PtVerificationStep $a -Name imported -Command 'Synthetic media evidence' -Action {
                    Add-PtVerificationArtifact $a $mp4 $kind fixture -Synthetic
                }
            }
            Invoke-PtVerificationStep $a -Name observation -Command 'Observe offline fixture' -Action { 'fixture' } | Out-Null
            if ($mode -eq 'history') {
                Reject { Add-PtVerificationAssertion $a opens PASS synthetic 'Historical video only' -Evidence @($proof) } 'Cross-attempt references'
                $fresh = Add-PtVerificationArtifact $a $fixture Evidence 'Fresh nonvisual observation' -Synthetic
                $proof = @($proof, $fresh)
            }
            foreach ($id in 'opens','content') {
                Add-PtVerificationAssertion $a $id PASS synthetic 'Explicit offline observation' -Evidence @($proof)
            }
            Stop-PtVerificationAttempt $a -Reason done
            Complete-PtVerificationItem $run L1 -Reason 'Gate fixture reviewed'
            Cleanup $run
            $export = Complete-PtVerificationRun $run -NoFriction
            Require ($export.Signoff -eq 'WITHHELD' -and (Get-PtReportState $run).Items[0].Verdict -eq 'BLOCKED') "Video bypassed $mode restriction"
        }
    }

    Check 'Cleanup retry requires its own restoration evidence, not an earlier PASS receipt' {
        $run = NewRun 'cleanup-retry-evidence'
        Preflight $run
        $a = Start-PtVerificationAttempt $run -ItemId L1 -Kind Normal -Name 'Observed Normal flow'
        Observe $a | Out-Null
        Stop-PtVerificationAttempt $a -Reason observed
        Complete-PtVerificationItem $run L1 -Reason observed
        $cleanup = Start-PtVerificationAttempt $run -Context Cleanup -Kind Normal -Name 'Cleanup later interrupted'
        Invoke-PtVerificationStep $cleanup -Name 'Initial comparison' -Command "'synthetic baseline matches'" -Action { 'baseline matches' } | Out-Null
        $proof = Add-PtVerificationArtifact $cleanup $fixture Restoration 'Earlier synthetic restoration receipt' -Synthetic
        Add-PtVerificationRestoration $cleanup -Verdict PASS -Reason 'Initial comparison only' -Evidence @($proof)
        Reject { Invoke-PtVerificationStep $cleanup -Name 'Cleanup error' -Command 'synthetic-cleanup-error' -Action { throw 'cleanup interrupted' } } 'cleanup interrupted'
        Stop-PtVerificationAttempt $cleanup -Reason 'Retry must verify the final state'
        $retry = Start-PtVerificationAttempt $run -Context Cleanup -Kind Normal -Name 'Driver probe only'
        Invoke-PtVerificationStep $retry -Name 'Driver ready' -Command "'driver available'" -Action { 'driver available' } | Out-Null
        Stop-PtVerificationAttempt $retry -Reason 'No final restoration observation yet'
        $state = Get-PtReportState $run
        Require (@($state.SignoffReasons | Where-Object { $_ -match 'Latest Normal Cleanup' }).Count -eq 1) 'Stale PASS receipt satisfied the current cleanup gate'
        $missing = Complete-PtVerificationRun $run -NoFriction
        Require ($missing.Signoff -eq 'WITHHELD') 'Cleanup retry without its own evidence was approved'
        Require ((Test-PtVerificationArchive $run.Workspace).Signoff -eq 'WITHHELD') 'Archive validation lost the missing-restoration gate'

        $run = NewRun 'cleanup-retry-verified'
        Preflight $run
        $a = Start-PtVerificationAttempt $run -ItemId L1 -Kind Normal -Name 'Observed Normal flow'
        Observe $a | Out-Null
        Stop-PtVerificationAttempt $a -Reason observed
        Complete-PtVerificationItem $run L1 -Reason observed
        $cleanup = Start-PtVerificationAttempt $run -Context Cleanup -Kind Normal -Name 'Failed driver'
        Reject { Invoke-PtVerificationStep $cleanup -Name 'Driver error' -Command 'synthetic-driver-error' -Action { throw 'driver unavailable' } } 'driver unavailable'
        Stop-PtVerificationAttempt $cleanup -Reason 'Driver repaired before repeating complete cleanup'
        Cleanup $run
        Require ((Complete-PtVerificationRun $run -NoFriction).Signoff -eq 'APPROVED') 'A retry with its own successful restoration evidence was rejected'
    }

    Check 'Frozen partial archive validates independently of damaged or absent live journal' {
        $run = NewRun 'partial-journal-isolation'
        Preflight $run
        $partial = Export-PtVerificationReport $run
        $manifestName = [IO.Path]::GetFileName($partial.Manifest)
        $live = Join-Path $run.Workspace 'events.jsonl'
        [IO.File]::AppendAllText($live, '{"Payload":')
        Require (Test-PtVerificationArchive $run.Workspace -ManifestName $manifestName).Valid 'Later interrupted append invalidated the frozen partial'
        Move-Item -LiteralPath $live -Destination "$live.interrupted"
        Require (Test-PtVerificationArchive $run.Workspace -ManifestName $manifestName).Valid 'Frozen partial depends on live journal existence'
        $manifest = Get-Content $partial.Manifest -Raw | ConvertFrom-Json
        $frozen = Join-Path $run.Workspace $manifest.JournalPath
        [IO.File]::AppendAllText($frozen, '{"Payload":')
        Reject { Test-PtVerificationArchive $run.Workspace -ManifestName $manifestName } 'JSON|parse|invalid'
    }

    Check 'ISO-looking verbatim text survives parsing; finalization corruption preserves diagnostics' {
        $inventory = Item 'L1'
        $inventory.Description = '2020-01-02T03:04:05.678Z'
        $run = NewRun 'verbatim-date' @($inventory)
        Preflight $run
        $state = Get-PtReportState $run
        Require ($state.Items[0].Description -is [string] -and $state.Items[0].Description -ceq $inventory.Description) 'ISO text was coerced into a date'
        Require ($state.Steps[0].Start -is [string] -and $state.Steps[0].Start.Contains('+00:00')) 'Event timestamp lost UTC offset/precision'
        $elapsed = ([DateTimeOffset]::Parse($state.Steps[0].End) - [DateTimeOffset]::Parse($state.Steps[0].Start)).TotalMilliseconds
        Require ([Math]::Abs($state.Steps[0].DurationMs - $elapsed) -lt 0.01) 'Step duration disagrees with start/end'
        [IO.File]::WriteAllText("$($run.Workspace)\inputs\skill.txt", 'corrupt')
        Reject { Complete-PtVerificationRun $run -NoFriction } 'Changed evidence'
        Require (@(Get-ChildItem $run.Workspace -Filter 'finalization-failure-*.txt').Count -eq 1) 'Finalization failure lost persistent error'
        Require (-not (Test-Path "$($run.Workspace)\report.html")) 'Invalid final report was produced'
        Require (@(Read-PtReportEvents $run | Where-Object Type -eq 'RunCompleted').Count -eq 0) 'Corrupt run was marked complete'
    }

    Check 'No implicit verdicts; Normal failures stay sticky and Diagnostic failures withhold signoff' {
        $run = NewRun 'verdict-gates' @((Item 'L1'),(Item 'L2'))
        Preflight $run
        $a = Start-PtVerificationAttempt $run -ItemId L1 -Kind Normal -Name 'Successful command without product observation'
        Invoke-PtVerificationStep $a -Name 'Command only' -Command "'zero exit code is not PASS'" -Action { 0 } | Out-Null
        Stop-PtVerificationAttempt $a -Reason 'No behavioral assertions made'
        Complete-PtVerificationItem $run L1 -Reason 'Commands alone do not prove product behavior'
        $a = Start-PtVerificationAttempt $run -ItemId L2 -Kind Normal -Name 'Normal failed'
        $proof = Observe $a
        Add-PtVerificationAssertion $a opens FAIL checklist-ambiguous 'Synthetic ambiguity is unresolved' -Evidence @($proof)
        Stop-PtVerificationAttempt $a -Reason failed
        $a = Start-PtVerificationAttempt $run -ItemId L2 -Kind Normal -Name 'Later Normal pass must not erase failure'
        Observe $a | Out-Null
        Stop-PtVerificationAttempt $a -Reason 'Later successful observation preserved separately'
        Complete-PtVerificationItem $run L2 -Reason 'Original checklist failure retained'
        Cleanup $run
        $state = Get-Content (Complete-PtVerificationRun $run -NoFriction).Results -Raw | ConvertFrom-Json
        Require ($state.Items[0].Verdict -eq 'BLOCKED') 'Successful command inferred PASS'
        Require ($state.Items[1].Verdict -eq 'FAIL' -and $state.Items[1].Category -eq 'checklist-ambiguous') 'Later Normal PASS erased earlier failure'
        $run = NewRun 'diagnostic-failure'
        Preflight $run
        $a = Start-PtVerificationAttempt $run -ItemId L1 -Kind Normal -Name 'Normal successful'
        Observe $a | Out-Null
        Stop-PtVerificationAttempt $a -Reason done
        $a = Start-PtVerificationAttempt $run -ItemId L1 -Kind Diagnostic -Name 'Additional diagnostic failed'
        $proof = Observe $a
        Add-PtVerificationAssertion $a content FAIL product 'Synthetic diagnostic failure must remain visible' -Evidence @($proof)
        Stop-PtVerificationAttempt $a -Reason failed
        Complete-PtVerificationItem $run L1 -Reason 'Normal observations intact; diagnostic failure retained'
        Cleanup $run
        $export = Complete-PtVerificationRun $run -NoFriction
        Require ($export.Signoff -eq 'WITHHELD') 'Diagnostic failure silently discarded'
    }

    Check 'Sealed evidence metadata cannot be relabeled; synthetic screenshots never prove product behavior' {
        $run = New-PtVerificationRun -Workspace "$Workspace\synthetic-product-gate" -Module 'Synthetic gate fixture only' `
            -Bits 'Synthetic offline fixture, not installed PowerToys' -Scenario A -Items @((Item 'L1' $true)) -Inputs $inputs
        Preflight $run
        $a = Start-PtVerificationAttempt $run -ItemId L1 -Kind Normal -Name 'Synthetic gate fixture'
        $proof = Add-PtVerificationArtifact $a $fixture Evidence 'Synthetic probe result' -Synthetic
        $image = Invoke-PtVerificationStep $a -Name 'Register synthetic screenshot' -Command 'Import synthetic.png' -Action {
            Add-PtVerificationArtifact $a $png Screenshot 'Synthetic fixture' -Synthetic
        }
        Reject { Add-PtVerificationAssertion $a opens PASS fake 'Only synthetic data' -Evidence @($proof,$image) } 'non-synthetic evidence'
        $forged = $proof | ConvertTo-Json | ConvertFrom-Json
        $forged.Kind = 'Screenshot'
        Reject { Add-PtVerificationAssertion $a opens PASS fake 'Forged screenshot label' -Evidence @($forged) } 'metadata differs'
        $forged = $proof | ConvertTo-Json | ConvertFrom-Json
        $forged.Synthetic = $false
        Reject { Add-PtVerificationAssertion $a opens PASS fake 'Removed synthetic label' -Evidence @($forged) } 'metadata differs'
        Stop-PtVerificationAttempt $a -Reason 'Synthetic observations deliberately cannot prove product behavior'
        Complete-PtVerificationItem $run L1 -Reason 'Synthetic fixtures did not establish a product assertion'
        Cleanup $run
        $state = Get-Content (Complete-PtVerificationRun $run -NoFriction).Results -Raw | ConvertFrom-Json
        Require ($state.Items[0].Verdict -eq 'BLOCKED' -and $state.Signoff -eq 'WITHHELD') 'Synthetic screenshot approved product signoff'
    }

    Check 'Normal recovery retains driver history and combines independently observed assertions' {
        $run = NewRun 'driver-recovery'
        Preflight $run
        $failed = Start-PtVerificationAttempt $run -ItemId L1 -Kind Normal -Name 'Driver not ready'
        Reject { Invoke-PtVerificationStep $failed -Name 'Broken driver' -Command 'synthetic-invalid-HWND' -Action { throw 'synthetic driver error' } } 'synthetic driver error'
        Stop-PtVerificationAttempt $failed -Reason 'Driver repaired; no product assertion was possible'
        $diagnostic = Start-PtVerificationAttempt $run -ItemId L1 -Kind Diagnostic -Name 'Unsupported probe'
        Reject { Invoke-PtVerificationStep $diagnostic -Name 'Unsupported pattern' -Command 'synthetic-unsupported-pattern' -Action { throw 'unsupported probe' } } 'unsupported probe'
        Stop-PtVerificationAttempt $diagnostic -Reason 'Probe did not support this path'
        $retry = Start-PtVerificationAttempt $run -ItemId L1 -Kind Normal -Name 'Complete ordinary-path rerun'
        Observe $retry | Out-Null
        Stop-PtVerificationAttempt $retry -Reason 'All required coverage repeated'
        Complete-PtVerificationItem $run L1 -Reason 'Normal flow observed after driver repair, not diagnostic recovery'
        Cleanup $run
        $export = Complete-PtVerificationRun $run -NoFriction
        $state = Get-Content $export.Results -Raw | ConvertFrom-Json
        Require ($state.Items[0].Verdict -eq 'PASS' -and $state.Signoff -eq 'APPROVED') 'Closed driver errors permanently blocked a complete Normal rerun'
        Require (@($state.Steps | Where-Object Status -eq 'Error').Count -eq 2) 'Earlier error evidence was erased'

        $run = NewRun 'partial-attempt-coverage'
        foreach ($child in 'opens','content') {
            $attempt = Start-PtVerificationAttempt $run -ItemId L1 -Kind Normal -Name "Only $child observed"
            Invoke-PtVerificationStep $attempt -Name 'Partial probe' -Command $child -Action { 'partial evidence' } | Out-Null
            $proof = Add-PtVerificationArtifact $attempt $fixture Evidence 'Partial observation' -Synthetic
            Add-PtVerificationAssertion $attempt $child PASS 'synthetic comparison' 'Only this child observed' -Evidence @($proof)
            Stop-PtVerificationAttempt $attempt -Reason 'Partial attempt'
        }
        Complete-PtVerificationItem $run L1 -Reason 'Each assertion has its own Normal observation'
        $state = Get-PtReportState $run
        Require ($state.Items[0].Verdict -eq 'PASS' -and @($state.Items[0].Assertions | Where-Object Verdict -eq PASS).Count -eq 2) 'Partial attempts discarded valid assertion coverage'
        Require (@($state.Items[0].Assertions.AttemptId | Select-Object -Unique).Count -eq 2) 'Combined assertions lost their distinct Normal origins'
    }

    Check 'Unwritten reservations remain exportable as incomplete, not missing registered evidence' {
        $run = NewRun 'unwritten-reservation'
        $attempt = Start-PtVerificationAttempt $run -ItemId L1 -Kind Normal -Name 'Capture aborted before file creation'
        New-PtVerificationArtifactPath $attempt 'never-captured.png' | Out-Null
        $export = Export-PtVerificationReport $run
        Require ($export.Signoff -eq 'WITHHELD') 'Unwritten reservation was approved'
        Require (Test-PtVerificationArchive $run.Workspace -ManifestName ([IO.Path]::GetFileName($export.Manifest))).Valid 'Partial reservation export is not portable'
    }

    Check 'Final export bypasses a live cache even for same-size same-timestamp journal edits' {
        $run = NewRun 'cache-integrity'
        Preflight $run
        Read-PtReportEvents $run | Out-Null
        $journal = Join-Path $run.Workspace 'events.jsonl'
        $original = [IO.File]::ReadAllText($journal)
        $timestamp = [IO.File]::GetLastWriteTimeUtc($journal)
        $changed = $original.Replace('Offline fixture preflight','Changed fixture preflight')
        Require ($changed -cne $original -and $changed.Length -eq $original.Length) 'Tamper fixture must preserve length'
        [IO.File]::WriteAllText($journal, $changed)
        [IO.File]::SetLastWriteTimeUtc($journal, $timestamp)
        Reject { Export-PtVerificationReport $run } 'hash mismatch'
    }

    Check 'Filesystem junctions remain rejected while cloud-placeholder support is enabled' {
        $target = Join-Path $Workspace 'junction-target'
        $link = Join-Path $Workspace 'junction-link'
        [IO.Directory]::CreateDirectory($target) | Out-Null
        New-Item -ItemType Junction -Path $link -Target $target -ErrorAction Stop | Out-Null
        try { Reject { Assert-PtReportNoLink $link } 'reparse point' }
        finally { [IO.Directory]::Delete($link) }
        Require ([IO.Directory]::Exists($target)) 'Removing the test junction affected its target'
    }

    Check 'Hash-chained journal detects missing/reordered/changed commands' {
        $run = NewRun 'corrupt-journal'
        Preflight $run
        $journal = "$($run.Workspace)\events.jsonl"
        $lines = [IO.File]::ReadAllLines($journal)
        [IO.File]::WriteAllLines($journal, @($lines[0]) + @($lines[2..($lines.Count - 1)]))
        Reject { Export-PtVerificationReport $run } 'missing/reordered'
        [IO.File]::WriteAllLines($journal, $lines)
        $envelope = $lines[2] | ConvertFrom-Json
        $envelope.Payload = $envelope.Payload.Replace('Synthetic preflight','FALSIFIED command')
        $changed = @($lines)
        $changed[2] = $envelope | ConvertTo-Json -Compress
        [IO.File]::WriteAllLines($journal, $changed)
        Reject { Export-PtVerificationReport $run } 'hash mismatch'
        [IO.File]::WriteAllLines($journal, $lines)
    }
    Check 'SKIPPED dispositions roll up to item SKIPPED while withholding signoff' {
        $adminItem = Item 'L-ADMIN'
        $adminItem.Admin = 'YES'
        $run = NewRun 'skipped-admin' @((Item 'L1'), $adminItem)
        Preflight $run
        $a = Start-PtVerificationAttempt $run -ItemId L1 -Kind Normal -Name 'Standard item observed'
        Observe $a | Out-Null
        Stop-PtVerificationAttempt $a -Reason done
        Complete-PtVerificationItem $run L1 -Reason 'Standard item passed'
        Reject {
            Add-PtVerificationDispositions -Run $run -ItemId 'L-ADMIN' -Dispositions @(
                @{Id='opens';Verdict='SKIPPED';Category='BLK-ENV';Reason='Wrong category for SKIPPED'}
            )
        } 'Unknown verdict taxonomy category'
        Add-PtVerificationDispositions -Run $run -ItemId 'L-ADMIN' -Dispositions @(
            @{Id='opens';Verdict='SKIPPED';Category='SKIP-ADMIN';Reason='Test-PtAdmin=False; requires elevation'}
            @{Id='content';Verdict='SKIPPED';Category='SKIP-ADMIN';Reason='Test-PtAdmin=False; requires elevation'}
        ) | Out-Null
        Complete-PtVerificationItem $run 'L-ADMIN' -Reason 'Skipped admin-required item in non-elevated session'
        Cleanup $run
        $review = Get-PtVerificationReview $run
        Require ($review.Counts.Pass -eq 1 -and $review.Counts.Skipped -eq 1 -and $review.Counts.Blocked -eq 0) 'Review counts did not separate SKIPPED from BLOCKED'
        $export = Complete-PtVerificationRun $run -NoFriction
        $state = Get-Content $export.Results -Raw | ConvertFrom-Json
        $skipped = @($state.Items | Where-Object Id -CEQ 'L-ADMIN')[0]
        Require ($skipped.Verdict -eq 'SKIPPED' -and $skipped.Category -eq 'SKIP-ADMIN') 'All-SKIPPED item did not roll up to SKIPPED'
        Require ($export.Signoff -eq 'WITHHELD') 'Run with SKIPPED items was approved for full signoff'
        $html = [IO.File]::ReadAllText($export.Report)
        Require ($html.Contains('<strong data-count="PASS">1</strong><span>checklist items PASS</span>') -and
            $html.Contains('<strong data-count="SKIPPED">1</strong><span>checklist items SKIPPED</span>') -and
            $html.Contains('<strong data-count="BLOCKED">0</strong><span>checklist items BLOCKED</span>')) 'HTML report did not display checklist-item PASS/SKIPPED/BLOCKED totals'
    }

    "PASS: $($results.Count) offline groups. Synthetic evidence: $Workspace"
}

if ($MyInvocation.InvocationName -ne '.') {
    Invoke-PtVerificationReportAcceptance -Workspace $Workspace
}
