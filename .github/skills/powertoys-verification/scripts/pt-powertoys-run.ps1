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
        [string]$RuntimeDataDir
    )

    $resolvedRuntimeDir = if ($RuntimeDataDir) {
        $RuntimeDataDir
    } else {
        $installDir = Split-Path -LiteralPath (Get-PtLifecycleRunner).path
        $portableDir = Join-Path $installDir 'UserData'
        if (Test-Path -LiteralPath $portableDir -PathType Container) { $portableDir } else { Join-Path $env:LOCALAPPDATA 'Microsoft\PowerToys\PowerToys Run' }
    }
    $logsRoot = Join-Path $resolvedRuntimeDir 'Logs'
    $readyPattern = 'Registered global hotkey|Using the Centralized Keyboard Hook for the HotKey\.'

    return Wait-PtCondition -Description 'PowerToys Run WPF window and hotkey registration ready' -TimeoutSeconds $TimeoutSeconds -PollMilliseconds $PollMilliseconds -Probe {
        $w = Get-PtPowerToysRunWindow
        if (-not $w -or $w.Hwnd -le 0) { return $null }
        if (-not (Test-Path -LiteralPath $logsRoot -PathType Container)) { return $null }

        $startDay = (Get-Process -Id $w.ProcessId -ErrorAction Stop).StartTime.Date
        $genLogs = @(Get-ChildItem -LiteralPath $logsRoot -Recurse -File -Filter '*.txt' -ErrorAction SilentlyContinue |
            Where-Object { $_.LastWriteTime -ge $startDay } |
            Sort-Object LastWriteTime)
        if ($genLogs.Count -eq 0) { return $null }

        $combined = ($genLogs | ForEach-Object {
            try {
                Read-PtSharedFileText -Path $_.FullName
            } catch [System.IO.FileNotFoundException], [System.IO.DirectoryNotFoundException], [System.IO.IOException] {
                ''
            }
        }) -join "`n"
        $pidMatches = [regex]::Matches($combined, "Starting PowerToys Run with PID=$([regex]::Escape([string]$w.ProcessId))(?!\d)")
        if ($pidMatches.Count -eq 0) { return $null }
        $tail = $combined.Substring($pidMatches[$pidMatches.Count - 1].Index)

        $cycleMatches = [regex]::Matches($tail, 'Set HotKey\(\)')
        if ($cycleMatches.Count -eq 0) { return $null }
        $latestCycle = $tail.Substring($cycleMatches[$cycleMatches.Count - 1].Index)
        if ($latestCycle -match $readyPattern) { return $w }
        return $null
    }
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

    # Use -SkipRecording so unfiltered global-query trees (which may include unrelated user paths/history)
    # are never archived directly; callers record only approved fixture observations.
    $rawJson = Invoke-PtWinApp -Arguments @('inspect', '-w', "$Hwnd", '--depth', "$Depth", '--json') -SkipRecording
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
        # Split before trimming so empty subtitles ("Title : ") retain their separator space.
        $parts = $withoutSuffix -split ' : ', 2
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
        $rowSelectionSupported = $true
        try {
            $sip = $row.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern)
            $isSelected = [bool]$sip.Current.IsSelected
        } catch [System.InvalidOperationException] {
            $rowSelectionSupported = $false
        }

        $ctxListCond = [Windows.Automation.PropertyCondition]::new(
            [Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::List)
        $ctxList = $row.FindFirst([Windows.Automation.TreeScope]::Descendants, $ctxListCond)
        $btnStates = @()
        if ($ctxList) {
            $btnItems = $ctxList.FindAll([Windows.Automation.TreeScope]::Children, $liCond)
            for ($j = 0; $j -lt $btnItems.Count; $j++) {
                $bItem = $btnItems[$j]
                $bSel = $false
                $bSelectionSupported = $true
                try {
                    $bsip = $bItem.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern)
                    $bSel = [bool]$bsip.Current.IsSelected
                } catch [System.InvalidOperationException] {
                    $bSelectionSupported = $false
                }
                if ($isSelected -and $bSel) {
                    $selectedBtnIdx = $j
                    $selectedBtnName = $bItem.Current.Name
                }
                $btnStates += [pscustomobject]@{ Index = $j; Name = $bItem.Current.Name; Selected = $bSel; SelectionSupported = $bSelectionSupported }
            }
        }
        if ($isSelected) { $selectedRowIdx = $i }
        $rowSummaries += [pscustomobject]@{
            Index              = $i
            Name               = ($row.Current.Name -replace "`r`n", ' ').Trim()
            Selected           = $isSelected
            SelectionSupported = $rowSelectionSupported
            Buttons            = $btnStates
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
    if ($FilterText.Length -gt 0 -and ([string]$vp.Current.Value -ceq $FilterText)) {
        # Re-setting the same non-empty filter after PowerLauncher steals focus can leave
        # WinUI 3 ItemsRepeater cards unrealized in UIA ControlView until toggled via ''.
        $vp.SetValue('')
        Start-Sleep -Milliseconds 150
    }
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
    $candidates = [System.Collections.Generic.List[object]]::new()
    $seenRuntimeIds = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($m in $matches) {
        $cur = $m
        for ($i = 0; $i -lt 6 -and $cur; $i++) {
            $pats = @($cur.GetSupportedPatterns() | ForEach-Object { $_.Id })
            if ($pats -contains [Windows.Automation.ExpandCollapsePattern]::Pattern.Id -and
                $cur.Current.ClassName -eq 'Microsoft.UI.Xaml.Controls.Expander') {
                $rid = ($cur.GetRuntimeId() -join ',')
                if ($seenRuntimeIds.Add($rid)) {
                    $candidates.Add([pscustomobject]@{ Expander = $cur; Card = $walker.GetParent($cur) })
                }
                break
            }
            $cur = $walker.GetParent($cur)
        }
    }
    if ($candidates.Count -eq 0) { return $null }
    if ($candidates.Count -gt 1) {
        throw "Ambiguous plugin card match for '$PluginName': found $($candidates.Count) distinct SettingsExpander controls."
    }
    $exp = $candidates[0].Expander
    $card = $candidates[0].Card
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
        PluginName        = $PluginName
        Expander          = $exp
        Card              = $card
        Toggle            = $toggle
        IsEnabled         = $isEnabled
        IsExpanded        = ($ec.Current.ExpandCollapseState -eq [Windows.Automation.ExpandCollapseState]::Expanded)
        ActionKeywordEdit = $kwEdit
        GlobalCheckBox    = $globalCb
        NotAccessibleText = $warnText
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

function Read-PtPowerToysRunSnapshotPayload {
    param([Parameter(Mandatory)]$Reference)

    if (-not $Reference.PSObject.Properties['Schema'] -or ($Reference.Schema -cne 'PtPowerToysRunSnapshotRef.v1')) {
        throw 'PowerToys Run snapshot operations require a PtPowerToysRunSnapshotRef.v1 reference.'
    }
    if (-not $Reference.PSObject.Properties['PrivateStorePath'] -or [string]::IsNullOrWhiteSpace([string]$Reference.PrivateStorePath)) {
        throw 'PowerToys Run snapshot reference is missing PrivateStorePath.'
    }
    if (-not $Reference.PSObject.Properties['PayloadSha256'] -or ([string]$Reference.PayloadSha256 -cnotmatch '^[A-Fa-f0-9]{64}$')) {
        throw 'PowerToys Run snapshot reference requires a valid 64-character SHA-256 PayloadSha256.'
    }
    $p = [IO.Path]::GetFullPath([string]$Reference.PrivateStorePath)
    Assert-PtReportNoLink -Path $p
    if (-not [IO.File]::Exists($p)) {
        throw "Private PowerToys Run snapshot file is missing: $p"
    }
    $bytes = [IO.File]::ReadAllBytes($p)
    if ((Get-PtReportHash $bytes) -cne ([string]$Reference.PayloadSha256)) {
        throw "Private PowerToys Run snapshot hash mismatch at '$p'."
    }
    return ([Text.Encoding]::UTF8.GetString($bytes) | ConvertFrom-Json)
}

function Get-PtPowerToysRunFileSnapshots {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$PrivateStorePath,
        [string]$RunDataDir = (Join-Path $env:LOCALAPPDATA 'Microsoft\PowerToys\PowerToys Run'),
        [string]$RuntimeDataDir,
        [string]$RunnerPath,
        $RootSnapshot,
        [long]$MaxBytes = 4MB,
        [int]$MaxFiles = 256,
        [int]$MaxDirectories = 128
    )

    if (-not [IO.Path]::IsPathFullyQualified($PrivateStorePath)) {
        throw "PrivateStorePath must be a fully qualified path under LOCALAPPDATA: $PrivateStorePath"
    }
    $fullPrivatePath = [IO.Path]::GetFullPath($PrivateStorePath)
    $localPrefix = ([IO.Path]::GetFullPath($env:LOCALAPPDATA).TrimEnd('\') + '\')
    if (-not $fullPrivatePath.StartsWith($localPrefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw "PrivateStorePath must reside under LOCALAPPDATA: $fullPrivatePath"
    }
    Assert-PtReportNoLink -Path $fullPrivatePath

    $activeAttempt = if (Get-Command Get-PtActiveVerificationAttempt -ErrorAction Ignore) { Get-PtActiveVerificationAttempt } else { $null }
    if ($activeAttempt -and $activeAttempt.Run -and $activeAttempt.Run.Workspace) {
        $wsPrefix = ([IO.Path]::GetFullPath($activeAttempt.Run.Workspace).TrimEnd('\') + '\')
        if ($fullPrivatePath.StartsWith($wsPrefix, [StringComparison]::OrdinalIgnoreCase)) {
            throw "PrivateStorePath must be outside the run evidence workspace: $fullPrivatePath"
        }
    }
    $activeSession = if (Get-Command Get-PtActiveResourceSession -ErrorAction Ignore) { Get-PtActiveResourceSession } else { $null }
    if ($activeSession -and $activeSession.PSObject.Properties['Path'] -and $activeSession.Path) {
        $sessWs = [IO.Path]::GetDirectoryName([IO.Path]::GetFullPath([string]$activeSession.Path))
        if ($sessWs -and $fullPrivatePath.StartsWith(($sessWs.TrimEnd('\') + '\'), [StringComparison]::OrdinalIgnoreCase)) {
            throw "PrivateStorePath must be outside the active resource-session workspace: $fullPrivatePath"
        }
    }
    if ([IO.File]::Exists($fullPrivatePath)) {
        throw "PrivateStorePath already exists; supply a distinct path so existing backups are never overwritten: $fullPrivatePath"
    }

    $resolvedRuntimeDir = if ($RuntimeDataDir) {
        $RuntimeDataDir
    } else {
        $resolvedRunner = if ($RunnerPath) { $RunnerPath } else { (Get-PtLifecycleRunner).path }
        $portableDir = Join-Path (Split-Path -LiteralPath $resolvedRunner) 'UserData'
        if (Test-Path -LiteralPath $portableDir -PathType Container) { $portableDir } else { $RunDataDir }
    }
    $settingsSubDir = Join-Path $resolvedRuntimeDir 'Settings'

    $rootGroup = if ($RootSnapshot) {
        $loadedRoot = Read-PtPowerToysRunSnapshotPayload -Reference $RootSnapshot
        if ($loadedRoot.PSObject.Properties['Root'] -and $loadedRoot.Root) { $loadedRoot.Root } else { $loadedRoot }
    } else {
        if (-not (Test-Path -LiteralPath $RunDataDir -PathType Container)) {
            throw "PowerToys Run data directory '$RunDataDir' does not exist; first-use profiles require an isolated fixture."
        }
        [pscustomobject]@{
            Path      = $RunDataDir
            FileNames = @('settings.json')
            Snapshot  = Get-PtFileSetSnapshot -Path $RunDataDir -FileNames @('settings.json') -MaxBytes $MaxBytes
        }
    }

    foreach ($dataRoot in @($RunDataDir, $resolvedRuntimeDir, $rootGroup.Path)) {
        if (-not $dataRoot) { continue }
        $rootPrefix = ([IO.Path]::GetFullPath([string]$dataRoot).TrimEnd('\') + '\')
        if ($fullPrivatePath.StartsWith($rootPrefix, [StringComparison]::OrdinalIgnoreCase)) {
            throw "PrivateStorePath must be outside PowerToys Run data directories ('$dataRoot'): $fullPrivatePath"
        }
    }

    $privateParentDir = [IO.Path]::GetDirectoryName($fullPrivatePath)
    if (-not [IO.Directory]::Exists($privateParentDir)) {
        $dirInfo = [IO.Directory]::CreateDirectory($privateParentDir)
        $acl = [Security.AccessControl.DirectorySecurity]::new()
        $acl.SetAccessRuleProtection($true, $false)
        foreach ($sid in @([Security.Principal.WindowsIdentity]::GetCurrent().User, [Security.Principal.SecurityIdentifier]::new('S-1-5-18'))) {
            $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new(
                $sid, 'FullControl', 'ContainerInherit,ObjectInherit', 'None', 'Allow'))
        }
        [IO.FileSystemAclExtensions]::SetAccessControl($dirInfo, $acl)
    }

    if (-not (Test-Path -LiteralPath $resolvedRuntimeDir -PathType Container)) {
        throw "PowerToys Run runtime data directory '$resolvedRuntimeDir' does not exist; first-use profiles require an isolated fixture."
    }
    $settingsGroup = [pscustomobject]@{
        Path             = $settingsSubDir
        DirectoryExisted = (Test-Path -LiteralPath $settingsSubDir -PathType Container)
        Snapshot         = Get-PtDirectorySnapshot -Path $settingsSubDir -MaxFiles $MaxFiles -MaxBytes $MaxBytes -MaxDirectories $MaxDirectories
    }

    $payload = [pscustomobject]@{
        RunDataDir      = $rootGroup.Path
        RuntimeDataDir  = $resolvedRuntimeDir
        SettingsSubDir  = $settingsSubDir
        MaxBytes        = $MaxBytes
        MaxFiles        = $MaxFiles
        MaxDirectories  = $MaxDirectories
        Root            = $rootGroup
        RuntimeSettings = $settingsGroup
    }

    Write-PtAtomicText -Path $fullPrivatePath -Content ($payload | ConvertTo-Json -Depth 20 -Compress) -Create
    $sha = Get-PtReportHash ([IO.File]::ReadAllBytes($fullPrivatePath))
    # Return only a sanitized reference so CleanupPlan.Arguments never archives private Base64 user history.
    return [pscustomobject]@{
        Schema           = 'PtPowerToysRunSnapshotRef.v1'
        PrivateStorePath = $fullPrivatePath
        PayloadSha256    = $sha
        RunDataDir       = $payload.RunDataDir
        RuntimeDataDir   = $payload.RuntimeDataDir
        SettingsExisted  = [bool]$settingsGroup.DirectoryExisted
    }
}

function Restore-PtPowerToysRunFileSnapshots {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]$Snapshots,
        [Parameter(Mandatory)]$ExpectedSnapshots,
        [string[]]$OwnedRelativePaths = @(
            'PowerToysRunSettings.json', 'PowerToysRunSettings_version.txt',
            'QueryHistory.json', 'QueryHistory_version.txt',
            'UserSelectedRecord.json', 'UserSelectedRecord_version.txt',
            'ImageCache.json', 'ImageCache_version.txt',
            'Pinyin.json', 'Pinyin_version.txt',
            'Plugins\Microsoft.Plugin.Folder\FolderSettings.json', 'Plugins\Microsoft.Plugin.Folder\FolderSettings_version.txt',
            'Plugins\Microsoft.Plugin.Indexer\IndexerSettings.json', 'Plugins\Microsoft.Plugin.Indexer\IndexerSettings_version.txt',
            'Plugins\Microsoft.Plugin.Program\ProgramPluginSettings.json', 'Plugins\Microsoft.Plugin.Program\ProgramPluginSettings_version.txt',
            'Plugins\Microsoft.Plugin.Shell\ShellPluginSettings.json', 'Plugins\Microsoft.Plugin.Shell\ShellPluginSettings_version.txt',
            'Plugins\Microsoft.Plugin.Uri\UriSettings.json', 'Plugins\Microsoft.Plugin.Uri\UriSettings_version.txt'
        ),
        [string[]]$OwnedRelativeDirectories = @(
            'Plugins',
            'Plugins\Microsoft.Plugin.Folder',
            'Plugins\Microsoft.Plugin.Indexer',
            'Plugins\Microsoft.Plugin.Program',
            'Plugins\Microsoft.Plugin.Shell',
            'Plugins\Microsoft.Plugin.Uri'
        )
    )

    $Snapshots = Read-PtPowerToysRunSnapshotPayload -Reference $Snapshots
    $ExpectedSnapshots = Read-PtPowerToysRunSnapshotPayload -Reference $ExpectedSnapshots

    $maxBytes = if ($Snapshots.MaxBytes) { [long]$Snapshots.MaxBytes } else { 4MB }
    $maxFiles = if ($Snapshots.MaxFiles) { [int]$Snapshots.MaxFiles } else { 256 }
    $maxDirs  = if ($Snapshots.MaxDirectories) { [int]$Snapshots.MaxDirectories } else { 128 }

    $receipts = [ordered]@{ RuntimeSettings = $null; Root = $null }
    $errors = [System.Collections.Generic.List[object]]::new()

    try {
        $origSet = $Snapshots.RuntimeSettings
        $expSet  = $ExpectedSnapshots.RuntimeSettings
        if (-not $expSet -or -not $expSet.Snapshot) {
            throw "Expected post-test directory snapshot is required for guarded rollback of '$($origSet.Path)'."
        }
        $restoreArgs = @{
            Snapshot                 = $origSet.Snapshot
            ExpectedState            = $expSet.Snapshot
            OwnedRelativePaths       = $OwnedRelativePaths
            OwnedRelativeDirectories = $OwnedRelativeDirectories
            MaxFiles                 = $maxFiles
            MaxBytes                 = $maxBytes
            MaxDirectories           = $maxDirs
        }
        if (-not $origSet.DirectoryExisted) { $restoreArgs.OwnRoot = $true }
        $receipts.RuntimeSettings = Restore-PtDirectorySnapshot @restoreArgs
    } catch {
        $receipts.RuntimeSettings = [pscustomobject]@{ Error = $_.Exception.Message }
        $errors.Add("RuntimeSettings: $($_.Exception.Message)")
    }

    try {
        $origRoot = $Snapshots.Root
        $expRoot  = $ExpectedSnapshots.Root
        if (-not $expRoot -or -not $expRoot.Snapshot) {
            throw "Expected post-test snapshot is required for guarded rollback of '$($origRoot.Path)'."
        }
        $receipts.Root = Restore-PtFileSetSnapshot -Snapshot $origRoot.Snapshot -ExpectedState $expRoot.Snapshot `
            -OwnedFileNames @($origRoot.FileNames) -MaxBytes $maxBytes
    } catch {
        $receipts.Root = [pscustomobject]@{ Error = $_.Exception.Message }
        $errors.Add("Root: $($_.Exception.Message)")
    }

    $result = [pscustomobject]$receipts
    if ($errors.Count -gt 0) {
        $ex = [System.InvalidOperationException]::new("PowerToys Run file restoration failed ($($errors -join '; ')).")
        $ex.Data['Receipts'] = $result
        throw $ex
    }
    return $result
}

function Test-PtPowerToysRunFileSnapshotsMatch {
    [CmdletBinding()]
    param([Parameter(Mandatory)]$Snapshots)

    $Snapshots = Read-PtPowerToysRunSnapshotPayload -Reference $Snapshots
    $maxBytes = if ($Snapshots.MaxBytes) { [long]$Snapshots.MaxBytes } else { 4MB }
    $maxFiles = if ($Snapshots.MaxFiles) { [int]$Snapshots.MaxFiles } else { 256 }
    $maxDirs  = if ($Snapshots.MaxDirectories) { [int]$Snapshots.MaxDirectories } else { 128 }

    $origRoot = $Snapshots.Root
    if (-not (Test-Path -LiteralPath $origRoot.Path -PathType Container)) { return $false }
    $nowRoot = Get-PtFileSetSnapshot -Path $origRoot.Path -FileNames @($origRoot.FileNames) -MaxBytes $maxBytes
    $mOrig = ConvertTo-PtFileSetSnapshotMap -Snapshot $origRoot.Snapshot -MaxBytes $maxBytes
    $mNow  = ConvertTo-PtFileSetSnapshotMap -Snapshot $nowRoot -MaxBytes $maxBytes
    foreach ($n in @($origRoot.FileNames)) {
        $a = $mOrig[$n]; $b = $mNow[$n]
        if ([bool]$a -ne [bool]$b) { return $false }
        if ($a -and ($a.Sha256 -cne $b.Sha256)) { return $false }
    }

    $origSet = $Snapshots.RuntimeSettings
    $setExistsNow = Test-Path -LiteralPath $origSet.Path -PathType Container
    if (-not $origSet.DirectoryExisted) { return (-not $setExistsNow) }
    if (-not $setExistsNow) { return $false }
    $nowSet = Get-PtDirectorySnapshot -Path $origSet.Path -MaxFiles $maxFiles -MaxBytes $maxBytes -MaxDirectories $maxDirs
    $origMap = ConvertTo-PtDirectorySnapshotMap -Snapshot $origSet.Snapshot -MaxFiles $maxFiles -MaxBytes $maxBytes -MaxDirectories $maxDirs
    $nowMap  = ConvertTo-PtDirectorySnapshotMap -Snapshot $nowSet -MaxFiles $maxFiles -MaxBytes $maxBytes -MaxDirectories $maxDirs
    if ($origMap.Count -ne $nowMap.Count) { return $false }
    foreach ($key in $origMap.Keys) {
        if (-not $nowMap.ContainsKey($key)) { return $false }
        $l = $origMap[$key]; $r = $nowMap[$key]
        if ($l.RelativePath -cne $r.RelativePath -or $l.Kind -cne $r.Kind) { return $false }
        if ($l.Kind -eq 'File' -and ($l.Sha256 -cne $r.Sha256)) { return $false }
    }
    return $true
}
