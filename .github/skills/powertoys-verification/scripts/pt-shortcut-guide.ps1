#requires -Version 7.2
<#
.SYNOPSIS
Shortcut Guide host readiness, open/close/hold flows, entrypoint observations and taskbar routing.
.NOTES
No implicit enable/restart, retry, trigger substitution, query clearing, Taskband registry writes,
or product verdicts. Expected lifecycle behavior stays in the checklist/profile.
#>
foreach ($dependency in 'pt-file-io','pt-desktop','pt-state-snapshot','pt-foreground-guard','pt-sendinput-chord','pt-uia','pt-module-lifecycle','pt-shortcut-recorder','pt-owned-capture') {
    . "$PSScriptRoot\$dependency.ps1"
}

#region Host readiness and taskbar baseline snapshots
function Get-PtShortcutGuideHost {
    <# .SYNOPSIS
    Resolve the current SG host by live process and native class, including its hidden state.
    #>
    [CmdletBinding()]
    param([switch]$Visible)
    $processes = @(Get-Process PowerToys.ShortcutGuide -ErrorAction SilentlyContinue)
    $hosts = @(foreach ($process in $processes) {
        Get-PtNativeWindow -ProcessId $process.Id -ClassName 'WinUIDesktopWin32WindowClass' -Visible:$Visible
    })
    if ($hosts.Count -gt 1) { throw 'Ambiguous Shortcut Guide hosts; inspect process/session identities before driving.' }
    if ($hosts.Count -eq 1) { $hosts[0] }
}

function Wait-PtShortcutGuideHost {
    <# .SYNOPSIS
    Wait for SG host readiness, independently of activation and populated pane content.
    #>
    param([switch]$Visible, [ValidateRange(0.1,300)][double]$TimeoutSeconds = 9)
    Wait-PtCondition -Description 'Shortcut Guide native host' -TimeoutSeconds $TimeoutSeconds -Probe {
        Get-PtShortcutGuideHost -Visible:$Visible
    }
}

function Wait-PtShortcutGuideContent {
    <# .SYNOPSIS
    Wait for mode-specific realized controls, not merely host visibility. Pixels still need review.
    #>
    param(
        [Parameter(Mandatory)][ValidateSet('FullGuide','Indicators')][string]$Mode,
        [ValidateRange(0.1,300)][double]$TimeoutSeconds = 9
    )
    Wait-PtCondition -Description "Shortcut Guide $Mode content" -TimeoutSeconds $TimeoutSeconds -Probe {
        $window = Get-PtShortcutGuideHost -Visible
        if ($window) {
            $tree = Invoke-PtWinApp -Arguments @('inspect','--depth','12','-w',"$($window.Hwnd)",'--json') | ConvertFrom-Json
            $elements = @(Get-PtUiElements $tree)
            $pane = @($elements | Where-Object { $_.automationId -eq 'ShortcutGuide_SearchBox' -and -not $_.isOffscreen })
            $indicators = @($elements | Where-Object { $_.automationId -eq 'IndicatorText' -and -not $_.isOffscreen -and $_.name -match '^[0-9]$' })
            if (($Mode -eq 'FullGuide' -and $pane.Count -eq 1) -or
                ($Mode -eq 'Indicators' -and $pane.Count -eq 0 -and $indicators.Count -gt 0)) {
                [pscustomobject]@{ window = $window; tree = $tree; mode = $Mode }
            }
        }
    }
}

function Get-PtShortcutGuideTaskbarSnapshot {
    <#
    .SYNOPSIS
    Capture primary-taskbar app order, pin files and selected raw Taskband values without mutation.
    .NOTES
    Registry fields are evidence only. Restore pins/order through UI, never by importing Taskband.
    #>
    param()
    $taskbars = @(Get-PtNativeWindow -ClassName 'Shell_TrayWnd' -Visible)
    if ($taskbars.Count -ne 1) { throw 'Expected one visible primary taskbar; resolve the target display explicitly.' }
    $tree = Invoke-PtWinApp -Arguments @('inspect','--depth','16','-w',"$($taskbars[0].Hwnd)",'--json') | ConvertFrom-Json
    $buttons = @(Get-PtUiElements -Tree $tree | Where-Object {
        $_.type -eq 'Button' -and $_.automationId -like 'Appid:*' -and -not $_.isOffscreen
    } | Sort-Object x)
    if (-not $buttons.Count) { throw 'No taskbar application buttons were exposed; do not guess slot order.' }
    $pinDirectory = Join-Path $env:APPDATA 'Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar'
    [pscustomobject]@{
        taskbar = Get-PtWindowIdentity -Hwnd $taskbars[0].Hwnd
        apps = @($buttons | Select-Object automationId,name,selector,x,y,width,height)
        pinDirectoryExists = Test-Path -LiteralPath $pinDirectory
        pinFiles = @(if (Test-Path -LiteralPath $pinDirectory) {
            Get-ChildItem -LiteralPath $pinDirectory -File | Sort-Object Name | ForEach-Object {
                [pscustomobject]@{ name = $_.Name; sha256 = (Get-FileHash -LiteralPath $_.FullName).Hash }
            }
        })
        taskband = Get-PtRegistrySnapshot -SubKey 'Software\Microsoft\Windows\CurrentVersion\Explorer\Taskband' -ValueNames @('Favorites','FavoritesResolve','FavoritesChanges')
    }
}

function Assert-PtShortcutGuideTaskbarRestored {
    <# .SYNOPSIS
    Compare restored app order and pin definitions, excluding FavoritesChanges bookkeeping.
    #>
    param([Parameter(Mandatory)]$Snapshot)
    $actual = Get-PtShortcutGuideTaskbarSnapshot
    if (($actual.apps.automationId -join '|') -cne ($Snapshot.apps.automationId -join '|')) { throw 'Taskbar app order differs from baseline.' }
    if ($actual.pinDirectoryExists -ne $Snapshot.pinDirectoryExists -or
        ($actual.pinFiles | ConvertTo-Json -Compress) -cne ($Snapshot.pinFiles | ConvertTo-Json -Compress)) {
        throw 'Taskbar pin files differ from baseline.'
    }
    $oldValues = @($Snapshot.taskband.values | Where-Object name -ne 'FavoritesChanges')
    $newValues = @($actual.taskband.values | Where-Object name -ne 'FavoritesChanges')
    if (($oldValues | ConvertTo-Json -Depth 8 -Compress) -cne ($newValues | ConvertTo-Json -Depth 8 -Compress)) {
        throw 'Taskbar pin definitions differ from baseline.'
    }
    $actual
}
#endregion

#region Composed open/close and Windows-key hold flows
function Get-PtSgLifecycleProfile {
    $runner = Get-PtLifecycleRunner
    $installRoot = Split-Path -Parent $runner.path
    [pscustomobject]@{
        Id='shortcut-guide';ModuleKey='Shortcut Guide';PageAutomationId='ShortcutGuideNavItem';ToggleName='Shortcut Guide'
        Model='Resident';ProcessName='PowerToys.ShortcutGuide'
        ProcessPath=(Join-Path $installRoot 'WinUI3Apps\PowerToys.ShortcutGuide.exe')
        WindowClass='WinUIDesktopWin32WindowClass'
        Events=@(@{Name='ShortcutGuide.Trigger';WhenEnabled='Present';WhenDisabled='Ignore'})
    }
}

function Get-PtSgFlowConfiguration {
    $path=Join-Path $env:LOCALAPPDATA 'Microsoft\PowerToys\Shortcut Guide\settings.json'
    $document=ConvertFrom-PtReportJson (Read-PtSharedFileText -Path $path)
    $properties=$document.properties
    Assert-PtShortcutBinding $properties.open_shortcutguide
    if(($properties.win_key_action.value -isnot [int] -and $properties.win_key_action.value -isnot [long]) -or
        ($properties.press_time.value -isnot [int] -and $properties.press_time.value -isnot [long]) -or
        $properties.win_key_action.value -notin 0,1,2 -or $properties.press_time.value -lt 100 -or
        $properties.press_time.value -gt 5000 -or $properties.close_on_windows_key_release.value -isnot [bool]){
        throw 'Unsupported SG hold configuration; no setting will be changed automatically.'
    }
    [pscustomobject]@{Chord=$properties.open_shortcutguide;HoldAction=$properties.win_key_action.value
        HoldMilliseconds=$properties.press_time.value;CloseOnRelease=$properties.close_on_windows_key_release.value}
}

function Get-PtShortcutGuidePresentation {
    <# .SYNOPSIS
    Observe host identity, actual visible presentation and exposed structural controls.
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)]$GuideTarget)
    Assert-PtWindowIdentity $GuideTarget
    $window=Get-PtNativeWindow -Hwnd $GuideTarget.hwnd
    $state=[ordered]@{Kind='Hidden';Target=$GuideTarget;Visible=$window.Visible;HostVisibleAtReadStart=$window.Visible
        ForegroundHwnd=[PtDesktop]::GetForegroundWindow().ToInt64();Indicators=@();SearchCount=0;RailCount=0;CloseCount=0}
    if(-not $window.Visible){return [pscustomobject]$state}
    Initialize-PtUiAutomation
    $root=[Windows.Automation.AutomationElement]::FromHandle([IntPtr][long]$GuideTarget.hwnd)
    $conditions=@('ShortcutGuide_SearchBox','MenuItemsHost','CloseButton','IndicatorText'|ForEach-Object{
        [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty,$_)
    })
    $condition=[Windows.Automation.OrCondition]::new([Windows.Automation.Condition[]]$conditions)
    $seen=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    $indicators=[Collections.Generic.List[object]]::new()
    try{
        foreach($element in @($root.FindAll([Windows.Automation.TreeScope]::Descendants,$condition))){
            $id=@($element.GetRuntimeId()) -join ','
            if(-not $id){throw 'SG element lacks a runtime identity.'}
            if(-not $seen.Add($id)){continue}
            $offscreen=$element.GetCurrentPropertyValue([Windows.Automation.AutomationElement]::IsOffscreenProperty,$true)
            if($offscreen -isnot [bool]){throw 'SG visibility metadata is unsupported; no visible-content default was assumed.'}
            if($offscreen){continue}
            switch($element.Current.AutomationId){
                ShortcutGuide_SearchBox {$state.SearchCount++}
                MenuItemsHost {$state.RailCount++}
                CloseButton {$state.CloseCount++}
                IndicatorText {
                    $name=$element.Current.Name
                    if($name -match '^[1-9]$'){
                        $rect=$element.Current.BoundingRectangle
                        $indicators.Add([pscustomobject]@{Number=[int]$name;RuntimeId=@($element.GetRuntimeId());X=$rect.X;Y=$rect.Y;Width=$rect.Width;Height=$rect.Height})
                    }
                }
            }
        }
    }catch [Windows.Automation.ElementNotAvailableException] {
        if((Get-PtNativeWindow -Hwnd $GuideTarget.hwnd).Visible){throw}
        $state.Visible=$false
        return [pscustomobject]$state
    }
    Assert-PtWindowIdentity $GuideTarget
    if(-not (Get-PtNativeWindow -Hwnd $GuideTarget.hwnd).Visible){$state.Visible=$false;return [pscustomobject]$state}
    $state.Indicators=$indicators.ToArray()
    if($state.SearchCount -gt 1 -or $state.RailCount -gt 1 -or $state.CloseCount -gt 1){throw 'Ambiguous SG presentation controls.'}
    $state.Kind=if($state.SearchCount -eq 1 -and $state.RailCount -eq 1 -and $state.CloseCount -eq 1){'FullGuide'}
        elseif($state.SearchCount -eq 0 -and $state.Indicators.Count -gt 0){'Indicators'}else{'VisibleUnclassified'}
    [pscustomobject]$state
}

function Get-PtSgHoldExpander {
    param($SettingsTarget)
    $container=Resolve-PtUiElement -Hwnd $SettingsTarget.hwnd -ControlType Group -AutomationId ShortcutGuideWindowsKeyAction
    $condition=[Windows.Automation.AndCondition]::new(
        [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ControlTypeProperty,[Windows.Automation.ControlType]::Button),
        [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::IsExpandCollapsePatternAvailableProperty,$true))
    $element=Select-PtUniqueUiElement -Elements @($container.FindAll([Windows.Automation.TreeScope]::Descendants,$condition)) `
        -Description 'SG hold-settings expander'
    $element.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern)
}

function Set-PtShortcutGuideCloseOnRelease {
    <# .SYNOPSIS
    Set the actual SG CheckBox through TogglePattern and verify UI plus persisted state. Caller restores Before.
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)]$SettingsTarget,[Parameter(Mandatory)][bool]$Enabled,
        [ValidateRange(0.2,15)][double]$TimeoutSeconds=5,[switch]$SkipRecording)
    $active=Get-PtActiveVerificationAttempt
    if($active -and -not $SkipRecording){
        return Invoke-PtVerificationStep $active -Name 'Set SG close-on-release CheckBox' `
            -Command 'Set-PtShortcutGuideCloseOnRelease -SettingsTarget $target -Enabled $value -TimeoutSeconds $timeout' `
            -Implementation ${function:Set-PtShortcutGuideCloseOnRelease} -ArgumentList @($SettingsTarget,$Enabled,$TimeoutSeconds) -Action {
                param($target,$value,$timeout)
                Set-PtShortcutGuideCloseOnRelease -SettingsTarget $target -Enabled $value -TimeoutSeconds $timeout -SkipRecording
            }
    }
    Assert-PtWindowIdentity $SettingsTarget
    $window=Get-PtNativeWindow -Hwnd $SettingsTarget.hwnd
    if(-not $window.Visible -or $window.Minimized){throw 'Settings must be visible and not minimized.'}
    $configuration=Get-PtSgFlowConfiguration
    if($configuration.HoldAction -ne 2){throw 'Select Open Shortcut Guide explicitly before changing close-on-release.'}
    $expander=Get-PtSgHoldExpander $SettingsTarget
    $expanded=$false;$failure=$null
    try{
        $expandState=$expander.Current.ExpandCollapseState
        if($expandState -notin [Windows.Automation.ExpandCollapseState]::Collapsed,[Windows.Automation.ExpandCollapseState]::Expanded){
            throw 'Hold-settings expander state is not actionable.'
        }
        if($expandState -eq [Windows.Automation.ExpandCollapseState]::Collapsed){
            $expanded=$true;$expander.Expand()
        }
        $control=Wait-PtCondition -Description 'realized SG close-on-release CheckBox' -TimeoutSeconds $TimeoutSeconds -Probe {
            try{
                $candidate=Resolve-PtUiElement -Hwnd $SettingsTarget.hwnd -ControlType CheckBox -AutomationId ShortcutGuide_CloseOnWindowsKeyRelease
                if(-not $candidate.Current.IsOffscreen){$candidate}
            }
            catch{if($_.Exception.Data['PtUiResolutionStatus'] -ne 'Missing'){throw}}
        }
        if(-not $control.Current.IsEnabled -or $control.Current.IsOffscreen){throw 'Close-on-release CheckBox is disabled or offscreen.'}
        $pattern=$control.GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern)
        $before=$pattern.Current.ToggleState
        if($before -notin [Windows.Automation.ToggleState]::On,[Windows.Automation.ToggleState]::Off){throw 'Close-on-release CheckBox is indeterminate.'}
        $original=($before -eq [Windows.Automation.ToggleState]::On)
        if($configuration.CloseOnRelease -ne $original){throw 'Close-on-release UI and saved configuration disagree before mutation.'}
        if($original -ne $Enabled){$pattern.Toggle()}
        Wait-PtCondition -Description 'SG close-on-release UI and saved readback' -TimeoutSeconds $TimeoutSeconds -Probe {
            Assert-PtWindowIdentity $SettingsTarget
            $saved=Get-PtSgFlowConfiguration
            if($saved.HoldAction -ne 2){throw 'Hold mode changed during close-on-release observation.'}
            $actual=$pattern.Current.ToggleState
            $expected=if($Enabled){[Windows.Automation.ToggleState]::On}else{[Windows.Automation.ToggleState]::Off}
            if($actual -eq $expected -and $saved.CloseOnRelease -eq $Enabled){
                [pscustomobject]@{Before=$original;Requested=$Enabled;Actual=$Enabled;Changed=($original -ne $Enabled)
                    AutomationId='ShortcutGuide_CloseOnWindowsKeyRelease';ControlType='CheckBox';SettingsTarget=$SettingsTarget}
            }
        }
    }catch{$failure=$_;throw}
    finally{
        if($expanded){
            try{
                $expander.Collapse()
                Wait-PtCondition -Description 'original collapsed hold-settings expander' -TimeoutSeconds $TimeoutSeconds -Probe {
                    $expander.Current.ExpandCollapseState -eq [Windows.Automation.ExpandCollapseState]::Collapsed
                }|Out-Null
            }
            catch{
                if($failure){$failure.Exception.Data['ExpanderCleanupFailure']=$_.Exception.Message;[Console]::Error.WriteLine($_.Exception.Message)}
                else{throw}
            }
        }
    }
}

function Get-PtSgOutsidePoint {
    param($ContentBounds,$HostRect,$TargetRect)
    foreach($number in @($ContentBounds.X,$ContentBounds.Y,$ContentBounds.Width,$ContentBounds.Height,
        $HostRect.Left,$HostRect.Top,$HostRect.Right,$HostRect.Bottom,$TargetRect.Left,$TargetRect.Top,$TargetRect.Right,$TargetRect.Bottom)){
        if($null -eq $number -or -not [double]::IsFinite([double]$number)){throw 'Outside click requires finite, observed geometry.'}
    }
    if($ContentBounds.Width -le 0 -or $ContentBounds.Height -le 0){throw 'Guide content geometry is empty.'}
    $left=[Math]::Max($HostRect.Left+16,$TargetRect.Left+16)
    $right=[Math]::Min($HostRect.Right-16,$TargetRect.Right-16)
    $top=[Math]::Max($ContentBounds.Y+16,[Math]::Max($HostRect.Top+16,$TargetRect.Top+64))
    $bottom=[Math]::Min($ContentBounds.Y+$ContentBounds.Height-16,[Math]::Min($HostRect.Bottom-16,$TargetRect.Bottom-16))
    $regions=@(
        @{Left=$left;Right=[Math]::Min($right,$ContentBounds.X-16)}
        @{Left=[Math]::Max($left,$ContentBounds.X+$ContentBounds.Width+16);Right=$right}
    )
    $region=@($regions|Where-Object {$_.Right-$_.Left -ge 2}|Sort-Object {$_.Right-$_.Left} -Descending|Select-Object -First 1)
    if($bottom-$top -lt 2 -or $region.Count -ne 1){throw 'Owned foreground window has no safe point outside the full guide content.'}
    [pscustomobject]@{X=[int][Math]::Floor(($region[0].Left+$region[0].Right)/2);Y=[int][Math]::Floor(($top+$bottom)/2)}
}

function Invoke-PtSgOutsideClick {
    param($Session,[double]$TimeoutSeconds)
    if(-not (Get-Command Initialize-PtTaskbarNative -ErrorAction Ignore)){. "$PSScriptRoot\pt-sendinput-chord.ps1"}
    Initialize-PtTaskbarNative
    Assert-PtShortcutInputIdle
    foreach($key in 1,2,4,5,6){if(([PtChord]::GetAsyncKeyState($key) -band 0x8000) -ne 0){throw 'Outside click requires released mouse buttons.'}}
    Assert-PtWindowIdentity $Session.ForegroundTarget
    $hostWindow=Get-PtNativeWindow -Hwnd $Session.GuideTarget.hwnd
    $underlying=Get-PtNativeWindow -Hwnd $Session.ForegroundTarget.hwnd
    if(-not $underlying.Visible -or $underlying.Minimized){throw 'Owned underlying window is hidden or minimized.'}
    $content=Get-PtUiObservation -Target $Session.GuideTarget -AutomationId WindowSelector -ControlType Custom -Property BoundingRectangle
    $point=Get-PtSgOutsidePoint $content.Value $hostWindow.Rect $underlying.Rect
    $oldPointer=New-Object PtDesktop+POINT
    if(-not [PtDesktop]::GetCursorPos([ref]$oldPointer)){throw 'Cannot capture pointer before outside click.'}
    $moved=$false;$pressed=$false;$failure=$null
    try{
        if(-not (Test-PtForeground -Hwnd $Session.GuideTarget.hwnd)){throw 'Guide lost foreground before outside click.'}
        $covered=@(Get-PtNativeWindow -Visible|Where-Object {
            $_.Hwnd -ne $Session.GuideTarget.hwnd -and -not $_.Minimized -and
            $point.X -ge $_.Rect.Left -and $point.X -lt $_.Rect.Right -and $point.Y -ge $_.Rect.Top -and $point.Y -lt $_.Rect.Bottom
        })
        if(-not $covered.Count -or $covered[0].Hwnd -ne $Session.ForegroundTarget.hwnd){throw 'Outside click would land above an unowned underlying window.'}
        if([PtTaskbarNative]::PointWindow($point.X,$point.Y) -ne $Session.GuideTarget.hwnd){throw 'Outside point is not covered by the owned guide.'}
        $moved=$true
        if(-not [PtDesktop]::SetCursorPos($point.X,$point.Y)){throw 'Outside-click pointer move failed.'}
        Wait-PtCondition -Description 'outside-click pointer delivery' -TimeoutSeconds $TimeoutSeconds -Probe {
            $actual=New-Object PtDesktop+POINT
            if(-not [PtDesktop]::GetCursorPos([ref]$actual)){throw 'Cannot read outside-click pointer delivery.'}
            $actual.X -eq $point.X -and $actual.Y -eq $point.Y
        }|Out-Null
        Assert-PtWindowIdentity $Session.GuideTarget
        Assert-PtWindowIdentity $Session.ForegroundTarget
        if(-not (Test-PtForeground -Hwnd $Session.GuideTarget.hwnd) -or
            [PtTaskbarNative]::PointWindow($point.X,$point.Y) -ne $Session.GuideTarget.hwnd){throw 'Guide or point ownership changed before click.'}
        $pressed=$true
        if([PtTaskbarNative]::Mouse('Down',0,0) -ne 1){throw 'Outside-click mouse down was not accepted.'}
    }catch{$failure=$_;throw}
    finally{
        try{
            if($pressed){
                if([PtTaskbarNative]::Mouse('Up',0,0) -ne 1){throw 'Outside-click mouse release was not accepted.'}
                Wait-PtCondition -Description 'outside-click button release' -TimeoutSeconds $TimeoutSeconds -Probe {
                    ([PtChord]::GetAsyncKeyState(1) -band 0x8000) -eq 0
                }|Out-Null
            }
        }catch{if($failure){$failure.Exception.Data['OutsideClickReleaseFailure']=$_.Exception.Message}else{$failure=$_}}
        try{
            if($moved){
                $actual=New-Object PtDesktop+POINT
                if(-not [PtDesktop]::GetCursorPos([ref]$actual)){throw 'Cannot read pointer before restoration.'}
                if($actual.X -ne $point.X -or $actual.Y -ne $point.Y){throw 'Pointer changed outside the owned click; restoration refused.'}
                if(-not [PtDesktop]::SetCursorPos($oldPointer.X,$oldPointer.Y)){throw 'Outside-click pointer restore failed.'}
                if(-not [PtDesktop]::GetCursorPos([ref]$actual) -or $actual.X -ne $oldPointer.X -or $actual.Y -ne $oldPointer.Y){throw 'Outside-click pointer restoration was not observed.'}
            }
        }catch{if($failure){$failure.Exception.Data['OutsideClickPointerFailure']=$_.Exception.Message}else{$failure=$_}}
        if($failure){throw $failure}
    }
    [pscustomobject]@{Point=$point;ContentBounds=$content.Value;UnderlyingTarget=$Session.ForegroundTarget;PointerRestored=$true}
}

function New-PtSgFlowSession {
    param($ForegroundTarget,[string]$Workspace,[string]$Entry,[string]$Mode)
    Assert-PtWindowIdentity $ForegroundTarget
    $runtime=Get-PtModuleLifecycleState (Get-PtSgLifecycleProfile)
    if(-not $runtime.RuntimeReady){throw 'SG native runtime is not ready; enable/diagnose it explicitly through H06.'}
    $guide=$runtime.Windows[0].identity
    $before=Get-PtShortcutGuidePresentation $guide
    if($before.Kind -ne 'Hidden'){throw 'SG is already visible; this operation does not own the existing surface.'}
    $foreground=Get-PtForegroundWindow
    if((Get-Process -Id $foreground.ProcessId -ErrorAction Stop).ProcessName -in 'SearchHost','StartMenuExperienceHost'){
        throw 'An existing Shell surface is not owned by this flow; close or restore it explicitly first.'
    }
    Assert-PtShortcutInputIdle
    $directory=(Get-Item -LiteralPath $Workspace -ErrorAction Stop).FullName
    if(-not [IO.Directory]::Exists($directory)){throw 'Flow receipts require an existing workspace directory.'}
    Assert-PtReportNoLink $directory
    $session=[pscustomobject]@{
        Schema='PtSgFlow.v1';Id=[Guid]::NewGuid().ToString('N');Workspace=$directory;ReceiptPath=''
        ForegroundTarget=$ForegroundTarget;GuideTarget=$guide;Entry=$Entry;Mode=$Mode
        Configuration=Get-PtSgFlowConfiguration;Before=$before;Phase='Prepared';Last=$before
        Timeline=[Collections.Generic.List[object]]::new();ActivationIssued=$false;Failure=$null
    }
    $session.ReceiptPath=Join-Path $directory "sg-flow-$($session.Id).json"
    Write-PtReportText $session.ReceiptPath (ConvertTo-Json $session -Depth 20)
    $session
}

function Assert-PtSgFlowSession {
    param($Session)
    if($Session.Schema -cne 'PtSgFlow.v1' -or $Session.Id -cnotmatch '^[a-f0-9]{32}$' -or
        [IO.Path]::GetFileName($Session.ReceiptPath) -cne "sg-flow-$($Session.Id).json" -or
        [IO.Path]::GetDirectoryName($Session.ReceiptPath) -ine $Session.Workspace){throw 'Invalid SG flow ownership receipt.'}
    Assert-PtReportNoLink $Session.ReceiptPath
    $saved=ConvertFrom-PtReportJson ([IO.File]::ReadAllText($Session.ReceiptPath))
    foreach($name in 'Id','GuideTarget','ForegroundTarget','Entry','Mode','Configuration'){
        if((ConvertTo-Json $saved.$name -Depth 12 -Compress) -cne (ConvertTo-Json $Session.$name -Depth 12 -Compress)){throw "SG flow identity changed: $name"}
    }
    if($Session.Timeline -isnot [Collections.Generic.List[object]]){
        $timeline=[Collections.Generic.List[object]]::new()
        foreach($entry in $Session.Timeline){$timeline.Add($entry)}
        $Session.Timeline=$timeline
    }
}

function Save-PtSgFlowSession {
    param($Session)
    Assert-PtSgFlowSession $Session
    Write-PtAtomicText -Path $Session.ReceiptPath -Content (ConvertTo-Json $Session -Depth 20)
}

function Get-PtSgChordModifiers {
    param($Chord)
    @(if($Chord.win){0x5B};if($Chord.ctrl){0x11};if($Chord.alt){0x12};if($Chord.shift){0x10})
}

function Wait-PtSgPresentation {
    param($Session,[string]$Kind,[double]$TimeoutSeconds,[bool]$RejectEarlyHide=$false)
    $clock=[Diagnostics.Stopwatch]::StartNew()
    $watch=@{SeenVisible=$false;LastSignature='';StableSince=-1.0}
    Wait-PtCondition -Description "SG $Kind presentation" -TimeoutSeconds $TimeoutSeconds -PollMilliseconds 25 -Probe {
        $state=Get-PtShortcutGuidePresentation $Session.GuideTarget
        $Session.Last=$state
        if($state.Visible -or $state.HostVisibleAtReadStart){$watch.SeenVisible=$true}
        $signature="$($state.Kind)|$($state.ForegroundHwnd)|$($state.Indicators.Count)"
        if($signature -cne $watch.LastSignature){
            if($Session.Timeline.Count -lt 128){$Session.Timeline.Add([pscustomobject]@{Milliseconds=$clock.Elapsed.TotalMilliseconds;Kind=$state.Kind;ForegroundHwnd=$state.ForegroundHwnd;IndicatorCount=$state.Indicators.Count})}
            $watch.LastSignature=$signature
        }
        if($RejectEarlyHide -and $watch.SeenVisible -and -not $state.Visible){throw 'SG dismissed before a stable requested presentation was observed; no activation retry was sent.'}
        if($state.Kind -eq $Kind){
            if($watch.StableSince -lt 0){$watch.StableSince=$clock.Elapsed.TotalMilliseconds}
            if($clock.Elapsed.TotalMilliseconds-$watch.StableSince -ge 100){return $state}
        }else{$watch.StableSince=-1.0}
    }
}

function Open-PtShortcutGuide {
    <# .SYNOPSIS
    Send exactly one explicit entry and observe stable FullGuide content; never replace Chord with an event.
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)]$ForegroundTarget,[Parameter(Mandatory)][string]$Workspace,
        [Parameter(Mandatory)][ValidateSet('NamedEvent','Chord')][string]$Entry,
        [ValidateRange(0.2,15)][double]$TimeoutSeconds=5)
    $session=New-PtSgFlowSession $ForegroundTarget $Workspace $Entry FullGuide
    $body={
        param($owned,$timeout)
        try{
            Assert-PtWindowIdentity $owned.ForegroundTarget
            Assert-PtForegroundOrAbort -Hwnd $owned.ForegroundTarget.hwnd
            Assert-PtShortcutInputIdle
            $owned.ActivationIssued=$true;$owned.Phase='Activating';Save-PtSgFlowSession $owned
            if($owned.Entry -eq 'NamedEvent'){
                if(-not (Invoke-PtSharedEvent -Name ShortcutGuide.Trigger)){throw 'SG trigger event was not accepted.'}
            }else{
                $chord=$owned.Configuration.Chord
                $mods=Get-PtSgChordModifiers $chord
                Send-PtChord -Hwnd $owned.ForegroundTarget.hwnd -Mods $mods -Key $chord.code|Out-Null
            }
            $owned.Last=Wait-PtSgPresentation $owned FullGuide $timeout $true
            $owned.Phase='Open';Save-PtSgFlowSession $owned
            $owned
        }catch{
            $failure=$_;$owned.Phase='OpenFailed'
            $owned.Failure=[pscustomobject]@{Stage='Open';Message=$failure.Exception.Message}
            $failure.Exception.Data['SgFlowReceipt']=$owned.ReceiptPath
            try{Save-PtSgFlowSession $owned}catch{$failure.Exception.Data['SgReceiptFailure']=$_.Exception.Message}
            try{Restore-PtShortcutGuideSession $owned|Out-Null}catch{$failure.Exception.Data['SgCleanupFailure']=$_.Exception.Message}
            throw $failure
        }
    }
    $active=Get-PtActiveVerificationAttempt
    if($active){
        $targetText=(ConvertTo-Json $ForegroundTarget -Compress).Replace("'","''")
        Invoke-PtVerificationStep $active -Name "Open SG via $Entry" `
            -Command "Open-PtShortcutGuide -ForegroundTarget (ConvertFrom-PtReportJson '$targetText') -Workspace '$($Workspace.Replace("'","''"))' -Entry $Entry -TimeoutSeconds $TimeoutSeconds" `
            -Implementation ${function:Open-PtShortcutGuide} -Action $body -ArgumentList @($session,$TimeoutSeconds)
    }else{& $body $session $TimeoutSeconds}
}

function Close-PtShortcutGuide {
    <# .SYNOPSIS
    Apply one requested close route to an owned visible full guide, then observe stable hidden state.
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)]$Session,[Parameter(Mandatory)][ValidateSet('CloseButton','Escape','Chord','OutsidePane')][string]$Route,
        [ValidateRange(0.2,15)][double]$TimeoutSeconds=5)
    Assert-PtSgFlowSession $Session
    if(-not $Session.ActivationIssued){throw 'This receipt does not own an issued activation.'}
    $body={
        param($owned,$closeRoute,$timeout)
        $state=Get-PtShortcutGuidePresentation $owned.GuideTarget
        if($state.Kind -ne 'FullGuide'){throw 'The owned full guide is not visible before the requested close route; close cannot be credited.'}
        $inputObservation=$null
        if($closeRoute -eq 'OutsidePane'){
            $inputObservation=Invoke-PtSgOutsideClick $owned $timeout
        }elseif($closeRoute -eq 'CloseButton'){
            (Resolve-PtUiElement -Hwnd $owned.GuideTarget.hwnd -AutomationId CloseButton -ControlType Button).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
        }else{
            if($closeRoute -eq 'Escape'){
                $query=Get-PtUiObservation -Target $owned.GuideTarget -AutomationId TextBox -ControlType Edit -WithinAutomationId ShortcutGuide_SearchBox -Property Text
                if($query.Value -cne ''){throw 'One Escape would clear the query; no query was silently cleared to make a close test pass.'}
                Send-PtChord -Hwnd $owned.GuideTarget.hwnd -Key 0x1B|Out-Null
            }else{
                $current=Get-PtSgFlowConfiguration
                if((ConvertTo-PtShortcutKey $current.Chord) -cne (ConvertTo-PtShortcutKey $owned.Configuration.Chord)){throw 'Configured chord changed after activation.'}
                $chord=$current.Chord
                $mods=Get-PtSgChordModifiers $chord
                Send-PtChord -Hwnd $owned.GuideTarget.hwnd -Mods $mods -Key $chord.code|Out-Null
            }
        }
        $owned.Last=Wait-PtSgPresentation $owned Hidden $timeout
        $owned.Phase='Closed';Save-PtSgFlowSession $owned
        [pscustomobject]@{Route=$closeRoute;After=$owned.Last;ReceiptPath=$owned.ReceiptPath;Input=$inputObservation}
    }
    $active=Get-PtActiveVerificationAttempt
    if($active){
        $text=(ConvertTo-Json $Session -Depth 20 -Compress).Replace("'","''")
        Invoke-PtVerificationStep $active -Name "Close SG via $Route" -Command "Close-PtShortcutGuide -Session (ConvertFrom-PtReportJson '$text') -Route $Route -TimeoutSeconds $TimeoutSeconds" `
            -Implementation ${function:Close-PtShortcutGuide} -Action $body -ArgumentList @($Session,$Route,$TimeoutSeconds)
    }else{& $body $Session $Route $TimeoutSeconds}
}

function Restore-PtShortcutGuideSession {
    <# .SYNOPSIS
    Cleanup only: close an owned full guide if necessary; an already-hidden result is not a tested close route.
    #>
    [CmdletBinding(DefaultParameterSetName='Session')]
    param([Parameter(Mandatory,Position=0,ParameterSetName='Session')]$Session,
        [Parameter(Mandatory,ParameterSetName='Receipt')][string]$ReceiptPath)
    if($PSCmdlet.ParameterSetName -eq 'Receipt'){
        $Session=ConvertFrom-PtReportJson ([IO.File]::ReadAllText($ReceiptPath))
        if([IO.Path]::GetFullPath($ReceiptPath) -ine $Session.ReceiptPath){throw 'SG receipt path mismatch.'}
    }
    Assert-PtSgFlowSession $Session
    $state=Get-PtShortcutGuidePresentation $Session.GuideTarget
    if($state.Kind -eq 'FullGuide' -and $Session.ActivationIssued){Close-PtShortcutGuide $Session -Route CloseButton|Out-Null}
    elseif($state.Kind -ne 'Hidden'){throw 'Owned SG surface is not a closable full guide; release owned hold input before cleanup.'}
    $Session.Last=Get-PtShortcutGuidePresentation $Session.GuideTarget
    $foreground=Wait-PtCondition -Description 'foreground after owned SG cleanup' -TimeoutSeconds 2 -Probe {
        try{Get-PtForegroundWindow}
        catch{if($_.Exception.Data['PtDesktopStatus'] -ne 'NoForeground'){throw}}
    }
    $owner=Get-Process -Id $foreground.ProcessId -ErrorAction Stop
    if($Session.ActivationIssued -and $owner.ProcessName -in 'SearchHost','StartMenuExperienceHost'){
        Restore-PtForegroundAfterShell -Hwnd $Session.ForegroundTarget.hwnd|Out-Null
    }
    $Session.Phase='RestoredHidden';Save-PtSgFlowSession $Session
    [pscustomobject]@{Hidden=($Session.Last.Kind -eq 'Hidden');CleanupOnly=$true;ReceiptPath=$Session.ReceiptPath}
}

function Invoke-PtShortcutGuideCycle {
    <# .SYNOPSIS
    Execute one explicit open/observe/close path; observation failures still close only the owned surface.
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)]$ForegroundTarget,[Parameter(Mandatory)][string]$Workspace,
        [Parameter(Mandatory)][ValidateSet('NamedEvent','Chord')][string]$Entry,
        [Parameter(Mandatory)][ValidateSet('CloseButton','Escape','Chord','OutsidePane')][string]$CloseRoute,
        [Parameter(Mandatory)][scriptblock]$Action,[object[]]$ArgumentList=@(),
        [ValidateRange(0.2,15)][double]$TimeoutSeconds=5)
    $session=$null;$original=$null
    try{
        $session=Open-PtShortcutGuide -ForegroundTarget $ForegroundTarget -Workspace $Workspace -Entry $Entry -TimeoutSeconds $TimeoutSeconds
        $active=Get-PtActiveVerificationAttempt
        $observed=if($active){
            @(Invoke-PtVerificationStep $active -Name 'Observe owned full guide' -Command 'Execute the supplied read/drive action on the owned full guide' `
                -Action $Action -ArgumentList (@($session)+$ArgumentList))
        }else{@(& $Action $session @ArgumentList)}
        if((Get-PtShortcutGuidePresentation $session.GuideTarget).Kind -ne 'FullGuide'){
            throw 'SG disappeared during the supplied observation; normal close was not attempted or credited.'
        }
        $closed=Close-PtShortcutGuide $session -Route $CloseRoute -TimeoutSeconds $TimeoutSeconds
        $result=[pscustomobject]@{Entry=$Entry;CloseRoute=$CloseRoute;Session=$session;Output=$observed;Close=$closed}
        $result|Add-Member -MemberType AliasProperty -Name Observation -Value Output
        $result
    }catch{
        $original=$_
        if($session){
            $original.Exception.Data['SgFlowReceipt']=$session.ReceiptPath
            $session.Failure=[pscustomobject]@{Stage='Cycle';Message=$original.Exception.Message}
            try{Save-PtSgFlowSession $session}catch{$original.Exception.Data['SgReceiptFailure']=$_.Exception.Message}
        }
        throw
    }
    finally{
        if($session){
            try{Restore-PtShortcutGuideSession $session|Out-Null}
            catch{
                if($original){$original.Exception.Data['SgCleanupFailure']=$_.Exception.Message;[Console]::Error.WriteLine($_.Exception.Message)}
                else{throw}
            }
        }
    }
}

function Invoke-PtShortcutGuideHold {
    <# .SYNOPSIS
    Keep one Windows key owned while a caller observes/drives the requested SG hold presentation.
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)]$ForegroundTarget,[Parameter(Mandatory)][string]$Workspace,
        [Parameter(Mandatory)][ValidateSet('Indicators','FullGuide')][string]$Mode,
        [Parameter(Mandatory)][scriptblock]$Action,[object[]]$ArgumentList=@(),
        [ValidateSet(91,92)][int]$WindowsKey=91,[ValidateRange(0.2,15)][double]$TimeoutSeconds=5,[switch]$SkipRecording)
    $sgHoldAction=$Action;$sgHoldArguments=$ArgumentList
    $active=Get-PtActiveVerificationAttempt
    if($active -and -not $SkipRecording){
        $targetText=(ConvertTo-Json $ForegroundTarget -Compress).Replace("'","''")
        return Invoke-PtVerificationStep $active -Name "Hold SG $Mode with VK $WindowsKey" `
            -Command "Invoke-PtShortcutGuideHold -ForegroundTarget (ConvertFrom-PtReportJson '$targetText') -Workspace '$($Workspace.Replace("'","''"))' -Mode $Mode -WindowsKey $WindowsKey -TimeoutSeconds $TimeoutSeconds -Action `$callbackAction -ArgumentList `$callbackValues" `
            -Implementation ${function:Invoke-PtShortcutGuideHold} -ArgumentList @($ForegroundTarget,$Workspace,$Mode,$WindowsKey,$TimeoutSeconds,$Action,$ArgumentList) -Action {
                param($target,$work,$presentation,$key,$timeout,$callbackAction,$callbackValues)
                Invoke-PtShortcutGuideHold -ForegroundTarget $target -Workspace $work -Mode $presentation -WindowsKey $key `
                    -TimeoutSeconds $timeout -Action $callbackAction -ArgumentList $callbackValues -SkipRecording
            }
    }
    $session=New-PtSgFlowSession $ForegroundTarget $Workspace WindowsHold $Mode
    $expectedAction=if($Mode -eq 'Indicators'){1}else{2}
    if($session.Configuration.HoldAction -ne $expectedAction){throw 'Actual Hold Windows key mode differs from the requested flow; change/restore it explicitly through Settings.'}
    $heldFacts=@{Output=@()};$originalError=$null
    try{
        Assert-PtForegroundOrAbort -Hwnd $ForegroundTarget.hwnd
        $session.ActivationIssued=$true;$session.Phase='Holding';Save-PtSgFlowSession $session
        Invoke-PtHeldKeys -Hwnd $ForegroundTarget.hwnd -Keys @($WindowsKey) -KeyDownDelayMilliseconds 0 -Action {
            $session.Last=Wait-PtSgPresentation $session $Mode ($TimeoutSeconds+$session.Configuration.HoldMilliseconds/1000.0) $true
            $active=Get-PtActiveVerificationAttempt
            if($active){
                $heldFacts.Output=@(Invoke-PtVerificationStep $active -Name 'Observe SG while Windows is held' -Command 'Invoke the supplied held-observation action without releasing Windows' `
                    -Action $sgHoldAction -ArgumentList (@($session)+$sgHoldArguments))
            }else{$heldFacts.Output=@(& $sgHoldAction $session @sgHoldArguments)}
        }
        $expectedAfter=if($Mode -eq 'Indicators' -or $session.Configuration.CloseOnRelease){'Hidden'}else{'FullGuide'}
        $session.Last=Wait-PtSgPresentation $session $expectedAfter $TimeoutSeconds
        $session.Phase='Released';Save-PtSgFlowSession $session
        [pscustomobject]@{Session=$session;WindowsKey=$WindowsKey;AfterRelease=$session.Last;Output=$heldFacts.Output}
    }catch{
        $originalError=$_
        $originalError.Exception.Data['SgFlowReceipt']=$session.ReceiptPath
        $session.Failure=[pscustomobject]@{Stage='Hold';Message=$originalError.Exception.Message}
        try{Save-PtSgFlowSession $session}catch{$originalError.Exception.Data['SgReceiptFailure']=$_.Exception.Message}
        throw
    }
    finally{
        try{
            if(($Mode -eq 'Indicators' -or $session.Configuration.CloseOnRelease) -and
                (Get-PtShortcutGuidePresentation $session.GuideTarget).Kind -ne 'Hidden'){
                $session.Last=Wait-PtSgPresentation $session Hidden $TimeoutSeconds
            }
            Restore-PtShortcutGuideSession $session|Out-Null
        }
        catch{
            if($originalError){$originalError.Exception.Data['SgCleanupFailure']=$_.Exception.Message;[Console]::Error.WriteLine($_.Exception.Message)}
            else{throw}
        }
    }
}
#endregion

#region Entrypoint observations, Quick Access and Settings
function Get-PtSgEntryWindowState {
    param([Parameter(Mandatory)]$Target)
    Assert-PtWindowIdentity $Target
    if(-not ('PtSgEntryNative' -as [type])){
        Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class PtSgEntryNative {
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
    public static int Cloaked(long hwnd) {
        int value;
        Marshal.ThrowExceptionForHR(DwmGetWindowAttribute(new IntPtr(hwnd), 14, out value, sizeof(int)));
        return value;
    }
}
'@
    }
    $window=Get-PtNativeWindow -Hwnd $Target.hwnd
    [pscustomobject]@{Target=$Target;Visible=$window.Visible;Minimized=$window.Minimized
        Cloaked=[PtSgEntryNative]::Cloaked($Target.hwnd);Rect=$window.Rect
        ForegroundHwnd=[PtDesktop]::GetForegroundWindow().ToInt64()}
}

function Test-PtSgEntryForeground {
    param($State)
    $State.Visible -and -not $State.Minimized -and $State.Cloaked -eq 0 -and
        $State.ForegroundHwnd -eq $State.Target.hwnd -and
        $State.Rect.Right -gt $State.Rect.Left -and $State.Rect.Bottom -gt $State.Rect.Top
}

function Find-PtSgListenerStart {
    param([string]$Text,[datetime]$LogDate,[datetime]$ProcessStartTime)
    $timestamp=$null
    foreach($line in $Text -split '\r?\n'){
        if($line -match '^\[(\d{2}:\d{2}:\d{2}\.\d{7})\]'){
            $timestamp=$LogDate.Date.Add([TimeSpan]::ParseExact($Matches[1],'hh\:mm\:ss\.fffffff',[Globalization.CultureInfo]::InvariantCulture))
        }elseif($line.Trim() -in 'Shortcut Guide activation-event listener started.','Shortcut Guide show-event listener started.'){
            if($timestamp -and $timestamp -ge $ProcessStartTime){return $timestamp}
        }
    }
}

function Wait-PtShortcutGuideInitialized {
    <# .SYNOPSIS
    Observe this SG process's listener-start receipt after its startup Activate/Hide sequence, not merely HWND existence.
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)]$GuideTarget,[ValidateRange(0.5,20)][double]$TimeoutSeconds=10)
    Assert-PtWindowIdentity $GuideTarget
    $process=Get-Process -Id $GuideTarget.processId -ErrorAction Stop
    try{$started=$process.StartTime;$version=$process.FileVersion}finally{$process.Dispose()}
    $logRoot=Join-Path $env:LOCALAPPDATA "Microsoft\PowerToys\ShortcutGuide\Logs\$version"
    Wait-PtCondition -Description 'SG startup activation/hide and listener initialization' -TimeoutSeconds $TimeoutSeconds -Probe {
        Assert-PtWindowIdentity $GuideTarget
        if(Test-Path -LiteralPath $logRoot){
            foreach($file in @(Get-ChildItem -LiteralPath $logRoot -File -Filter '*.log')){
                if($file.Name -notmatch '(\d{4}-\d{2}-\d{2})\.log$'){continue}
                $date=[datetime]::ParseExact($Matches[1],'yyyy-MM-dd',[Globalization.CultureInfo]::InvariantCulture)
                if($date.Date -lt $started.Date){continue}
                $text=Read-PtSharedFileText -Path $file.FullName
                $listener=Find-PtSgListenerStart $text $date $started
                if($listener -and -not (Get-PtNativeWindow -Hwnd $GuideTarget.hwnd).Visible){
                    return [pscustomobject]@{GuideTarget=$GuideTarget;ProcessStarted=$started.ToString('o')
                        ListenerStarted=$listener.ToString('o');LogPath=$file.FullName;Hidden=$true}
                }
            }
        }
    }
}

function Wait-PtSgEntryState {
    param([scriptblock]$Probe,[scriptblock]$Ready,[string]$Description,[double]$TimeoutSeconds=5,
        [Collections.Generic.List[object]]$Observations)
    if($null -eq $Observations){$Observations=[Collections.Generic.List[object]]::new()}
    $watch=@{Signature='';Count=0}
    $entryStateProbe=$Probe
    $entryStateReady=$Ready
    try{
        Wait-PtCondition -Description $Description -TimeoutSeconds $TimeoutSeconds -PollMilliseconds 100 -Probe {
            $sample=& $entryStateProbe
            $signature=ConvertTo-Json -InputObject $sample -Depth 12 -Compress
            if($signature -cne $watch.Signature){$Observations.Add($sample)}
            if(& $entryStateReady $sample){
                $watch.Count=if($signature -ceq $watch.Signature){$watch.Count+1}else{1}
                $watch.Signature=$signature
                if($watch.Count -ge 2){$sample}
            }else{$watch.Signature=$signature;$watch.Count=0}
        }
    }catch{
        $_.Exception.Data['PtSgEntryObservations']=$Observations.ToArray()
        throw
    }
}

function Get-PtSgQuickAccessState {
    param([Parameter(Mandatory)]$QuickAccessTarget,[string[]]$ModuleName=@('Shortcut Guide'),[switch]$IncludeOffscreen)
    $state=Get-PtSgEntryWindowState $QuickAccessTarget
    $state|Add-Member NoteProperty ControlsObserved $false
    $state|Add-Member NoteProperty ButtonCount 0
    $state|Add-Member NoteProperty TileCount 0
    $state|Add-Member NoteProperty TileEnabled $false
    if(Test-PtSgEntryForeground $state){
        Initialize-PtUiAutomation
        $root=[Windows.Automation.AutomationElement]::FromHandle([IntPtr]$QuickAccessTarget.hwnd)
        $condition=[Windows.Automation.PropertyCondition]::new(
            [Windows.Automation.AutomationElement]::ControlTypeProperty,[Windows.Automation.ControlType]::Button)
        $allButtons=@($root.FindAll([Windows.Automation.TreeScope]::Descendants,$condition))
        $buttons=if($IncludeOffscreen){$allButtons}else{@($allButtons|Where-Object {-not $_.Current.IsOffscreen})}
        $tiles=@($buttons|Where-Object {$_.Current.Name -cin $ModuleName})
        if($tiles.Count -gt 1){throw 'Quick Access has more than one matching module tile; no arbitrary selection is allowed.'}
        $state.ControlsObserved=$true;$state.ButtonCount=$buttons.Count;$state.TileCount=$tiles.Count
        if($tiles.Count){$state.TileEnabled=$tiles[0].Current.IsEnabled}
    }
    $state
}

function Wait-PtShortcutGuideQuickAccess {
    [CmdletBinding()]
    param([Parameter(Mandatory)]$QuickAccessTarget,[Parameter(Mandatory)][bool]$Enabled,
        [string[]]$ModuleName=@('Shortcut Guide'),[switch]$IncludeOffscreen,[ValidateRange(0.5,15)][double]$TimeoutSeconds=5)
    Wait-PtSgEntryState -Description 'settled Quick Access module entry' -TimeoutSeconds $TimeoutSeconds `
        -Probe {Get-PtSgQuickAccessState $QuickAccessTarget $ModuleName -IncludeOffscreen:$IncludeOffscreen} -Ready {
            param($sample)
            Test-PtSgQuickAccessReady $sample $Enabled
        }
}

function Test-PtSgQuickAccessReady {
    param($State,[bool]$Enabled)
    (Test-PtSgEntryForeground $State) -and $State.ControlsObserved -and $State.ButtonCount -gt 0 -and
        $(if($Enabled){$State.TileCount -eq 1 -and $State.TileEnabled}else{$State.TileCount -eq 0 -or -not $State.TileEnabled})
}

function Get-PtSgSettingsLandingState {
    param([Parameter(Mandatory)]$SettingsTarget,$GuideTarget)
    $state=Get-PtSgEntryWindowState $SettingsTarget
    $state|Add-Member NoteProperty PageObserved $false
    $state|Add-Member NoteProperty ShortcutGuideSelected $false
    if($GuideTarget){
        Assert-PtWindowIdentity $GuideTarget
        $state|Add-Member NoteProperty GuideVisible (Get-PtNativeWindow -Hwnd $GuideTarget.hwnd).Visible
    }
    if(Test-PtSgEntryForeground $state){
        try{
            $page=Resolve-PtUiElement -Hwnd $SettingsTarget.hwnd -AutomationId ShortcutGuideNavItem -ControlType ListItem
            $state.PageObserved=$true
            $state.ShortcutGuideSelected=$page.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected
        }catch{
            if($_.Exception.Data['PtUiResolutionStatus'] -ne 'Missing'){throw}
        }
    }
    $state
}

function Invoke-PtShortcutGuideSettings {
    <# .SYNOPSIS
    Click the rail Settings action once, then observe the existing Settings window actually coming foreground.
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)]$Session,[Parameter(Mandatory)]$SettingsTarget,
        [string]$SettingsName='Settings',[ValidateRange(0.5,15)][double]$TimeoutSeconds=5)
    Assert-PtSgFlowSession $Session
    Assert-PtWindowIdentity $SettingsTarget
    if(-not $Session.ActivationIssued -or
        (Get-PtShortcutGuidePresentation $Session.GuideTarget).Kind -ne 'FullGuide' -or
        -not (Test-PtForeground -Hwnd $Session.GuideTarget.hwnd)){
        throw 'The owned full guide must be foreground before clicking its Settings action.'
    }
    $tree=Invoke-PtWinApp -Arguments @('inspect','--depth','18','-w',"$($Session.GuideTarget.hwnd)",'--json')|ConvertFrom-Json
    $items=@(Get-PtUiElements $tree|Where-Object {$_.type -eq 'ListItem' -and $_.name -ceq $SettingsName -and -not $_.isOffscreen})
    if($items.Count -ne 1 -or -not $items[0].selector){throw 'The visible Settings rail item is not uniquely identified.'}
    # The shipped rail handles Tapped; UIA Invoke alone need not dispatch that mouse action.
    Invoke-PtWinApp -Arguments @('click',$items[0].selector,'-w',"$($Session.GuideTarget.hwnd)")|Out-Null
    Wait-PtSgEntryState -Description 'Settings foreground with Shortcut Guide selected' -TimeoutSeconds $TimeoutSeconds `
        -Probe {Get-PtSgSettingsLandingState $SettingsTarget $Session.GuideTarget} -Ready {
            param($sample)
            (Test-PtSgEntryForeground $sample) -and $sample.PageObserved -and $sample.ShortcutGuideSelected
        }
}

function Save-PtSgEntryCapture {
    <# .SYNOPSIS
    Capture only the observed target over an owned opaque background. Never retry the action.
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)]$Attempt,[Parameter(Mandatory)][string]$Name,
        [Parameter(Mandatory)][scriptblock]$Probe,[Parameter(Mandatory)][scriptblock]$Ready,
        [Parameter(Mandatory)]$OpaqueBackgroundIdentity,[Parameter(Mandatory)]$Region,
        [ValidateRange(0.5,15)][double]$TimeoutSeconds=5)
    $clock=[Diagnostics.Stopwatch]::StartNew()
    $rejected=[Collections.Generic.List[object]]::new()
    $observations=[Collections.Generic.List[object]]::new()
    $image=$null
    try{
        do{
            $remaining=$TimeoutSeconds-$clock.Elapsed.TotalSeconds
            if($remaining -lt 0.1){throw 'Window did not settle for a valid passive capture before the observation timeout.'}
            $settled=Wait-PtSgEntryState -Description "$Name capture readiness" -Probe $Probe -Ready $Ready `
                -TimeoutSeconds $remaining -Observations $observations
            if(-not $image){$image=New-PtVerificationArtifactPath $Attempt "$Name.png"}
            try{
                $capture=Save-PtOwnedScreenshot -Path $image -WindowIdentity @($settled.Target) `
                    -OpaqueBackgroundIdentity $OpaqueBackgroundIdentity -Region $Region -Observe $Probe
            }catch{
                if($_.Exception.Data['PtCaptureStatus'] -ne 'ObservationChanged'){throw}
                # The owned capture helper discards unsafe pixels; reuse the empty reservation.
                continue
            }
            $before=$capture.before.observation.Observation
            $after=$capture.after.observation.Observation
            if($before.Target.hwnd -ne $settled.Target.hwnd -or $after.Target.hwnd -ne $settled.Target.hwnd -or
                -not (& $Ready $before) -or -not (& $Ready $after)){
                $rejected.Add((Add-PtVerificationArtifact $Attempt $image Evidence 'Capture no longer satisfies target readiness'))
                $rejected.Add((Add-PtVerificationArtifact $Attempt "$image.state.json" Evidence 'Capture readiness mismatch'))
                $image=$null
                continue
            }
            $photo=Add-PtVerificationArtifact $Attempt $image Screenshot 'Settled target and unchanged before/after passive capture'
            $sidecar=Add-PtVerificationArtifact $Attempt "$image.state.json" Evidence 'Settled capture state'
            return [pscustomobject]@{State=$after;Screenshot=$photo;StateEvidence=$sidecar
                RejectedCaptures=$rejected.ToArray();Observations=$observations.ToArray()}
        }while($clock.Elapsed.TotalSeconds -lt $TimeoutSeconds)
        throw 'Window did not settle for a valid passive capture before the observation timeout.'
    }catch{
        $_.Exception.Data['PtSgEntryObservations']=$observations.ToArray()
        $_.Exception.Data['PtRejectedCaptures']=$rejected.ToArray()
        $failure=$_
        try{
            $path=New-PtVerificationArtifactPath $Attempt "$Name-observations.json"
            Write-PtAtomicText -Path $path -Content (ConvertTo-Json -InputObject $observations.ToArray() -Depth 20)
            $failure.Exception.Data['PtSgEntryObservationEvidence']=Add-PtVerificationArtifact $Attempt $path Evidence 'Actual window states before capture timeout/error'
        }catch{$failure.Exception.Data['PtEntryEvidenceFailure']=$_.Exception.Message;[Console]::Error.WriteLine($_.Exception.Message)}
        throw $failure
    }
}
#endregion

#region Taskbar slot discovery and guarded Win+N routing
function Get-PtTaskbarSlotKeyCode {
    param([Parameter(Mandatory)][ValidateRange(1,10)][int]$Slot)
    if ($Slot -eq 10) { return [uint16]0x30 }
    return [uint16](0x30 + $Slot)
}

function Get-PtTaskbarSurface {
    Initialize-PtUiAutomation
    Initialize-PtTaskbarNative
    $taskbars = @(Get-PtNativeWindow -ClassName Shell_TrayWnd -Visible)
    if ($taskbars.Count -ne 1) { throw 'Expected exactly one visible primary taskbar.' }
    $window = $taskbars[0]
    $dpi = [PtDesktop]::SetThreadDpiAwarenessContext([IntPtr](-4))
    if ($dpi -eq [IntPtr]::Zero) { throw 'Cannot establish physical taskbar coordinates.' }
    try {
        $monitor = [PtTaskbarNative]::PrimaryMonitor($window.Hwnd)
        $root = [Windows.Automation.AutomationElement]::FromHandle([IntPtr]$window.Hwnd)
        $condition = [Windows.Automation.PropertyCondition]::new(
            [Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::Button)
        $apps = @(foreach ($element in $root.FindAll([Windows.Automation.TreeScope]::Descendants, $condition)) {
            $current = $element.Current
            if ($current.AutomationId.StartsWith('Appid:', [StringComparison]::Ordinal)) {
                $rect = $current.BoundingRectangle
                [pscustomobject]@{
                    AutomationId = $current.AutomationId; Offscreen = $current.IsOffscreen
                    RuntimeId = @($element.GetRuntimeId())
                    X = $rect.X; Y = $rect.Y; Width = $rect.Width; Height = $rect.Height
                }
            }
        })
        [pscustomobject]@{ Taskbar = (Get-PtWindowIdentity $window.Hwnd); Rect = $window.Rect; Monitor = $monitor; Apps = $apps }
    } finally { [void][PtDesktop]::SetThreadDpiAwarenessContext($dpi) }
}

function ConvertTo-PtTaskbarSlots {
    [CmdletBinding()]
    param([Parameter(Mandatory)]$Surface)
    $rect = $Surface.Rect
    $monitor = $Surface.Monitor
    if ($Surface.Taskbar.hwnd -le 0 -or $Surface.Taskbar.className -cne 'Shell_TrayWnd' -or
        $rect.Right -le $rect.Left -or $rect.Bottom -le $rect.Top -or
        ($rect.Right - $rect.Left) -le ($rect.Bottom - $rect.Top) -or
        $rect.Left -lt $monitor.Left -or $rect.Right -gt $monitor.Right -or
        $rect.Top -lt $monitor.Top -or $rect.Bottom -gt $monitor.Bottom -or
        ($rect.Top -ne $monitor.Top -and $rect.Bottom -ne $monitor.Bottom)) {
        throw 'Only a fully visible horizontal primary taskbar is supported.'
    }
    $ids = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    $apps = @($Surface.Apps | Sort-Object X)
    if (-not $apps.Count) { throw 'No taskbar app slots were observed.' }
    $slots = @()
    $right = $rect.Left
    $rowTop = $rect.Top
    $rowBottom = $rect.Bottom
    foreach ($app in $apps) {
        if ($app.AutomationId -cnotmatch '^Appid: .+$' -or -not $ids.Add($app.AutomationId)) {
            throw 'Wrong or duplicate taskbar app identity; never infer a group from its caption.'
        }
        foreach ($value in @($app.X,$app.Y,$app.Width,$app.Height)) {
            if ($null -eq $value -or -not [double]::IsFinite([double]$value)) { throw 'Non-finite taskbar slot geometry.' }
        }
        if ($app.Offscreen -or $app.Width -le 0 -or $app.Height -le 0 -or
            $app.X -lt $right -or $app.Y -lt $rect.Top -or
            $app.X + $app.Width -gt $rect.Right -or $app.Y + $app.Height -gt $rect.Bottom) {
            $err = [Management.Automation.ErrorRecord]::new(
                [InvalidOperationException]::new('Taskbar slot geometry is zero, overlapping, offscreen or outside the primary taskbar.'),
                'PtTaskbarGeometryUnavailable', [Management.Automation.ErrorCategory]::ResourceUnavailable, $Surface.Taskbar)
            $PSCmdlet.ThrowTerminatingError($err)
        }
        $rowTop = [Math]::Max($rowTop, $app.Y)
        $rowBottom = [Math]::Min($rowBottom, $app.Y + $app.Height)
        if ($rowTop -ge $rowBottom) { throw 'Multiple taskbar rows are unsupported.' }
        $right = $app.X + $app.Width
        $slotNumber = $slots.Count + 1
        $slots += [pscustomobject]@{
            Slot = $slotNumber
            KeyCode = if ($slotNumber -le 10) { Get-PtTaskbarSlotKeyCode -Slot $slotNumber } else { $null }
            AutomationId = $app.AutomationId
            AppId = $app.AutomationId.Substring(7)
            X = $app.X; Y = $app.Y; Width = $app.Width; Height = $app.Height
            CenterX = [int][Math]::Floor($app.X + $app.Width / 2)
            CenterY = [int][Math]::Floor($app.Y + $app.Height / 2)
        }
    }
    [pscustomobject]@{
        Taskbar = $Surface.Taskbar; CoordinateSpace = 'Physical'
        ObservedAtUtc = [DateTime]::UtcNow.ToString('o')
        Bounds = $rect; Apps = $slots
    }
}

function Get-PtTaskbarSlots {
    <# .SYNOPSIS
    Fresh, shallow physical app identities/slots on the visible horizontal primary taskbar.
    #>
    param()
    ConvertTo-PtTaskbarSlots (Get-PtTaskbarSurface)
}

function Find-PtTaskbarSlot {
    <# .SYNOPSIS
    Resolve exactly one routable taskbar slot (1..10) matching -AppIdPattern.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$AppIdPattern,
        $Slots
    )
    $snapshot = if ($Slots) { $Slots } else { Get-PtTaskbarSlots }
    $matches = @($snapshot.Apps | Where-Object { $_.AppId -match $AppIdPattern })
    if ($matches.Count -ne 1) {
        throw "Expected exactly one taskbar slot matching '$AppIdPattern'; found $($matches.Count)."
    }
    if ($matches[0].Slot -lt 1 -or $matches[0].Slot -gt 10) {
        throw "Matched taskbar slot $($matches[0].Slot) for '$($matches[0].AppId)' is outside Win+1..0 routable slots (1..10)."
    }
    $matches[0]
}

function Test-PtTaskbarKeyDown {
    param([int]$Key)
    (([PtChord]::GetAsyncKeyState($Key) -band 0x8000) -ne 0)
}

function Assert-PtTaskbarInputIdle {
    param([int]$HeldWindowsKey = 0)
    foreach ($key in @(1,2,4,5,6,0x10,0x11,0x12,0x5B,0x5C,0xA0,0xA1,0xA2,0xA3,0xA4,0xA5) + (0x30..0x39)) {
        if ($key -eq $HeldWindowsKey) { continue }
        if (Test-PtTaskbarKeyDown $key) { throw "Input state is not idle before taskbar routing (VK $key is held)." }
    }
    if ($HeldWindowsKey -and -not (Test-PtTaskbarKeyDown $HeldWindowsKey)) { throw 'The specified Windows key is not held.' }
    Get-PtForegroundWindow | Out-Null
}

function Invoke-PtTaskbarSlot {
    <# .SYNOPSIS
    Route a guarded Win+N (slot 1..10 -> keys 1..9, 0) to one exact owned window identity.
    Returns observed routing facts, never a product PASS.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][ValidateRange(1,10)][int]$Slot,
        [Parameter(Mandatory)][ValidateNotNull()]$TargetIdentity,
        [string]$ExpectedAppId,
        [switch]$WhileWindowsHeld,
        [ValidateSet(0x5B,0x5C)][int]$WindowsKey = 0x5B,
        [ValidateNotNull()]$AllowedForegroundTarget,
        [ValidateRange(0.5,30)][double]$TimeoutSeconds = 4
    )
    $hasAllowedForeground = $PSBoundParameters.ContainsKey('AllowedForegroundTarget')
    if ($hasAllowedForeground -and -not $WhileWindowsHeld) { throw 'AllowedForegroundTarget requires -WhileWindowsHeld.' }
    $keyCode = Get-PtTaskbarSlotKeyCode -Slot $Slot
    $validateAllowedForeground = {
        if ($hasAllowedForeground) {
            Assert-PtWindowIdentity $AllowedForegroundTarget
            if ((Get-PtForegroundWindow).Hwnd -ne $AllowedForegroundTarget.hwnd) {
                throw 'Allowed foreground target is not the current foreground window.'
            }
        }
    }
    $assertSlot = {
        $slots = Get-PtTaskbarSlots
        $entry = @($slots.Apps | Where-Object Slot -eq $Slot)
        if ($entry.Count -ne 1) { throw "Taskbar slot $Slot was not observed; no digit sent." }
        if ($ExpectedAppId -and $entry[0].AppId -cne $ExpectedAppId) {
            throw "Taskbar slot $Slot AppId mismatch: expected '$ExpectedAppId', observed '$($entry[0].AppId)'."
        }
        $entry[0]
    }
    $held = if ($WhileWindowsHeld) { $WindowsKey } else { 0 }
    Assert-PtTaskbarInputIdle -HeldWindowsKey $held
    & $validateAllowedForeground
    Assert-PtWindowIdentity $TargetIdentity
    $beforeEntry = & $assertSlot
    $priorForeground = (Get-PtForegroundWindow).Hwnd
    if ($priorForeground -eq $TargetIdentity.hwnd) {
        throw 'Target is already foreground; Win+digit could minimize it instead of proving routing.'
    }
    $route = {
        Assert-PtTaskbarInputIdle -HeldWindowsKey $WindowsKey
        & $validateAllowedForeground
        $freshEntry = & $assertSlot
        if ($freshEntry.AppId -cne $beforeEntry.AppId) { throw 'Slot AppId changed before digit input.' }
        Send-PtChord -Key $keyCode | Out-Null
        Wait-PtCondition -Description "exact routed foreground HWND $($TargetIdentity.hwnd)" `
            -TimeoutSeconds $TimeoutSeconds -PollMilliseconds 50 -Probe {
            Assert-PtWindowIdentity $TargetIdentity
            if (-not (Test-PtTaskbarKeyDown $WindowsKey)) { throw 'Windows key was released before routing observation.' }
            $fgHwnd = try { (Get-PtForegroundWindow).Hwnd } catch {
                if ($_.Exception.Message -match 'No foreground window') { 0L } else { throw }
            }
            $fgHwnd -eq $TargetIdentity.hwnd
        } | Out-Null
    }
    if ($WhileWindowsHeld) {
        & $route
    } else {
        Invoke-PtHeldKeys -Keys @([uint16]$WindowsKey) -KeyDownDelayMilliseconds 0 -Action {
            Wait-PtCondition -Description 'owned Windows-key down' -TimeoutSeconds 1 -PollMilliseconds 10 -Probe {
                Test-PtTaskbarKeyDown $WindowsKey
            } | Out-Null
            & $route
        }
    }
    Assert-PtTaskbarInputIdle -HeldWindowsKey $held
    $afterEntry = & $assertSlot
    if ($afterEntry.AppId -cne $beforeEntry.AppId -or (Get-PtForegroundWindow).Hwnd -ne $TargetIdentity.hwnd) {
        throw 'Target mapping or foreground changed after routing.'
    }
    [pscustomobject]@{
        Slot = $Slot
        KeyCode = $keyCode
        AppId = $beforeEntry.AppId
        Target = $TargetIdentity
        ForegroundHwnd = $TargetIdentity.hwnd
        PriorForegroundHwnd = $priorForeground
        WindowsKey = $WindowsKey
        WhileWindowsHeld = [bool]$WhileWindowsHeld
        WindowsHeldAfter = (Test-PtTaskbarKeyDown $WindowsKey)
        AllowedForegroundTarget = $AllowedForegroundTarget
    }
}
#endregion
