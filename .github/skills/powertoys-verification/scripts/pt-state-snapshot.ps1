# Paired snapshots. These functions never restart apps or infer which resources a case owns.
. "$PSScriptRoot\pt-file-io.ps1"
. "$PSScriptRoot\pt-session-safety.ps1"

function Get-PtFileSnapshot {
    <# .SYNOPSIS
    Capture exact file bytes and absence. Persist the returned object before a mutation.
    #>
    param([Parameter(Mandatory)][string]$Path)
    $fullPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Path)
    if (Test-Path -LiteralPath $fullPath -PathType Container) { throw "Expected a file, not a directory: $fullPath" }
    $exists = Test-Path -LiteralPath $fullPath -PathType Leaf
    $content = $null
    if ($exists) {
        $content = [Convert]::ToBase64String((Read-PtSharedFileBytes -Path $fullPath))
        $confirmation = [Convert]::ToBase64String((Read-PtSharedFileBytes -Path $fullPath))
        if ($content -cne $confirmation) { throw "File changed during baseline capture: $fullPath" }
    }
    [pscustomobject]@{
        path = $fullPath
        exists = $exists
        base64 = $content
    }
}

function Restore-PtFileSnapshot {
    <# .SYNOPSIS
    Restore bytes/existence without consuming the backup; safe to repeat after partial failure.
    .PARAMETER ExpectedState
    Optional known owned post-state. Requires existing regular files and guards compare/write/readback
    under one exclusive handle. Without it, legacy byte/existence rollback remains unguarded.
    #>
    param([Parameter(Mandatory)]$Snapshot, $ExpectedState)
    if ($PSBoundParameters.ContainsKey('ExpectedState')) {
        # Keep legacy callers compatible; new shared-state callers opt into guarded rollback.
        foreach ($value in @($Snapshot, $ExpectedState)) {
            if ($null -eq $value -or $value.exists -isnot [bool] -or -not $value.exists -or
                $value.path -isnot [string] -or [string]::IsNullOrWhiteSpace($value.path) -or
                $value.base64 -isnot [string]) {
                throw 'Guarded file restore requires existing-file baseline and expected snapshots; use the directory helper for absence.'
            }
            $decoded = [Convert]::FromBase64String($value.base64)
            if ([Convert]::ToBase64String($decoded) -cne $value.base64) { throw 'Invalid snapshot Base64.' }
        }
        $path = [IO.Path]::GetFullPath($Snapshot.path)
        if ($path -cne $Snapshot.path -or $path -ine [IO.Path]::GetFullPath($ExpectedState.path)) {
            throw 'Guarded file restore requires snapshots of the same canonical path.'
        }
        for ($part = $path; $part; $part = [IO.Path]::GetDirectoryName($part)) {
            if ([IO.File]::Exists($part) -or [IO.Directory]::Exists($part)) {
                if ([IO.File]::GetAttributes($part) -band [IO.FileAttributes]::ReparsePoint) {
                    throw "Guarded file restore does not follow reparse points: $part"
                }
            }
        }
        $stream = [IO.File]::Open($path, [IO.FileMode]::Open, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
        try {
            $buffer = [IO.MemoryStream]::new()
            try { $stream.CopyTo($buffer); $currentBase64 = [Convert]::ToBase64String($buffer.ToArray()) }
            finally { $buffer.Dispose() }
            if ($currentBase64 -cne $Snapshot.base64 -and $currentBase64 -cne $ExpectedState.base64) {
                throw "File restore conflict: $path changed outside the declared operation."
            }
            if ($currentBase64 -cne $Snapshot.base64) {
                $bytes = [Convert]::FromBase64String($Snapshot.base64)
                $stream.Position = 0
                $stream.Write($bytes, 0, $bytes.Length)
                $stream.SetLength($bytes.Length)
                $stream.Flush($true)
            }
            $stream.Position = 0
            $buffer = [IO.MemoryStream]::new()
            try { $stream.CopyTo($buffer); $actual = [Convert]::ToBase64String($buffer.ToArray()) }
            finally { $buffer.Dispose() }
            if ($actual -cne $Snapshot.base64) { throw "Guarded file restore did not match: $path" }
            return [pscustomobject]@{ path = $path; exists = $true; base64 = $actual }
        } finally { $stream.Dispose() }
    }
    $current = Get-PtFileSnapshot -Path $Snapshot.path
    if ($current.exists -eq $Snapshot.exists -and $current.base64 -ceq $Snapshot.base64) { return $current }
    if (Test-Path -LiteralPath $Snapshot.path -PathType Container) { throw "Restore conflict: a directory occupies $($Snapshot.path)." }
    if ($Snapshot.exists) {
        [IO.File]::WriteAllBytes($Snapshot.path, [Convert]::FromBase64String($Snapshot.base64))
    } elseif (Test-Path -LiteralPath $Snapshot.path -PathType Leaf) {
        Remove-Item -LiteralPath $Snapshot.path -ErrorAction Stop
    }
    $actual = Get-PtFileSnapshot -Path $Snapshot.path
    if ($actual.exists -ne $Snapshot.exists -or $actual.base64 -cne $Snapshot.base64) { throw "File restore did not match: $($Snapshot.path)" }
    $actual
}

function Get-PtRegistrySnapshot {
    <#
    .SYNOPSIS
    Capture explicitly selected HKCU value names, kinds and raw values, never a provider object.
    .NOTES
    Other values/subkeys are outside the restore scope. Do not use registry writes to restore
    taskbar pin/order state; that must be restored through normal taskbar UI.
    #>
    param([Parameter(Mandatory)][string]$SubKey, [Parameter(Mandatory)][AllowEmptyString()][string[]]$ValueNames)
    if (-not $SubKey.Trim('\') -or $SubKey.StartsWith('\')) { throw 'Specify a non-root HKCU subkey.' }
    $key = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($SubKey, $false)
    try {
        $names = if ($null -ne $key) { $key.GetValueNames() } else { @() }
        $values = @(foreach ($name in $ValueNames) {
            $exists = $names -contains $name
            $kind = if ($exists) { $key.GetValueKind($name).ToString() } else { $null }
            $raw = if ($exists) { ,$key.GetValue($name, $null, [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames) } else { $null }
            [pscustomobject]@{
                name = $name; exists = $exists; kind = $kind
                value = $(if ($kind -in 'Binary','None') { [Convert]::ToBase64String([byte[]]$raw) }
                    elseif ($kind -eq 'MultiString') { ,([string[]]$raw) } else { $raw })
            }
        })
        [pscustomobject]@{ subKey = $SubKey; keyExists = ($null -ne $key); values = $values }
    } finally { if ($null -ne $key) { $key.Dispose() } }
}

function Restore-PtRegistrySnapshot {
    <# .SYNOPSIS
    Restore only selected HKCU values still at their attributed post-state. Quiesce writers first.
    #>
    param([Parameter(Mandatory)]$Snapshot, [Parameter(Mandatory)]$ExpectedState)
    if (-not $Snapshot.subKey.Trim('\') -or $Snapshot.subKey.StartsWith('\')) { throw 'Refusing a root registry restore.' }
    if ($Snapshot.subKey -ine $ExpectedState.subKey -or $Snapshot.values.Count -ne $ExpectedState.values.Count) {
        throw 'Registry snapshots must select the same key and values.'
    }
    $current = Get-PtRegistrySnapshot -SubKey $Snapshot.subKey -ValueNames @($Snapshot.values.name)
    if ($current.keyExists -ne $Snapshot.keyExists -and $current.keyExists -ne $ExpectedState.keyExists) {
        throw 'Registry key existence changed outside the declared operation.'
    }
    $changes = @(for ($i = 0; $i -lt $Snapshot.values.Count; $i++) {
        $value = $Snapshot.values[$i]
        $expected = $ExpectedState.values[$i]
        if ($value.name -cne $expected.name) { throw 'Registry snapshots must use the same ordered value names.' }
        $observed = ConvertTo-Json $current.values[$i] -Depth 10 -Compress
        if ($observed -ceq (ConvertTo-Json $value -Depth 10 -Compress)) { continue }
        if ($observed -cne (ConvertTo-Json $expected -Depth 10 -Compress)) {
            throw "Registry restore conflict for '$($value.name)'; no values written."
        }
        $value
    })
    if (-not $changes.Count -and $current.keyExists -eq $Snapshot.keyExists) { return $current }
    $key = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($Snapshot.subKey, $true)
    if ($null -eq $key -and ($Snapshot.keyExists -or @($Snapshot.values | Where-Object exists).Count)) {
        $key = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey($Snapshot.subKey)
    }
    if ($null -ne $key) {
        try {
            if (-not $Snapshot.keyExists -and ($key.SubKeyCount -or @($key.GetValueNames() | Where-Object { $_ -notin $Snapshot.values.name }).Count)) {
                throw 'Registry restore conflict: unrelated contents in run-created key.'
            }
            foreach ($value in $changes) {
                $fresh = Get-PtRegistrySnapshot -SubKey $Snapshot.subKey -ValueNames @($value.name)
                $prior = $current.values | Where-Object name -CEQ $value.name
                if ((ConvertTo-Json $fresh.values[0] -Depth 10 -Compress) -cne (ConvertTo-Json $prior -Depth 10 -Compress)) {
                    throw 'Registry value changed after precheck; restoration may be partial.'
                }
                if (-not $value.exists) { $key.DeleteValue($value.name, $false); continue }
                $kind = [Microsoft.Win32.RegistryValueKind]$value.kind
                $raw = switch ($value.kind) {
                    { $_ -in 'Binary','None' } { ,([Convert]::FromBase64String($value.value)); break }
                    'DWord' { [int]$value.value; break }
                    'QWord' { [long]$value.value; break }
                    'MultiString' { ,([string[]]$value.value); break }
                    default { [string]$value.value }
                }
                $key.SetValue($value.name, $raw, $kind)
            }
            $empty = $key.ValueCount -eq 0 -and $key.SubKeyCount -eq 0
        } finally { $key.Dispose() }
        if (-not $Snapshot.keyExists) {
            if (-not $empty) { throw "Registry restore conflict: new unrelated contents remain in HKCU\$($Snapshot.subKey)." }
            [Microsoft.Win32.Registry]::CurrentUser.DeleteSubKey($Snapshot.subKey, $false)
        }
    }
    $actual = Get-PtRegistrySnapshot -SubKey $Snapshot.subKey -ValueNames @($Snapshot.values.name)
    if (($actual | ConvertTo-Json -Depth 10 -Compress) -cne ($Snapshot | ConvertTo-Json -Depth 10 -Compress)) {
        throw "Registry restore did not match: HKCU\$($Snapshot.subKey)"
    }
    $actual
}

function Get-PtWindowIdentity {
    <# .SYNOPSIS
    Track HWND, owner PID, process start time and class; a recycled PID/HWND is not the same target.
    #>
    param([Parameter(Mandatory)][long]$Hwnd)
    $window = Get-PtNativeWindow -Hwnd $Hwnd
    $process = Get-Process -Id $window.ProcessId -ErrorAction Stop
    [pscustomobject]@{
        hwnd = $Hwnd; processId = $window.ProcessId
        processStartTicks = $process.StartTime.ToUniversalTime().Ticks
        className = $window.ClassName
    }
}

function Assert-PtWindowIdentity {
    <# .SYNOPSIS
    Reject stale/replaced windows before restoration or closing a tracked fixture.
    #>
    param([Parameter(Mandatory)]$Identity)
    $current = Get-PtWindowIdentity -Hwnd $Identity.hwnd
    if (($current | ConvertTo-Json -Compress) -cne ($Identity | ConvertTo-Json -Compress)) {
        throw "Window identity changed; refusing to act on HWND $($Identity.hwnd)."
    }
}

function Get-PtWindowSnapshot {
    <# .SYNOPSIS
    Capture complete native WINDOWPLACEMENT and visibility, not just the rendered rectangle.
    #>
    param([Parameter(Mandatory)][long]$Hwnd)
    $identity = Get-PtWindowIdentity -Hwnd $Hwnd
    [pscustomobject]@{
        identity = $identity
        placement = [PtDesktop]::Placement([IntPtr]$Hwnd)
        visible = [PtDesktop]::IsWindowVisible([IntPtr]$Hwnd)
    }
}

function Restore-PtWindowSnapshot {
    <# .SYNOPSIS
    Restore a surviving tracked window. Never substitute another window by title/process name.
    #>
    param([Parameter(Mandatory)]$Snapshot)
    Assert-PtWindowIdentity -Identity $Snapshot.identity
    $h = [IntPtr][long]$Snapshot.identity.hwnd
    $expected = $Snapshot | ConvertTo-Json -Depth 8 -Compress
    $actual = Get-PtWindowSnapshot -Hwnd $h.ToInt64()
    if (($actual | ConvertTo-Json -Depth 8 -Compress) -ceq $expected) { return $actual }
    $original = $Snapshot.placement
    $placement = [PtDesktop+PLACEMENT]::new()
    $placement.flags = $original.flags
    $placement.showCmd = $original.showCmd
    # Assign nested value types whole: changing a boxed field would only modify a copy.
    $placement.ptMinPosition = [PtDesktop+POINT]@{ X = $original.ptMinPosition.X; Y = $original.ptMinPosition.Y }
    $placement.ptMaxPosition = [PtDesktop+POINT]@{ X = $original.ptMaxPosition.X; Y = $original.ptMaxPosition.Y }
    $placement.rcNormalPosition = [PtDesktop+RECT]@{
        Left = $original.rcNormalPosition.Left; Top = $original.rcNormalPosition.Top
        Right = $original.rcNormalPosition.Right; Bottom = $original.rcNormalPosition.Bottom
    }
    [PtDesktop]::Place($h, $placement)
    if (-not $Snapshot.visible) { [void][PtDesktop]::ShowWindow($h, 0) }
    $actual = Get-PtWindowSnapshot -Hwnd $h.ToInt64()
    if (($actual | ConvertTo-Json -Depth 8 -Compress) -cne $expected -and
        $original.ptMinPosition.X -eq -32000 -and $original.ptMinPosition.Y -eq -32000) {
        [void][PtDesktop]::ShowWindow($h, 6)
        [void][PtDesktop]::ShowWindow($h, $original.showCmd)
        if (-not $Snapshot.visible) { [void][PtDesktop]::ShowWindow($h, 0) }
    }
    Wait-PtCondition -Description "complete placement restoration for HWND $h" -TimeoutSeconds 3 -Probe {
        $actual = Get-PtWindowSnapshot -Hwnd $h.ToInt64()
        if (($actual | ConvertTo-Json -Depth 8 -Compress) -ceq $expected) { $actual }
    }
}

function Get-PtDesktopSnapshot {
    <# .SYNOPSIS
    Capture only explicitly affected windows plus original foreground identity and pointer.
    #>
    param([long[]]$WindowHwnd = @())
    $foreground = [PtDesktop]::GetForegroundWindow().ToInt64()
    if (-not $foreground) { throw 'Cannot capture desktop baseline without a foreground window.' }
    $point = [PtDesktop+POINT]::new()
    if (-not [PtDesktop]::GetCursorPos([ref]$point)) { throw 'Cannot capture pointer position.' }
    [pscustomobject]@{
        coordinateSpace = 'Physical'
        foreground = Get-PtWindowIdentity -Hwnd $foreground
        pointer = $point
        windows = @(foreach ($h in $WindowHwnd) { Get-PtWindowSnapshot -Hwnd $h })
    }
}

function Restore-PtPointerPosition {
    <#
    .SYNOPSIS
    Restore a physical pointer position once, or verify an already-restored position without input.
    #>
    param([Parameter(Mandatory)]$Point)
    foreach($coordinate in 'X','Y'){
        if(($Point.$coordinate -isnot [int] -and $Point.$coordinate -isnot [long]) -or
            $Point.$coordinate -lt [int]::MinValue -or $Point.$coordinate -gt [int]::MaxValue){
            throw 'Pointer restoration requires explicit integer physical X/Y coordinates.'
        }
    }
    $actual=[PtDesktop+POINT]::new()
    if(-not [PtDesktop]::GetCursorPos([ref]$actual)){throw 'Cannot read pointer before restoration; no pointer input was sent.'}
    if($actual.X -eq $Point.X -and $actual.Y -eq $Point.Y){return $actual}
    if(-not [PtDesktop]::SetCursorPos($Point.X,$Point.Y)){
        throw "Pointer restore failed: SetCursorPos refused ($($Point.X),$($Point.Y)); foreground HWND $([PtDesktop]::GetForegroundWindow().ToInt64()). Restore while the owned interaction window is still active, before returning to a higher-integrity foreground."
    }
    if(-not [PtDesktop]::GetCursorPos([ref]$actual) -or $actual.X -ne $Point.X -or $actual.Y -ne $Point.Y){
        throw 'Pointer restore comparison failed after the single position request.'
    }
    $actual
}

function Restore-PtDesktopSnapshot {
    <# .SYNOPSIS
    Attempt every restoration, then surface all errors; never mask partial cleanup as success.
    #>
    param([Parameter(Mandatory)]$Snapshot)
    if($Snapshot.coordinateSpace -cne 'Physical'){
        throw 'Desktop snapshot has unspecified coordinate units; do not replay a legacy DPI-dependent pointer position.'
    }
    $errors = [Collections.Generic.List[string]]::new()
    foreach ($window in $Snapshot.windows) {
        try { Restore-PtWindowSnapshot -Snapshot $window | Out-Null }
        catch { $errors.Add($_.Exception.Message) }
    }
    try { Restore-PtPointerPosition -Point $Snapshot.pointer | Out-Null }
    catch { $errors.Add($_.Exception.Message) }
    try {
        Assert-PtWindowIdentity -Identity $Snapshot.foreground
        Assert-PtForegroundOrAbort -Hwnd $Snapshot.foreground.hwnd
    } catch { $errors.Add($_.Exception.Message) }
    $point = [PtDesktop+POINT]::new()
    if (-not [PtDesktop]::GetCursorPos([ref]$point) -or $point.X -ne $Snapshot.pointer.X -or $point.Y -ne $Snapshot.pointer.Y) {
        $errors.Add('Pointer restore comparison failed.')
    }
    if ($errors.Count) { throw "Desktop restoration incomplete: $($errors -join '; ')" }
    Get-PtDesktopSnapshot -WindowHwnd @(foreach ($window in $Snapshot.windows) { $window.identity.hwnd })
}

function Test-PtTrackedWindowClosed {
    <#.SYNOPSIS
    Observe disappearance without reading a destroyed HWND; reject a reused identity.
    #>
    param([Parameter(Mandatory)]$Identity,[switch]$AllowHidden)
    if(-not [PtDesktop]::IsWindow([IntPtr][long]$Identity.hwnd)){return $true}
    try {
        Assert-PtWindowIdentity $Identity
        $window=Get-PtNativeWindow -Hwnd $Identity.hwnd
        return $AllowHidden.IsPresent -and -not $window.Visible
    } catch {
        if(-not [PtDesktop]::IsWindow([IntPtr][long]$Identity.hwnd)){return $true}
        throw
    }
}

function Wait-PtTrackedWindowClosed {
    param([Parameter(Mandatory)]$Identity,[switch]$AllowHidden,
        [ValidateRange(0.1,30)][double]$TimeoutSeconds=5)
    Wait-PtCondition -Description "tracked HWND $($Identity.hwnd) to close" -TimeoutSeconds $TimeoutSeconds -Probe {
        Test-PtTrackedWindowClosed -Identity $Identity -AllowHidden:$AllowHidden
    }|Out-Null
}

function Close-PtTrackedWindow {
    <# .SYNOPSIS
    Request normal close for an owned fixture after checking identity; never kill its shared host.
    #>
    param([Parameter(Mandatory)]$Identity)
    Assert-PtWindowRelease -Identity $Identity
    Assert-PtWindowIdentity -Identity $Identity
    if (-not [PtDesktop]::PostMessage([IntPtr][long]$Identity.hwnd, 0x10, [IntPtr]::Zero, [IntPtr]::Zero)) {
        throw "WM_CLOSE failed for HWND $($Identity.hwnd)."
    }
    Wait-PtTrackedWindowClosed -Identity $Identity
}
