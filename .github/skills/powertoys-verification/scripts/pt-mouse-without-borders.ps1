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
    and active TCP 15100/15101 listeners without mutating state.
    #>
    [CmdletBinding()]
    param()
    Initialize-PtMwbNative
    $consoleSessionId = [uint32][PtMwbSessionNative]::WTSGetActiveConsoleSessionId()
    $currentSessionId = [int](Get-Process -Id $PID).SessionId
    $workerProcs = @(Get-Process -Name 'PowerToys.MouseWithoutBorders' -ErrorAction SilentlyContinue |
        Select-Object Id, SessionId, Path)
    $serviceProcs = @(Get-Process -Name 'PowerToys.MouseWithoutBordersService' -ErrorAction SilentlyContinue |
        Select-Object Id, SessionId, Path)
    $helperProcs = @(Get-Process -Name 'PowerToys.MouseWithoutBordersHelper' -ErrorAction SilentlyContinue |
        Select-Object Id, SessionId, Path)
    $listeners = @(Get-NetTCPConnection -LocalPort 15100, 15101 -State Listen -ErrorAction SilentlyContinue |
        Select-Object LocalAddress, LocalPort, OwningProcess)
    $svc = Get-Service -Name 'PowerToys.MWB.Service' -ErrorAction SilentlyContinue
    [pscustomobject]@{
        CurrentSessionId       = $currentSessionId
        ActiveConsoleSessionId = $consoleSessionId
        IsConsoleSession       = ($consoleSessionId -ne [uint32]::MaxValue -and $currentSessionId -eq [int]$consoleSessionId)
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
    #>
    [CmdletBinding()]
    param(
        [string]$Path = (Join-Path $env:LOCALAPPDATA 'Microsoft\PowerToys\MouseWithoutBorders\settings.json')
    )
    $bytes = Read-PtSharedFileBytes -Path $Path
    $fileSha256 = Get-PtReportHash $bytes
    $text = [Text.Encoding]::UTF8.GetString($bytes).TrimStart([char]0xFEFF)
    $json = $text | ConvertFrom-Json
    $p = $json.properties
    $sk = if ($p -and $p.PSObject.Properties['SecurityKey'] -and $p.SecurityKey) { [string]$p.SecurityKey.value } else { '' }
    $skHash = if ($sk) { Get-PtReportHash ([Text.Encoding]::UTF8.GetBytes($sk)) } else { '' }
    [pscustomobject]@{
        Path                   = $Path
        FileSha256             = $fileSha256
        SecurityKeyLen         = $sk.Length
        SecurityKeySha256Pfx   = if ($skHash) { $skHash.Substring(0, [Math]::Min(16, $skHash.Length)) } else { '' }
        SecurityKeyIsEncrypted = $sk.StartsWith('mwb-dpapi:', [StringComparison]::OrdinalIgnoreCase)
        UseService             = [bool]$p.UseService.value
        ShowOriginalUI         = [bool]$p.ShowOriginalUI.value
        WrapMouse              = [bool]$p.WrapMouse.value
        MoveMouseRelatively    = [bool]$p.MoveMouseRelatively.value
        BlockMouseAtScreenCorners = [bool]$p.BlockMouseAtScreenCorners.value
        HideMouseAtScreenEdge  = [bool]$p.HideMouseAtScreenEdge.value
        DrawMouseCursor        = [bool]$p.DrawMouseCursor.value
        ShareClipboard         = [bool]$p.ShareClipboard.value
        TransferFile           = [bool]$p.TransferFile.value
        ValidateRemoteMachineIP = [bool]$p.ValidateRemoteMachineIP.value
        SameSubnetOnly         = [bool]$p.SameSubnetOnly.value
        BlockScreenSaverOnOtherMachines = [bool]$p.BlockScreenSaverOnOtherMachines.value
        ShowClipboardAndNetworkStatusMessages = [bool]$p.ShowClipboardAndNetworkStatusMessages.value
        MatrixOneRow           = [bool]$p.MatrixOneRow.value
        MachineMatrixString    = @($p.MachineMatrixString)
        EasyMouse              = [int]$p.EasyMouse.value
        DisableEasyMouseWhenForegroundWindowIsFullscreen = [bool]$p.DisableEasyMouseWhenForegroundWindowIsFullscreen.value
        EasyMouseFullscreenSwitchBlockExcludedApps = @($p.EasyMouseFullscreenSwitchBlockExcludedApps.value)
        HotKeySwitchMachine    = [int]$p.HotKeySwitchMachine.value
        ToggleEasyMouseShortcut = $p.ToggleEasyMouseShortcut
        LockMachineShortcut    = $p.LockMachineShortcut
        ReconnectShortcut      = $p.ReconnectShortcut
        Switch2AllPCShortcut   = $p.Switch2AllPCShortcut
        Name2IP                = [string]$p.Name2IP.value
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
    while ([DateTime]::UtcNow -lt $deadline) {
        try {
            $hash = Get-PtReportHash (Read-PtSharedFileBytes -Path $Path)
            $matchesExpected = (-not $ExpectedSha256) -or ($hash -ceq $ExpectedSha256)
            if ($matchesExpected -and $hash -ceq $lastHash) {
                if (([DateTime]::UtcNow - $stableSince).TotalMilliseconds -ge $StableMilliseconds) {
                    return [pscustomobject]@{ Settled = $true; Sha256 = $hash; MatchesExpected = $matchesExpected }
                }
            } else {
                $lastHash = $hash
                $stableSince = [DateTime]::UtcNow
            }
        } catch [System.IO.IOException] {
            $lastHash = $null
            $stableSince = $null
        }
        Start-Sleep -Milliseconds 150
    }
    throw "Mouse Without Borders settings file '$Path' did not settle within $TimeoutSeconds seconds (last hash: $lastHash)."
}
