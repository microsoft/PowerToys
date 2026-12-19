#requires -Version 7.2
# Read-only taskbar slot discovery and guarded Win+N routing for Shortcut Guide.
# Never drags taskbar icons, writes Taskband registry keys, or launches/closes apps.
foreach ($dependency in 'pt-desktop','pt-state-snapshot','pt-foreground-guard','pt-sendinput-chord','pt-uia') {
    . "$PSScriptRoot\$dependency.ps1"
}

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
