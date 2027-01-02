#requires -Version 7.2
<#
.SYNOPSIS
Read-only Mouse Without Borders session-policy/TCP probes, redacted settings inspection,
and settings-file settle waits.
.NOTES
Observations and settle waits only: never mutates settings.json, terminates processes,
exposes raw SecurityKey strings, or assigns verification verdicts.
#>

function Initialize-PtMwbNative {
    if (-not ('PtMwbSessionNative' -as [type])) {
        Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class PtMwbSessionNative {
    [DllImport("kernel32.dll")]
    public static extern uint WTSGetActiveConsoleSessionId();
}
'@ -ErrorAction Stop
    }
}

function Get-PtMwbSessionPolicyState {
    <#
    .SYNOPSIS
    Observe current vs. active console session ID, MWB worker/service/helper processes,
    and active TCP listeners (configured TCPPort and TCPPort+1, default 15100/15101)
    without mutating state.
    #>
    [CmdletBinding()]
    param(
        [string]$SettingsPath = (Join-Path $env:LOCALAPPDATA 'Microsoft\PowerToys\MouseWithoutBorders\settings.json'),
        [Nullable[int]]$BasePort
    )
    Initialize-PtMwbNative
    $consoleSessionId = [uint32][PtMwbSessionNative]::WTSGetActiveConsoleSessionId()
    $currentSessionId = [int](Get-Process -Id $PID).SessionId
    $resolvedBasePort = if ($null -ne $BasePort) { [int]$BasePort } else { 15100 }
    if ($null -eq $BasePort -and $SettingsPath -and [IO.File]::Exists($SettingsPath)) {
        try {
            $parsed = ConvertFrom-PtReportJson ([Text.Encoding]::UTF8.GetString((Read-PtSharedFileBytes -Path $SettingsPath)).TrimStart([char]0xFEFF))
            if ($parsed -and $parsed.properties -and $parsed.properties.PSObject.Properties['TCPPort'] -and
                $parsed.properties.TCPPort -and $parsed.properties.TCPPort.PSObject.Properties['value'] -and
                $null -ne $parsed.properties.TCPPort.value) {
                $candidatePort = [int]$parsed.properties.TCPPort.value
                if ($candidatePort -gt 0 -and $candidatePort -lt 65535) { $resolvedBasePort = $candidatePort }
            }
        } catch [System.IO.IOException] {
        } catch [System.ArgumentException] {
        }
    }
    $probedPorts = @($resolvedBasePort, ($resolvedBasePort + 1))
    $workerProcs = @(Get-Process -Name 'PowerToys.MouseWithoutBorders' -ErrorAction SilentlyContinue |
        Select-Object Id, SessionId, Path)
    $serviceProcs = @(Get-Process -Name 'PowerToys.MouseWithoutBordersService' -ErrorAction SilentlyContinue |
        Select-Object Id, SessionId, Path)
    $helperProcs = @(Get-Process -Name 'PowerToys.MouseWithoutBordersHelper' -ErrorAction SilentlyContinue |
        Select-Object Id, SessionId, Path)
    $listeners = @(Get-NetTCPConnection -LocalPort $probedPorts -State Listen -ErrorAction SilentlyContinue |
        Select-Object LocalAddress, LocalPort, OwningProcess)
    $svc = Get-Service -Name 'PowerToys.MWB.Service' -ErrorAction SilentlyContinue
    [pscustomobject]@{
        CurrentSessionId       = $currentSessionId
        ActiveConsoleSessionId = $consoleSessionId
        IsConsoleSession       = ($consoleSessionId -ne [uint32]::MaxValue -and $currentSessionId -eq [int]$consoleSessionId)
        ProbedTcpPorts         = $probedPorts
        WorkerProcesses        = $workerProcs
        ServiceProcesses       = $serviceProcs
        HelperProcesses        = $helperProcs
        TcpListeners           = $listeners
        ServiceRegistered      = ($null -ne $svc)
        ServiceStatus          = if ($svc) { $svc.Status.ToString() } else { 'Absent' }
    }
}

function Get-PtMwbRedactedSettings {
    <#
    .SYNOPSIS
    Read MouseWithoutBorders\settings.json and return parsed fields with SecurityKey replaced
    by its length, SHA256 prefix, and encrypted-prefix flag so raw pairing keys never leak.
    Absent JSON properties remain $null rather than coerced defaults.
    #>
    [CmdletBinding()]
    param(
        [string]$Path = (Join-Path $env:LOCALAPPDATA 'Microsoft\PowerToys\MouseWithoutBorders\settings.json'),
        [ValidateRange(1, 20)][int]$MaxReadAttempts = 6
    )
    $bytes = $null
    $json = $null
    $lastError = $null
    for ($attempt = 1; $attempt -le $MaxReadAttempts; $attempt++) {
        try {
            $candidateBytes = Read-PtSharedFileBytes -Path $Path
            if (-not $candidateBytes -or $candidateBytes.Length -eq 0) {
                throw [System.IO.InvalidDataException]::new("Settings file '$Path' was empty during concurrent write.")
            }
            $text = [Text.Encoding]::UTF8.GetString($candidateBytes).TrimStart([char]0xFEFF)
            if ([string]::IsNullOrWhiteSpace($text)) {
                throw [System.IO.InvalidDataException]::new("Settings file '$Path' contained only whitespace during concurrent write.")
            }
            $parsed = ConvertFrom-PtReportJson $text
            if (-not $parsed -or -not $parsed.PSObject.Properties['properties'] -or $null -eq $parsed.properties) {
                throw [System.IO.InvalidDataException]::new("Settings file '$Path' is missing the required 'properties' object.")
            }
            $bytes = $candidateBytes
            $json = $parsed
            break
        } catch [System.IO.IOException] {
            $lastError = $_
        } catch [System.ArgumentException] {
            $lastError = $_
        }
        if ($attempt -lt $MaxReadAttempts) { Start-Sleep -Milliseconds 150 }
    }
    if (-not $json) {
        throw [System.IO.InvalidDataException]::new("Failed to read valid Mouse Without Borders settings from '$Path' after $MaxReadAttempts attempt(s): $($lastError.Exception.Message)", $lastError.Exception)
    }

    $fileSha256 = Get-PtReportHash $bytes
    $p = $json.properties
    $getWrapped = {
        param([string]$Name)
        if (-not $p.PSObject.Properties[$Name] -or $null -eq $p.$Name) { return $null }
        if ($p.$Name.PSObject.Properties['value']) { return $p.$Name.value }
        return $null
    }
    $getDirect = {
        param([string]$Name)
        if (-not $p.PSObject.Properties[$Name]) { return $null }
        return $p.$Name
    }

    $skRaw = & $getWrapped 'SecurityKey'
    $skPresent = ($null -ne $skRaw)
    $sk = if ($skPresent) { [string]$skRaw } else { $null }
    $skHash = if ($sk) { Get-PtReportHash ([Text.Encoding]::UTF8.GetBytes($sk)) } else { '' }
    $exclRaw = & $getWrapped 'EasyMouseFullscreenSwitchBlockExcludedApps'
    $matrixRaw = & $getDirect 'MachineMatrixString'

    [pscustomobject]@{
        Path                   = $Path
        FileSha256             = $fileSha256
        SecurityKeyLen         = if ($skPresent) { $sk.Length } else { $null }
        SecurityKeySha256Pfx   = if ($skHash) { $skHash.Substring(0, [Math]::Min(16, $skHash.Length)) } elseif ($skPresent) { '' } else { $null }
        SecurityKeyIsEncrypted = if ($skPresent) { $sk.StartsWith('mwb-dpapi:', [StringComparison]::OrdinalIgnoreCase) } else { $null }
        UseService             = & $getWrapped 'UseService'
        ShowOriginalUI         = & $getWrapped 'ShowOriginalUI'
        WrapMouse              = & $getWrapped 'WrapMouse'
        MoveMouseRelatively    = & $getWrapped 'MoveMouseRelatively'
        BlockMouseAtScreenCorners = & $getWrapped 'BlockMouseAtScreenCorners'
        HideMouseAtScreenEdge  = & $getWrapped 'HideMouseAtScreenEdge'
        DrawMouseCursor        = & $getWrapped 'DrawMouseCursor'
        ShareClipboard         = & $getWrapped 'ShareClipboard'
        TransferFile           = & $getWrapped 'TransferFile'
        ValidateRemoteMachineIP = & $getWrapped 'ValidateRemoteMachineIP'
        SameSubnetOnly         = & $getWrapped 'SameSubnetOnly'
        BlockScreenSaverOnOtherMachines = & $getWrapped 'BlockScreenSaverOnOtherMachines'
        ShowClipboardAndNetworkStatusMessages = & $getWrapped 'ShowClipboardAndNetworkStatusMessages'
        MatrixOneRow           = & $getWrapped 'MatrixOneRow'
        MachineMatrixString    = if ($null -ne $matrixRaw) { @($matrixRaw) } else { $null }
        EasyMouse              = & $getWrapped 'EasyMouse'
        DisableEasyMouseWhenForegroundWindowIsFullscreen = & $getWrapped 'DisableEasyMouseWhenForegroundWindowIsFullscreen'
        EasyMouseFullscreenSwitchBlockExcludedApps = if ($null -ne $exclRaw) { @($exclRaw) } else { $null }
        HotKeySwitchMachine    = & $getWrapped 'HotKeySwitchMachine'
        ToggleEasyMouseShortcut = & $getDirect 'ToggleEasyMouseShortcut'
        LockMachineShortcut    = & $getDirect 'LockMachineShortcut'
        ReconnectShortcut      = & $getDirect 'ReconnectShortcut'
        Switch2AllPCShortcut   = & $getDirect 'Switch2AllPCShortcut'
        TCPPort                = & $getWrapped 'TCPPort'
        Name2IP                = & $getWrapped 'Name2IP'
    }
}

function Wait-PtMwbSettingsSettled {
    <#
    .SYNOPSIS
    Observe MouseWithoutBorders\settings.json until its SHA256 stays unchanged across
    consecutive samples (optionally matching ExpectedSha256).
    .NOTES
    Post-write stability observer only — does not quiesce in-flight writers or verify
    in-memory runtime adoption. Quiesce writers before file rollback and verify runtime
    state separately. Retries only transient IOException sharing/rename races.
    #>
    [CmdletBinding()]
    param(
        [string]$Path = (Join-Path $env:LOCALAPPDATA 'Microsoft\PowerToys\MouseWithoutBorders\settings.json'),
        [string]$ExpectedSha256,
        [ValidateRange(200, 10000)][int]$StableMilliseconds = 900,
        [ValidateRange(1, 30)][double]$TimeoutSeconds = 10
    )
    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    $lastHash = $null
    $stableSince = $null
    $lastIoError = $null
    while ([DateTime]::UtcNow -lt $deadline) {
        try {
            $hash = Get-PtReportHash (Read-PtSharedFileBytes -Path $Path)
            $lastIoError = $null
            $matchesExpected = (-not $ExpectedSha256) -or ($hash -ieq $ExpectedSha256)
            if ($matchesExpected -and $hash -ieq $lastHash) {
                if (([DateTime]::UtcNow - $stableSince).TotalMilliseconds -ge $StableMilliseconds) {
                    return [pscustomobject]@{ Settled = $true; Sha256 = $hash; MatchesExpected = $matchesExpected }
                }
            } else {
                $lastHash = $hash
                $stableSince = [DateTime]::UtcNow
            }
        } catch [System.IO.IOException] {
            $lastIoError = $_.Exception.Message
            $lastHash = $null
            $stableSince = $null
        }
        Start-Sleep -Milliseconds 150
    }
    $ioDetail = if ($lastIoError) { "; last I/O error: $lastIoError" } else { '' }
    throw "Mouse Without Borders settings file '$Path' did not settle within $TimeoutSeconds seconds (last hash: $lastHash$ioDetail)."
}
