#requires -Version 7.2
<#
.SYNOPSIS
Command Not Found module verification helpers: OneDrive-safe $PROFILE snapshotting,
header-scoped Settings UIA button lookup, log observation, and fresh PowerShell 7
FeedbackProvider session checks.
.NOTES
Observations and restoration receipts only; never embeds PASS/FAIL verdicts or discloses
private user $PROFILE contents. Top-level code is definitions-only (no import-time side effects).
#>

function Resolve-PtCommandNotFoundPwsh {
    <#
    .SYNOPSIS
    Resolve pwsh.exe using the same Machine-then-User PATH order as CmdNotFoundViewModel.
    #>
    [CmdletBinding()]
    param()
    $machinePath = [Environment]::GetEnvironmentVariable('PATH', [EnvironmentVariableTarget]::Machine)
    $userPath = [Environment]::GetEnvironmentVariable('PATH', [EnvironmentVariableTarget]::User)
    $combined = (($machinePath ?? '') + ';' + ($userPath ?? '')).Split(';', [StringSplitOptions]::RemoveEmptyEntries)
    $resolved = $null
    $isPreview = $false
    foreach ($dir in $combined) {
        $trimmed = $dir.Trim()
        if (-not $trimmed) { continue }
        $candidate = Join-Path $trimmed 'pwsh.exe'
        if ([IO.File]::Exists($candidate)) {
            $resolved = $candidate
            break
        }
    }
    if (-not $resolved) {
        foreach ($dir in $combined) {
            $trimmed = $dir.Trim()
            if (-not $trimmed) { continue }
            $preview = Join-Path $trimmed 'pwsh-preview.cmd'
            if ([IO.File]::Exists($preview)) {
                $resolved = $preview
                $isPreview = $true
                break
            }
        }
    }
    if (-not $resolved) {
        return [pscustomobject]@{
            Found     = $false
            Path      = $null
            IsPreview = $false
            Version   = $null
            Profile   = $null
        }
    }
    $probe = & $resolved -NoProfile -NonInteractive -Command '[pscustomobject]@{ Version = $PSVersionTable.PSVersion.ToString(); Profile = $PROFILE } | ConvertTo-Json -Compress' 2>$null
    $parsed = if ($probe) { ($probe -join "`n") | ConvertFrom-Json } else { $null }
    [pscustomobject]@{
        Found     = $true
        Path      = $resolved
        IsPreview = $isPreview
        Version   = if ($parsed) { [string]$parsed.Version } else { $null }
        Profile   = if ($parsed) { [string]$parsed.Profile } else { $null }
    }
}

function Assert-PtCommandNotFoundLeafRegularFile {
    param([Parameter(Mandatory)][string]$Path)
    if (Test-Path -LiteralPath $Path -PathType Container) {
        throw "Expected a file, not a directory: $Path"
    }
    if ([IO.File]::Exists($Path)) {
        $fi = [IO.FileInfo]::new($Path)
        if ($null -ne $fi.LinkTarget) {
            throw "Leaf profile file is a symbolic link or junction: $Path"
        }
        $attrs = [uint32]$fi.Attributes
        # Reject offline or unhydrated Cloud Files placeholders (Offline | RecallOnOpen | RecallOnDataAccess).
        # Locally hydrated OneDrive Known Folder Move files carry ReparsePoint (0x400) with LinkTarget = null and are supported.
        if (($attrs -band (0x1000u -bor 0x40000u -bor 0x400000u)) -ne 0) {
            throw "Leaf profile file is an unhydrated Cloud Files placeholder: $Path"
        }
    }
}

function Get-PtCommandNotFoundProfileSnapshot {
    <#
    .SYNOPSIS
    Capture exact in-memory baseline bytes, existence, SHA256, and non-empty line set of PowerShell 7 $PROFILE.
    Supports hydrated files inside OneDrive Known Folder Move while rejecting leaf symlinks/placeholders.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Path
    )
    $fullPath = [IO.Path]::GetFullPath($Path)
    Assert-PtCommandNotFoundLeafRegularFile -Path $fullPath
    $exists = [IO.File]::Exists($fullPath)
    $bytes = [byte[]]@()
    $base64 = $null
    $sha256 = ''
    $nonEmptyLines = @()
    if ($exists) {
        $bytes1 = Read-PtSharedFileBytes -Path $fullPath
        $bytes2 = Read-PtSharedFileBytes -Path $fullPath
        if ($bytes1.Length -ne $bytes2.Length -or [Convert]::ToBase64String($bytes1) -cne [Convert]::ToBase64String($bytes2)) {
            throw "Profile file changed during baseline capture: $fullPath"
        }
        $bytes = $bytes1
        $base64 = [Convert]::ToBase64String($bytes)
        $sha256 = Get-PtReportHash $bytes
        $text = [Text.Encoding]::UTF8.GetString($bytes)
        if ($text.Length -gt 0 -and $text[0] -eq [char]0xFEFF) { $text = $text.Substring(1) }
        $nonEmptyLines = @($text -split "`r?`n" | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
    }
    [pscustomobject]@{
        Schema        = 'PtCnfProfileSnapshot.v1'
        Path          = $fullPath
        Exists        = $exists
        LengthBytes   = $bytes.Length
        Sha256        = $sha256
        Base64        = $base64
        NonEmptyLines = $nonEmptyLines
    }
}

function Restore-PtCommandNotFoundProfileSnapshot {
    <#
    .SYNOPSIS
    Conflict-checked byte-exact restoration of PowerShell 7 $PROFILE (including restoring original absence).
    Never consumes the baseline snapshot; safe to inspect and retry on failure.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]$Baseline,
        [Parameter(Mandatory)]$ExpectedState
    )
    if ($Baseline.Schema -cne 'PtCnfProfileSnapshot.v1' -or $ExpectedState.Schema -cne 'PtCnfProfileSnapshot.v1') {
        throw 'Restore-PtCommandNotFoundProfileSnapshot requires PtCnfProfileSnapshot.v1 snapshots.'
    }
    if ($Baseline.Path -ine $ExpectedState.Path) {
        throw 'Baseline and ExpectedState must refer to the same profile path.'
    }
    $path = $Baseline.Path
    Assert-PtCommandNotFoundLeafRegularFile -Path $path
    $current = Get-PtCommandNotFoundProfileSnapshot -Path $path
    $matchesBaseline = ($current.Exists -eq $Baseline.Exists) -and ($current.Sha256 -ceq $Baseline.Sha256)
    $matchesExpected = ($current.Exists -eq $ExpectedState.Exists) -and ($current.Sha256 -ceq $ExpectedState.Sha256)
    if (-not $matchesBaseline -and -not $matchesExpected) {
        return [pscustomobject]@{
            Path            = $path
            Restored        = $false
            MatchesBaseline = $false
            Conflict        = $true
            OriginalExists  = $Baseline.Exists
            CurrentExists   = $current.Exists
            OriginalSha256  = $Baseline.Sha256
            CurrentSha256   = $current.Sha256
            Reason          = "Conflict: current file ($($current.Sha256)) matches neither baseline ($($Baseline.Sha256)) nor expected post-mutation state ($($ExpectedState.Sha256))."
        }
    }
    if (-not $matchesBaseline) {
        if ($Baseline.Exists) {
            $parent = Split-Path $path -Parent
            if ($parent -and -not (Test-Path -LiteralPath $parent)) {
                New-Item -ItemType Directory -Path $parent -Force | Out-Null
            }
            $origBytes = [Convert]::FromBase64String($Baseline.Base64)
            [IO.File]::WriteAllBytes($path, $origBytes)
        } elseif ([IO.File]::Exists($path)) {
            [IO.File]::Delete($path)
        }
    }
    $after = Get-PtCommandNotFoundProfileSnapshot -Path $path
    $verified = ($after.Exists -eq $Baseline.Exists) -and ($after.Sha256 -ceq $Baseline.Sha256)
    [pscustomobject]@{
        Path            = $path
        Restored        = $verified
        MatchesBaseline = $verified
        Conflict        = $false
        OriginalExists  = $Baseline.Exists
        CurrentExists   = $after.Exists
        OriginalSha256  = $Baseline.Sha256
        CurrentSha256   = $after.Sha256
        Reason          = if ($verified) { 'Profile matches captured baseline.' } else { 'Post-write verification did not match baseline.' }
    }
}

function Get-PtCommandNotFoundProfileState {
    <#
    .SYNOPSIS
    Inspect privacy-safe Command Not Found registration markers in PowerShell 7 $PROFILE
    without disclosing private user profile lines.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Path,
        [string[]]$BaselineNonEmptyLines = @()
    )
    $fullPath = [IO.Path]::GetFullPath($Path)
    Assert-PtCommandNotFoundLeafRegularFile -Path $fullPath
    $exists = [IO.File]::Exists($fullPath)
    $bytes = if ($exists) { Read-PtSharedFileBytes -Path $fullPath } else { [byte[]]@() }
    $sha256 = if ($exists) { Get-PtReportHash $bytes } else { '' }
    $text = if ($exists) { [Text.Encoding]::UTF8.GetString($bytes) } else { '' }
    if ($text.Length -gt 0 -and $text[0] -eq [char]0xFEFF) { $text = $text.Substring(1) }
    $lines = if ($exists) { @($text -split "`r?`n") } else { @() }
    $allBaselineIntact = $true
    foreach ($bl in @($BaselineNonEmptyLines | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })) {
        if ($lines -notcontains $bl) {
            $allBaselineIntact = $false
            break
        }
    }
    [pscustomobject]@{
        Path                   = $fullPath
        Exists                 = $exists
        LengthBytes            = $bytes.Length
        Sha256                 = $sha256
        CurrentGuidMarkerCount = ([regex]::Matches($text, 'f45873b3-b655-43a6-b217-97c00aa0db58')).Count
        LegacyGuidMarkerCount  = ([regex]::Matches($text, '34de4b3d-13a8-4540-b76d-b9e8d3851756')).Count
        HasCurrentImport       = [bool]($text -match 'Import-Module\s+-Name\s+Microsoft\.WinGet\.CommandNotFound')
        HasLegacyPsd1Import    = [bool]($text -match 'Import-Module\s+.*WinGetCommandNotFound\.psd1')
        AllBaselineLinesIntact = $allBaselineIntact
    }
}

function Find-PtCommandNotFoundHeaderAction {
    <#
    .SYNOPSIS
    Locate the Command Not Found SettingsExpander header action button (Install or Uninstall)
    while excluding Install buttons inside prerequisite SettingsCards.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][long]$Hwnd,
        [Parameter(Mandatory)][string]$Name,
        [switch]$SkipRecording
    )
    $winappArgs = @('inspect', 'CmdNotFoundEnable', '-w', "$Hwnd", '--depth', '5', '--json')
    $raw = if ($SkipRecording) {
        Invoke-PtWinApp -Arguments $winappArgs -SkipRecording
    } else {
        Invoke-PtWinApp -Arguments $winappArgs
    }
    $tree = $raw | ConvertFrom-Json
    $matches = [System.Collections.Generic.List[object]]::new()
    function Walk-CnfNode($node, [bool]$insidePrereqCard) {
        if (-not $node) { return }
        $aid = if ($node.PSObject.Properties['automationId']) { [string]$node.automationId } else { '' }
        $isPrereq = $insidePrereqCard -or ($aid -in 'CmdNotFoundPowerShellDetection', 'CmdNotFoundWinGetClientDetection')
        $type = if ($node.PSObject.Properties['type']) { [string]$node.type } else { '' }
        $nodeName = if ($node.PSObject.Properties['name']) { [string]$node.name } else { '' }
        if (-not $isPrereq -and $nodeName -eq $Name -and $type -in 'Button', 'Hyperlink') {
            $matches.Add([pscustomobject]@{
                Name         = $nodeName
                Type         = $type
                Selector     = [string]$node.selector
                IsEnabled    = [bool]$node.isEnabled
                IsOffscreen  = [bool]$node.isOffscreen
                IsInvokable  = [bool]$node.isInvokable
            })
        }
        if ($node.PSObject.Properties['children'] -and $node.children) {
            foreach ($child in $node.children) {
                Walk-CnfNode $child $isPrereq
            }
        }
    }
    $roots = if ($tree.PSObject.Properties['windows'] -and $tree.windows) {
        @($tree.windows | ForEach-Object { $_.elements })
    } else {
        @($tree)
    }
    foreach ($root in $roots) {
        Walk-CnfNode $root $false
    }
    return @($matches)
}

function Get-PtCommandNotFoundLogs {
    <#
    .SYNOPSIS
    Read the Command Not Found Settings page read-only Installation logs TextBox value.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][long]$Hwnd,
        [string]$LabelName = 'Installation logs',
        [switch]$SkipRecording
    )
    $winappArgs = @('get-value', $LabelName, '--type', 'Edit', '-w', "$Hwnd", '--json')
    $raw = if ($SkipRecording) {
        Invoke-PtWinApp -Arguments $winappArgs -SkipRecording
    } else {
        Invoke-PtWinApp -Arguments $winappArgs
    }
    $parsed = $raw | ConvertFrom-Json
    if ($parsed.PSObject.Properties['text']) { return [string]$parsed.text }
    if ($parsed.PSObject.Properties['value']) { return [string]$parsed.value }
    return [string]$raw
}

function Test-PtCommandNotFoundSession {
    <#
    .SYNOPSIS
    Launch a fresh PowerShell 7 session that loads the user's real $PROFILE and observe startup
    errors, Microsoft.WinGet.CommandNotFound module load, WinGet FeedbackProvider registration,
    and package suggestion output for an uninstalled command.
    #>
    [CmdletBinding()]
    param(
        [string]$PwshPath,
        [string[]]$CandidateCommands = @('jq', 'fzf', 'bat', 'fd', 'hyperfine', 'atom', 'powertoys'),
        [int]$MaxAttempts = 4,
        [int]$RetryDelaySeconds = 2,
        [int]$FeedbackTimeoutMs = 15000
    )
    if (-not $PwshPath) {
        $resolved = Resolve-PtCommandNotFoundPwsh
        if (-not $resolved.Found) { throw 'PowerShell 7 executable not found on Machine/User PATH.' }
        $PwshPath = $resolved.Path
    }
    $candLiteral = ($CandidateCommands | ForEach-Object { "'" + ($_.Replace("'", "''")) + "'" }) -join ','
    $probeScript = @"
`$ErrorActionPreference = 'Continue'
`$startupErrors = @(`$Error | ForEach-Object { `$_.ToString() })
`$mod = Get-Module -Name Microsoft.WinGet.CommandNotFound | Select-Object -First 1
`$sm = [System.Management.Automation.Subsystem.SubsystemManager]
`$mi = (`$sm.GetMethods([Reflection.BindingFlags]'Public,NonPublic,Static') | Where-Object { `$_.Name -eq 'GetSubsystems' -and `$_.IsGenericMethodDefinition } | Select-Object -First 1).MakeGenericMethod([System.Management.Automation.Subsystem.Feedback.IFeedbackProvider])
`$providers = @(`$mi.Invoke(`$null, @()))
`$wg = `$providers | Where-Object { `$_.Id -eq [guid]'09cd038b-a75f-4d91-8f71-f29e1ab480dc' -or `$_.Name -like '*WinGet*' } | Select-Object -First 1
`$chosen = `$null
foreach (`$c in @($candLiteral)) {
    if (-not (Get-Command `$c -ErrorAction SilentlyContinue)) {
        `$chosen = `$c
        break
    }
}
`$header = `$null
`$actions = @()
`$attemptsUsed = 0
`$fbError = `$null
if (`$wg -and `$chosen) {
    `$errRec = `$null
    try { & `$chosen 2>`$null } catch { `$errRec = `$_ }
    `$ctor = [System.Management.Automation.Subsystem.Feedback.FeedbackContext].GetConstructors([Reflection.BindingFlags]'Public,NonPublic,Instance') | Where-Object { `$_.GetParameters().Count -eq 4 } | Select-Object -First 1
    `$cwd = `$ExecutionContext.SessionState.Path.CurrentLocation
    `$ctx = `$ctor.Invoke(@(
        [System.Management.Automation.Subsystem.Feedback.FeedbackTrigger]::CommandNotFound,
        `$chosen,
        `$cwd,
        `$errRec
    ))
    for (`$i = 1; `$i -le $MaxAttempts; `$i++) {
        `$attemptsUsed = `$i
        `$cts = [System.Threading.CancellationTokenSource]::new($FeedbackTimeoutMs)
        try {
            `$item = `$wg.GetFeedback(`$ctx, `$cts.Token)
            if (`$item) {
                `$header = [string]`$item.Header
                if (`$item.RecommendedActions) { `$actions = @(`$item.RecommendedActions | ForEach-Object { [string]`$_ }) }
                break
            }
        } catch {
            `$fbError = `$_.Exception.Message
        } finally {
            `$cts.Dispose()
        }
        if (`$i -lt $MaxAttempts) { Start-Sleep -Seconds $RetryDelaySeconds }
    }
}
[pscustomobject]@{
    PwshVersion             = `$PSVersionTable.PSVersion.ToString()
    StartupErrorCount       = `$startupErrors.Count
    StartupErrors           = `$startupErrors
    ModuleLoaded            = [bool]`$mod
    ModuleVersion           = if (`$mod) { `$mod.Version.ToString() } else { `$null }
    WinGetProviderRegistered = [bool]`$wg
    WinGetProviderId        = if (`$wg) { `$wg.Id.ToString() } else { `$null }
    ProbedCommand           = `$chosen
    FeedbackReceived        = [bool](`$header -and `$actions.Count -gt 0)
    FeedbackHeader          = `$header
    RecommendedActions      = `$actions
    AttemptsUsed            = `$attemptsUsed
    FeedbackError           = `$fbError
} | ConvertTo-Json -Depth 4 -Compress
"@
    $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($probeScript))
    $psi = [Diagnostics.ProcessStartInfo]::new()
    $psi.FileName = $PwshPath
    $psi.Arguments = "-NoLogo -NonInteractive -EncodedCommand $encoded"
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.CreateNoWindow = $true
    $proc = [Diagnostics.Process]::Start($psi)
    try {
        $stdout = $proc.StandardOutput.ReadToEnd()
        $stderr = $proc.StandardError.ReadToEnd()
        if (-not $proc.WaitForExit(60000)) {
            $proc.Kill()
            throw 'Timed out waiting for child PowerShell 7 Command Not Found probe session.'
        }
    } finally {
        $proc.Dispose()
    }
    $jsonLine = @($stdout -split "`r?`n" | Where-Object { $_.TrimStart().StartsWith('{') } | Select-Object -Last 1)
    if (-not $jsonLine) {
        throw "Child PowerShell 7 probe produced no JSON output (stderr: $stderr)."
    }
    $obj = $jsonLine[0] | ConvertFrom-Json
    [pscustomobject]@{
        PwshPath                 = $PwshPath
        PwshVersion              = $obj.PwshVersion
        StartupErrorCount        = [int]$obj.StartupErrorCount
        StartupErrors            = @($obj.StartupErrors)
        ModuleLoaded             = [bool]$obj.ModuleLoaded
        ModuleVersion            = $obj.ModuleVersion
        WinGetProviderRegistered = [bool]$obj.WinGetProviderRegistered
        WinGetProviderId         = $obj.WinGetProviderId
        ProbedCommand            = $obj.ProbedCommand
        FeedbackReceived         = [bool]$obj.FeedbackReceived
        FeedbackHeader           = $obj.FeedbackHeader
        RecommendedActions       = @($obj.RecommendedActions)
        AttemptsUsed             = [int]$obj.AttemptsUsed
        FeedbackError            = $obj.FeedbackError
        Stderr                   = $stderr.Trim()
    }
}
