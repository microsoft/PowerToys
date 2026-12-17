#requires -Version 7.2
param([Parameter(Mandatory)][string]$Workspace,[switch]$RoutingOnly)
$ErrorActionPreference='Stop'
$helpers=Split-Path $PSScriptRoot -Parent
. "$helpers\pt-shortcut-guide-flow.ps1"
. "$helpers\pt-shortcut-guide-taskbar.ps1"
. "$helpers\pt-owned-fixtures.ps1"
$inputs=@(
    @{Name='SKILL.md';Role='Skill';Path="$helpers\..\SKILL.md"}
    @{Name='acceptance.ps1';Role='Checklist';Path=$PSCommandPath}
    foreach($name in 'pt-shortcut-guide-flow','pt-shortcut-guide-taskbar','pt-shortcut-guide','pt-owned-fixtures','pt-module-lifecycle','pt-shortcut-recorder','pt-sendinput-chord','pt-foreground-guard','pt-desktop','pt-state-snapshot','pt-uia','pt-ui-observation','pt-verification-report','pt-verification-render'){
        @{Name="$name.ps1";Role='Helper';Path="$helpers\$name.ps1"}
    }
)
$items=@(
    @{Id='Slots';Description='Owned routing target occupies an observed routable slot (1..10) among at least three app slots without dragging'}
    @{Id='NamedEvent';Description='Repeated named-event open, passive observation and UI close'}
    @{Id='Chord';Description='Repeated exact configured chord open and Escape close'}
    @{Id='WinN';Description='Owned slot-N routing while SG indicators and Windows remain held'}
)
if($RoutingOnly){$items=@($items|Where-Object {$_.Id -in 'Slots','WinN'})}
foreach($item in $items){
    $item.Admin='NO';$item.Clarity='CLEAR';$item.UserVisible=$true
    $item.Assertions=@(@{Id='contract';Description=$item.Description})
}
$run=New-PtVerificationRun -Workspace $Workspace -Module 'Composed SG/taskbar Win+N acceptance' `
    -Bits "Installed PowerToys $((Get-Process PowerToys).FileVersion); owned Notepad fixture, no taskbar drag or pin/registry writes" `
    -Scenario InfrastructureAcceptance -Inputs $inputs -Items $items
$notepad=$null;$originForeground=$null;$baselineTaskbar=$null;$ownedSlot=$null
$failures=[Collections.Generic.List[string]]::new();$rootFailure=$null
function Require([bool]$Value,[string]$Message){if(-not $Value){throw $Message}}
function CaptureProof($Attempt,[string]$Name,$Data,[string]$Description){
    $path=New-PtVerificationArtifactPath $Attempt "$Name.json"
    $Data|ConvertTo-Json -Depth 25|Set-Content $path
    Add-PtVerificationArtifact $Attempt $path Evidence $Description
}
function CheckCase([string]$Id,[scriptblock]$Action,[object[]]$Arguments){
    try{
        $case=Invoke-PtVerificationCase -Run $run -ItemId $Id -Name $Id `
            -Command "Execute the supplied $Id contract with owned fixtures and explicit observations" -Action $Action -ArgumentList $Arguments
        if($Id -eq 'WinN'){
            @{ItemId=$Id;AttemptId=$case.Attempt.Id;Evidence=@($case.Output);Reason='Native routing/key checks completed; review held screenshots for indicator content.'}|
                ConvertTo-Json -Depth 20|Set-Content "$Workspace\pending-visual-review.json"
            return
        }
        Add-PtVerificationAssertion $case.Attempt contract PASS 'Owned native/UIA/input observations' 'All explicit contract comparisons succeeded.' -Evidence @($case.Output)
        Complete-PtVerificationItem $run $Id -Reason 'Observed contract completed'
    }catch{
        $failure=$_
        $review=Get-PtVerificationReview $run -ItemId $Id
        $attempt=Get-PtVerificationAttempt $run -AttemptId $review.Items[0].LatestNormalAttemptId
        $productEvidence=$failure.Exception.Data['PtSgIndicatorRetentionEvidence']
        if($productEvidence){
            Add-PtVerificationAssertion $attempt contract FAIL product $failure.Exception.Message -Evidence @($productEvidence)
        }else{
            Add-PtVerificationAssertion $attempt contract BLOCKED BLK-INFRASTRUCTURE $failure.Exception.Message
        }
        Complete-PtVerificationItem $run $Id -Reason 'Original execution and observed outcome retained; independent cases continue'
        $failures.Add("$Id`: $($failure.Exception.Message)")
    }
}
try{
    $preflight=Invoke-PtVerificationCase -Run $run -Context Preflight -Name 'Capture baseline and create owned Notepad fixture' `
        -Command 'Capture taskbar baseline, original foreground, and launch owned Notepad target' -ArgumentList @($Workspace) -Action {
            param($attempt,$work)
            $fg=Get-PtWindowIdentity (Get-PtForegroundWindow).Hwnd
            $tb=Get-PtShortcutGuideTaskbarSnapshot
            $np=New-PtNotepadFixture -Workspace $work
            Force-PtForeground -Hwnd $fg.hwnd|Out-Null
            [pscustomobject]@{Foreground=$fg;Taskbar=$tb;Notepad=$np}
        }
    $originForeground=$preflight.Output[0].Foreground
    $baselineTaskbar=$preflight.Output[0].Taskbar
    $notepad=$preflight.Output[0].Notepad

    CheckCase Slots {
        param($attempt)
        $slots=Get-PtTaskbarSlots
        $slot=Find-PtTaskbarSlot -Slots $slots -AppIdPattern 'Notepad'
        Require ($slots.Apps.Count -ge 3) 'At least three identified app slots are required'
        $script:ownedSlot=$slot
        $proof=CaptureProof $attempt slots @{Slot=$slot;Slots=$slots} 'Observed natural slot/AppID mapping without dragging'
        $image=New-PtVerificationArtifactPath $attempt taskbar-slots.png
        Save-PtPassiveScreenshot -Path $image|Out-Null
        $photo=Add-PtVerificationArtifact $attempt $image Screenshot 'Primary taskbar with owned Notepad slot'
        @($proof,$photo)
    } @()

    foreach($entry in $(if(-not $RoutingOnly){@('NamedEvent','Chord')})){
        CheckCase $entry {
            param($attempt,$fg,$entryPath,$work)
            $proofs=[Collections.Generic.List[object]]::new()
            for($cycle=1;$cycle -le 3;$cycle++){
                $close=if($entryPath -eq 'Chord'){'Escape'}else{'CloseButton'}
                $result=Invoke-PtShortcutGuideCycle -ForegroundTarget $fg -Workspace $work -Entry $entryPath -CloseRoute $close `
                    -ArgumentList @($proofs,$cycle) -Action {
                        param($session,$evidence,$number)
                        $active=Get-PtActiveVerificationAttempt
                        $image=New-PtVerificationArtifactPath $active "guide-$number.png"
                        Save-PtPassiveScreenshot -Path $image|Out-Null
                        $evidence.Add((Add-PtVerificationArtifact $active $image Screenshot 'Owned full guide survived passive observation'))
                        Get-PtShortcutGuidePresentation $session.GuideTarget
                    }
                $proofs.Add((CaptureProof $attempt "cycle-$cycle" $result 'Actual explicit entry/observation/close flow'))
            }
            $proofs.ToArray()
        } @($originForeground,$entry,$Workspace)
    }

    if(-not $ownedSlot){
        Invoke-PtVerificationCase -Run $run -ItemId WinN -Name 'Routing prerequisite not established' -RecordOnly `
            -Command 'Record missing slot without pressing Windows or a taskbar digit' -Action {
                param($attempt)
                Add-PtVerificationAssertion $attempt contract BLOCKED BLK-INCOMPLETE 'Owned slot was not established; held routing was not attempted.'
            }|Out-Null
        Complete-PtVerificationItem $run WinN -Reason 'Held routing requires an observed owned slot'
        $failures.Add('WinN: slot not established; no held routing attempted')
    }else{
        CheckCase WinN {
            param($attempt,$fg,$target,$slot,$work)
            $proofs=[Collections.Generic.List[object]]::new()
            foreach($key in 91,92,91){
                Force-PtForeground -Hwnd $fg.hwnd|Out-Null
                $held=Invoke-PtShortcutGuideHold -ForegroundTarget $fg -Workspace $work -Mode Indicators -WindowsKey $key `
                    -ArgumentList @($target,$slot,$key,$proofs) -Action {
                        param($session,$targetId,$slotInfo,$virtualKey,$evidence)
                        $before=Get-PtShortcutGuidePresentation $session.GuideTarget
                        Require ($before.Kind -eq 'Indicators') 'Indicator-only state was not observed before routing'
                        $routed=Invoke-PtTaskbarSlot -Slot $slotInfo.Slot -TargetIdentity $targetId -ExpectedAppId $slotInfo.AppId `
                            -WhileWindowsHeld -WindowsKey $virtualKey -AllowedForegroundTarget $session.GuideTarget
                        $after=Get-PtShortcutGuidePresentation $session.GuideTarget
                        $active=Get-PtActiveVerificationAttempt
                        $routingState=@{
                            Before=$before;Routing=$routed;After=$after
                            WinDown=(([PtChord]::GetAsyncKeyState($virtualKey) -band 0x8000) -ne 0)
                        }
                        $nativeRouteProof=CaptureProof $active "routing-state-$($evidence.Count)" $routingState `
                            'Immediate post-routing observation retained before judging indicator lifetime'
                        $evidence.Add($nativeRouteProof)
                        if(-not $after.Visible -and $routingState.WinDown -and $routed.WindowsHeldAfter -and
                            $after.ForegroundHwnd -eq $routed.Target.hwnd){
                            $failure=[InvalidOperationException]::new("Win+$($slotInfo.Slot) routing succeeded with Windows still held, but SG indicators became hidden before Windows release.")
                            $failure.Data['PtSgIndicatorRetentionEvidence']=$nativeRouteProof
                            throw $failure
                        }
                        Require $after.Visible 'SG host became hidden before Windows release'
                        Require ([PtDesktop]::GetForegroundWindow().ToInt64() -eq $targetId.hwnd) "Win+$($slotInfo.Slot) did not route to the exact owned window"
                        Require (([PtChord]::GetAsyncKeyState($virtualKey) -band 0x8000) -ne 0) 'The outer Windows hold was released by routing'
                        $image=New-PtVerificationArtifactPath $active "held-win$($slotInfo.Slot).png"
                        Save-PtPassiveScreenshot -Path $image|Out-Null
                        $evidence.Add((Add-PtVerificationArtifact $active $image Screenshot 'Post-routing capture while Windows is held; visual review required'))
                        [pscustomobject]@{Before=$before;Routing=$routed;After=$after;WindowsKey=$virtualKey
                            IndicatorContentVerifiedByUia=($after.Kind -eq 'Indicators');VisualReviewRequired=$true}
                    }
                Require ($held.AfterRelease.Kind -eq 'Hidden') 'Indicators remained after release'
                Require ([PtDesktop]::GetForegroundWindow().ToInt64() -eq $target.hwnd) 'Foreground routing was replaced after release'
                $proofs.Add((CaptureProof $attempt "win$($slot.Slot)-$($proofs.Count)" $held 'While-held routing and after-release native observations'))
            }
            $proofs.ToArray()
        } @($originForeground,$notepad.Identity,$ownedSlot,$Workspace)
    }
}catch{$rootFailure=$_;throw}
finally{
    if($notepad){
        try{Invoke-PtVerificationCase -Run $run -Context Cleanup -Name 'Remove owned Notepad and verify taskbar untouched' `
            -Command 'Close owned Notepad fixture and verify taskbar baseline unchanged' -ArgumentList @($notepad,$baselineTaskbar) -Action {
                param($attempt,$np,$tbBefore)
                $removed=Remove-PtNotepadFixture -Fixture $np
                $tbCompared=Assert-PtShortcutGuideTaskbarRestored -Snapshot $tbBefore
                $path=New-PtVerificationArtifactPath $attempt fixture-restoration.json
                @{Notepad=$removed;Taskbar=$tbCompared}|ConvertTo-Json -Depth 20|Set-Content $path
                $proof=Add-PtVerificationArtifact $attempt $path Restoration 'Owned Notepad closed and taskbar verified unchanged'
                Add-PtVerificationRestoration $attempt PASS 'Owned Notepad closed; taskbar order and pins unchanged.' -Evidence @($proof)
            }|Out-Null}catch{
                if($rootFailure){$rootFailure.Exception.Data['FixtureCleanupFailure']=$_.Exception.Message}
                else{throw}
            }
    }
    Set-PtActiveVerificationAttempt -Attempt $null
    $failures.ToArray()|ConvertTo-Json|Set-Content "$Workspace\failures.json"
}
if($failures.Count){"PARTIAL: $($failures -join '; ')"}else{"Native contracts completed; held screenshots require explicit visual review before WinN verdict."}
"Caller-owned Settings/config/whole-task desktop cleanup remains before finalization: $Workspace"
