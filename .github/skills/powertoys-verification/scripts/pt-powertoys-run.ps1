#requires -Version 7.2
<#
.SYNOPSIS
PowerToys Run (PowerLauncher) verification helpers: window discovery, WPF result/tab
observation, Settings Plugin Manager card resolution, and guarded file-set restoration.
.NOTES
Observations and restoration receipts only; never assign PASS/FAIL verdicts or kill
unowned processes. Top-level code is definitions-only (no import-time side effects).
#>

function Get-PtPowerToysRunLifecycleProfile {
    [CmdletBinding()]
    param([string]$RunnerPath)

    $resolvedRunner = if ($RunnerPath) {
        $RunnerPath
    } else {
        (Get-PtLifecycleRunner).path
    }
    $installDir = Split-Path -LiteralPath $resolvedRunner
    $launcherExe = Join-Path $installDir 'PowerToys.PowerLauncher.exe'

    return @{
        Id                 = 'powertoys-run'
        ModuleKey          = 'PowerToys Run'
        PageAutomationId   = 'PowerLauncherNavItem'
        ToggleName         = 'PowerToys Run'
        WithinAutomationId = 'PowerLauncherEnablePowerLauncher'
        Model              = 'Resident'
        ProcessName        = 'PowerToys.PowerLauncher'
        ProcessPath        = $launcherExe
        Events             = @(
            @{ Name = 'PowerLauncher.Invoke'; WhenEnabled = 'Present'; WhenDisabled = 'Ignore' }
        )
    }
}

function Get-PtPowerToysRunWindow {
    [CmdletBinding()]
    param([switch]$VisibleOnly)

    $procs = @(Get-Process PowerToys.PowerLauncher -ErrorAction SilentlyContinue)
    foreach ($p in $procs) {
        $wins = if ($VisibleOnly) {
            @(Get-PtNativeWindow -ProcessId $p.Id -Visible)
        } else {
            @(Get-PtNativeWindow -ProcessId $p.Id)
        }
        $main = $wins | Where-Object {
            $_.Title -ceq 'PowerToys.PowerLauncher' -and
            $_.ClassName -and
            $_.ClassName.StartsWith('HwndWrapper[PowerToys.PowerLauncher;;', [StringComparison]::Ordinal)
        } | Select-Object -First 1
        if ($main) {
            $width = [int]($main.Rect.Right - $main.Rect.Left)
            $height = [int]($main.Rect.Bottom - $main.Rect.Top)
            return [pscustomobject]@{
                Hwnd      = [long]$main.Hwnd
                ProcessId = [int]$main.ProcessId
                ClassName = $main.ClassName
                Title     = $main.Title
                Visible   = [bool]$main.Visible
                Rect      = $main.Rect
                Width     = $width
                Height    = $height
            }
        }
    }
    return $null
}

function Wait-PtPowerToysRunVisible {
    [CmdletBinding()]
    param(
        [bool]$Visible = $true,
        [double]$TimeoutSeconds = 8,
        [int]$PollMilliseconds = 150
    )

    $desc = if ($Visible) { 'PowerToys Run main window visible' } else { 'PowerToys Run main window hidden' }
    return Wait-PtCondition -Description $desc -TimeoutSeconds $TimeoutSeconds -PollMilliseconds $PollMilliseconds -Probe {
        $w = Get-PtPowerToysRunWindow -VisibleOnly
        if ($Visible) {
            if ($w -and $w.Width -gt 100 -and $w.Height -gt 30) { return $w }
            return $null
        } else {
            if (-not $w) { return $true }
            return $null
        }
    }
}

function Wait-PtPowerToysRunReady {
    [CmdletBinding()]
    param(
        [double]$TimeoutSeconds = 12,
        [int]$PollMilliseconds = 200,
        [int]$PostHwndSettleMilliseconds = 1500
    )

    $win = Wait-PtCondition -Description 'PowerToys Run WPF main window initialized' -TimeoutSeconds $TimeoutSeconds -PollMilliseconds $PollMilliseconds -Probe {
        $w = Get-PtPowerToysRunWindow
        if ($w -and $w.Hwnd -gt 0) { return $w }
        return $null
    }
    if ($PostHwndSettleMilliseconds -gt 0) {
        Start-Sleep -Milliseconds $PostHwndSettleMilliseconds
    }
    return $win
}

function Close-PtPowerToysRunWindow {
    [CmdletBinding()]
    param([double]$TimeoutSeconds = 5)

    $w = Get-PtPowerToysRunWindow -VisibleOnly
    if (-not $w) { return $true }
    Invoke-PtWinApp -Arguments @('send-keys', 'escape', '-w', "$($w.Hwnd)") | Out-Null
    try {
        Wait-PtPowerToysRunVisible -Visible $false -TimeoutSeconds $TimeoutSeconds | Out-Null
    } catch {}
    return (-not [bool](Get-PtPowerToysRunWindow -VisibleOnly))
}

function Set-PtPowerToysRunQuery {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][long]$Hwnd,
        [AllowEmptyString()][Parameter(Mandatory)][string]$Query,
        [switch]$ForceRefresh
    )

    if ($ForceRefresh -and -not [string]::IsNullOrEmpty($Query)) {
        Invoke-PtWinApp -Arguments @('set-value', 'QueryTextBox', '', '-w', "$Hwnd") | Out-Null
        Start-Sleep -Milliseconds 100
    }
    Invoke-PtWinApp -Arguments @('set-value', 'QueryTextBox', $Query, '-w', "$Hwnd") | Out-Null
}

function Find-PtPowerToysRunUiaNodes {
    param($Node, [scriptblock]$Predicate)

    $acc = [System.Collections.Generic.List[object]]::new()
    function Walk($n) {
        if (-not $n) { return }
        if ($n.PSObject.Properties['windows']) {
            foreach ($w in @($n.windows)) {
                foreach ($el in @($w.elements)) { Walk $el }
            }
            return
        }
        if (& $Predicate $n) { $acc.Add($n) }
        foreach ($c in @($n.children)) { Walk $c }
    }
    Walk $Node
    return $acc.ToArray()
}

function Get-PtPowerToysRunResults {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][long]$Hwnd,
        [int]$Depth = 10
    )

    $rawJson = Invoke-PtWinApp -Arguments @('inspect', '-w', "$Hwnd", '--depth', "$Depth", '--json')
    $tree = $rawJson | ConvertFrom-Json
    $list = Find-PtPowerToysRunUiaNodes $tree { param($n) $n.automationId -eq 'SuggestionsList' } | Select-Object -First 1
    if (-not $list) { return @() }

    $items = @()
    foreach ($li in @($list.children)) {
        if ($li.type -ne 'ListItem') { continue }
        $rawOriginal = if ($li.name) { ($li.name -replace "`r`n", ' ') } else { '' }
        # ResultViewModel.ToString() formats "{Result.ToString()}, {contextMenuInfo}" where
        # contextMenuInfo is "" or "{count} {ContextMenuItemsAvailable}". Strip only that suffix.
        $withoutSuffix = $rawOriginal
        if ($withoutSuffix -match '^(.*),\s*$') {
            $withoutSuffix = $Matches[1]
        } elseif ($withoutSuffix -match '^(.*),\s+\d+\s+[^,]+$') {
            $withoutSuffix = $Matches[1]
        }
        $raw = $rawOriginal.Trim()
        $parts = $withoutSuffix.Trim() -split ' : ', 2
        $title = $parts[0].Trim()
        $sub = if ($parts.Count -gt 1) { $parts[1].Trim() } else { '' }

        $ctxList = Find-PtPowerToysRunUiaNodes $li { param($n) $n.type -eq 'List' } | Select-Object -First 1
        $btns = @()
        if ($ctxList) {
            foreach ($cli in @($ctxList.children)) {
                if ($cli.type -ne 'ListItem') { continue }
                $btnNode = Find-PtPowerToysRunUiaNodes $cli { param($n) $n.automationId -eq 'commandButton' -or $n.type -eq 'Button' } | Select-Object -First 1
                if ($btnNode) {
                    $btns += [pscustomobject]@{
                        Label            = $cli.name
                        Selector         = $btnNode.selector
                        ListItemSelector = $cli.selector
                    }
                }
            }
        }
        $items += [pscustomobject]@{
            Selector = $li.selector
            Name     = $raw
            Title    = $title
            SubTitle = $sub
            Buttons  = $btns
        }
    }
    return $items
}

function Get-PtPowerToysRunTabState {
    [CmdletBinding()]
    param([Parameter(Mandatory)][long]$Hwnd)

    Initialize-PtUiAutomation
    $root = [Windows.Automation.AutomationElement]::FromHandle([IntPtr]$Hwnd)
    $listCond = [Windows.Automation.PropertyCondition]::new(
        [Windows.Automation.AutomationElement]::AutomationIdProperty, 'SuggestionsList')
    $list = $root.FindFirst([Windows.Automation.TreeScope]::Descendants, $listCond)
    if (-not $list) {
        return [pscustomobject]@{ Found = $false; ResultCount = 0; SelectedResultIndex = -1; SelectedButtonIndex = -1; SelectedButtonName = $null; Results = @() }
    }

    $liCond = [Windows.Automation.PropertyCondition]::new(
        [Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::ListItem)
    $rows = $list.FindAll([Windows.Automation.TreeScope]::Children, $liCond)

    $selectedRowIdx = -1
    $selectedBtnIdx = -1
    $selectedBtnName = $null
    $rowSummaries = @()

    for ($i = 0; $i -lt $rows.Count; $i++) {
        $row = $rows[$i]
        $isSelected = $false
        try {
            $sip = $row.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern)
            $isSelected = [bool]$sip.Current.IsSelected
        } catch {}

        $ctxListCond = [Windows.Automation.PropertyCondition]::new(
            [Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::List)
        $ctxList = $row.FindFirst([Windows.Automation.TreeScope]::Descendants, $ctxListCond)
        $btnStates = @()
        if ($ctxList) {
            $btnItems = $ctxList.FindAll([Windows.Automation.TreeScope]::Children, $liCond)
            for ($j = 0; $j -lt $btnItems.Count; $j++) {
                $bItem = $btnItems[$j]
                $bSel = $false
                try {
                    $bsip = $bItem.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern)
                    $bSel = [bool]$bsip.Current.IsSelected
                } catch {}
                if ($isSelected -and $bSel) {
                    $selectedBtnIdx = $j
                    $selectedBtnName = $bItem.Current.Name
                }
                $btnStates += [pscustomobject]@{ Index = $j; Name = $bItem.Current.Name; Selected = $bSel }
            }
        }
        if ($isSelected) { $selectedRowIdx = $i }
        $rowSummaries += [pscustomobject]@{
            Index    = $i
            Name     = ($row.Current.Name -replace "`r`n", ' ').Trim()
            Selected = $isSelected
            Buttons  = $btnStates
        }
    }

    return [pscustomobject]@{
        Found               = $true
        ResultCount         = $rows.Count
        SelectedResultIndex = $selectedRowIdx
        SelectedButtonIndex = $selectedBtnIdx
        SelectedButtonName  = $selectedBtnName
        Results             = $rowSummaries
    }
}

function Get-PtPowerToysRunPluginFilter {
    [CmdletBinding()]
    param([Parameter(Mandatory)][long]$SettingsHwnd)

    Initialize-PtUiAutomation
    $root = [Windows.Automation.AutomationElement]::FromHandle([IntPtr]$SettingsHwnd)
    $rpuCond = [Windows.Automation.PropertyCondition]::new(
        [Windows.Automation.AutomationElement]::AutomationIdProperty, 'RunPluginUse')
    $rpu = $root.FindFirst([Windows.Automation.TreeScope]::Descendants, $rpuCond)
    if (-not $rpu) { throw 'RunPluginUse card not found on PowerLauncherPage.' }
    $editCond = [Windows.Automation.PropertyCondition]::new(
        [Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::Edit)
    $edit = $rpu.FindFirst([Windows.Automation.TreeScope]::Descendants, $editCond)
    if (-not $edit) { throw 'Plugin search Edit control not found inside RunPluginUse.' }
    return [string]$edit.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value
}

function Set-PtPowerToysRunPluginFilter {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][long]$SettingsHwnd,
        [AllowEmptyString()][Parameter(Mandatory)][string]$FilterText
    )

    Initialize-PtUiAutomation
    $root = [Windows.Automation.AutomationElement]::FromHandle([IntPtr]$SettingsHwnd)
    $rpuCond = [Windows.Automation.PropertyCondition]::new(
        [Windows.Automation.AutomationElement]::AutomationIdProperty, 'RunPluginUse')
    $rpu = $root.FindFirst([Windows.Automation.TreeScope]::Descendants, $rpuCond)
    if (-not $rpu) { throw 'RunPluginUse card not found on PowerLauncherPage.' }
    try { $rpu.GetCurrentPattern([Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView() } catch {}
    $editCond = [Windows.Automation.PropertyCondition]::new(
        [Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::Edit)
    $edit = $rpu.FindFirst([Windows.Automation.TreeScope]::Descendants, $editCond)
    if (-not $edit) { throw 'Plugin search Edit control not found inside RunPluginUse.' }
    $vp = $edit.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern)
    $vp.SetValue($FilterText)
}

function Find-PtPowerToysRunPluginCard {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][long]$SettingsHwnd,
        [Parameter(Mandatory)][string]$PluginName,
        [switch]$Expand
    )

    Initialize-PtUiAutomation
    $root = [Windows.Automation.AutomationElement]::FromHandle([IntPtr]$SettingsHwnd)
    $walker = [Windows.Automation.TreeWalker]::ControlViewWalker
    $textCond = [Windows.Automation.AndCondition]::new(
        [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::Text),
        [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::NameProperty, $PluginName)
    )
    $matches = $root.FindAll([Windows.Automation.TreeScope]::Descendants, $textCond)
    $exp = $null
    $card = $null
    foreach ($m in $matches) {
        $cur = $m
        for ($i = 0; $i -lt 6 -and $cur; $i++) {
            $pats = @($cur.GetSupportedPatterns() | ForEach-Object { $_.Id })
            if ($pats -contains [Windows.Automation.ExpandCollapsePattern]::Pattern.Id -and
                $cur.Current.ClassName -eq 'Microsoft.UI.Xaml.Controls.Expander') {
                $exp = $cur
                $card = $walker.GetParent($cur)
                break
            }
            $cur = $walker.GetParent($cur)
        }
        if ($exp) { break }
    }
    if (-not $exp -or -not $card) { return $null }

    $ec = $exp.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern)
    if ($Expand -and $ec.Current.ExpandCollapseState -ne [Windows.Automation.ExpandCollapseState]::Expanded) {
        try { $exp.GetCurrentPattern([Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView() } catch {}
        $ec.Expand()
        try {
            Wait-PtCondition -Description "Expanded $PluginName plugin card controls" -TimeoutSeconds 3 -PollMilliseconds 150 -Probe {
                $kwProbe = $card.FindFirst([Windows.Automation.TreeScope]::Descendants,
                    [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty, 'PowerLauncherActionKeyword'))
                if ($kwProbe) { return $true }
                return $null
            } | Out-Null
        } catch {}
    }

    $toggleCond = [Windows.Automation.AndCondition]::new(
        [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::Button),
        [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::NameProperty, 'Enable plugin')
    )
    $toggle = $card.FindFirst([Windows.Automation.TreeScope]::Descendants, $toggleCond)
    $isEnabled = $null
    if ($toggle) {
        $isEnabled = ($toggle.GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Current.ToggleState -eq [Windows.Automation.ToggleState]::On)
    }

    $kwCard = $card.FindFirst([Windows.Automation.TreeScope]::Descendants,
        [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty, 'PowerLauncherActionKeyword'))
    $kwEdit = if ($kwCard) {
        $kwCard.FindFirst([Windows.Automation.TreeScope]::Descendants,
            [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::Edit))
    } else { $null }

    $globalCb = $card.FindFirst([Windows.Automation.TreeScope]::Descendants,
        [Windows.Automation.AndCondition]::new(
            [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::CheckBox),
            [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::NameProperty, 'Include in global result')
        ))

    $wbCard = $card.FindFirst([Windows.Automation.TreeScope]::Descendants,
        [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty, 'PowerLauncherPluginWeightBoost'))
    $wbInput = if ($wbCard) {
        $wbCard.FindFirst([Windows.Automation.TreeScope]::Descendants,
            [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty, 'InputBox'))
    } else { $null }
    $wbSpinner = if ($wbCard) {
        $wbCard.FindFirst([Windows.Automation.TreeScope]::Descendants,
            [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::Spinner))
    } else { $null }

    # Detect in-card Run_NotAccessibleWarning InfoBar. Collapsed visibility removes the element from
    # UIA ControlView completely, whereas an open InfoBar below the scroll viewport can report IsOffscreen=True.
    $allTexts = $card.FindAll([Windows.Automation.TreeScope]::Descendants,
        [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::Text))
    $warnText = $null
    foreach ($t in $allTexts) {
        if ($t.Current.Name -match '(?i)Please define an activation command or allow this plugin') {
            $warnText = $t.Current.Name
            break
        }
    }

    return [pscustomobject]@{
        PluginName         = $PluginName
        Expander           = $exp
        Card               = $card
        Toggle             = $toggle
        IsEnabled          = $isEnabled
        IsExpanded         = ($ec.Current.ExpandCollapseState -eq [Windows.Automation.ExpandCollapseState]::Expanded)
        ActionKeywordEdit  = $kwEdit
        GlobalCheckBox     = $globalCb
        WeightBoostSpinner = $wbSpinner
        WeightBoostInput   = $wbInput
        NotAccessibleText  = $warnText
    }
}

function Get-PtPowerToysRunAllDisabledWarning {
    [CmdletBinding()]
    param([Parameter(Mandatory)][long]$SettingsHwnd)

    Initialize-PtUiAutomation
    $root = [Windows.Automation.AutomationElement]::FromHandle([IntPtr]$SettingsHwnd)
    $texts = $root.FindAll([Windows.Automation.TreeScope]::Descendants,
        [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::Text))
    # InfoBar IsOpen=False removes these Text nodes from UIA ControlView completely.
    foreach ($t in $texts) {
        if ($t.Current.Name -match "(?i)PowerToys Run can't provide any results without plugins|Enable at least one plugin to get started") {
            return [pscustomobject]@{ Visible = $true; Text = $t.Current.Name }
        }
    }
    return [pscustomobject]@{ Visible = $false; Text = $null }
}

function Resolve-PtPowerToysRunRuntimeDataDir {
    [CmdletBinding()]
    param(
        [string]$RunDataDir = (Join-Path $env:LOCALAPPDATA 'Microsoft\PowerToys\PowerToys Run'),
        [string]$RunnerPath
    )

    # Wox.Plugin.Constant.DetermineDataDirectory uses <installDir>\UserData when present (portable mode),
    # while PowerToys Settings always stores PowerToys Run\settings.json under LocalAppData.
    $installDir = $null
    if ($RunnerPath) {
        $installDir = Split-Path -LiteralPath $RunnerPath
    } else {
        try { $installDir = Split-Path -LiteralPath (Get-PtLifecycleRunner).path } catch {}
    }
    if ($installDir) {
        $portableDir = Join-Path $installDir 'UserData'
        if (Test-Path -LiteralPath $portableDir -PathType Container) {
            return $portableDir
        }
    }
    return $RunDataDir
}

function Get-PtPowerToysRunFileSnapshots {
    [CmdletBinding()]
    param(
        [string]$RunDataDir = (Join-Path $env:LOCALAPPDATA 'Microsoft\PowerToys\PowerToys Run'),
        [string]$RuntimeDataDir,
        [string]$RunnerPath,
        [long]$MaxBytes = 1048576
    )

    $resolvedRuntimeDir = if ($RuntimeDataDir) {
        $RuntimeDataDir
    } else {
        Resolve-PtPowerToysRunRuntimeDataDir -RunDataDir $RunDataDir -RunnerPath $RunnerPath
    }
    $settingsSubDir = Join-Path $resolvedRuntimeDir 'Settings'
    $shellDir = Join-Path $resolvedRuntimeDir 'Settings\Plugins\Microsoft.Plugin.Shell'

    function Capture-Group([string]$Dir, [string[]]$Names) {
        $exists = Test-Path -LiteralPath $Dir -PathType Container
        return [pscustomobject]@{
            Path             = $Dir
            FileNames        = $Names
            DirectoryExisted = $exists
            Snapshot         = if ($exists) { Get-PtFileSetSnapshot -Path $Dir -FileNames $Names -MaxBytes $MaxBytes } else { $null }
        }
    }

    return [pscustomobject]@{
        RunDataDir     = $RunDataDir
        RuntimeDataDir = $resolvedRuntimeDir
        SettingsSubDir = $settingsSubDir
        ShellDir       = $shellDir
        MaxBytes       = $MaxBytes
        Root           = Capture-Group $RunDataDir @('settings.json')
        Settings       = Capture-Group $settingsSubDir @('QueryHistory.json', 'UserSelectedRecord.json', 'ImageCache.json')
        Shell          = Capture-Group $shellDir @('ShellPluginSettings.json')
    }
}

function Restore-PtPowerToysRunFileSnapshots {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]$Snapshots,
        [Parameter(Mandatory)]$ExpectedSnapshots
    )

    $maxBytes = if ($Snapshots.MaxBytes) { [long]$Snapshots.MaxBytes } else { 1048576 }

    function Restore-Group($origGroup, $expGroup) {
        if (-not $origGroup) { return $null }
        $dir = $origGroup.Path
        $names = @($origGroup.FileNames)

        if ($origGroup.DirectoryExisted) {
            if (-not $expGroup -or -not $expGroup.Snapshot) {
                throw "Expected post-test snapshot is required for guarded rollback of '$dir'."
            }
            return Restore-PtFileSetSnapshot -Snapshot $origGroup.Snapshot -ExpectedState $expGroup.Snapshot -OwnedFileNames $names -MaxBytes $maxBytes
        }

        # Directory did not exist at baseline: remove only attributable files matching ExpectedSnapshots
        # and remove the directory only if it is now empty.
        if (-not (Test-Path -LiteralPath $dir -PathType Container)) {
            return [pscustomobject]@{ Path = $dir; Action = 'AlreadyAbsent'; RemovedFiles = @() }
        }
        $expMap = if ($expGroup -and $expGroup.Snapshot) { ConvertTo-PtFileSetSnapshotMap -Snapshot $expGroup.Snapshot -MaxBytes $maxBytes } else { @{} }
        $curSnap = Get-PtFileSetSnapshot -Path $dir -FileNames $names -MaxBytes $maxBytes
        $curMap = ConvertTo-PtFileSetSnapshotMap -Snapshot $curSnap -MaxBytes $maxBytes
        $removed = @()
        foreach ($n in $names) {
            $curEntry = $curMap[$n]
            if (-not $curEntry) { continue }
            $expEntry = $expMap[$n]
            if (-not $expEntry -or ($curEntry.Sha256 -cne $expEntry.Sha256)) {
                throw "Conflict on originally absent file '$(Join-Path $dir $n)': live state does not match retained post-test snapshot."
            }
            Remove-Item -LiteralPath (Join-Path $dir $n) -ErrorAction Stop
            $removed += $n
        }
        if (@(Get-ChildItem -LiteralPath $dir -Force).Count -eq 0) {
            Remove-Item -LiteralPath $dir -ErrorAction Stop
        }
        return [pscustomobject]@{ Path = $dir; Action = 'RemovedCreatedFiles'; RemovedFiles = $removed }
    }

    $receipts = @{
        Root     = Restore-Group $Snapshots.Root $ExpectedSnapshots.Root
        Settings = Restore-Group $Snapshots.Settings $ExpectedSnapshots.Settings
        Shell    = Restore-Group $Snapshots.Shell $ExpectedSnapshots.Shell
    }
    return [pscustomobject]$receipts
}

function Test-PtPowerToysRunFileSnapshotsMatch {
    [CmdletBinding()]
    param([Parameter(Mandatory)]$Snapshots)

    $maxBytes = if ($Snapshots.MaxBytes) { [long]$Snapshots.MaxBytes } else { 1048576 }

    function Test-Group($origGroup) {
        if (-not $origGroup) { return $true }
        $dir = $origGroup.Path
        $names = @($origGroup.FileNames)
        $existsNow = Test-Path -LiteralPath $dir -PathType Container
        if (-not $origGroup.DirectoryExisted) {
            if (-not $existsNow) { return $true }
            foreach ($n in $names) {
                if (Test-Path -LiteralPath (Join-Path $dir $n)) { return $false }
            }
            return $true
        }
        if (-not $existsNow) { return $false }
        $now = Get-PtFileSetSnapshot -Path $dir -FileNames $names -MaxBytes $maxBytes
        $mOrig = ConvertTo-PtFileSetSnapshotMap -Snapshot $origGroup.Snapshot -MaxBytes $maxBytes
        $mNow = ConvertTo-PtFileSetSnapshotMap -Snapshot $now -MaxBytes $maxBytes
        foreach ($n in $names) {
            $a = $mOrig[$n]; $b = $mNow[$n]
            if ([bool]$a -ne [bool]$b) { return $false }
            if ($a -and ($a.Sha256 -cne $b.Sha256)) { return $false }
        }
        return $true
    }

    $okRoot = Test-Group $Snapshots.Root
    $okSet = Test-Group $Snapshots.Settings
    $okShell = Test-Group $Snapshots.Shell
    return [bool]($okRoot -and $okSet -and $okShell)
}
