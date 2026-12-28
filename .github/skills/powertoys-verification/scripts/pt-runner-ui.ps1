#requires -Version 7.2
foreach($dependency in 'pt-file-io','pt-verification-report','pt-uia','pt-state-snapshot','pt-sendinput-chord'){. "$PSScriptRoot\$dependency.ps1"}

function Invoke-PtRunnerTrayRightClick {
    param([Parameter(Mandatory)]$Target,[Parameter(Mandatory)]$Icon)
    Initialize-PtTaskbarNative
    if([PtDesktop]::GetForegroundWindow() -eq [IntPtr]::Zero){throw 'An attached interactive desktop is required for the tray gesture.'}
    if([PtTaskbarNative]::RightButtonDown() -or [PtTaskbarNative]::LeftButtonDown()){throw 'A mouse button is already held; no input issued.'}
    Assert-PtWindowIdentity $Target
    $element=Resolve-PtUiElement -Hwnd $Target.hwnd -Name $Icon.name -ControlType Button
    $rect=$element.Current.BoundingRectangle
    if($element.Current.IsOffscreen -or -not $element.Current.IsEnabled -or $rect.Width -le 0 -or $rect.Height -le 0){
        throw 'The actual tray icon is not a usable pointer target.'
    }
    $x=[int][Math]::Floor($rect.Left+$rect.Width/2);$y=[int][Math]::Floor($rect.Top+$rect.Height/2)
    if([PtTaskbarNative]::PointWindow($x,$y) -ne $Target.hwnd){throw 'The tray icon is covered by a different native window.'}
    if((Send-PtTaskbarMouse -Kind Move -X $x -Y $y) -ne 1){throw 'Tray pointer input was not accepted.'}
    Wait-PtCondition -Description 'actual pointer at the observed tray icon' -TimeoutSeconds 2 -PollMilliseconds 25 -Probe {
        $point=Get-PtTaskbarPointer
        $point.X -eq $x -and $point.Y -eq $y
    }|Out-Null
    Assert-PtWindowIdentity $Target
    if([PtTaskbarNative]::PointWindow($x,$y) -ne $Target.hwnd){throw 'Tray hit receiver changed after pointer movement.'}
    $fresh=Resolve-PtUiElement -Hwnd $Target.hwnd -Name $Icon.name -ControlType Button
    $actual=$fresh.Current.BoundingRectangle
    if($fresh.Current.IsOffscreen -or -not $fresh.Current.IsEnabled -or
        $actual.Left -ne $rect.Left -or $actual.Top -ne $rect.Top -or
        $actual.Width -ne $rect.Width -or $actual.Height -ne $rect.Height -or
        [PtTaskbarNative]::PointWindow($x,$y) -ne $Target.hwnd){
        throw 'The unique tray target moved or became covered before the gesture.'
    }
    $pressed=$false;$failure=$null
    try{
        if([PtTaskbarNative]::RightButtonDown() -or [PtTaskbarNative]::LeftButtonDown()){throw 'Mouse button state changed before the gesture.'}
        if((Send-PtTaskbarMouse -Kind RightDown) -ne 1){throw 'Tray right-button down was not accepted.'}
        $pressed=$true
    }catch{$failure=$_}
    finally{
        if($pressed){
            try{
                if((Send-PtTaskbarMouse -Kind RightUp) -ne 1){throw 'Tray right-button release was not accepted.'}
                Wait-PtCondition -Description 'injected right button released' -TimeoutSeconds 2 -PollMilliseconds 25 -Probe {
                    -not [PtTaskbarNative]::RightButtonDown()
                }|Out-Null
            }catch{if($failure){$failure.Exception.Data['RightButtonReleaseFailure']=$_.Exception.Message}else{$failure=$_}}
        }
    }
    if($failure){throw $failure}
    [pscustomobject]@{Method='UIA target plus native SendInput right-click';Target=$Target;Name=$Icon.name;X=$x;Y=$y
        Guard='Unique live Button, stable bounds and native root hit receiver; no UIA point-child assumption'}
}

function Find-PtRunnerTrayControl {
    param([Parameter(Mandatory)]$Target,[Parameter(Mandatory)][string]$Query,
        [ValidateSet('Button','MenuItem')][string]$Type='Button',[switch]$RunnerIcon)
    Assert-PtWindowIdentity $Target
    $arguments=@('search',$Query,'-w',"$($Target.hwnd)",'--type',$Type,'--max','100','--json')
    if($RunnerIcon){$arguments+=@('--class-name','SystemTray.NormalButton')}
    $result=ConvertFrom-PtReportJson (Invoke-PtWinApp -Arguments $arguments -AllowNoMatches)
    if($result.hasMore -ne $false -or $result.matchCount -ne @($result.matches).Count){
        throw 'Tray query is incomplete; no action permitted.'
    }
    $matches=@($result.matches)
    if($RunnerIcon){$matches=@($matches|Where-Object {$_.name -match '^PowerToys v[0-9]'})}
    if($matches.Count -gt 1){throw 'Ambiguous tray control; no first-match action permitted.'}
    if($matches.Count -eq 1){
        if(-not $matches[0].isEnabled -or $matches[0].isOffscreen -or
            $matches[0].width -le 0 -or $matches[0].height -le 0){return}
        $matches[0]
    }
}

function Get-PtRunnerTrayOverflow {
    @(Get-PtNativeWindow -ClassName TopLevelWindowForOverflowXamlIsland -Visible |
        Where-Object {-not (Test-PtWindowCloaked -Hwnd $_.Hwnd)})
}

function Close-PtRunnerTrayOverflow {
    param([Parameter(Mandatory)]$Taskbar,[Parameter(Mandatory)]$Overflow,
        [string]$OverflowButtonName='Show Hidden Icons',[string]$ClosedButtonName,[double]$TimeoutSeconds=8)
    if(-not $ClosedButtonName){$ClosedButtonName=$OverflowButtonName}
    $visible=@(Get-PtRunnerTrayOverflow|Where-Object Hwnd -EQ $Overflow.hwnd)
    if(-not $visible.Count){return [pscustomobject]@{Hidden=$true;AlreadyHidden=$true}}
    Assert-PtWindowIdentity $Overflow
    Assert-PtWindowIdentity $Taskbar
    $gesture=Invoke-PtRunnerOverflowDismissClick -Taskbar $Taskbar -Overflow $Overflow -ClosedButtonName $ClosedButtonName
    Wait-PtCondition -Description 'owned tray overflow hidden' -TimeoutSeconds $TimeoutSeconds -Probe {
        @(Get-PtRunnerTrayOverflow|Where-Object Hwnd -EQ $Overflow.hwnd).Count -eq 0
    }|Out-Null
    [pscustomobject]@{Hidden=$true;AlreadyHidden=$false;Gesture=$gesture}
}

function Invoke-PtRunnerOverflowDismissClick {
    param($Taskbar,$Overflow,[string]$ClosedButtonName)
    Initialize-PtTaskbarNative
    Initialize-PtUiAutomation
    if([PtDesktop]::GetForegroundWindow() -eq [IntPtr]::Zero){throw 'An attached interactive desktop is required for popup dismissal.'}
    if([PtTaskbarNative]::LeftButtonDown() -or [PtTaskbarNative]::RightButtonDown()){throw 'A mouse button is held before popup dismissal.'}
    $root=[Windows.Automation.AutomationElement]::FromHandle([IntPtr][long]$Taskbar.hwnd)
    $condition=[Windows.Automation.AndCondition]::new(
        [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ControlTypeProperty,[Windows.Automation.ControlType]::Button),
        [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ClassNameProperty,'SystemTray.NormalButton'))
    $buttons=@($root.FindAll([Windows.Automation.TreeScope]::Descendants,$condition)|Where-Object {
        $_.Current.Name.StartsWith($ClosedButtonName,[StringComparison]::Ordinal)
    })
    $button=Select-PtUniqueUiElement -Elements $buttons -Description 'owned overflow control'
    if(-not @(Get-PtRunnerTrayOverflow|Where-Object Hwnd -EQ $Overflow.hwnd).Count){return [pscustomobject]@{Pressed=$false;Reason='Popup already closed before pointer move'}}
    $rect=$button.Current.BoundingRectangle
    if($button.Current.IsOffscreen -or -not $button.Current.IsEnabled -or $rect.Width -le 0 -or $rect.Height -le 0){
        throw 'Overflow dismissal control is not usable.'
    }
    $x=[int][Math]::Floor($rect.Left+$rect.Width/2);$y=[int][Math]::Floor($rect.Top+$rect.Height/2)
    if([PtTaskbarNative]::PointWindow($x,$y) -ne $Taskbar.hwnd){throw 'Overflow dismissal control is covered.'}
    if((Send-PtTaskbarMouse -Kind Move -X $x -Y $y) -ne 1){throw 'Dismissal pointer move was not accepted.'}
    Wait-PtCondition -Description 'pointer on the actual overflow control' -TimeoutSeconds 2 -PollMilliseconds 25 -Probe {
        $point=Get-PtTaskbarPointer;$point.X -eq $x -and $point.Y -eq $y
    }|Out-Null
    if(-not @(Get-PtRunnerTrayOverflow|Where-Object Hwnd -EQ $Overflow.hwnd).Count){
        return [pscustomobject]@{Pressed=$false;Reason='Popup closed before the pointer action'}
    }
    Assert-PtWindowIdentity $Taskbar
    $actual=$button.Current.BoundingRectangle
    if($button.Current.IsOffscreen -or -not $button.Current.IsEnabled -or
        -not $button.Current.Name.StartsWith($ClosedButtonName,[StringComparison]::Ordinal) -or
        $actual.Left -ne $rect.Left -or $actual.Top -ne $rect.Top -or
        $actual.Width -ne $rect.Width -or $actual.Height -ne $rect.Height -or
        [PtTaskbarNative]::PointWindow($x,$y) -ne $Taskbar.hwnd){throw 'Overflow dismissal target changed before input.'}
    $pressed=$false
    try{
        if([PtTaskbarNative]::LeftButtonDown() -or [PtTaskbarNative]::RightButtonDown()){throw 'Mouse button state changed before dismissal.'}
        if(-not @(Get-PtRunnerTrayOverflow|Where-Object Hwnd -EQ $Overflow.hwnd).Count){
            return [pscustomobject]@{Pressed=$false;Reason='Popup closed before button-down'}
        }
        if((Send-PtTaskbarMouse -Kind Down) -ne 1){throw 'Dismissal button-down was not accepted.'}
        $pressed=$true
    }finally{
        if($pressed -and (Send-PtTaskbarMouse -Kind Up) -ne 1){throw 'Dismissal button release was not accepted.'}
    }
    Wait-PtCondition -Description 'dismissal button released' -TimeoutSeconds 2 -PollMilliseconds 25 -Probe {
        -not [PtTaskbarNative]::LeftButtonDown()
    }|Out-Null
    [pscustomobject]@{Pressed=$true;Method='State-checked physical chevron click';X=$x;Y=$y}
}

function Invoke-PtRunnerTrayCommand {
    <#
    .SYNOPSIS
    Invoke a real Runner-owned tray menu item through winapp; no WM_COMMAND/WM_CLOSE substitute.
    .NOTES
    Requires an interactive Windows 11 desktop and a visible or overflowed Runner icon.
    Command IDs are the native menu AutomationIds, not commands sent directly to the window.
    Existing open menus/overflow are not adopted. Only this operation's popup is dismissed.
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)]$State,[Parameter(Mandatory)]
        [ValidateSet('Exit','Settings','QuickAccess')][string]$Command,
        [ValidateNotNullOrEmpty()][string]$OverflowButtonName='Show Hidden Icons',
        [scriptblock]$Observe,[object[]]$ObservationArguments=@(),
        [ValidateRange(0.1,30)][double]$TimeoutSeconds=8)
    Assert-PtRunnerRestartIdentity $State.Runner
    if(@(Get-PtNativeWindow -ProcessId $State.Runner.processId -ClassName '#32768' -Visible).Count -or
        @(Get-PtRunnerTrayOverflow).Count){throw 'An existing tray menu/overflow must be preserved or dismissed before this operation.'}
    $bars=@(Get-PtNativeWindow -ClassName Shell_TrayWnd -Visible)
    if($bars.Count -ne 1){throw 'Exactly one primary taskbar is required.'}
    $bar=Get-PtWindowIdentity $bars[0].Hwnd
    $desktop=Get-PtDesktopSnapshot
    $overflow=$null;$menu=$null;$failure=$null;$issued=$false;$result=$null;$closedButtonName=$null
    try{
        $owner=$bar
        $icon=Find-PtRunnerTrayControl -Target $owner -Query 'PowerToys v' -RunnerIcon
        if(-not $icon){
            $toggle=Find-PtRunnerTrayControl -Target $bar -Query $OverflowButtonName
            if(-not $toggle){throw 'Runner icon and hidden-icons control are unavailable; no preference was changed.'}
            $closedButtonName=$toggle.name
            Invoke-PtWinApp -Arguments @('invoke',$toggle.selector,'-w',"$($bar.hwnd)",'--action','invoke','--json')|Out-Null
            $overflow=Wait-PtCondition -Description 'the newly opened tray overflow' -TimeoutSeconds $TimeoutSeconds -Probe {
                $found=@(Get-PtRunnerTrayOverflow)
                if($found.Count -gt 1){throw 'Ambiguous new tray overflow.'}
                if($found.Count -eq 1){Get-PtWindowIdentity $found[0].Hwnd}
            }
            $owner=$overflow
            $icon=Wait-PtCondition -Description 'the exact PowerToys Runner icon, not Awake or a taskbar app button' `
                -TimeoutSeconds $TimeoutSeconds -Probe {
                    Find-PtRunnerTrayControl -Target $owner -Query 'PowerToys v' -RunnerIcon
                }
        }
        Assert-PtRunnerRestartIdentity $State.Runner
        $gesture=Invoke-PtRunnerTrayRightClick -Target $owner -Icon $icon
        $menu=Wait-PtCondition -Description 'one actual menu owned by the attested Runner' -TimeoutSeconds $TimeoutSeconds -Probe {
            $found=@(Get-PtNativeWindow -ProcessId $State.Runner.processId -ClassName '#32768' -Visible)
            if($found.Count -gt 1){throw 'Ambiguous Runner context menu.'}
            if($found.Count -eq 1){Get-PtWindowIdentity $found[0].Hwnd}
        }
        $id=switch($Command){'Exit'{'40001'} 'Settings'{'40002'} 'QuickAccess'{'40006'}}
        $item=Find-PtRunnerTrayControl -Target $menu -Query $id -Type MenuItem
        if(-not $item -or -not $item.isInvokable -or $item.automationId -cne $id){
            throw "The actual $Command menu item does not expose the expected Invoke operation."
        }
        Assert-PtRunnerRestartIdentity $State.Runner
        $result=[pscustomobject]@{Command=$Command;Runner=$State.Runner;IconName=$icon.name
            Menu=$menu;AutomationId=$id;Caption=$item.name;OverflowOpened=($null -ne $overflow);Gesture=$gesture}
        Invoke-PtWinApp -Arguments @('invoke',$item.selector,'-w',"$($menu.hwnd)",'--action','invoke','--json')|Out-Null
        $issued=$true
        if($Observe){$result|Add-Member NoteProperty Observation @(& $Observe $result @ObservationArguments)}
    }catch{$failure=$_}
    finally{
        try{
            if(-not $issued -and $menu -and [PtDesktop]::IsWindow([IntPtr][long]$menu.hwnd)){
                Assert-PtWindowIdentity $menu
                $foreground=Get-PtForegroundWindow
                if($foreground.ProcessId -ne $State.Runner.processId){throw 'Cannot safely cancel the owned menu after foreground changed.'}
                Send-PtChord -Key 0x1B|Out-Null
                Wait-PtCondition -Description 'owned Runner menu cancellation' -TimeoutSeconds $TimeoutSeconds -Probe {
                    @(Get-PtNativeWindow -ProcessId $State.Runner.processId -ClassName '#32768' -Visible).Count -eq 0
                }|Out-Null
            }
            if($overflow){
                $closed=Close-PtRunnerTrayOverflow -Taskbar $bar -Overflow $overflow -OverflowButtonName $OverflowButtonName -ClosedButtonName $closedButtonName -TimeoutSeconds $TimeoutSeconds
                if($result){$result|Add-Member NoteProperty OverflowCleanup $closed}
            }
        }catch{if($failure){$failure.Exception.Data['TrayCleanupFailure']=$_.Exception.Message}else{$failure=$_}}
        try{
            if(('PtTaskbarNative' -as [type]) -and ([PtTaskbarNative]::RightButtonDown() -or [PtTaskbarNative]::LeftButtonDown())){
                throw 'Mouse-button state remains held; refusing pointer restoration until release is resolved.'
            }
            Restore-PtPointerPosition $desktop.pointer|Out-Null
        }catch{if($failure){$failure.Exception.Data['TrayPointerCleanupFailure']=$_.Exception.Message}else{$failure=$_}}
    }
    if($failure){$failure.Exception.Data['TrayCommandReceipt']=$result;throw $failure}
    $result
}

function Get-PtRunnerShellLaunchTarget {
    <#.SYNOPSIS
    Resolve the installed Start menu shortcut before exit; never guess an installation or elevation.
    #>
    param([Parameter(Mandatory)]$State)
    if($State.Elevated){throw 'Normal tray restart currently requires a non-elevated Runner; use the real product restart action for elevation-sensitive coverage.'}
    $settings=Get-PtSettings
    if($null -eq $settings -or $settings.run_elevated -isnot [bool] -or $settings.run_elevated){
        throw 'Normal shortcut launch must not request elevation; inspect the actual startup preference before exit.'
    }
    $shell=New-Object -ComObject WScript.Shell
    try{
        $matches=@(foreach($root in @(
            (Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs'),
            (Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs'))){
            foreach($file in @(Get-ChildItem -LiteralPath $root -File -Filter '*PowerToys*.lnk' -Recurse -ErrorAction Stop)){
                $link=$shell.CreateShortcut($file.FullName)
                try{
                    if($link.TargetPath -ieq $State.Runner.path -and [string]::IsNullOrWhiteSpace($link.Arguments)){
                        $bytes=[IO.File]::ReadAllBytes($file.FullName)
                        if($bytes.Length -lt 76 -or [BitConverter]::ToUInt32($bytes,0) -ne 0x4C){
                            throw 'Installed shortcut has an invalid Shell Link header.'
                        }
                        if(([BitConverter]::ToUInt32($bytes,20) -band 0x2000) -ne 0){
                            throw 'Installed shortcut requests elevation; normal restart will not silently approve it.'
                        }
                        [pscustomobject]@{Shortcut=$file.FullName;Target=$link.TargetPath
                            Sha256=(Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash}
                    }
                }finally{[void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($link)}
            }
        })
    }finally{[void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($shell)}
    if($matches.Count -ne 1){throw 'Exactly one installed no-argument PowerToys shortcut matching the attested executable is required before exit.'}
    $matches[0]
}

function Invoke-PtRunnerShellLaunch {
    param([Parameter(Mandatory)]$Target)
    if((Get-FileHash -LiteralPath $Target.Shortcut -Algorithm SHA256 -ErrorAction Stop).Hash -cne $Target.Sha256){
        throw 'Installed shortcut changed after preflight; no launch issued.'
    }
    $shell=New-Object -ComObject Shell.Application
    $folder=$null;$item=$null
    try{
        $folder=$shell.NameSpace([IO.Path]::GetDirectoryName($Target.Shortcut))
        if(-not $folder){throw 'Windows Shell could not resolve the installed shortcut folder.'}
        $item=$folder.ParseName([IO.Path]::GetFileName($Target.Shortcut))
        if(-not $item){throw 'Windows Shell could not resolve the attested shortcut.'}
        $item.InvokeVerb('open')
        [pscustomobject]@{Method='Windows Shell shortcut Open';Shortcut=$Target.Shortcut;Target=$Target.Target}
    }finally{
        foreach($value in @($item,$folder,$shell)){
            if($null -ne $value){[void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($value)}
        }
    }
}

function Get-PtRunnerRestartState {
    param()
    foreach($dep in @(@{N='Get-PtLifecycleRunner';F='pt-module-lifecycle'},@{N='Test-ProcessElevated';F='pt-admin-probe'})){
        if(-not (Get-Command $dep.N -ErrorAction Ignore)){. "$PSScriptRoot\$($dep.F).ps1"}
    }
    $runner=Get-PtLifecycleRunner
    $elevated=Test-ProcessElevated -ProcessId $runner.processId
    if($elevated -isnot [bool]){throw 'Cannot establish Runner elevation before restart.'}
    $root=[IO.Path]::GetDirectoryName($runner.path).TrimEnd('\')+'\'
    $processes=@($runner)+@(foreach($process in @(Get-Process|Where-Object {
        $_.ProcessName -like 'PowerToys.*' -and $_.SessionId -eq $runner.sessionId
    })){
        $identity=Get-PtLifecycleProcessIdentity $process -AllowExited
        if($identity -and $identity.path.StartsWith($root,[StringComparison]::OrdinalIgnoreCase)){$identity}
    })
    $hosts=@(Get-PtNativeWindow -ProcessId $runner.processId -ClassName 'PToyTrayIconWindow')
    if($hosts.Count -ne 1){throw 'Exactly one native Runner tray host is required before restart.'}
    $children=@(Get-CimInstance Win32_Process -Filter "ParentProcessId=$($runner.processId)" -ErrorAction Stop |
        Select-Object -ExpandProperty ProcessId)
    [pscustomobject]@{
        Runner=$runner;Elevated=$elevated;Host=Get-PtWindowIdentity $hosts[0].Hwnd
        ImageHash=(Get-FileHash -LiteralPath $runner.path -Algorithm SHA256 -ErrorAction Stop).Hash
        Processes=$processes
        ChildProcesses=@($processes|Where-Object processId -In $children)
        VisibleWindows=@(foreach($identity in $processes){
            foreach($window in @(Get-PtNativeWindow -ProcessId $identity.processId -Visible)){
                if(-not (Test-PtWindowCloaked -Hwnd $window.Hwnd)){
                    Get-PtWindowIdentity $window.Hwnd
                }
            }
        })
    }
}

function Assert-PtRunnerRestartIdentity {
    param([Parameter(Mandatory)]$Expected)
    $actual=Get-PtLifecycleProcessProbe -ProcessId $Expected.processId
    if(-not $actual -or $actual.processStartTicks -ne $Expected.processStartTicks -or
        $actual.path -ine $Expected.path -or $actual.sessionId -ne $Expected.sessionId){
        throw 'Runner restart target exited or changed identity; no restart action was sent.'
    }
}

function Assert-PtRunnerRestartResources {
    param([Parameter(Mandatory)]$State)
    Assert-PtProcessRelease -ProcessId @($State.Processes.processId)
    $session=Get-PtActiveResourceSession
    if(-not $session){return}
    Assert-PtResourceSession $session
    $affected=@($State.Processes.processId)
    foreach($record in @($session.Windows|Where-Object {
        $_.Ownership -eq 'Borrowed' -and ($_.Identity.processId -in $affected -or $_.ReplacementIdentity.processId -in $affected)
    })){
        if(-not $record.AllowRunnerRestart -and -not @($session.Settings|Where-Object {
            $_.Identity.hwnd -eq $record.Identity.hwnd -and $_.AllowRunnerRestart
        }).Count){
            throw "Restart would invalidate borrowed window $($record.Identity.hwnd)'s same-instance restoration contract. Declare supported logical-state preservation before the run; do not rewrite its baseline."
        }
    }
    if(@($session.Settings|Where-Object {
        ($_.Identity.processId -in $affected -or $_.ReplacementIdentity.processId -in $affected) -and -not $_.AllowRunnerRestart
    }).Count){
        throw 'Restart requires an originally restartable Settings resource, not a same-instance restoration promise.'
    }
    $baseline=ConvertFrom-PtReportJson ([IO.File]::ReadAllText($session.BaselinePath))
    $extraScopes=if($session.PSObject.Properties['AdditionalProcessScopes']){@($session.AdditionalProcessScopes)}else{@()}
    $processScopes=@($baseline.ProcessScopes)+@(foreach($reference in $extraScopes){
        if($reference){Get-PtAdditionalProcessScope -Session $session -Reference $reference}
    })
    $scopeIdentities=@(foreach($scope in $processScopes){if($scope -and $scope.PSObject.Properties['Identities']){$scope.Identities}})
    if(@($scopeIdentities|Where-Object {$_.processId -in $affected}).Count){
        throw 'Restart conflicts with a declared pre-existing process identity that must survive. Use an explicit logical lifecycle resource instead of a same-instance process scope.'
    }
}

function Send-PtRunnerExit {
    param([Parameter(Mandatory)]$State,[string]$OverflowButtonName='Show Hidden Icons')
    Invoke-PtRunnerTrayCommand -State $State -Command Exit -OverflowButtonName $OverflowButtonName
}

function Start-PtRunnerAfterExit {
    param([Parameter(Mandatory)]$State)
    if(-not $State.LaunchTarget){throw 'No attested Windows Shell launch target was prepared before exit.'}
    Invoke-PtRunnerShellLaunch -Target $State.LaunchTarget
}

function Restart-PtRunner {
    <#
    .SYNOPSIS
    Explicitly restart PowerToys through its Runner, not Windows or an isolated module.
    .DESCRIPTION
    Discover the actual current-session installation, prepare affected state, request normal
    shutdown and relaunch once, or observe one supplied product UI restart action. Preserve
    errors and return fresh identities, never force-kill or silently retry the action.
    .PARAMETER Prepare
    Required preparation callback. Receives the read-only Before state and ArgumentList.
    Preserve affected settings, resolve actual draft/clipboard concerns and return exactly
    Boolean true. Existing module processes alone are not a reason to skip restart.
    .PARAMETER VerifyReady
    Required read-only callback receiving the new Runner identity and ArgumentList. Return
    exactly Boolean true when the case's Settings/module readiness contract is satisfied.
    False is polled; exceptions and non-Boolean output are errors, not success.
    .PARAMETER RestartAction
    Optional real UI restart action receiving Before and ArgumentList. It must perform the
    complete product restart; the helper never substitutes its own exit/launch on failure.
    .PARAMETER Launch
    Optional normal launch adapter receiving Before and ArgumentList, used only after normal
    exit. Supply this when caller/Runner tokens differ; preserve the attested installation
    and token. The default never launches from a mismatched caller token.
    .NOTES
    This operation is not restoration of files, drafts or borrowed HWNDs. Run it inside an
    existing recorded step and pair its preparation with verified logical-state cleanup.
    UI-under-test routes must use RestartAction; manual restart cannot certify their behavior.
    #>
    [CmdletBinding()]
    param(
        [scriptblock]$Prepare,
        [scriptblock]$VerifyReady,
        [scriptblock]$RestartAction,
        [scriptblock]$Launch,
        [ValidateNotNullOrEmpty()][string]$OverflowButtonName='Show Hidden Icons',
        [object[]]$ArgumentList=@(),
        [ValidateSet('Preserve','Elevated','NonElevated')][string]$ExpectedElevation='Preserve',
        [ValidateRange(0.1,300)][double]$TimeoutSeconds=30
    )
    foreach($dependency in @(
        @{Name='Get-PtLifecycleRunner';File='pt-module-lifecycle'},
        @{Name='Test-ProcessElevated';File='pt-admin-probe'},
        @{Name='Get-PtActiveResourceSession';File='pt-session-safety'})){
        if(-not (Get-Command $dependency.Name -ErrorAction Ignore)){. "$PSScriptRoot\$($dependency.File).ps1"}
    }
    if(-not $Prepare -or -not $VerifyReady){
        throw 'Restart-PtRunner requires explicit Prepare and VerifyReady callbacks; the old unguarded force-kill route is no longer supported.'
    }
    if($RestartAction -and $Launch){throw 'RestartAction and Launch are mutually exclusive.'}
    if(-not $RestartAction -and $ExpectedElevation -ne 'Preserve'){
        throw 'An elevation transition requires the explicit product RestartAction, not a generic relaunch.'
    }
    $before=Get-PtRunnerRestartState
    $expected=if($ExpectedElevation -eq 'Preserve'){$before.Elevated}else{$ExpectedElevation -eq 'Elevated'}
    $receipt=[pscustomobject]@{
        Scope='PowerToys';Route=$(if($RestartAction){'ProductAction'}else{'TrayExitAndShellLaunch'})
        Before=$before;After=$null;ExpectedElevated=$expected
        Phase='Preparation';ActionIssued=$false;ExitResult=$null;LaunchIssued=$false;LaunchResult=$null
        InvalidatePriorReferences=$false;Ready=$false
    }
    try{
        if(-not $RestartAction -and -not $Launch){
            $caller=Test-ProcessElevated -ProcessId $PID
            if($caller -isnot [bool] -or $caller -ne $before.Elevated){
                throw 'Caller and Runner elevation differ. Supply a verified same-user Launch adapter or the real product RestartAction; no process was stopped.'
            }
            $before|Add-Member NoteProperty LaunchTarget (Get-PtRunnerShellLaunchTarget $before)
        }
        $prepared=@(& $Prepare (ConvertFrom-PtReportJson (ConvertTo-Json $before -Depth 15)) @ArgumentList)
        if($prepared.Count -ne 1 -or $prepared[0] -isnot [bool] -or -not $prepared[0]){
            throw 'Restart preparation must return exactly Boolean true after preserving/resolving the affected state.'
        }
        $current=Get-PtRunnerRestartState
        Assert-PtRunnerRestartIdentity $before.Runner
        if($current.ImageHash -cne $before.ImageHash -or $current.Elevated -ne $before.Elevated){
            throw 'Runner image or elevation changed during preparation.'
        }
        foreach($window in $current.VisibleWindows){
            if(-not @($before.VisibleWindows|Where-Object {
                $_.hwnd -eq $window.hwnd -and $_.processId -eq $window.processId -and
                $_.processStartTicks -eq $window.processStartTicks -and $_.className -ceq $window.className
            }).Count){throw 'A new affected visible window appeared during preparation; review it before issuing another explicit restart.'}
        }
        Assert-PtRunnerRestartResources $current
        $session=Get-PtActiveResourceSession
        if($session){
            foreach($record in @($session.Windows|Where-Object {
                $_.AllowRunnerRestart -and
                ($_.Identity.processId -in $current.Processes.processId -or $_.ReplacementIdentity.processId -in $current.Processes.processId)
            })){
                $record.RestartAuthorization=[pscustomobject]@{Runner=$before.Runner;StartedTicks=[DateTime]::UtcNow.Ticks}
            }
            foreach($record in @($session.Settings|Where-Object {
                $_.AllowRunnerRestart -and
                ($_.Identity.processId -in $current.Processes.processId -or $_.ReplacementIdentity.processId -in $current.Processes.processId)
            })){
                $record.RestartAuthorization=[pscustomobject]@{Runner=$before.Runner;StartedTicks=[DateTime]::UtcNow.Ticks}
                $record.Restored=$false
            }
            Save-PtResourceSession $session
        }
        $receipt.Phase='Request';$receipt.ActionIssued=$true;$receipt.InvalidatePriorReferences=$true
        if($RestartAction){& $RestartAction (ConvertFrom-PtReportJson (ConvertTo-Json $current -Depth 15)) @ArgumentList|Out-Null}
        else{$receipt.ExitResult=Send-PtRunnerExit -State $current -OverflowButtonName $OverflowButtonName}
        $receipt.Phase='Exit'
        Wait-PtCondition -Description 'the recorded Runner instance to exit' -TimeoutSeconds $TimeoutSeconds -Probe {
            $actual=Get-PtLifecycleProcessProbe -ProcessId $before.Runner.processId
            -not $actual -or $actual.processStartTicks -ne $before.Runner.processStartTicks
        }|Out-Null
        if(-not $RestartAction){
            Wait-PtCondition -Description 'the original direct Runner children to finish their production shutdown' `
                -TimeoutSeconds $TimeoutSeconds -Probe {
                    foreach($child in $before.ChildProcesses){
                        $actual=Get-PtLifecycleProcessProbe -ProcessId $child.processId
                        if($actual -and $actual.processStartTicks -eq $child.processStartTicks){return $false}
                    }
                    $true
                }|Out-Null
            $receipt.Phase='Launch'
            $existing=@(Get-PtLifecycleProcessCandidates 'PowerToys'|Where-Object SessionId -EQ $before.Runner.sessionId)
            if($existing.Count){throw 'A Runner already appeared after exit; refusing a duplicate launch.'}
            if((Get-FileHash -LiteralPath $before.Runner.path -Algorithm SHA256 -ErrorAction Stop).Hash -cne $before.ImageHash){
                throw 'Installed Runner image changed before relaunch.'
            }
            $receipt.LaunchIssued=$true
            if($Launch){& $Launch (ConvertFrom-PtReportJson (ConvertTo-Json $before -Depth 15)) @ArgumentList|Out-Null}
            else{$receipt.LaunchResult=Start-PtRunnerAfterExit $before}
        }
        $receipt.Phase='Readiness'
        $settled=@{Key=$null;Count=0}
        $after=Wait-PtCondition -Description 'a new same-installation Runner and the declared readiness contract' `
            -TimeoutSeconds $TimeoutSeconds -Probe {
                $candidates=@(foreach($candidate in @(Get-PtLifecycleProcessCandidates 'PowerToys')){
                    if($candidate.SessionId -eq $before.Runner.sessionId){
                        Get-PtLifecycleProcessIdentity $candidate -AllowExited
                    }
                })
                if($candidates.Count -gt 1){throw 'Ambiguous current-session Runner instances after restart.'}
                if(-not $candidates.Count){$settled.Key=$null;$settled.Count=0;return $false}
                $identity=$candidates[0]
                if($identity.path -ine $before.Runner.path -or
                    ($identity.processId -eq $before.Runner.processId -and $identity.processStartTicks -eq $before.Runner.processStartTicks)){
                    throw 'Restart did not produce a new Runner from the attested installation.'
                }
                $elevated=Test-ProcessElevated -ProcessId $identity.processId
                if($elevated -isnot [bool] -or $elevated -ne $expected){throw 'Restarted Runner elevation could not be confirmed or differs from the requested state.'}
                $hosts=@(Get-PtNativeWindow -ProcessId $identity.processId -ClassName 'PToyTrayIconWindow')
                if($hosts.Count -gt 1){throw 'Restarted Runner has ambiguous native tray hosts.'}
                if(-not $hosts.Count){$settled.Key=$null;$settled.Count=0;return $false}
                $ready=@(& $VerifyReady $identity @ArgumentList)
                if($ready.Count -ne 1 -or $ready[0] -isnot [bool]){throw 'VerifyReady must return exactly one Boolean observation.'}
                Assert-PtRunnerRestartIdentity $identity
                if(-not $ready[0]){$settled.Key=$null;$settled.Count=0;return $false}
                $key="$($identity.processId):$($identity.processStartTicks):$($hosts[0].Hwnd)"
                if($key -ceq $settled.Key){$settled.Count++}else{$settled.Key=$key;$settled.Count=1}
                if($settled.Count -lt 2){return $false}
                [pscustomobject]@{Runner=$identity;Elevated=$elevated;Host=Get-PtWindowIdentity $hosts[0].Hwnd}
            }
        if((Get-FileHash -LiteralPath $before.Runner.path -Algorithm SHA256 -ErrorAction Stop).Hash -cne $before.ImageHash){
            throw 'Runner image changed during restart; installed-bit identity is not preserved.'
        }
        $receipt.After=$after;$receipt.Phase='Complete';$receipt.Ready=$true
        $receipt
    }catch{
        $failure=$_
        $failure.Exception.Data['RunnerRestartReceipt']=$receipt
        throw $failure
    }
}
