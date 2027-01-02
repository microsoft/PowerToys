#requires -Version 7.2
<#
.SYNOPSIS
Thin one-run lifecycle. Supply module observations/review and explicit restoration callbacks.
.NOTES
Callbacks receive the run (Cases) or active attempt (Preflight/Cleanup). This is not a scheduler.
Preflight is read-only and runs before automatic Settings baseline preparation. Cases run after it.
No UI, retries, restarts, fixtures or verdicts are invented by this template.
Report receives a reporting-only Diagnostic attempt after cleanup and before sealing.
Its optionality preserves legacy callers; new skill-guided runs supply the required statistics.
#>
param(
    [Parameter(Mandatory)][string]$Skill,
    [Parameter(Mandatory)][string]$Workspace,
    [Parameter(Mandatory)][string]$Module,
    [Parameter(Mandatory)][string]$Bits,
    [ValidateSet('A','B','InfrastructureAcceptance')][string]$Scenario = 'A',
    [Parameter(Mandatory)][object[]]$Items,
    [Parameter(Mandatory)][object[]]$Inputs,
    [object[]]$VideoPlan,
    [Parameter(Mandatory)][scriptblock]$Preflight,
    [Parameter(Mandatory)][scriptblock]$Cases,
    [scriptblock]$Report,
    [scriptblock]$Cleanup,
    [object[]]$CleanupPlan,
    $ResourcePlan,
    [long[]]$SettingsHwnd=@(),
    [object[]]$Retrospective,
    [switch]$NoFriction,
    [switch]$Resume,
    $ResumeRun
)
$ErrorActionPreference = 'Stop'
if($ResumeRun -and -not $Resume){throw 'ResumeRun requires Resume.'}
if($PSBoundParameters.ContainsKey('VideoPlan') -and $Scenario -ne 'B'){throw 'VideoPlan applies only to Scenario B.'}
if (($NoFriction -and $Retrospective.Count) -or (-not $NoFriction -and -not $Retrospective.Count)) {
    throw 'Supply actual retrospective rows or an explicit NoFriction choice.'
}
if([bool]$Cleanup -eq [bool]$CleanupPlan){throw 'Supply exactly one CleanupPlan or legacy Cleanup callback.'}
Get-ChildItem "$Skill\scripts" -Filter '*.ps1' |
    Where-Object Name -ne 'pt-session-diagnose.ps1' | ForEach-Object { . $_.FullName }
$inventoryKey=switch($Module.Replace(' ','').ToLowerInvariant()){
    'awake'{'awake'}
    'alwaysontop'{'always-on-top'} 'aot'{'always-on-top'}
    'advancedpaste'{'advanced-paste'} 'cropandlock'{'crop-and-lock'}
    'fileexploreradd-ons'{'file-explorer-addons'} 'fileexploreraddons'{'file-explorer-addons'} 'file-explorer-addons'{'file-explorer-addons'} 'powerpreview'{'file-explorer-addons'} 'fileexplorer'{'file-explorer-addons'}
    'filelocksmith'{'file-locksmith'} 'imageresizer'{'image-resizer'}
    'new+'{'new-plus'} 'newplus'{'new-plus'} 'peek'{'peek'} 'powerrename'{'power-rename'}
    'settings'{'settings'} 'powertoyssettings'{'settings'} 'zoomit'{'zoomit'}
    'colorpicker'{'color-picker'} 'workspaces'{'workspaces'} 'shortcutguide'{'shortcut-guide'}
    'environmentvariables'{'environment-variables'} 'quickaccent'{'quick-accent'}
    'keyboardmanager'{'keyboard-manager'} 'powerdisplay'{'power-display'}
    'light-switch'{'light-switch'} 'lightswitch'{'light-switch'}
    'fancyzones'{'fancyzones'} 'fz'{'fancyzones'}
    'textextractor'{'text-extractor'} 'powerocr'{'text-extractor'}
    'registrypreview'{'registry-preview'}
    'screenruler'{'screen-ruler'} 'measuretool'{'screen-ruler'}
    'hosts'{'hosts-file-editor'} 'hostsfileeditor'{'hosts-file-editor'}
    'commandpalette'{'command-palette'} 'cmdpal'{'command-palette'}
    'mouse-utils'{'mouse-utils'} 'mouseutils'{'mouse-utils'} 'mouseutilities'{'mouse-utils'}
    'mouse-without-borders'{'mouse-without-borders'} 'mousewithoutborders'{'mouse-without-borders'} 'mwb'{'mouse-without-borders'}
    'window-hopper'{'window-hopper'} 'windowhopper'{'window-hopper'} 'altwindowcycle'{'window-hopper'}
}
$profileKey=if($inventoryKey -in 'color-picker','command-palette','file-explorer-addons','light-switch','mouse-utils','mouse-without-borders','window-hopper','workspaces','shortcut-guide','environment-variables','quick-accent'){$inventoryKey}
if($Scenario -eq 'A' -and $profileKey -and (-not $ResourcePlan -or $Cleanup)){
    throw 'Aligned module runs require ResourcePlan and CleanupPlan; legacy Cleanup cannot substitute for resource wiring.'
}
if($ResourcePlan){
    if($Cleanup){throw 'ResourcePlan requires CleanupPlan, not the legacy Cleanup callback.'}
    Assert-PtRunResourcePlan -Plan $ResourcePlan -CleanupPlan $CleanupPlan -SettingsHwnd $SettingsHwnd
    $ResourcePlan=ConvertFrom-PtReportJson (ConvertTo-Json $ResourcePlan -Depth 20)
    $SettingsHwnd=@($ResourcePlan.Resources|Where-Object Kind -EQ 'Settings'|ForEach-Object Hwnd)
}
elseif($CleanupPlan){Assert-PtCleanupPlan $CleanupPlan}
if($Scenario -eq 'A' -and $inventoryKey){
    $checklistPath="$Skill\references\release-checklist\$inventoryKey.md"
    $inventory=Import-PtAssertionInventory -ChecklistPath $checklistPath
    if((ConvertTo-Json -InputObject $Items -Depth 30 -Compress) -cne
        (ConvertTo-Json -InputObject $inventory.Items -Depth 30 -Compress)){
        throw 'Use the frozen module inventory Items; run-local child regrouping is not accepted.'
    }
    $source=@{Path=$checklistPath;Name="$inventoryKey-checklist.md";Role='Checklist'}
    if(-not @($Inputs|Where-Object {[IO.Path]::GetFullPath($_.Path) -ieq [IO.Path]::GetFullPath($source.Path)}).Count){$Inputs+=@($source)}
}
if ($Resume) {
    if($ResumeRun){
        if($ResumeRun.Workspace -ine [IO.Path]::GetFullPath($Workspace).TrimEnd('\')){
            throw 'ResumeRun must belong to this workspace.'
        }
        $run=$ResumeRun
    }else{$run = Open-PtVerificationRun -Workspace $Workspace}
    Assert-PtReportOpen $run
    $state = Get-PtReportState $run
    if (@($state.Attempts | Where-Object { -not $_.Complete }).Count -or @($state.Steps | Where-Object Status -eq 'INCOMPLETE').Count) {
        throw 'Resume requires stopped attempts; interrupted gestures require explicit recovery, not automatic continuation.'
    }
    $metadata = ConvertFrom-PtReportJson ([IO.File]::ReadAllText((Join-Path $run.Workspace 'run.json')))
    if($PSBoundParameters.ContainsKey('VideoPlan')){
        if(-not $metadata.PSObject.Properties['VideoPolicy'] -or $metadata.VideoPolicy.Version -ne 1 -or
            (ConvertTo-Json -InputObject @(ConvertTo-PtReportVideoPlan $Items $VideoPlan) -Depth 20 -Compress) -cne
            (ConvertTo-Json -InputObject @($metadata.VideoPolicy.Flows) -Depth 20 -Compress)){
            throw 'Resume requires the original video plan; legacy runs cannot be retrofitted.'
        }
    }
    $planPath=Join-Path $run.Workspace 'run-resource-plan.json'
    if(Test-Path -LiteralPath $planPath){
        $originalPlan=ConvertFrom-PtReportJson ([IO.File]::ReadAllText($planPath))
        if((ConvertTo-Json $originalPlan -Depth 20 -Compress) -cne (ConvertTo-Json $ResourcePlan -Depth 20 -Compress)){
            throw 'Resume requires the original resource plan; do not weaken or replace its scope.'
        }
    }elseif($ResourcePlan){throw 'Resume cannot add a missing original resource plan after mutations.'}
    if ($metadata.Module -cne $Module -or $metadata.Bits -cne $Bits -or $metadata.Scenario -cne $Scenario -or
        (ConvertTo-Json -InputObject $metadata.Items -Depth 30 -Compress) -cne (ConvertTo-Json -InputObject $Items -Depth 30 -Compress)) {
        throw 'Resume requires the same module, bits, scenario and complete inventory; use recorded inputs.'
    }
    $currentInputs = @(Get-PtVerificationInputs -Skill $Skill -Inputs $Inputs)
    $recordedByName = @{}
    foreach ($entry in @($metadata.Inputs)) { $recordedByName[$entry.Name.ToLowerInvariant()] = $entry }
    if ($currentInputs.Count -ne $recordedByName.Count) {
        throw 'Resume inputs differ in count from frozen run metadata; do not mix changed inputs with an existing run.'
    }
    foreach ($inputFile in $currentInputs) {
        $key = $inputFile.Name.ToLowerInvariant()
        if (-not $recordedByName.ContainsKey($key)) {
            throw "Resume input '$($inputFile.Name)' was not in the frozen run metadata."
        }
        $recorded = $recordedByName[$key]
        if ($recorded.Role -cne $inputFile.Role) {
            throw "Resume input '$($inputFile.Name)' changed role from '$($recorded.Role)' to '$($inputFile.Role)'."
        }
        Assert-PtReportNoLink $inputFile.Path
        if (-not [IO.File]::Exists($inputFile.Path)) {
            throw "Resume input file is missing: $($inputFile.Path)"
        }
        $currentHash = Get-PtReportHash ([IO.File]::ReadAllBytes($inputFile.Path))
        if ($currentHash -cne $recorded.File.Sha256) {
            throw "Resume input '$($inputFile.Name)' content hash differs from the frozen run metadata; start a new run for modified code/inputs."
        }
    }
} else {
    $recordedInputs = @(Get-PtVerificationInputs -Skill $Skill -Inputs $Inputs)
    $videoArguments=@{}
    if($PSBoundParameters.ContainsKey('VideoPlan')){$videoArguments.VideoPlan=$VideoPlan}
    $run = New-PtVerificationRun -Workspace $Workspace -Module $Module -Bits $Bits -Scenario $Scenario -Items $Items -Inputs $recordedInputs @videoArguments
    if($ResourcePlan){Write-PtReportText (Join-Path $run.Workspace 'run-resource-plan.json') (ConvertTo-Json $ResourcePlan -Depth 20)}
}
$rootError = $null
$sessionOpened=$false
$scopeState=[pscustomobject]@{Settings=@();Desktop=$null}
try {
    if($Resume){Open-PtResourceSession -Run $run|Out-Null}
    else{New-PtResourceSession -Run $run -ResourcePlan $ResourcePlan|Out-Null}
    $sessionOpened=$true
    $resources=Get-PtActiveResourceSession
    if($ResourcePlan){
        if($Resume){
            $sessionPlan = $resources.ResourcePlan
            if(-not $sessionPlan -or -not $sessionPlan.PSObject.Properties['Resources']){
                throw 'Resource-session plan is missing from the resumed session.'
            }
            $baseCount = @($ResourcePlan.Resources).Count
            $sessionResources = @($sessionPlan.Resources)
            $extraScopes = if($resources.PSObject.Properties['AdditionalProcessScopes']){@($resources.AdditionalProcessScopes)}else{@()}
            if($sessionResources.Count -ne ($baseCount + $extraScopes.Count)){
                throw 'Resource-session plan differs from the original run plan and recorded process-scope extensions.'
            }
            $baseClone = ConvertFrom-PtReportJson (ConvertTo-Json $sessionPlan -Depth 20)
            $baseClone.Resources = @($sessionResources | Select-Object -First $baseCount)
            if((ConvertTo-Json $baseClone -Depth 20 -Compress) -cne (ConvertTo-Json $ResourcePlan -Depth 20 -Compress)){
                throw 'Resource-session base plan differs from the original run plan.'
            }
            $cleanupIds = @($CleanupPlan | ForEach-Object Id)
            $workspacePrefix = ([IO.Path]::GetFullPath($run.Workspace).TrimEnd('\') + '\')
            for($i = 0; $i -lt $extraScopes.Count; $i++){
                $scope = $extraScopes[$i]
                $entry = $sessionResources[$baseCount + $i]
                if(-not $scope.Path -or -not [IO.File]::Exists($scope.Path) -or
                    -not ([IO.Path]::GetFullPath($scope.Path).StartsWith($workspacePrefix, [StringComparison]::OrdinalIgnoreCase))){
                    throw "Additional process-scope receipt is missing or outside workspace: $($scope.ResourceId)"
                }
                if((Get-PtReportHash ([IO.File]::ReadAllBytes($scope.Path))) -cne $scope.Hash){
                    throw "Additional process-scope receipt hash mismatch: $($scope.ResourceId)"
                }
                $receipt = ConvertFrom-PtReportJson ([IO.File]::ReadAllText($scope.Path))
                if($receipt.Schema -cne 'PtProcessScope.v1' -or $receipt.RunId -cne $run.Id -or
                    $receipt.ResourceId -cne $scope.ResourceId -or $receipt.FilePath -ine $scope.FilePath -or
                    $entry.Id -cne $scope.ResourceId -or $entry.Kind -cne 'Process' -or $entry.Ownership -cne 'Owned' -or
                    $entry.FilePath -ine $scope.FilePath -or $entry.RestoreStep -cnotin $cleanupIds){
                    throw "Additional process-scope extension failed validation: $($scope.ResourceId)"
                }
            }
        } else {
            $resources.ResourcePlan=$ResourcePlan;Save-PtResourceSession $resources
        }
    }
    Invoke-PtVerificationCase -Run $run -Context Preflight -Name 'Preflight' `
        -Command 'Check actual prerequisites without changing product or desktop state' -Action $Preflight | Out-Null
    if($SettingsHwnd.Count){
        $needsDesktop=$false
        foreach($hwndValue in $SettingsHwnd){
            $resource=@($ResourcePlan.Resources|Where-Object {$_.Kind -eq 'Settings' -and $_.Hwnd -eq $hwndValue})
            if($resource.Count -ne 1 -or $resource[0].NoActivate -ne $true){$needsDesktop=$true}
        }
        if($needsDesktop -and -not $resources.Desktop){
            if($Resume){throw 'Resume has no original desktop baseline; do not replace it with current state.'}
            $resources.Desktop=Get-PtDesktopSnapshot
            Save-PtResourceSession $resources
        }
        foreach($hwndValue in $SettingsHwnd){
            $resource=@($ResourcePlan.Resources|Where-Object {$_.Kind -eq 'Settings' -and $_.Hwnd -eq $hwndValue})
            $restartable=$resource.Count -eq 1 -and $resource[0].AllowRunnerRestart -eq $true
            $noActivate=$resource.Count -eq 1 -and $resource[0].NoActivate -eq $true
            $existing=@($resources.Settings|Where-Object {$_.Identity.hwnd -eq $hwndValue})
            if($Resume -and $restartable -and $existing.Count -eq 1 -and $existing[0].RestartAuthorization){
                if($existing[0].Hash -cne (Get-PtReportHash ([IO.File]::ReadAllBytes($existing[0].Path)))){
                    throw 'Restartable Settings baseline changed before resume.'
                }
                continue
            }
            Get-PtSettingsUiSnapshot -Hwnd $hwndValue -Workspace $run.Workspace `
                -AllowRunnerRestart:$restartable -NoActivate:$noActivate|Out-Null
        }
    }
    & $Cases $run | Out-Null
} catch { $rootError = $_ }
finally {
    if($sessionOpened){
        $resources=Get-PtActiveResourceSession
        $scopeState.Desktop=$resources.Desktop
        $scopeState.Settings=@($resources.Settings)
        $cleanupSucceeded=$false
        try {
            Invoke-PtVerificationCase -Run $run -Context Cleanup -Name 'Final restoration' `
                -Command 'Execute declared restoration steps and validate resource obligations' `
                -ArgumentList @($Cleanup,$CleanupPlan,$scopeState) -Action {
                    param($attempt,$legacy,$plan,$state)
                    $cleanupError=$null
                    try{
                        if($plan){Invoke-PtCleanupPlan -Attempt $attempt -Steps $plan|Out-Null}
                        else{& $legacy $attempt|Out-Null}
                    }catch{$cleanupError=$_}
                    foreach($record in $state.Settings){
                        try{
                            $snapshot=ConvertFrom-PtReportJson ([IO.File]::ReadAllText($record.Path))
                            Restore-PtSettingsUiSnapshot $snapshot -NoActivate:($snapshot.NoActivate -eq $true)|Out-Null
                        }
                        catch{
                            if($cleanupError){$cleanupError.Exception.Data["Settings-$($record.Identity.hwnd)"]=$_.Exception.Message}
                            else{$cleanupError=$_}
                        }
                    }
                    if($state.Desktop){
                        try{
                            $desktop=ConvertFrom-PtReportJson (ConvertTo-Json $state.Desktop -Depth 20)
                            foreach($record in (Get-PtActiveResourceSession).Settings){
                                if($record.Restored -and $record.ReplacementIdentity -and
                                    (ConvertTo-Json $desktop.foreground -Compress) -ceq (ConvertTo-Json $record.Identity -Compress)){
                                    $desktop.foreground=$record.ReplacementIdentity
                                }
                            }
                            Restore-PtDesktopSnapshot $desktop|Out-Null
                        }
                        catch{
                            if($cleanupError){$cleanupError.Exception.Data['DesktopCleanupFailure']=$_.Exception.Message}
                            else{$cleanupError=$_}
                        }
                    }
                    try{Complete-PtResourceSession -Attempt $attempt|Out-Null}
                    catch{
                        if($cleanupError){$cleanupError.Exception.Data['ResourceCleanupFailure']=$_.Exception.Message}
                        else{$cleanupError=$_}
                    }
                    if($cleanupError){throw $cleanupError}
                } | Out-Null
            $cleanupSucceeded=$true
        } catch {
            if ($rootError) {
                $rootError.Exception.Data['CleanupFailure'] = $_.Exception.Message
                [Console]::Error.WriteLine("Cleanup failed: $($_.Exception.Message)")
            } else { $rootError = $_ }
        }
        Set-PtActiveVerificationAttempt -Attempt $null
        if($cleanupSucceeded){
            $global:PtActiveResourceSession=$null
            $global:PtLiveResourceGuards=@{}
        }
    }
}
if($Report){
    try{
        Invoke-PtVerificationCase -Run $run -Context Diagnostic -Kind Diagnostic -Name 'Report preparation' `
            -Command 'Extract bounded agent-origin execution statistics; no product actions or cleanup' -Action $Report|Out-Null
    }catch{
        if($rootError){
            $rootError.Exception.Data['ReportPreparationFailure']=$_.Exception.Message
            [Console]::Error.WriteLine("Report preparation failed: $($_.Exception.Message)")
        }else{$rootError=$_}
    }
}
try {
    $retrospectiveChoice = if ($NoFriction) { @{NoFriction=$true} } else { @{Retrospective=$Retrospective} }
    $export = if ($rootError) { Export-PtVerificationReport -Run $run } else { Complete-PtVerificationRun -Run $run @retrospectiveChoice }
} catch {
    if (-not $rootError) { throw }
    $rootError.Exception.Data['ReportFailure'] = $_.Exception.Message
    [Console]::Error.WriteLine("Report export failed: $($_.Exception.Message)")
}
if ($rootError) { throw $rootError }
$export
