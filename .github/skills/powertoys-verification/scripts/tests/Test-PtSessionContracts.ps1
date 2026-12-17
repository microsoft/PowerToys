#requires -Version 7.2
param([string]$Workspace=(Join-Path $env:TEMP "pt-session-$([guid]::NewGuid().ToString('N'))"))
$ErrorActionPreference='Stop'
$helpers=Split-Path $PSScriptRoot -Parent
foreach($name in 'pt-desktop','pt-verification-report','pt-settings-session','pt-session-safety'){
    . "$helpers\$name.ps1"
}
[IO.Directory]::CreateDirectory($Workspace)|Out-Null
$results=[Collections.Generic.List[object]]::new()
function Require([bool]$Value,[string]$Message){if(-not $Value){throw $Message}}
function Reject([scriptblock]$Body,[string]$Pattern){
    try{& $Body|Out-Null}catch{if($_.Exception.Message -notmatch $Pattern){throw};return}
    throw "Expected rejection: $Pattern"
}
function Check([string]$Name,[scriptblock]$Body){
    try{& $Body|Out-Null;$results.Add(@{Name=$Name;Status='PASS'})}
    catch{$results.Add(@{Name=$Name;Status='FAIL';Error=$_.Exception.Message;Stack=$_.ScriptStackTrace});throw}
    finally{ConvertTo-Json -InputObject @($results) -Depth 8|Set-Content "$Workspace\results.json"}
}
$script:windows=@{}
$script:processes=@{}
$script:nextProcess=20
function Get-PtNativeWindow {
    param([long]$Hwnd,[int]$ProcessId)
    if($Hwnd){if(-not $script:windows.ContainsKey($Hwnd)){throw 'Missing fixture HWND'};$script:windows[$Hwnd]}
    else{$script:windows.Values|Where-Object {-not $ProcessId -or $_.ProcessId -eq $ProcessId}}
}
function Get-Process {
    param([int]$Id)
    if($Id){$script:processes[$Id]}else{$script:processes.Values}
}
function Get-PtResourceProcessIdentity {
    param([int]$ProcessId)
    if($ProcessId -eq $script:deniedProcess){throw 'Synthetic process identity access denied'}
    $process=$script:processes[$ProcessId]
    if($process){[pscustomobject]@{processId=$ProcessId;processStartTicks=$process.StartTime.ToUniversalTime().Ticks
        path=$process.Path;sessionId=1}}
}
function Start-Process {
    param($FilePath,$ArgumentList,[switch]$PassThru,$ErrorAction)
    if($FilePath -eq 'reused.exe'){return $script:processes[10]}
    if($FilePath -eq 'failed.exe'){throw 'Synthetic launch failure'}
    $script:nextProcess++
    $value=[pscustomobject]@{Id=$script:nextProcess;StartTime=[datetime]'2026-01-01T01:00:00Z'
        Path=[IO.Path]::GetFullPath($FilePath);ProcessName=[IO.Path]::GetFileNameWithoutExtension($FilePath)}
    $script:processes[$value.Id]=$value
    $value
}
function Native([long]$Hwnd,[int]$ProcessId){
    $script:windows[$Hwnd]=[pscustomobject]@{Hwnd=$Hwnd;ProcessId=$ProcessId;ClassName='OwnedFixture'}
    Get-PtWindowIdentity $Hwnd
}
function Session {
    param($ResourcePlan,[string]$BaselineHelper)
    $global:PtActiveResourceSession=$null;$global:PtLiveResourceGuards=@{}
    $script:windows=@{};$script:processes=@{10=[pscustomobject]@{Id=10;StartTime=[datetime]'2025-01-01T00:00:00Z'}}
    Native 10 10|Out-Null
    if($BaselineHelper){
        $script:processes[11]=[pscustomobject]@{Id=11;StartTime=[datetime]'2025-01-02T00:00:00Z'
            Path=$BaselineHelper;ProcessName=[IO.Path]::GetFileNameWithoutExtension($BaselineHelper)}
    }
    $run=New-PtVerificationRun -Workspace (Join-Path $Workspace ([guid]::NewGuid().ToString('N'))) `
        -Module 'Session fixture' -Bits 'Offline synthetic objects; no product mutation' -Scenario InfrastructureAcceptance `
        -Items @(@{Id='I1';Description='Contract';Admin='NO';Clarity='CLEAR';UserVisible=$false;Assertions=@(@{Id='a';Description='Synthetic behavior'})}) `
        -Inputs @(Get-PtVerificationInputs -Skill (Split-Path $helpers -Parent) -Inputs @(@{Name='test.ps1';Role='Checklist';Path=$PSCommandPath}))
    $session=New-PtResourceSession $run -ResourcePlan $ResourcePlan
    Require ((ConvertTo-Json $session.ResourcePlan -Depth 20 -Compress) -ceq
        (ConvertTo-Json $ResourcePlan -Depth 20 -Compress)) 'Direct bootstrap discarded the supplied resource plan'
    $run
}
Check 'Borrowed and pre-existing windows cannot become owned or be closed' {
    $run=Session;$identity=Get-PtWindowIdentity 10
    Register-PtBorrowedWindow $identity|Out-Null
    Reject {Close-PtTrackedWindow $identity} 'no explicit owned'
    Reject {Register-PtOwnedWindowRecord (Get-PtActiveResourceSession) $identity Run 'fake'} 'Pre-existing'
    Require ($script:windows.Count -eq 1) 'Borrowed window changed'
}
Check 'Additional process scopes retain the original baseline and seal pre-activation identities' {
    $path=[IO.Path]::GetFullPath('late-helper.exe')
    $run=Session -ResourcePlan @{Schema='PtRunResources.v1';Resources=@()} -BaselineHelper $path
    $session=Get-PtActiveResourceSession
    $hash=$session.BaselineHash
    $scope=Add-PtResourceProcessScope -Id late-helper -FilePath $path -RestoreStep helper-exit
    Require ($session.BaselineHash -ceq $hash -and (Get-PtReportHash ([IO.File]::ReadAllBytes($session.BaselinePath))) -ceq $hash) 'Original baseline was rewritten'
    $captured=Get-PtAdditionalProcessScope $session $scope
    Require ($captured.Identities.Count -eq 1 -and $captured.Identities[0].processId -eq 11) 'Existing helper was omitted from the added scope'
    Reject {Add-PtResourceProcessScope -Id duplicate -FilePath $path -RestoreStep helper-exit} 'already declared'
    [IO.File]::AppendAllText($scope.Path,' ')
    Reject {Assert-PtResourceSession $session} 'snapshot changed'
}
Check 'Same-session resume retains live guards and refuses a different run' {
    $run=Session
    $session=Get-PtActiveResourceSession
    $guard=[pscustomobject]@{Restored=$false}
    Add-PtClipboardObligation $guard 10
    $resumed=Open-PtResourceSession $run
    Require ([object]::ReferenceEquals($session,$resumed)) 'Resume replaced the active session'
    $guard.Restored=$true
    Assert-PtProcessRelease @(10)
    $other=[pscustomobject]@{Id='different';Workspace=$run.Workspace}
    Reject {Open-PtResourceSession $other} 'different resource session'
}
Check 'Candidate identity errors retain blocked evidence and do not omit other resources' {
    $path=[IO.Path]::GetFullPath('probe.exe')
    $plan=@{Schema='PtRunResources.v1';Resources=@(@{Id='probe';Kind='Process';Ownership='Owned';FilePath=$path;RestoreStep='exit'})}
    $run=Session $plan
    $script:processes[98]=[pscustomobject]@{Id=98;StartTime=[datetime]'2026-01-01T00:00:00Z';Path=$path;ProcessName='probe'}
    $script:processes[99]=[pscustomobject]@{Id=99;StartTime=[datetime]'2026-01-01T00:00:00Z';Path=$path;ProcessName='probe'}
    $script:deniedProcess=98
    $attempt=Start-PtVerificationAttempt $run -Context Cleanup -Name 'Candidate probe failure' -Kind Normal
    try{
        Reject {Get-PtResourceProcessCandidates $path} 'access denied'
        Reject {Complete-PtResourceSession $attempt} 'unresolved ownership'
        $state=Get-PtReportState $run
        $rows=Get-Content (Join-Path $run.Workspace $state.CurrentRestoration[0].Data.Evidence[0].Path) -Raw|ConvertFrom-Json
        Require (@($rows|Where-Object {$_.Resource -eq 'process-probe-98' -and $_.Status -eq 'BLOCKED' -and $_.Reason -match 'access denied'}).Count -eq 1) 'Probe failure lost its receipt'
        Require (@($rows|Where-Object {$_.Resource -eq 'process-probe-99' -and $_.Status -eq 'BLOCKED'}).Count -eq 1) 'Independent candidate was omitted'
    }finally{
        $script:deniedProcess=0
        Stop-PtVerificationAttempt $attempt -Reason 'Failures remain blocked, independent candidates assessed'
    }
}
Check 'An attempted helper activation cannot acquire a replacement scope' {
    $run=Session -ResourcePlan @{Schema='PtRunResources.v1';Resources=@()}
    $session=Get-PtActiveResourceSession
    $path=[IO.Path]::GetFullPath('attempted.exe')
    $session.Processes+=@([pscustomobject]@{Id='failed';FilePath=$path;ImagePath=$path;State='Unresolved'})
    Save-PtResourceSession $session
    Reject {Add-PtResourceProcessScope -Id attempted -FilePath $path -RestoreStep helper-exit} 'activation already attempted'
    Require (-not $session.AdditionalProcessScopes) 'Failed launch acquired a new baseline'
}
Check 'Direct launches require actual PID/start time and reject shared process adoption' {
    $run=Session
    Reject {Start-PtOwnedProcess reused.exe} 'reused'
    $creation=Start-PtOwnedProcess fixture.exe
    $identity=Native 21 $creation.ProcessId
    Reject {Register-PtCreatedWindow $identity @{Id='fake'}} 'not a product'
    Register-PtCreatedWindow $identity $creation|Out-Null
    Native 22 $creation.ProcessId|Out-Null
    Reject {Assert-PtWindowRelease $identity} 'unowned sibling'
    $script:windows.Remove(22L)
    Assert-PtWindowRelease $identity
    $script:processes[$creation.ProcessId].StartTime=[datetime]'2026-02-01T00:00:00Z'
    Reject {Assert-PtWindowIdentity $identity} 'identity changed'
}
Check 'Receipt and immutable baseline edits fail before further mutation' {
    $run=Session;$session=Get-PtActiveResourceSession
    $saved=[IO.File]::ReadAllText($session.Path)
    [IO.File]::WriteAllText($session.Path,$saved.Replace('PtResources.v1','invalid'))
    Reject {Start-PtOwnedProcess fixture.exe} 'session changed'
    [IO.File]::WriteAllText($session.Path,$saved)
    [IO.File]::AppendAllText($session.BaselinePath,' ')
    Reject {Register-PtBorrowedWindow (Get-PtWindowIdentity 10)} 'baseline was altered'
}
Check 'Owned sibling discovery is repeatable and registers later windows before cleanup' {
    $run=Session
    $creation=Start-PtOwnedProcess fixture.exe
    Native 21 $creation.ProcessId|Out-Null
    Native 22 $creation.ProcessId|Out-Null
    Register-PtCreatedProcessWindows $creation|Out-Null
    $again=Register-PtCreatedProcessWindows $creation
    Require ($again.Registered -eq 0 -and $again.Existing -eq 2) 'Repeated discovery registered the same HWND twice'
    Native 23 $creation.ProcessId|Out-Null
    Register-PtCreatedProcessWindows $creation|Out-Null
    Require (@((Get-PtActiveResourceSession).Windows).Count -eq 3) 'Later owned sibling was omitted or duplicated'
    Assert-PtWindowRelease (Get-PtWindowIdentity 21)
}
Check 'Sibling discovery preserves mismatched and closed ownership records' {
    $run=Session
    $creation=Start-PtOwnedProcess fixture.exe
    $identity=Native 21 $creation.ProcessId
    Register-PtCreatedWindow $identity $creation|Out-Null
    $session=Get-PtActiveResourceSession
    $session.Windows[0].Creation='another-creation';Save-PtResourceSession $session
    Native 22 $creation.ProcessId|Out-Null
    Reject {Register-PtCreatedProcessWindows $creation} 'different or closed ownership'
    Require ($session.Windows.Count -eq 1) 'Conflicting ownership allowed new registrations'
    $session.Windows[0].Creation=$creation.Id;$session.Windows[0].Closed=$true
    Save-PtResourceSession $session
    Reject {Register-PtCreatedProcessWindows $creation} 'different or closed ownership'
    Require $session.Windows[0].Closed 'A closed HWND record was silently reopened'
}
Check 'Sibling discovery rejects reused process identities and tolerates actual exit' {
    $run=Session
    $creation=Start-PtOwnedProcess fixture.exe
    Native 21 $creation.ProcessId|Out-Null
    $script:processes[$creation.ProcessId].StartTime=[datetime]'2026-02-01T00:00:00Z'
    Reject {Register-PtCreatedProcessWindows $creation} 'Process identity changed'
    Require ((Get-PtActiveResourceSession).Windows.Count -eq 0) 'Reused process acquired window ownership'
    $script:processes.Remove($creation.ProcessId)
    Require (Register-PtCreatedProcessWindows $creation).AlreadyExited 'Exited process was not recognized'
}
Check 'Clipboard owner/writer release is gated, restored guards clear it, resume retains unresolved data' {
    $run=Session;$guard=[pscustomobject]@{Restored=$false}
    Add-PtClipboardObligation $guard 10
    Protect-PtClipboardWriter $guard 25
    Reject {Assert-PtProcessRelease @(25)} 'clipboard obligation'
    Assert-PtProcessRelease @(26)
    $guard.Restored=$true;Assert-PtProcessRelease @(10,25)
    $other=[pscustomobject]@{Restored=$false};Add-PtClipboardObligation $other 26
    $global:PtActiveResourceSession=$null
    Open-PtResourceSession $run|Out-Null
    Reject {Assert-PtProcessRelease @(26)} 'clipboard obligation'
    Assert-PtProcessRelease @(25)
}
Check 'Explicit clipboard disposition releases only its obligation without claiming restoration' {
    $run=Session
    $guard=[pscustomobject]@{Restored=$false;Disposition='Pending';DiscardReason=$null}
    Add-PtClipboardObligation $guard 10
    Protect-PtClipboardWriter $guard 25
    $unrelated=[pscustomobject]@{Restored=$false}
    Add-PtClipboardObligation $unrelated 26
    Reject {Assert-PtProcessRelease @(25)} 'protects PID\(s\) 25'
    Assert-PtProcessRelease @(99)
    $guard.Disposition='DiscardedByPolicy'
    Reject {Assert-PtProcessRelease @(25)} 'clipboard obligation'
    $guard.DiscardReason='Caller authorized discarding only this synthetic original'
    Assert-PtProcessRelease @(10,25)
    Reject {Assert-PtProcessRelease @(26)} 'clipboard obligation'
    Require (-not (Get-PtActiveResourceSession).Obligations[0].Restored) 'Discard was mislabeled as restoration'
    $global:PtActiveResourceSession=$null;$global:PtLiveResourceGuards=@{}
    Open-PtResourceSession $run|Out-Null
    Assert-PtProcessRelease @(25)
    Reject {Assert-PtProcessRelease @(26)} 'clipboard obligation'
}
Check 'Disposable clipboard does not block owned process teardown or independent subsequent runs' {
    $run=Session
    $creation=Start-PtOwnedProcess disposable-fixture.exe
    $guard=[pscustomobject]@{Restored=$false;Policy='Disposable';PolicyReason='Explicit disposable fixture session';Disposition='NotPreserved'}
    Add-PtClipboardObligation $guard 10
    Protect-PtClipboardWriter $guard $creation.ProcessId
    Stop-PtOwnedProcess $creation -RequestExit {param($identity) $script:processes.Remove($identity.processId)}|Out-Null
    $attempt=Start-PtVerificationAttempt $run -Context Cleanup -Name 'Disposable cleanup' -Kind Normal
    try{
        $rows=@(Complete-PtResourceSession $attempt)
        $row=@($rows|Where-Object Resource -Like 'clipboard-*')[0]
        Require ($row.Status -eq 'PASS' -and -not $row.Restored -and $row.Reason -match 'not captured or restored') 'Completion falsely certified restored contents'
    }finally{Stop-PtVerificationAttempt $attempt -Reason 'Policy-aware release, not clipboard restoration'}
    $old=Session
    Add-PtClipboardObligation ([pscustomobject]@{Restored=$false}) 10
    Reject {Assert-PtProcessRelease @(10)} 'clipboard obligation'
    $next=Session
    Assert-PtProcessRelease @(10)
    Require ($old.Id -ne $next.Id -and (Get-PtActiveResourceSession).Obligations.Count -eq 0) 'New independent run inherited a historical global block'
}
Check 'Unresolved launches remain visible at final resource completion' {
    $run=Session
    Reject {Start-PtOwnedProcess failed.exe} 'Synthetic launch'
    $attempt=Start-PtVerificationAttempt -Run $run -Context Cleanup -Name 'Cleanup' -Kind Normal
    try{Reject {Complete-PtResourceSession $attempt} 'unresolved ownership'}
    finally{Stop-PtVerificationAttempt $attempt -Reason 'Expected unresolved launch'}
    Require (@((Get-PtReportState $run).Restoration|Where-Object Verdict -eq 'PASS').Count -eq 0) 'Failed launch certified clean'
}
Check 'Headless launches require declaration, gate cleanup and survive controller resume' {
    $path=[IO.Path]::GetFullPath('headless.exe')
    $steps=@(@{Id='helper-exit';Phase='Quiesce';DependsOn=@();Action={};Verify={$true}})
    $plan=@{Schema='PtRunResources.v1';Resources=@(@{Id='helper';Kind='Process';Ownership='Owned';FilePath=$path;RestoreStep='helper-exit'})}
    Assert-PtRunResourcePlan $plan $steps
    $run=Session $plan
    Reject {Start-PtOwnedProcess other.exe} 'not declared'
    $creation=Start-PtOwnedProcess $path
    $attempt=Start-PtVerificationAttempt $run -Context Cleanup -Name 'Alive helper' -Kind Normal
    try{Reject {Complete-PtResourceSession $attempt} 'unresolved ownership'}
    finally{Stop-PtVerificationAttempt $attempt -Reason 'Owned headless process correctly blocked cleanup'}
    $global:PtActiveResourceSession=$null
    Open-PtResourceSession $run|Out-Null
    $script:exitRequests=0
    $exit={param($identity) $script:exitRequests++;$script:processes.Remove($identity.processId)}
    $receipt=Stop-PtOwnedProcess $creation -RequestExit $exit
    Require ($receipt.Exited -and $script:exitRequests -eq 1) 'Headless shutdown was not observed exactly once'
    $receipt=Stop-PtOwnedProcess $creation -RequestExit $exit
    Require ($receipt.AlreadyExited -and $script:exitRequests -eq 1) 'Exited process received a second shutdown request'
    $attempt=Start-PtVerificationAttempt $run -Context Cleanup -Name 'Exited helper' -Kind Normal
    try{Complete-PtResourceSession $attempt|Out-Null}
    finally{Stop-PtVerificationAttempt $attempt -Reason 'Headless absence observed'}
}
Check 'Headless release rejects changed identities, borrowed siblings and clipboard obligations' {
    $run=Session
    $creation=Start-PtOwnedProcess headless.exe
    $script:exitRequests=0
    $exit={param($identity) $script:exitRequests++;$script:processes.Remove($identity.processId)}
    $guard=[pscustomobject]@{Restored=$false};Add-PtClipboardObligation $guard $creation.ProcessId
    Reject {Stop-PtOwnedProcess $creation -RequestExit $exit} 'clipboard obligation'
    $guard.Restored=$true
    Native 31 $creation.ProcessId|Out-Null
    Reject {Stop-PtOwnedProcess $creation -RequestExit $exit} 'unowned window'
    $script:windows.Remove(31L)
    $original=$script:processes[$creation.ProcessId].StartTime
    $script:processes[$creation.ProcessId].StartTime=$original.AddDays(1)
    Reject {Stop-PtOwnedProcess $creation -RequestExit $exit} 'identity changed'
    Require ($script:exitRequests -eq 0) 'Rejected shutdown invoked its callback'
    $script:processes[$creation.ProcessId].StartTime=$original
    Reject {Stop-PtOwnedProcess $creation -RequestExit {throw 'Shutdown protocol failed'}} 'Shutdown protocol failed'
    Reject {Stop-PtOwnedProcess $creation -RequestExit {} -TimeoutSeconds 0.1} 'Timed out'
    Require ($script:processes.ContainsKey($creation.ProcessId)) 'Failed graceful exit silently terminated the process'
}
Check 'Indirect activation tracks new processes and detects omitted or ambiguous ownership' {
    $path=[IO.Path]::GetFullPath('extension.exe')
    $plan=@{Schema='PtRunResources.v1';Resources=@(@{Id='extension';Kind='Process';Ownership='Owned';FilePath=$path;RestoreStep='exit'})}
    $run=Session $plan
    $creation=Invoke-PtOwnedProcessActivation -FilePath $path -Action {param($exe) Start-Process $exe -PassThru|Out-Null} -ArgumentList @($path)
    Require ($creation.State -eq 'Started' -and $creation.ImagePath -ceq $path) 'Indirect process was not tracked'
    Reject {Invoke-PtOwnedProcessActivation $path -Action {throw 'must not activate twice'}} 'borrowed process'
    Stop-PtOwnedProcess $creation -RequestExit {param($identity) $script:processes.Remove($identity.processId)}|Out-Null
    Start-Process $path -PassThru|Out-Null
    $attempt=Start-PtVerificationAttempt $run -Context Cleanup -Name 'Omitted process' -Kind Normal
    try{Reject {Complete-PtResourceSession $attempt} 'unresolved ownership'}
    finally{Stop-PtVerificationAttempt $attempt -Reason 'Unregistered declared executable remains'}
    $rows=Get-Content (Join-Path $run.Workspace (Get-PtReportState $run).CurrentRestoration[0].Data.Evidence[0].Path) -Raw|ConvertFrom-Json
    Require (@($rows|Where-Object Reason -Like '*without a launch record*').Count -eq 1) 'An omitted headless launch was certified clean'
    $run=Session $plan
    Reject {Invoke-PtOwnedProcessActivation $path -Action {
        param($exe) Start-Process $exe -PassThru|Out-Null;Start-Process $exe -PassThru|Out-Null
    } -ArgumentList @($path)} 'ambiguous process ownership'
    Require ((Get-PtActiveResourceSession).Processes[0].State -eq 'Unresolved') 'Ambiguous activation silently adopted one process'
}
Check 'Pre-existing declared helpers remain borrowed and PID reuse does not preserve their identity' {
    $path=[IO.Path]::GetFullPath('borrowed-helper.exe')
    $plan=@{Schema='PtRunResources.v1';Resources=@(@{Id='helper';Kind='Process';Ownership='Owned';FilePath=$path;RestoreStep='exit'})}
    $run=Session $plan -BaselineHelper $path
    Reject {Invoke-PtOwnedProcessActivation $path -Action {throw 'must not activate'}} 'borrowed process'
    $script:processes[11].StartTime=$script:processes[11].StartTime.AddDays(1)
    $attempt=Start-PtVerificationAttempt $run -Context Cleanup -Name 'Recycled borrowed PID' -Kind Normal
    try{Reject {Complete-PtResourceSession $attempt} 'unresolved ownership'}
    finally{Stop-PtVerificationAttempt $attempt -Reason 'Original helper identity was not retained'}
    $state=Get-PtReportState $run
    $rows=Get-Content (Join-Path $run.Workspace $state.CurrentRestoration[0].Data.Evidence[0].Path) -Raw|ConvertFrom-Json
    Require (@($rows|Where-Object {$_.Resource -eq 'borrowed-process-11' -and $_.Status -eq 'BLOCKED'}).Count -eq 1) 'PID reuse was mistaken for original-process preservation'
}
Check 'Settings restores page, scroll and minimized placement; failed UI cleanup still restores placement' {
    $run=Session
    $script:ui=[pscustomobject]@{PageAutomationId='DashboardNavItem';Expansion=@();Scroll=@(@{Id='scroll';Vertical=42;Horizontal=-1});UnsupportedControls=@()}
    $script:placement=[pscustomobject]@{showCmd=2;Normal=@(10,20,600,800)}
    $script:restoreCount=0
    function Get-PtWindowSnapshot {param($Hwnd) [pscustomobject]@{identity=Get-PtWindowIdentity $Hwnd;placement=$script:placement;visible=$true}}
    function Restore-PtWindowSnapshot {param($Snapshot) $script:restoreCount++;$script:placement=$Snapshot.placement;$Snapshot}
    function Read-PtSettingsUiState {param($Hwnd) $script:ui}
    function Get-PtSettingsCurrentState {param($Hwnd,[switch]$AllowTemporaryRestore) [pscustomobject]@{Native=Get-PtWindowSnapshot $Hwnd;Ui=$script:ui}}
    function Set-PtSettingsUiState {param($Hwnd,$State) if($script:failUi){throw 'Synthetic UI failure'};$script:ui=$State}
    function Assert-PtForegroundOrAbort {param($Hwnd)}
    function Show-PtSettingsForObservation {param($Hwnd)}
    $snapshot=Get-PtSettingsUiSnapshot 10 $run.Workspace
    $script:ui=[pscustomobject]@{PageAutomationId='FixtureNavItem';Expansion=@();Scroll=@();UnsupportedControls=@()}
    $script:placement=[pscustomobject]@{showCmd=1;Normal=@(20,30,700,900)}
    $actual=Restore-PtSettingsUiSnapshot $snapshot
    Require ($actual.Restored -and $script:ui.PageAutomationId -eq 'DashboardNavItem' -and $script:placement.showCmd -eq 2) 'Settings state was not restored'
    Require ((Get-PtActiveResourceSession).Settings[0].Restored) 'Settings obligation not completed'
    $script:ui=[pscustomobject]@{PageAutomationId='FixtureNavItem';Expansion=@();Scroll=@();UnsupportedControls=@()}
    $script:failUi=$true
    Reject {Restore-PtSettingsUiSnapshot $snapshot} 'Synthetic UI failure'
    Require ($script:restoreCount -eq 4) 'UI failure skipped placement restoration'
    $script:failUi=$false
    $attempt=Start-PtVerificationAttempt -Run $run -Context Cleanup -Name 'Late Settings mutation' -Kind Normal
    try{Reject {Complete-PtResourceSession $attempt} 'unresolved ownership'}
    finally{Stop-PtVerificationAttempt $attempt -Reason 'Expected current-state mismatch despite prior receipt'}
    [IO.File]::AppendAllText($snapshot.Path,' ')
    Reject {Restore-PtSettingsUiSnapshot $snapshot} 'original snapshot changed'
    Require ($script:restoreCount -eq 4) 'Changed baseline was replayed'
}
Check 'Cleanup enforces order, requires Boolean comparison and continues independent steps after failure' {
    $run=Session;$script:ran=[Collections.Generic.List[string]]::new()
    $attempt=Start-PtVerificationAttempt -Run $run -Context Cleanup -Name 'Plan' -Kind Normal
    $steps=@(
        @{Id='clipboard';Phase='Clipboard';DependsOn=@();Action={throw 'Synthetic clipboard failure'};Verify={$true}},
        @{Id='writer';Phase='Quiesce';DependsOn=@('clipboard');Action={$script:ran.Add('writer')};Verify={$true}},
        @{Id='independent';Phase='Files';DependsOn=@();Action={$script:ran.Add('files')};Verify={$true}},
        @{Id='false-success';Phase='Verify';DependsOn=@();Action={};Verify={'true'}}
    )
    try{
        Reject {Assert-PtCleanupPlan @(@{Id='missing';Phase='Files';Action={};Verify={$true}})} 'explicit DependsOn'
        Reject {Assert-PtCleanupPlan @(@{Id='null';Phase='Files';DependsOn=$null;Action={};Verify={$true}})} 'explicit DependsOn'
        Reject {Invoke-PtCleanupPlan $attempt $steps} 'Cleanup incomplete'
        Require (($script:ran -join ',') -ceq 'files') 'Dependent action ran or independent action skipped'
        Reject {Invoke-PtCleanupPlan $attempt @($steps[2],$steps[0])} 'safe order'
    }finally{Stop-PtVerificationAttempt $attempt -Reason 'Expected injected failures'}
}
Check 'Restartable Settings restores onto an authorized replacement without altering the baseline' {
    $run=Session
    $script:ui=[pscustomobject]@{PageAutomationId='DashboardNavItem';Expansion=@();Scroll=@();UnsupportedControls=@()}
    $script:placement=[pscustomobject]@{showCmd=1;Normal=@(10,20,600,800)}
    $script:processes[10]|Add-Member NoteProperty Path 'C:\fixture\PowerToys.Settings.exe'
    function Get-PtWindowSnapshot {param($Hwnd) [pscustomobject]@{identity=Get-PtWindowIdentity $Hwnd;placement=$script:placement;visible=$true}}
    function Restore-PtWindowSnapshot {param($Snapshot) $script:placement=$Snapshot.placement;$Snapshot}
    function Read-PtSettingsUiState {param($Hwnd) $script:ui}
    function Get-PtSettingsCurrentState {param($Hwnd,[switch]$AllowTemporaryRestore) [pscustomobject]@{Native=Get-PtWindowSnapshot $Hwnd;Ui=$script:ui}}
    function Set-PtSettingsUiState {param($Hwnd,$State) $script:ui=$State}
    function Show-PtSettingsForObservation {param($Hwnd)}
    function Get-PtLifecycleRunner {[pscustomobject]@{processId=31;processStartTicks=300L;sessionId=1;path='C:\fixture\PowerToys.exe'}}
    $snapshot=Get-PtSettingsUiSnapshot 10 $run.Workspace -AllowRunnerRestart
    $original=[IO.File]::ReadAllText($snapshot.Path)
    $script:processes[30]=[pscustomobject]@{Id=30;StartTime=[datetime]'2026-01-01T00:00:00Z';Path='C:\fixture\PowerToys.Settings.exe'}
    $replacement=Native 30 30
    Reject {Restore-PtSettingsUiSnapshot $snapshot -ReplacementIdentity $replacement} 'recorded Restart-PtRunner'
    $session=Get-PtActiveResourceSession
    $session.Settings[0].RestartAuthorization=[pscustomobject]@{
        Runner=[pscustomobject]@{processId=29;processStartTicks=200L;sessionId=1;path='C:\fixture\PowerToys.exe'}
        StartedTicks=([datetime]'2025-12-31T00:00:00Z').Ticks
    }
    Save-PtResourceSession $session
    $script:processes[30].Path='C:\foreign\PowerToys.Settings.exe'
    Reject {Restore-PtSettingsUiSnapshot $snapshot -ReplacementIdentity $replacement} 'replacement path/session'
    $script:processes[30].Path='C:\fixture\PowerToys.Settings.exe'
    $script:windows.Remove(10L);$script:processes.Remove(10)
    $script:ui=[pscustomobject]@{PageAutomationId='GeneralNavItem';Expansion=@();Scroll=@();UnsupportedControls=@()}
    $restored=Restore-PtSettingsUiSnapshot $snapshot -ReplacementIdentity $replacement
    Require ($restored.Restored -and $restored.Identity.hwnd -eq 30 -and $script:ui.PageAutomationId -ceq 'DashboardNavItem') 'Logical state did not follow authorized replacement'
    Require ([IO.File]::ReadAllText($snapshot.Path) -ceq $original -and $snapshot.Identity.hwnd -eq 10) 'Original baseline identity was overwritten'
    $session.Settings[0].RestartAuthorization=[pscustomobject]@{Runner=Get-PtLifecycleRunner;StartedTicks=[datetime]::UtcNow.Ticks}
    Save-PtResourceSession $session
    Restore-PtSettingsUiSnapshot $snapshot|Out-Null
    $other=Native 31 30
    Reject {Restore-PtSettingsUiSnapshot $snapshot -ReplacementIdentity $other} 'authorized Runner has not been replaced'
    $script:windows.Remove(31L)
    $attempt=Start-PtVerificationAttempt $run -Context Cleanup -Name 'Restarted Settings logical restoration' -Kind Normal
    try{Complete-PtResourceSession $attempt|Out-Null}
    finally{Stop-PtVerificationAttempt $attempt -Reason 'Actual replacement and original logical state compared'}
    $session.Settings[0].ReplacementIdentity.processStartTicks++
    Save-PtResourceSession $session
    Reject {Restore-PtSettingsUiSnapshot $snapshot} 'identity changed'
}
$global:PtActiveResourceSession=$null;$global:PtLiveResourceGuards=@{}
Check 'Originally restartable companions track replacements without acquiring termination ownership' {
    $path='C:\fixture\PowerToys.QuickAccess.exe'
    $plan=@{Schema='PtRunResources.v1';Resources=@(
        @{Id='quick-access';Kind='Window';Ownership='Borrowed';Hwnd=10L;FilePath=$path
            AllowRunnerRestart=$true;RestoreStep='quick-access-state'})}
    Assert-PtRunResourcePlan $plan @(@{Id='quick-access-state';Phase='Windows';DependsOn=@();Action={};Verify={$true}})
    $run=Session $plan
    $script:processes[10]|Add-Member NoteProperty Path $path
    $original=Get-PtWindowIdentity 10
    $record=Register-PtBorrowedWindow $original
    $script:processes[30]=[pscustomobject]@{Id=30;StartTime=[datetime]'2026-01-01T00:00:00Z';Path=$path}
    $replacement=Native 30 30
    function Get-PtLifecycleRunner {[pscustomobject]@{processId=31;processStartTicks=300L;sessionId=1;path='C:\fixture\PowerToys.exe'}}
    Reject {Register-PtRestartedWindow $original $replacement} 'recorded Runner restart'
    $record.RestartAuthorization=[pscustomobject]@{
        Runner=[pscustomobject]@{processId=29;processStartTicks=200L;sessionId=1;path='C:\fixture\PowerToys.exe'}
        StartedTicks=([datetime]'2025-12-31T00:00:00Z').Ticks
    }
    Save-PtResourceSession (Get-PtActiveResourceSession)
    $script:processes[30].Path='C:\other\PowerToys.QuickAccess.exe'
    Reject {Register-PtRestartedWindow $original $replacement} 'replacement path/session'
    $script:processes[30].Path=$path
    $script:windows.Remove(10L);$script:processes.Remove(10)
    Register-PtRestartedWindow $original $replacement|Out-Null
    Require ($record.Identity.hwnd -eq 10 -and $record.ReplacementIdentity.hwnd -eq 30 -and $record.Ownership -ceq 'Borrowed') 'Original identity or borrowed ownership was rewritten'
    Reject {Assert-PtWindowRelease $replacement} 'no explicit owned'
    $record.RestartAuthorization=[pscustomobject]@{Runner=Get-PtLifecycleRunner;StartedTicks=[datetime]::UtcNow.Ticks}
    Save-PtResourceSession (Get-PtActiveResourceSession)
    Register-PtRestartedWindow $original $replacement|Out-Null
    $other=Native 31 30
    Reject {Register-PtRestartedWindow $original $other} 'authorized Runner has not been replaced'
    $script:windows.Remove(31L)
    $attempt=Start-PtVerificationAttempt $run -Context Cleanup -Name 'Companion replacement identity check' -Kind Normal
    try{Complete-PtResourceSession $attempt|Out-Null}
    finally{Stop-PtVerificationAttempt $attempt -Reason 'Only authorized identity replacement checked; logical UI belongs to the declared cleanup step'}
}
$global:PtActiveResourceSession=$null;$global:PtLiveResourceGuards=@{}
"PASS: $($results.Count) session contract groups; no real desktop/clipboard mutation. $Workspace"
