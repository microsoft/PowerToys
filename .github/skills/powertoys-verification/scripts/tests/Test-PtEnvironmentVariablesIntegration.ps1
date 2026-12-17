#requires -Version 7.2
param([string]$Workspace=(Join-Path $env:TEMP "pt-env-integration-$([guid]::NewGuid().ToString('N'))"))
$ErrorActionPreference='Stop'
$skill=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
Get-ChildItem "$skill\scripts" -Filter '*.ps1' |
    Where-Object Name -NE 'pt-session-diagnose.ps1' | ForEach-Object {. $_.FullName}
if(Test-Path -LiteralPath $Workspace){throw 'Use a new test workspace.'}
[IO.Directory]::CreateDirectory($Workspace)|Out-Null
$private=Join-Path $Workspace 'private'
[IO.Directory]::CreateDirectory($private)|Out-Null
$journal=Join-Path $private 'recovery.dpapi'
$file=Join-Path $private 'fixture.txt'
$baselineReceipts=@()
$results=[Collections.Generic.List[object]]::new()
function Require([bool]$Value,[string]$Message){if(-not $Value){throw $Message}}
function Reject([scriptblock]$Action,[string]$Pattern){
    try{& $Action|Out-Null}catch{if($_.Exception.Message -notmatch $Pattern){throw};return}
    throw "Expected rejection: $Pattern"
}
function Check([string]$Name,[scriptblock]$Action){
    try{& $Action|Out-Null;$results.Add(@{Name=$Name;Status='PASS'})}
    catch{$results.Add(@{Name=$Name;Status='FAIL';Error=$_.Exception.Message;Stack=$_.ScriptStackTrace});throw}
    finally{$results|ConvertTo-Json -Depth 8|Set-Content "$Workspace\results.json"}
}
try{
    $inventoryPath="$skill\references\assertion-inventories\environment-variables.json"
    $checklistPath="$skill\references\release-checklist\environment-variables.md"
    $inventory=Import-PtAssertionInventory $inventoryPath $checklistPath
    Check 'Functional checklist and explicit inventory align with PR #52365 live UI scope' {
        $text=[IO.File]::ReadAllText("$skill\references\release-checklist\environment-variables.md")
        Require ($inventory.Revision -eq 11 -and $inventory.Items.Count -eq 3 -and @($inventory.Items.Assertions).Count -eq 8) 'Frozen revision/counts changed'
        Require (($inventory.Items.Id -join ',') -ceq 'EV-UI-01,EV-UI-02,EV-UI-03') 'Expected EV-UI-01..03 scenario IDs'
        foreach($removed in 'Provenance and applicability','Original baseline','PR disposition map','Coverage accounting',
            'Canonical execution inventory','Draft validation matrices','Entry points and conditional coverage'){
            Require (-not $text.Contains($removed)) "Removed narrative heading remains: $removed"
        }
        Require ($text.Contains('## Legend') -and $text.Contains('## Fixtures & conventions') -and
            $text.Contains('## Environment Variables (3 items)')) 'Standard checklist layout missing'
        Require ([regex]::Matches($text,'(?m)^  - \*\*EV-').Count -eq 0) 'Detailed child list still duplicated in checklist'
        Require (@($inventory.Items.Assertions|Where-Object {$_.Description -match '^- \*\*EV-'}).Count -eq 0) 'Inventory descriptions still contain source-label markup'
        foreach($id in 'EV-UI-01.launch','EV-UI-01.permissions','EV-UI-02.add','EV-UI-02.edit','EV-UI-02.remove','EV-UI-03.path-edit','EV-UI-03.reopen','EV-UI-03.remove'){
            Require ($inventory.Items.Assertions.Id -ccontains $id) "Missing canonical assertion: $id"
        }
        foreach($item in $inventory.Items){
            Require ($item.Admin -ceq 'NO') "Live smoke scenario must be non-admin: $($item.Id)"
        }
    }
    Check 'Scenario A template rejects run-local regrouping before initialization' {
        $changed=ConvertFrom-PtReportJson (ConvertTo-Json -InputObject $inventory.Items -Depth 30)
        $crud=@($changed|Where-Object Id -EQ 'EV-UI-02')[0]
        $crud.Assertions=@($crud.Assertions|Where-Object Id -NE 'EV-UI-02.edit')
        $target=Join-Path $Workspace 'rejected-regrouping'
        foreach($module in 'Environment Variables','EnvironmentVariables'){
            Reject {& "$skill\templates\verification-run.ps1" -Skill $skill -Workspace $target -Module $module `
                -Bits 'Synthetic inventory rejection; no product execution' -Items $changed `
                -Inputs @(@{Name='test.ps1';Role='Other';Path=$PSCommandPath}) -Preflight {throw 'must not run'} `
                -Cases {throw 'must not run'} -NoFriction `
                -ResourcePlan @{Schema='PtRunResources.v1';Resources=@(@{Id='fixture';Kind='Other';RestoreStep='fixture'})} `
                -CleanupPlan @(@{Id='fixture';Phase='Verify';DependsOn=@();Action={};Verify={$true}})} 'frozen module inventory'
            Require (-not (Test-Path $target)) 'Regrouping reached run creation'
        }
    }
    $inputs=@(Get-PtVerificationInputs -Skill $skill -Inputs @(
        @{Name='integration-test.ps1';Role='Other';Path=$PSCommandPath},
        @{Name='environment-variables.md';Role='Profile';Path="$skill\references\modules\environment-variables.md"},
        @{Name='env-checklist.md';Role='Checklist';Path="$skill\references\release-checklist\environment-variables.md"},
        @{Name='env-inventory.json';Role='Other';Path=$inventoryPath},
        @{Name='environment-variables-fixtures.md';Role='Other';Path="$skill\references\environment-variables-fixtures.md"}))
    Check 'WIP bootstrap and source manifest include the private helper and module material' {
        foreach($name in 'New-PtEnvJournal','Restore-PtEnvJournal','Set-PtEnvOwnedVariableValue',
            'Invoke-PtVerificationCase','Invoke-PtCleanupPlan','Get-PtSettingsUiSnapshot','Assert-PtWindowRelease'){
            Require ([bool](Get-Command $name -ErrorAction Ignore)) "Missing integration API: $name"
        }
        Require (@($inputs|Where-Object Path -EQ "$skill\scripts\pt-environment-variables-state.ps1").Count -eq 1) 'Module helper source was not included exactly once'
    }
    Check 'Partial CRUD PASS cannot hide unobserved remove assertion' {
        $coverage=New-PtVerificationRun -Workspace "$Workspace\coverage" -Module 'Environment Variables inventory fixture' `
            -Scenario InfrastructureAcceptance -Bits 'Synthetic assertion projection only; no product or desktop access' `
            -Inputs $inputs -Items $inventory.Items
        $attempt=Start-PtVerificationAttempt -Run $coverage -ItemId 'EV-UI-02' -Kind Normal -Name 'Synthetic partial CRUD observations'
        $path=New-PtVerificationArtifactPath $attempt 'synthetic.json'
        Write-PtReportText $path '{"Synthetic":true}'
        $evidence=Add-PtVerificationArtifact $attempt $path Evidence 'Synthetic observation, not product evidence' -Synthetic
        foreach($stage in 'add','edit'){
            Add-PtVerificationAssertion -Attempt $attempt -AssertionId "EV-UI-02.$stage" `
                -Verdict PASS -Category 'Synthetic contract' -Reason 'Partial CRUD fixture only' -Evidence @($evidence)
        }
        Stop-PtVerificationAttempt $attempt -Reason 'No remove observation supplied'
        Complete-PtVerificationItem $coverage 'EV-UI-02' -Reason 'Incomplete CRUD lifecycle'
        $state=Get-PtReportState $coverage
        $item=@($state.Items|Where-Object Id -EQ 'EV-UI-02')[0]
        Require ($item.Verdict -ceq 'BLOCKED') 'Partial CRUD coverage became a complete PASS'
        Require (@($item.Assertions|Where-Object {$_.Id -eq 'EV-UI-02.remove' -and $_.Verdict -eq 'NOT-OBSERVED'}).Count -eq 1) 'Unobserved remove coverage disappeared'
        Require (@($item.Assertions|Where-Object {$_.Id -in 'EV-UI-02.add','EV-UI-02.edit' -and $_.Verdict -eq 'PASS'}).Count -eq 2) 'Independent add/edit coverage was discarded'
        $export=Export-PtVerificationReport $coverage
        Test-PtVerificationArchive $coverage.Workspace -ManifestName (Split-Path $export.Manifest -Leaf)|Out-Null
        $rendered=[IO.File]::ReadAllText($export.Report)
        foreach($child in $inventory.Items.Assertions){
            Require ($rendered.Contains($child.Id)) "Canonical assertion missing from report: $($child.Id)"
        }
    }
    $secret='PRIVATE_ENV_FIXTURE_'+[guid]::NewGuid().ToString('N')
    [IO.File]::WriteAllText($file,$secret)
    New-PtEnvJournal $journal
    $baselineReceipts=@(Add-PtEnvTrackedResource $journal 'owned-file' -FilePath $file)
    $run=New-PtVerificationRun -Workspace "$Workspace\run" -Module 'Environment Variables integration fixture' `
        -Scenario InfrastructureAcceptance -Bits 'Synthetic private file only; no product, environment or UI access' `
        -Inputs $inputs -Items @(@{Id='local-state';Admin='NO';Clarity='CLEAR';UserVisible=$false
            Description='Module private journal uses the common recorder and cleanup plan'
            Assertions=@(@{Id='guard';Description='Conflict refusal and exact original restoration'})})
    $attempt=Start-PtVerificationAttempt -Run $run -ItemId local-state -Kind Normal -Name 'Private journal boundaries'
    Check 'Recorded private write emits sanitized receipts rather than original payload' {
        $null=Invoke-PtVerificationStep -Attempt $attempt -Name 'Owned synthetic write' `
            -Command 'Write one disposable file; register only a sanitized resource receipt' `
            -ArgumentList @($journal,$file) -Action {
                param($privateJournal,$ownedFile)
                [IO.File]::WriteAllText($ownedFile,'owned-change')
                $receipt=Get-PtEnvResourceReceipt $privateJournal 'owned-file'
                Set-PtEnvOwnedPostState $privateJournal 'owned-file' $receipt.Fingerprint 'Synthetic independently attributed file write'
                $receipt
            }
    }
    Stop-PtVerificationAttempt $attempt -Reason 'Synthetic write recorded without the private original'
    $cleanup=@(@{Id='private-state';Phase='Files';DependsOn=@();Arguments=@($journal,$baselineReceipts)
        Action={param($privateJournal,$originalReceipts) Restore-PtEnvJournal $privateJournal|Out-Null}
        Verify={
            param($privateJournal,$originalReceipts)
            $matches=$originalReceipts.Count -gt 0
            foreach($baseline in $originalReceipts){
                $actual=Get-PtEnvResourceReceipt $privateJournal $baseline.Id
                if($actual.Exists -ne $baseline.Exists -or $actual.Fingerprint -cne $baseline.Fingerprint){$matches=$false}
            }
            $matches
        }})
    Assert-PtRunResourcePlan -Plan @{Schema='PtRunResources.v1';Resources=@(
        @{Id='owned-file';Kind='File';RestoreStep='private-state'})} -CleanupPlan $cleanup
    Check 'Common cleanup records a conflict without overwriting it or deleting the journal' {
        [IO.File]::WriteAllText($file,'foreign-change')
        $attempt=Start-PtVerificationAttempt -Run $run -Context Cleanup -Kind Normal -Name 'Expected conflict'
        try{Reject {Invoke-PtCleanupPlan $attempt $cleanup} 'Cleanup incomplete'}
        finally{Stop-PtVerificationAttempt $attempt -Reason 'Expected synthetic conflict retained'}
        Require ([IO.File]::ReadAllText($file) -ceq 'foreign-change' -and [IO.File]::Exists($journal)) 'Foreign data or private journal was discarded'
    }
    Check 'Common cleanup restores exact original bytes and retains failed history' {
        # Undo the test's injected conflict to the already sealed synthetic state.
        [IO.File]::WriteAllText($file,'owned-change')
        $attempt=Start-PtVerificationAttempt -Run $run -Context Cleanup -Kind Normal -Name 'Verified private rollback'
        try{Invoke-PtCleanupPlan $attempt $cleanup|Out-Null}
        finally{Stop-PtVerificationAttempt $attempt -Reason 'Original private bytes and receipts compared'}
        Require ([IO.File]::ReadAllText($file) -ceq $secret) 'Private original was not restored'
        $state=Get-PtReportState $run
        Require (@($state.Restoration|Where-Object {$_.Data.Verdict -eq 'BLOCKED'}).Count -eq 1) 'Earlier conflict history lost'
        Require (@($state.Restoration|Where-Object {$_.Data.Verdict -eq 'PASS'}).Count -eq 1) 'Fresh restoration evidence missing'
    }
    Export-PtVerificationReport $run|Out-Null
    Check 'Run artifact output excludes decrypted snapshots and encrypted journals' {
        foreach($artifact in Get-ChildItem $run.Workspace -Recurse -File){
            Require ($artifact.Extension -ne '.dpapi' -and $artifact.Extension -ne '.pending') 'Private journal entered the report workspace'
            Require (-not [IO.File]::ReadAllText($artifact.FullName).Contains($secret)) 'Private original leaked into recorded arguments/output/evidence'
        }
    }
}
finally{
    if([IO.File]::Exists($journal)){
        foreach($baseline in $baselineReceipts){
            $actual=Get-PtEnvResourceReceipt $journal $baseline.Id
            if($actual.Exists -ne $baseline.Exists -or $actual.Fingerprint -cne $baseline.Fingerprint){
                throw "Synthetic fixture restoration incomplete; preserve private test journal at $journal"
            }
        }
        [IO.File]::Delete($journal)
    }
    if([IO.File]::Exists($file)){[IO.File]::Delete($file)}
    [IO.Directory]::Delete($private,$false)
}
"PASS: $($results.Count) WIP Environment Variables integration groups; no product or environment-variable mutation. $Workspace"
