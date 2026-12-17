#requires -Version 7.2
param([string]$Workspace=(Join-Path $env:TEMP "pt-resources-$([guid]::NewGuid().ToString('N'))"))
$ErrorActionPreference='Stop'
$skill=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
foreach($helper in 'pt-verification-report','pt-session-safety','pt-session-safety','pt-clipboard'){
    . "$skill\scripts\$helper.ps1"
}
[IO.Directory]::CreateDirectory($Workspace)|Out-Null
$results=[Collections.Generic.List[object]]::new()
function Require([bool]$Value,[string]$Message){if(-not $Value){throw $Message}}
function Reject([scriptblock]$Body,[string]$Pattern){
    try{& $Body|Out-Null}catch{if($_.Exception.Message -notmatch $Pattern){throw};return}
    throw "Expected failure: $Pattern"
}
function Check([string]$Name,[scriptblock]$Body){
    try{& $Body|Out-Null;$results.Add(@{Name=$Name;Status='PASS'})}
    catch{$results.Add(@{Name=$Name;Status='FAIL';Error=$_.Exception.Message});throw}
    finally{$results|ConvertTo-Json -Depth 8|Set-Content "$Workspace\results.json"}
}
$steps=@(@{Id='files';Phase='Files';DependsOn=@();Action={};Verify={$true}},
    @{Id='windows';Phase='Windows';DependsOn=@('files');Action={};Verify={$true}})
$plan=@{Schema='PtRunResources.v1';Resources=@(
    @{Id='settings';Kind='Settings';Hwnd=42L},
    @{Id='module-file';Kind='File';RestoreStep='files'},
    @{Id='fixture';Kind='Window';Ownership='Owned';RestoreStep='windows'})}
Check 'Explicit used resources wire to Settings and local cleanup without requiring clipboard' {
    Assert-PtRunResourcePlan $plan $steps
    Require (@($plan.Resources|Where-Object Kind -EQ Clipboard).Count -eq 0) 'Non-clipboard scope gained clipboard dependency'
}
Check 'Missing Settings target and cleanup comparisons fail before driving' {
    Reject {Assert-PtRunResourcePlan $plan $steps -SettingsHwnd 43} 'SettingsHwnd'
    Reject {Assert-PtRunResourcePlan $plan @($steps[1])} 'dependency'
    $copy=ConvertFrom-PtReportJson (ConvertTo-Json $plan -Depth 10)
    $copy.Resources[1].RestoreStep='missing'
    Reject {Assert-PtRunResourcePlan $copy $steps} 'no matching cleanup'
    $copy.Resources[0].Hwnd=0
    Reject {Assert-PtRunResourcePlan $copy $steps} 'unique, positive'
}
Check 'Settings restart permission must be an explicit Boolean resource field' {
    $copy=ConvertFrom-PtReportJson (ConvertTo-Json $plan -Depth 10)
    $copy.Resources[0]|Add-Member NoteProperty AllowRunnerRestart 'yes'
    Reject {Assert-PtRunResourcePlan $copy $steps} 'AllowRunnerRestart must be Boolean'
    $copy.Resources[0].AllowRunnerRestart=$true
    Assert-PtRunResourcePlan $copy $steps
}
Check 'Non-activating Settings is explicit and cannot also allow restart' {
    $copy=ConvertFrom-PtReportJson (ConvertTo-Json $plan -Depth 10)
    $copy.Resources[0]|Add-Member NoteProperty NoActivate 'true'
    Reject {Assert-PtRunResourcePlan $copy $steps} 'NoActivate must be Boolean'
    $copy.Resources[0].NoActivate=$true
    Assert-PtRunResourcePlan $copy $steps
    $copy.Resources[0]|Add-Member NoteProperty AllowRunnerRestart $true
    Reject {Assert-PtRunResourcePlan $copy $steps} 'cannot permit Runner restart'
}
Check 'Borrowed windows cannot omit ownership and duplicate resources remain invalid' {
    $copy=ConvertFrom-PtReportJson (ConvertTo-Json $plan -Depth 10)
    $copy.Resources[2].Ownership=$null
    Reject {Assert-PtRunResourcePlan $copy $steps} 'Borrowed or Owned'
    $copy.Resources[2].Ownership='Borrowed'
    Assert-PtRunResourcePlan $copy $steps
    $copy.Resources[2].Id=$copy.Resources[1].Id
    Reject {Assert-PtRunResourcePlan $copy $steps} 'unique IDs'
}
Check 'Companion restart opt-in requires a borrowed HWND and exact executable scope' {
    $resource=@{Id='companion';Kind='Window';Ownership='Owned';Hwnd=90L
        FilePath='C:\fixture\PowerToys.QuickAccess.exe';AllowRunnerRestart=$true;RestoreStep='windows'}
    $restartPlan=@{Schema='PtRunResources.v1';Resources=@($resource)}
    Reject {Assert-PtRunResourcePlan $restartPlan $steps} 'Restartable borrowed windows'
    $resource.Ownership='Borrowed';$resource.FilePath='relative.exe'
    Reject {Assert-PtRunResourcePlan $restartPlan $steps} 'exact HWND'
    $resource.FilePath='C:\fixture\PowerToys.QuickAccess.exe'
    Assert-PtRunResourcePlan $restartPlan $steps
    $resource.AllowRunnerRestart='yes'
    Reject {Assert-PtRunResourcePlan $restartPlan $steps} 'must be Boolean'
}
Check 'Aligned module entry paths reject absent wiring before creating a run' {
    foreach($module in 'Color Picker','Workspaces','Shortcut Guide','Environment Variables','Quick Accent'){
        $target=Join-Path $Workspace $module.Replace(' ','')
        Reject {& "$skill\templates\verification-run.ps1" -Skill $skill -Workspace $target -Module $module `
            -Bits 'Synthetic wiring rejection; no product execution' -Items @(@{Id='unused'}) `
            -Inputs @(@{Name='test.ps1';Role='Checklist';Path=$PSCommandPath}) -Preflight {throw 'must not run'} `
            -Cases {throw 'must not run'} -Cleanup {} -NoFriction} 'require ResourcePlan'
        Require (-not (Test-Path $target)) 'Missing wiring reached run creation'
    }
    Check 'Every supplied checklist rejects run-local regrouping before creating a run' {
        foreach($module in 'Advanced Paste','Color Picker','Crop And Lock','Environment Variables',
            'File Locksmith','Image Resizer','New+','Peek','PowerRename','PowerToys Settings',
            'Shortcut Guide','Workspaces','ZoomIt','Quick Accent','Keyboard Manager'){
            $target=Join-Path $Workspace ('inventory-'+$module.Replace(' ',''))
            Reject {& "$skill\templates\verification-run.ps1" -Skill $skill -Workspace $target -Module $module `
                -Bits 'Synthetic inventory rejection; no product execution' -Items @(@{Id='regrouped'}) `
                -Inputs @(@{Name='test.ps1';Role='Checklist';Path=$PSCommandPath}) -Preflight {throw 'must not run'} `
                -Cases {throw 'must not run'} -ResourcePlan $plan -CleanupPlan $steps -NoFriction} 'frozen module inventory'
            Require (-not (Test-Path $target)) 'Regrouped inventory reached run creation'
        }
    }
    Check 'Additional inventories do not silently require the aligned resource adapter' {
        foreach($module in 'Advanced Paste','Crop And Lock','File Locksmith','Image Resizer',
            'NewPlus','Peek','PowerRename','Settings','ZoomIt','KeyboardManager'){
            $target=Join-Path $Workspace ('legacy-wiring-'+$module.Replace(' ',''))
            Reject {& "$skill\templates\verification-run.ps1" -Skill $skill -Workspace $target -Module $module `
                -Bits 'Synthetic legacy wiring boundary' -Items @(@{Id='regrouped'}) `
                -Inputs @(@{Name='test.ps1';Role='Checklist';Path=$PSCommandPath}) -Preflight {throw 'must not run'} `
                -Cases {throw 'must not run'} -Cleanup {} -NoFriction} 'frozen module inventory'
            Require (-not (Test-Path $target)) 'Boundary probe reached run creation'
        }
    }
}
Check 'A file resource needs only its local cleanup and explicit verifier' {
    $local=@{Schema='PtRunResources.v1';Resources=@(@{Id='local';Kind='File';RestoreStep='files'})}
    Assert-PtRunResourcePlan $local $steps
    Reject {Assert-PtRunResourcePlan $local @(@{Id='files';Phase='Files';DependsOn=@();Action={}})} 'Action/Verify'
}
Check 'Declared clipboard resources must use the clipboard phase' {
    $clipboard=@{Schema='PtRunResources.v1';Resources=@(@{Id='clipboard';Kind='Clipboard';RestoreStep='files'})}
    Reject {Assert-PtRunResourcePlan $clipboard $steps} 'Clipboard-phase'
}
Check 'Disposable clipboard policy requires a reason and is frozen before access' {
    $cleanup=@(@{Id='clipboard';Phase='Clipboard';DependsOn=@();Action={};Verify={$true}})
    $resource=@{Id='clipboard';Kind='Clipboard';RestoreStep='clipboard';Policy='Disposable'}
    $clipboard=@{Schema='PtRunResources.v1';Resources=@($resource)}
    Reject {Assert-PtRunResourcePlan $clipboard $cleanup} 'policy reason'
    $resource.Reason='Caller explicitly declared this test clipboard disposable'
    Assert-PtRunResourcePlan $clipboard $cleanup
    $resource.Policy='IgnoreAllCleanup'
    Reject {Assert-PtRunResourcePlan $clipboard $cleanup} 'policy must be'
    $resource.Policy='Preserve'
    Assert-PtRunResourcePlan $clipboard $cleanup
    $clipboard.Resources+=@(@{Id='second';Kind='Clipboard';RestoreStep='clipboard'})
    Reject {Assert-PtRunResourcePlan $clipboard $cleanup} 'exactly one clipboard policy'
}
Check 'A no-clipboard resource session blocks capture before starting a keeper' {
    function Get-PtNativeWindow {}
    $run=New-PtVerificationRun -Workspace "$Workspace\no-clipboard" -Module 'Wiring fixture' `
        -Bits 'Offline declaration only' -Scenario InfrastructureAcceptance `
        -Items @(@{Id='I1';Description='Resource contract';Admin='NO';Clarity='CLEAR';UserVisible=$false;Assertions=@(@{Id='a';Description='No clipboard'})}) `
        -Inputs @(Get-PtVerificationInputs -Skill $skill -Inputs @(@{Name='test.ps1';Role='Checklist';Path=$PSCommandPath}))
    $session=New-PtResourceSession $run
    $session.ResourcePlan=$plan;Save-PtResourceSession $session
    Reject {New-PtClipboardSession $run.Workspace} 'not declared'
    Require (@(Get-ChildItem $run.Workspace -Filter 'clipboard-session-*').Count -eq 0) 'A keeper started for undeclared clipboard use'
    $global:PtActiveResourceSession=$null;$global:PtLiveResourceGuards=@{}
}
Check 'A preserve resource plan cannot be silently changed to disposable at capture' {
    function Get-PtNativeWindow {}
    $run=New-PtVerificationRun -Workspace "$Workspace\preserve-policy" -Module 'Wiring fixture' `
        -Bits 'Offline declaration only' -Scenario InfrastructureAcceptance `
        -Items @(@{Id='I1';Description='Resource contract';Admin='NO';Clarity='CLEAR';UserVisible=$false;Assertions=@(@{Id='a';Description='Frozen clipboard policy'})}) `
        -Inputs @(Get-PtVerificationInputs -Skill $skill -Inputs @(@{Name='test.ps1';Role='Checklist';Path=$PSCommandPath}))
    New-PtResourceSession $run -ResourcePlan @{Schema='PtRunResources.v1';Resources=@(
        @{Id='clipboard';Kind='Clipboard';Policy='Preserve';RestoreStep='clipboard'})}|Out-Null
    try{
        Reject {New-PtClipboardSession $run.Workspace -Policy Disposable -Reason 'Unapproved override'} 'differs from the original resource plan'
        Require (@(Get-ChildItem $run.Workspace -Filter 'clipboard-session-*').Count -eq 0) 'Policy rejection accessed clipboard'
    }finally{$global:PtActiveResourceSession=$null;$global:PtLiveResourceGuards=@{}}
}
"PASS: $($results.Count) resource wiring groups; no Settings or clipboard access. $Workspace"
